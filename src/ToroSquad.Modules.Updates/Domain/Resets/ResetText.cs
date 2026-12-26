using System.Globalization;
using System.Text.RegularExpressions;

namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>What the wording of an announcement proves about a reset. Weaker readings win over stronger ones.</summary>
public enum ResetWording
{
    /// <summary>The text does not say (or there is none).</summary>
    Unclear = 0,

    /// <summary>Called off or postponed.</summary>
    Withdrawn = 1,

    /// <summary>Will happen.</summary>
    Pending = 2,

    /// <summary>Is happening.</summary>
    Rolling = 3,

    /// <summary>Has reached most accounts.</summary>
    Mostly = 4,

    /// <summary>Has happened.</summary>
    Completed = 5,
}

/// <summary>A temporary increase as an announcement words it. <paramref name="Until"/> is null when its end has no exact time.</summary>
/// <param name="UpTo">The size is a ceiling ("up to 2x"), not what everybody gets.</param>
/// <param name="Limited">The sentence names a condition besides the plans.</param>
public sealed record ResetBoost(string Factor, DateTimeOffset? Until, bool UpTo = false, bool Limited = false);

/// <summary>
/// Reads the few facts TSQ needs from the wording of an announcement: a small, fixed set of English phrases, checked clause
/// by clause. Pure and bounded; a wording it does not know is <see cref="ResetWording.Unclear"/>, never a guess. The text
/// itself is used in memory only — it is not stored, logged or shown.
/// </summary>
public static partial class ResetText
{
    /// <summary>More of a note than this is not read (the sources cut theirs far below it).</summary>
    public const int MaxLength = 1200;

    private static readonly TimeZoneInfo Pacific = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");

    /// <summary>What one clause says. A clause can say more than one thing ("mostly propagated, second one tomorrow").</summary>
    [Flags]
    private enum Says
    {
        Nothing = 0,
        Mostly = 1,
        Delivering = 2,
        Done = 4,
        DoneBarely = 8,
        Now = 16,
        Future = 32,
        CalledOff = 64,
        NotNow = 128,
        Vetoed = 256,
        Giving = 512,
        Happened = Mostly | Delivering | Done,
    }

