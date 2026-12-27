using System.Globalization;
using System.Text;
using ToroSquad.Core.Guilds;
using ToroSquad.Core.Localization;
using ToroSquad.Core.Messaging;
using ToroSquad.Modules.Updates.Domain;

namespace ToroSquad.Modules.Updates.Application;

/// <summary>
/// The card of a notice (<see cref="UpdateNotice"/>): title and one block per kind of offer — what it is, how far it has come,
/// who it is for, until when, how it is used — the link to the original announcement, and in the footer the service it was
/// read from (which is not the author). Every sentence is TSQ's own localized text; from a source come only times, plan names
/// and model names out of fixed lists. What is unknown is left out. It never speaks about the reader's own account.
/// </summary>
public sealed class UpdateNoticeCard(ILocalizer localizer)
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById(GuildSettings.DefaultTimeZoneId);

    /// <summary>A deadline announced as a day is that day in California (<see cref="NoticeOffer.UntilDay"/>).</summary>
    private static readonly TimeZoneInfo Pacific = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");

    /// <param name="url">The original announcement; null for the preview's made-up card, which has nothing to link to.</param>
    public MessageEmbed Build(GameUpdateDefinition game, NoticeCardStyle style, IGameUpdateProvider provider, string? url, DateTimeOffset? publishedAt, UpdateNotice notice, string language)
    {
        string T(string key, params object[] args) => localizer.Get(language, key, args);

        var text = new StringBuilder();
        void Line(string line) => text.Append(text.Length == 0 ? "" : "\n").Append(line);

        if (notice.State != NoticeState.Active)
        {
            Line(notice.State switch
            {
                NoticeState.Withdrawn => T("updates.notice.called_off"),
                NoticeState.Lapsed when notice.Offers is [{ At: { } target }, ..] => T("updates.notice.lapsed", Time(target, language)),
                NoticeState.Lapsed => T("updates.notice.lapsed_unknown"),
                _ => T("updates.notice.confirmed_elsewhere"),
            });
        }
        else
        {
            foreach (var kind in notice.Offers.GroupBy(o => o.Kind).OrderBy(g => g.Key))
            {
                if (text.Length > 0)
                    Line("");
                Block(kind.Key, kind.ToList());
            }

            if (notice.WeeklyUnchanged)
                Line(T("updates.notice.weekly_unchanged"));
        }

        var read = T(provider.ReadLinkKey);
        Line("");
        foreach (var via in notice.Via)
        {
            if (provider.CreditLink(via) is { } home)
                Line(T("updates.notice.credit", "[" + via + "](" + home + ")"));
        }

        if (url is null || !notice.Via.Any(via => provider.CreditLink(via) == url)) // without an announcement the credit is the only link
            Line(url is null ? read : "[" + read + "](" + url + ")");
        return new MessageEmbed(Title(game, style, notice, T), text.ToString(), url, [], T("updates.notice.footer", notice.Via.Count > 0 ? string.Join(", ", notice.Via) : provider.DisplayName), publishedAt, style.Color);

        void Block(NoticeOfferKind kind, List<NoticeOffer> offers)
        {
            var first = offers[0];
            Line("**" + T(kind switch
            {
                NoticeOfferKind.Reset => "updates.notice.reset",
                NoticeOfferKind.Grant => "updates.notice.grant",
                _ => "updates.notice.boost",
            }) + "**");
            var measured = kind == NoticeOfferKind.Reset ? notice.MeasuredAt : null;
            Line(measured is null ? Progress(first, language) : T("updates.notice.stage.reset_measured"));
            if (measured is { } measuredAt)
                Line(T("updates.notice.measured_at", Time(measuredAt, language)));
            if (first is { Kind: NoticeOfferKind.Reset, Stage: NoticeStage.Completed, At: { } completed })
                Line(T("updates.notice.completed_at", Time(completed, language)));
            if (first.OtherModels)
                Line(T("updates.notice.models", (first.Models.Count > 0 ? Models(first, T) + ", " : "") + T("updates.notice.audience.other")));
            else if (first.Models.Count > 0)
                Line(T("updates.notice.models", Models(first, T)));
            foreach (var offer in offers)
            {
                var audience = Audience(offer, language);
                if (offers.Count > 1)
                    Line("• **" + (audience ?? T("updates.notice.audience.other")) + "**");
                else if (audience is not null)
                    Line(T("updates.notice.scope", audience));
                if (offer is { UntilDay: true, Until: { } lastDay })
                    Line(T("updates.notice.use_until_day", TimeZoneInfo.ConvertTime(lastDay, Pacific).ToString("d MMMM yyyy", Languages.Culture(language))));
                else if (offer.Until is { } until)
                    Line(T(kind == NoticeOfferKind.Boost ? "updates.notice.ends" : "updates.notice.use_until", Time(until, language), DiscordText.Timestamp(until, 'R')));
                foreach (var condition in offer.Conditions)
                    Line("• " + Condition(condition, language));
            }

            if (kind == NoticeOfferKind.Grant && first.Stage != NoticeStage.Planned && style.GrantHowToKey is { } how)
                Line(T(how));
        }
    }

    /// <summary>The card's title, also where an administrator sees which notice is meant.</summary>
    public static string Title(GameUpdateDefinition game, NoticeCardStyle style, UpdateNotice notice, Func<string, object[], string> text)
    {
        var name = game.ShortName;
        string T(string key, params object[] args) => text(key, args);
        switch (notice.State)
        {
            case NoticeState.Withdrawn:
                return T("updates.notice.title.called_off", name);
            case NoticeState.Lapsed:
                return T("updates.notice.title.lapsed", name);
            case NoticeState.ConfirmedElsewhere:
                return T("updates.notice.title.confirmed_elsewhere", name);
        }

        var lead = notice.Offers.OrderBy(o => o.Kind).First();
        if (lead.Stage == NoticeStage.Planned)
            return T("updates.notice.title.planned", name);
        if (notice.MeasuredAt is not null && lead.Kind == NoticeOfferKind.Reset)
            return T("updates.notice.title.measured", style.Mark, name);
        // Models that cannot all be named are not named in the title either; the card says where they are listed.
        var models = lead.Models.Count == 0 || lead.OtherModels ? null : Models(lead, text);
        if (lead.Kind == NoticeOfferKind.Boost)
        {
            return (lead.Factor is { } factor && factor.EndsWith('%'), lead.FactorUpTo) switch
            {
                (true, false) => T("updates.notice.title.boost_percent", name, lead.Factor![..^1]),
                (true, true) => T("updates.notice.title.boost_percent_up_to", name, lead.Factor![..^1]),
                (false, true) => T("updates.notice.title.boost_up_to", name, lead.Factor ?? ""),
                _ => T("updates.notice.title.boost", name, lead.Factor ?? ""),
            };
        }

        if (lead.Kind == NoticeOfferKind.Grant)
            return models is null ? T("updates.notice.title.grant", name) : T("updates.notice.title.grant_models", name, models);
        // Only announced: the title must not sound as if it had begun.
        var key = (lead.Stage, style.LimitsAreQuotas, models is not null) switch
        {
            (NoticeStage.Announced, false, false) => "updates.notice.title.limits_announced",
            (NoticeStage.Announced, false, true) => "updates.notice.title.limits_models_announced",
            (NoticeStage.Announced, true, false) => "updates.notice.title.quota_announced",
            (NoticeStage.Announced, true, true) => "updates.notice.title.quota_models_announced",
            (NoticeStage.Completed, false, false) => "updates.notice.title.limits_done",
            (NoticeStage.Completed, false, true) => "updates.notice.title.limits_models_done",
            (NoticeStage.Completed, true, false) => "updates.notice.title.quota_done",
            (NoticeStage.Completed, true, true) => "updates.notice.title.quota_models_done",
            (_, false, false) => "updates.notice.title.limits",
            (_, false, true) => "updates.notice.title.limits_models",
            (_, true, false) => "updates.notice.title.quota",
            _ => "updates.notice.title.quota_models",
        };
        return models is null ? T(key, style.Mark, name) : T(key, style.Mark, name, models);
    }

    private string Progress(NoticeOffer offer, string language) => (offer.Kind, offer.Stage) switch
    {
        (_, NoticeStage.Planned) => localizer.Get(language, "updates.notice.stage.planned", offer.At is { } at ? Time(at, language) : "—", offer.At is { } relative ? DiscordText.Timestamp(relative, 'R') : "—"),
        (NoticeOfferKind.Boost, _) => localizer.Get(language, "updates.notice.stage.boost"),
        (NoticeOfferKind.Grant, NoticeStage.Completed) => localizer.Get(language, "updates.notice.stage.grant_completed"),
        (NoticeOfferKind.Grant, NoticeStage.MostlyDone) => localizer.Get(language, "updates.notice.stage.grant_mostly"),
        (NoticeOfferKind.Grant, NoticeStage.RollingOut) => localizer.Get(language, "updates.notice.stage.grant_rolling"),
        (NoticeOfferKind.Grant, _) => localizer.Get(language, "updates.notice.stage.grant_announced"),
        (_, NoticeStage.Completed) => localizer.Get(language, "updates.notice.stage.reset_completed"),
        (_, NoticeStage.MostlyDone) => localizer.Get(language, "updates.notice.stage.reset_mostly"),
        (_, NoticeStage.RollingOut) => localizer.Get(language, "updates.notice.stage.reset_rolling"),
        _ => localizer.Get(language, "updates.notice.stage.reset_announced"),
    };

    private string? Audience(NoticeOffer offer, string language)
    {
        if (offer.Audience.Count == 0)
            return null;
        // "Affected Pro and Max users" are not Pro, Max and the affected ones: the restriction applies to the plans it stands with.
        var plans = offer.Audience.Where(a => a is not (NoticeAudience.Affected or NoticeAudience.Eligible or NoticeAudience.Other)).ToList();
        if (plans.Count == 0 || plans.Contains(NoticeAudience.Everyone) || plans.Count == offer.Audience.Count(a => a != NoticeAudience.Other))
            return Names(offer.Audience);
        var restricted = localizer.Get(language, offer.Audience.Contains(NoticeAudience.Affected) ? "updates.notice.audience.affected_of" : "updates.notice.audience.eligible_of", Names(plans));
        return offer.Audience.Contains(NoticeAudience.Other) ? restricted + ", " + Names([NoticeAudience.Other]) : restricted;

        string Names(IEnumerable<NoticeAudience> audience) => string.Join(", ", audience.Select(a => a switch
        {
            NoticeAudience.Everyone => localizer.Get(language, "updates.notice.audience.everyone"),
            NoticeAudience.Paid => localizer.Get(language, "updates.notice.audience.paid"),
            NoticeAudience.Free => "Free",
            NoticeAudience.Plus => "Plus",
            NoticeAudience.Pro => "Pro",
            NoticeAudience.Max => "Max",
            NoticeAudience.Ultra => "Ultra",
            NoticeAudience.Team => "Team",
            NoticeAudience.TeamStandard => localizer.Get(language, "updates.notice.audience.team_standard"),
            NoticeAudience.TeamPremium => localizer.Get(language, "updates.notice.audience.team_premium"),
            NoticeAudience.Business => "Business",
            NoticeAudience.Enterprise => "Enterprise",
            NoticeAudience.EnterpriseSeats => localizer.Get(language, "updates.notice.audience.enterprise_seats"),
            NoticeAudience.Edu => "Edu",
            NoticeAudience.Affected => localizer.Get(language, "updates.notice.audience.affected"),
            NoticeAudience.Eligible => localizer.Get(language, "updates.notice.audience.eligible"),
            _ => localizer.Get(language, "updates.notice.audience.other"),
        }));
    }

    private string Condition(NoticeCondition condition, string language) => condition switch
    {
        { Term: NoticeTerm.OneUse } => localizer.Get(language, "updates.notice.term.one_use"),
        { Term: NoticeTerm.AllLimits } => localizer.Get(language, "updates.notice.term.all_limits"),
        { Term: NoticeTerm.SubscribedBefore, At: { } before } => localizer.Get(language, "updates.notice.term.subscribed_before", Time(before, language)),
        { Term: NoticeTerm.HipaaExcluded } => localizer.Get(language, "updates.notice.term.hipaa"),
        { Term: NoticeTerm.ByTenure } => localizer.Get(language, "updates.notice.term.tenure"),
        _ => localizer.Get(language, "updates.notice.term.other"),
    };

    /// <summary>"Gemini ve Argon": names from a fixed list, still defused like any other name.</summary>
    private static string Models(NoticeOffer offer, Func<string, object[], string> text)
    {
        var names = offer.Models.Take(4).Select(m => DiscordText.UntrustedPlain(m, 40)).ToList();
        return names.Count < 2 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " " + text("updates.notice.and", []) + " " + names[^1];
    }

    /// <summary>Date, year and time in Turkey, named as such; stored times are UTC.</summary>
    private string Time(DateTimeOffset at, string language) =>
        localizer.Get(language, "updates.notice.time", TimeZoneInfo.ConvertTime(at, Istanbul).ToString("d MMMM yyyy HH:mm", Languages.Culture(language)));
}
