using ToroSquad.Modules.Updates.Domain.Resets;

namespace ToroSquad.Modules.Updates.Domain.Games;

/// <summary>
/// Limit resets of OpenAI Codex, Anthropic Claude and Google Antigravity. Not games, but followed like one: each is switched
/// on by itself, has its own history and its own channel — which it must have, because these notices never go to the channel
/// the game updates share.
/// </summary>
public static class AiResetGames
{
    public const string Provider = "ai-resets";

    public static GameUpdateDefinition Codex { get; } = Define("codex-limits", "OpenAI Codex", "Codex", ResetProducts.Codex,
        new NoticeCardStyle(0x10A37F, "🟢", LimitsAreQuotas: false, now => Sample(
            new NoticeOffer(NoticeOfferKind.Reset, NoticeStage.MostlyDone) { Audience = [NoticeAudience.Paid] }))
        { GrantHowToKey = "updates.notice.how.codex" });

    public static GameUpdateDefinition Claude { get; } = Define("claude-limits", "Anthropic Claude", "Claude", ResetProducts.Claude,
        new NoticeCardStyle(0xD97757, "🟠", LimitsAreQuotas: false, now => Sample(
            new NoticeOffer(NoticeOfferKind.Grant, NoticeStage.Completed)
            {
                Audience = [NoticeAudience.Pro, NoticeAudience.Max, NoticeAudience.Team],
                Until = now.AddDays(7),
                Conditions = [new NoticeCondition(NoticeTerm.OneUse)],
            }))
        { GrantHowToKey = "updates.notice.how.claude" });

    public static GameUpdateDefinition Antigravity { get; } = Define("antigravity", "Google Antigravity", "Antigravity", ResetProducts.Antigravity,
        new NoticeCardStyle(0x4285F4, "🔵", LimitsAreQuotas: true, now => Sample(
            new NoticeOffer(NoticeOfferKind.Reset, NoticeStage.RollingOut) { Models = ["Gemini"] })));

    private static UpdateNotice Sample(NoticeOffer offer) => new([offer]);

    private static GameUpdateDefinition Define(string key, string name, string shortName, ResetProduct product, NoticeCardStyle card) =>
        new(key, name, shortName, Provider, product.Id, new ResetClassifier()) { RequiresOwnChannel = true, NoticeCard = card };
}