    /// <summary>Straight quotes, one space, lower case, "pm" without dots; an ellipsis ends a sentence.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var value = text.Length > MaxLength ? text[..MaxLength] : text;
        value = value.Replace('’', '\'').Replace('‘', '\'').Replace("…", " … ", StringComparison.Ordinal).ToLowerInvariant();
        return DottedHalfDay.Replace(Spaces.Replace(value, " ").Trim(), "$1m");
    }

    /// <summary>What the text (already <see cref="Normalize">normalized</see>) proves about its reset.</summary>
    public static ResetWording Read(string text)
    {
        if (text.Length == 0)
            return ResetWording.Unclear;
        var (all, elsewhere, promised, soon, arrives, late, afterAll) = (Says.Nothing, Says.Nothing, false, false, false, false, false);
        foreach (var clause in Clause.Split(text))
        {
            var says = Judge(clause);
            var names = NamesLimits.IsMatch(clause);
            var ahead = says.HasFlag(Says.Future) && !OneMore.IsMatch(clause);
            promised |= ahead && names;
            soon |= ahead && ItWill.IsMatch(clause);
            arrives |= ahead && ItWill.IsMatch(clause) && LaterDay.IsMatch(clause);
            // Only the clause of the delay or the one right behind it: further on, "it" can be the fix.
            var delayed = Any(Postponed, clause) && !DelayedUntil.IsMatch(clause);
            afterAll |= (delayed && UnderWayInside.IsMatch(clause)) || (late && UnderWayNow.IsMatch(clause));
            late = delayed;
            if (!names)
            {
                elsewhere |= says & Says.Happened;
                says &= ~Says.Happened;
            }

            all |= says;
        }

        // "GPT-6.4 has landed. We will reset limits tomorrow." What has landed is not the reset that is only promised.
        if (!promised)
            all |= elsewhere;
        // "It's done. We will reset limits tomorrow." is not about the reset, nor is the end of an incident.
        var done = all.HasFlag(Says.Done) || (all.HasFlag(Says.DoneBarely) && !promised && !soon && (!Incident.IsMatch(text) || ResetIsDone.IsMatch(text)));
        if (all.HasFlag(Says.Mostly))
            return ResetWording.Mostly;
        // "The reset was delayed. It's rolling out now."
        if (!done && afterAll && !promised && !all.HasFlag(Says.CalledOff))
            return ResetWording.Rolling;
        // What is proven to have happened was not called off, whatever else the text denies or was late with.
        if (!done && (all.HasFlag(Says.CalledOff) || (all.HasFlag(Says.NotNow) && (all & (Says.Delivering | Says.Now | Says.Giving)) == 0)))
            return ResetWording.Withdrawn;
        return all.HasFlag(Says.Delivering) ? ResetWording.Rolling
            : done ? ResetWording.Completed
            : all.HasFlag(Says.Now) || (all.HasFlag(Says.Giving) && !arrives) ? ResetWording.Rolling
            : all.HasFlag(Says.Future) ? ResetWording.Pending
            : ResetWording.Unclear;
    }

    private static Says Judge(string clause)
    {
        clause = PastOccasion.Replace(clause, "$1");
        var ours = OtherLanding.Replace(clause, " ");
        var says = Any(Mostly, ours) ? Says.Mostly : Says.Nothing;
        var off = Any(CalledOff, clause) ? Says.CalledOff : Any(NotNow, clause) || Any(Postponed, clause) ? Says.NotNow : Says.Nothing;
        says |= off;
        if (Any(DoneExplicitly, clause))
            return says | Reached(clause);
        if (Any(Veto, clause))
        {
            var rest = Apart.Match(clause) is { Success: true } apart ? clause[(apart.Index + apart.Length)..] : null;
            return rest is null || Any(Veto, rest) || StillOpen.IsMatch(rest) ? says | Says.Vetoed : says | Judge(rest);
        }

        if (off == Says.CalledOff)
            return says;
        var (done, barely, delivering, now, giving) = (End(Done, clause), End(DoneBarely, clause), End(Delivering, clause), End(Now, clause), End(Giving, clause));
        var phrase = new[] { done, barely, delivering, now, giving }.Max();
        var later = Any(Future, clause) || (phrase == 0 && Dated.IsMatch(clause)) ||
                    (phrase > 0 && (LaterTime.IsMatch(clause) || (Promise.Match(clause) is { Success: true } promise && promise.Index < phrase))) ||
                    ((delivering > 0 || now > 0 || giving > 0) && Appointed.IsMatch(clause));
        if (later)
            return says | Says.Future;
        if (delivering > 0 && Any(Delivering, ours))
            says |= Says.Delivering;
        if (done > 0 && Any(Done, ours))
            says |= Reached(clause);
        if (barely > 0)
            says |= Says.DoneBarely;
        // "Postponed" names the reset it postpones; that is not one that is happening.
        return off != Says.Nothing ? says
            : now > 0 ? says | Says.Now
            : giving > 0 ? says | Says.Giving
            : says;
    }

    /// <summary>"… for most accounts" is not all of them, and half of them is a rollout under way.</summary>
    private static Says Reached(string clause) => ForAll.IsMatch(clause) ? Says.Done
        : Most.IsMatch(clause) ? Says.Mostly
        : Some.IsMatch(clause) ? Says.Delivering
        : Says.Done;

    /// <summary>The text only considers, denies or conditions a reset ("we might reset …") and proves nothing else.</summary>
    public static bool OnlyConsiders(string text) => Read(text) == ResetWording.Unclear && Clause.Split(text).Any(s => Any(Veto, s));

    /// <summary>The announced reset is for another day or a later hour than the announcement ("tomorrow", "on Friday", "at 5pm").</summary>
    public static bool NamesLaterDay(string text) => Clause.Split(text).Any(s => LaterDay.IsMatch(s) && Judge(s).HasFlag(Says.Future));

    /// <summary>"The reset is cancelled."</summary>
    public static bool CallsOff(string text) => Clause.Split(text).Any(s => Any(CalledOff, s));

    /// <summary>"The reset is postponed", "no reset today".</summary>
    public static bool Postpones(string text) => Clause.Split(text).Any(s => Any(Postponed, s) || Any(NotNow, s));

    /// <summary>The announcement also hands out a banked reset, or puts one "into your bank".</summary>
    public static bool GrantsToBank(string text) => IntoBank.IsMatch(text) || GivesBanked.IsMatch(text);

    /// <summary>
    /// What the text says besides the banked reset it hands out proves an automatic one as well: "reset limits for all, and gave
    /// Max users a banked reset".
    /// </summary>
    public static bool AlsoResets(string text) => Read(GivesBanked.Replace(text, " ")) is ResetWording.Rolling or ResetWording.Mostly or ResetWording.Completed;

    /// <summary>What is handed out is a banked reset ("we have added a banked reset to …"), not only mentioned.</summary>
    public static bool GivesBankedReset(string text) => GivesBanked.IsMatch(text);

    /// <summary>
    /// How far the banked reset of a text that also announces an automatic one has come: read from the part of the sentence
    /// that names it, because "we have reset limits and will credit one into your bank" is two different stages.
    /// </summary>
    public static ResetWording ReadBank(string text)
    {
        foreach (var part in Part.Split(text).Where(p => IntoBank.IsMatch(p) || Banked.IsMatch(p)))
        {
            if (Any(Veto, part))
                continue;
            if (Promise.IsMatch(part) || LaterTime.IsMatch(part) || Any(Future, part))
                return ResetWording.Pending;
            if (BankDone.IsMatch(part))
                return ResetWording.Completed;
            if (BankNow.IsMatch(part))
                return ResetWording.Rolling;
        }

        // "… gave Pro and Max users a banked reset": the verb stands in the part before.
        var given = Clause.Split(text).FirstOrDefault(c => GivesBanked.IsMatch(c) && !Any(Veto, c) && !Promise.IsMatch(c) && !LaterTime.IsMatch(c));
        return given is not null && BankDone.IsMatch(GivesBanked.Match(given).Value) ? ResetWording.Completed : ResetWording.Unclear;
    }

    public static bool KeepsWeeklySchedule(string text) => WeeklySame.IsMatch(text);

    public static bool NamesAntigravity(string text) => AntigravityName.IsMatch(text);

    /// <summary>
    /// The models the reset is said to cover, in a fixed spelling. Empty: none is named in a form that is understood; whether
    /// the text limits the reset to some all the same says <see cref="LimitsToOtherModels"/>.
    /// </summary>
    public static IReadOnlyList<string> Models(string text)
    {
        if (GeminiModels.Match(text) is { Success: true } gemini)
            return ModelNames.Where(m => gemini.Groups[1].Value.Contains(m, StringComparison.OrdinalIgnoreCase)).ToList();
        if (Clause.Split(text).Where(c => SpeaksOfReset.IsMatch(c)).Select(c => CodexModel.Match(c)).FirstOrDefault(m => m.Success) is { } codex)
            return ["GPT" + codex.Groups[1].Value[3..^5] + "Codex"];
        if (FableModel.Match(text) is { Success: true } fable)
            return ["F" + fable.Groups[1].Value[1..]];
        return FableLimits.IsMatch(text) ? ["Fable"] : [];
    }

    /// <summary>The reset is limited to models, but not in a form <see cref="Models"/> can name: a card must not sound as if it were for all.</summary>
    public static bool LimitsToOtherModels(string text) => Models(text).Count == 0 && Clause.Split(text).Any(c => SpeaksOfReset.IsMatch(c) && OnlyModels.IsMatch(c));

    /// <summary>
    /// Who a reset is for when only the text says it, in the words of a scope ("plus and pro users"), or null. Only from the clause
    /// that speaks of the reset; "everyone" is not returned, because it narrows nothing.
    /// </summary>
    public static string? Recipients(string text)
    {
        foreach (var clause in Clause.Split(text).Where(c => SpeaksOfReset.IsMatch(c) && !Judge(c).HasFlag(Says.Vetoed)))
        {
            // "Thanks to our Pro users, we have reset limits for everyone": whom it thanks is not whom it is for.
            if (ForAll.IsMatch(clause) || (EveryonesLimits.Match(clause) is { Success: true } all && !NamedPlans.IsMatch(all.Groups[1].Value) && !OnlyAffected.IsMatch(all.Groups[1].Value)))
                continue;
            // What is left out is not named; <see cref="ResetRows.Audience"/> marks the rest as incomplete.
            var except = Except.IsMatch(clause) ? " except some" : "";
            if (OnlyAffected.IsMatch(clause))
                return "affected";
            if (SomeUsers.IsMatch(clause))
                return "some";
            if (NamedPlans.Match(clause) is { Success: true } plans)
                return plans.Groups[1].Value.Replace("chatgpt", "", StringComparison.Ordinal).Trim() + " users" + except;
            if (except.Length > 0)
                return "everyone" + except;
        }

        return null;
    }

    /// <summary>
    /// A temporary increase that already applies: one sentence that raises limits by a factor or percentage and names its end.
    /// Permanent raises, sentences without an end, one that starts later and a total ("to 150%") are not one.
    /// </summary>
    public static ResetBoost? Boost(string text, DateTimeOffset announced)
    {
        foreach (var sentence in Sentence.Split(text))
        {
            if (!HasEnd.IsMatch(sentence) || !Raise.IsMatch(sentence) || PermanentRaise.IsMatch(sentence) || StartsLater.IsMatch(sentence) || NoIncrease.IsMatch(sentence) || Multiplier.Match(sentence) is not { Success: true } size)
                continue;
            var end = HasEnd.Match(sentence);
            return new ResetBoost(size.Groups["x"].Success ? size.Groups["x"].Value + "×" : size.Groups["p"].Value + "%", PacificTime(sentence[end.Index..], announced),
                Ceiling.IsMatch(sentence[..size.Index]), HasCondition.IsMatch(sentence));
        }

        return null;
    }

    /// <summary>
    /// "January 3 at 4pm PT" as an instant (with Pacific daylight saving), in the year closest to <paramref name="announced"/>.
    /// Null when the text names no exact time: a day alone is not turned into one.
    /// </summary>
    public static DateTimeOffset? PacificTime(string text, DateTimeOffset announced)
    {
        if (UsDate.Match(text) is not { Success: true } match || !match.Groups[4].Success)
            return null;
        var month = Month.Trim('(', ')')[2..].Split('|').ToList().IndexOf(match.Groups[1].Value) + 1;
        var day = Number(match.Groups[2].Value);
        var hour = Number(match.Groups[4].Value);
        var minute = match.Groups[5].Success ? Number(match.Groups[5].Value) : 0;
        if (hour is < 1 or > 12 || minute > 59)
            return null;
        hour = hour % 12 + (match.Groups[6].Value == "pm" ? 12 : 0);
        var years = match.Groups[3].Success ? [Number(match.Groups[3].Value)] : new[] { announced.Year - 1, announced.Year, announced.Year + 1 };
        return years.Where(y => y is > 2000 and < 2100 && day >= 1 && day <= DateTime.DaysInMonth(y, month))
            .Select(y => new DateTime(y, month, day, hour, minute, 0, DateTimeKind.Unspecified))
            .Where(local => !Pacific.IsInvalidTime(local))
            .Select(local => (DateTimeOffset?)new DateTimeOffset(local, Pacific.GetUtcOffset(local)).ToUniversalTime())
            .OrderBy(at => (at!.Value - announced).Duration())
            .FirstOrDefault();
    }

    private static int Number(string digits) => int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

    private static bool Any(Regex[] phrases, string clause) => phrases.Any(p => p.IsMatch(clause));

    /// <summary>Where the last of the phrases ends in the clause; 0 when there is none.</summary>
    private static int End(Regex[] phrases, string clause) => phrases.Select(p => p.Match(clause)).Where(m => m.Success).Select(m => m.Index + m.Length).DefaultIfEmpty(0).Max();
}
