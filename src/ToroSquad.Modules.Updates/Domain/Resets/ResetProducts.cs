namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>
/// One AI service whose limit resets can be followed: how each source names it, and whose posts count as its announcements.
/// </summary>
/// <param name="Id">The product at the first source, and the definition's <see cref="GameUpdateDefinition.ProviderGameId"/>.</param>
/// <param name="CatalogId">The product's branch at the second source.</param>
/// <param name="CatalogFreshness">The second source's own field that says whether that branch is up to date.</param>
/// <param name="Accounts">
/// The accounts whose posts are accepted, in their own spelling (docs/updates/AI_RESETS.md lists the evidence for each).
/// A display name proves nothing; a row that rests on any other account is not used.
/// </param>
/// <param name="NeedsContext">
/// The second source's branch covers more than this product: a row it has alone must name the product itself.
/// </param>
/// <param name="Monitored">A third source measures this product's resets on accounts of its own (<see cref="ResetSighting"/>).</param>
public sealed record ResetProduct(string Id, string CatalogId, string CatalogFreshness, IReadOnlyList<string> Accounts, bool NeedsContext = false, bool Monitored = false)
{
    /// <summary>The account in the spelling TSQ writes, or null when it is not accepted.</summary>
    public string? Accept(string account) => Accounts.FirstOrDefault(a => string.Equals(a, account, StringComparison.OrdinalIgnoreCase));
}

public static class ResetProducts
{
    public static ResetProduct Codex { get; } = new("codex", "codex", "codexSync", ["thsottiaux", "OpenAI", "OpenAIDevs"], Monitored: true);

    public static ResetProduct Claude { get; } = new("claude", "claude", "detector", ["ClaudeDevs", "claudeai", "lydiahallie", "bcherny"]);

    public static ResetProduct Antigravity { get; } = new("antigravity", "gemini", "geminiSync", ["antigravity", "_mohansolo"], NeedsContext: true);

    public static IReadOnlyList<ResetProduct> All { get; } = [Codex, Claude, Antigravity];

    public static ResetProduct? Find(string id) => All.FirstOrDefault(p => p.Id == id);
}
