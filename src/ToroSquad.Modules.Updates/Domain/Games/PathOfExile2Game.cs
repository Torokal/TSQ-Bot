namespace ToroSquad.Modules.Updates.Domain.Games;

/// <summary>
/// Path of Exile 2, followed through All Patch Notes' published RSS feed of the game (an index of Grinding Gear Games'
/// official patch notes, run independently of GGG). The feed gives a title, the All Patch Notes page of the notes, a GUID and
/// a publication time per post — not the notes themselves, and no category. Its optional description is an AI-written
/// summary and is never read.
/// </summary>
public static class PathOfExile2Game
{
    public const string Key = "poe2";

    /// <summary>The game's slug at All Patch Notes (<c>/g/path-of-exile-2</c>).</summary>
    public const string FeedSlug = "path-of-exile-2";

    public static GameUpdateDefinition Definition { get; } =
        new(Key, "Path of Exile 2", "Path of Exile 2", "allpatchnotes", FeedSlug, new PathOfExile2UpdateClassifier());
}

/// <summary>
/// Which posts of the Path of Exile 2 feed are patch notes. The feed carries nothing but a title to decide on (no category,
/// no change list; the description is an AI summary and is not read), so the rule is the title, deterministic and small:
/// <list type="number">
/// <item>A title that names something else — the store, supporter packs, Twitch drops, player counts, contests, trailers,
/// guides, livestreams — is not an update (<c>excluded_topic</c>).</item>
/// <item>A title that announces only a restart or maintenance ("0.5.5h Restart", "Server Maintenance") is not a patch
/// (<c>maintenance_or_restart</c>).</item>
/// <item>A title that names Path of Exile 1 is ambiguous (<c>other_game_title</c>): the feed is the second game's.</item>
/// <item>A title that names a patch kind is an update, the kind being the reason: Hotfix ("1.0.0 Hotfix", "1.0.0 Hotfix 9")
/// → <c>hotfix</c>; Patch Notes ("0.5.5h Patch Notes") → <c>patch_notes</c>; Content Update ("Content Update 1.0.0 — Path of
/// Exile 2: Full Release") → <c>content_update</c>.</item>
/// <item>Anything else is ambiguous (<c>untyped_title</c>), shown in status and the log, never posted. A version number
/// alone, or the word "update" alone, is not a patch kind.</item>
/// </list>
/// No version or hotfix number is listed anywhere: the kind words decide, whatever the numbers are.
/// </summary>
public sealed class PathOfExile2UpdateClassifier : IGameUpdateClassifier
{
    private static readonly (string Phrase, string Kind)[] Kinds =
    [
        ("hotfixes", "hotfix"),
        ("hotfix", "hotfix"),
        ("patch notes", "patch_notes"),
        ("content update", "content_update"),
    ];

    private static readonly string[] NotAnUpdate =
    [
        // Whole phrases where a single word could also appear in a patch title ("item drops", "players stuck in …").
        "store", "shop", "supporter", "supporter pack", "supporter packs", "bundle", "bundles", "sale", "twitch", "twitch drops",
        "player count", "concurrent players", "contest", "competition", "giveaway", "trailer", "teaser", "guide", "guides", "livestream",
        "interview", "podcast", "merch", "microtransaction", "microtransactions",
    ];

    private static readonly string[] MaintenanceOrRestart = ["restart", "restarts", "maintenance", "downtime", "outage", "server issue", "server issues"];

    private static readonly string[] OtherGame = ["path of exile 1", "poe 1", "poe1"];

    public UpdateClassificationResult Classify(GameUpdateCandidate candidate)
    {
        var title = UpdateText.Normalize(candidate.Title);
        if (title.Length == 0)
            return new(UpdateClassification.Ambiguous, "no_title");
        if (NotAnUpdate.Any(p => UpdateText.ContainsWord(title, p)))
            return new(UpdateClassification.NotUpdate, "excluded_topic");
        if (MaintenanceOrRestart.Any(p => UpdateText.ContainsWord(title, p)))
            return new(UpdateClassification.NotUpdate, "maintenance_or_restart");
        if (OtherGame.Any(p => UpdateText.ContainsWord(title, p)))
            return new(UpdateClassification.Ambiguous, "other_game_title");
        var kind = Kinds.FirstOrDefault(k => UpdateText.ContainsWord(title, k.Phrase)).Kind;
        return kind is null ? new(UpdateClassification.Ambiguous, "untyped_title") : new(UpdateClassification.Update, kind);
    }
}
