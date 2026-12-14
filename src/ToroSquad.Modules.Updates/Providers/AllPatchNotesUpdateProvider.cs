using System.Globalization;
using Microsoft.Extensions.Options;
using ToroSquad.Modules.Updates.Domain;

namespace ToroSquad.Modules.Updates.Providers;

/// <summary>Section "Updates:AllPatchNotes": how often a game's feed is read. A project choice — the site documents no quota.</summary>
public sealed class AllPatchNotesOptions
{
    public const string Section = "Updates:AllPatchNotes";

    /// <summary>Shortest time between two rounds for one game (the feed answers "max-age=0": it declares no cache lifetime).</summary>
    public int PollIntervalMinutes { get; set; } = 15;

    public IReadOnlyList<string> Validate() =>
        PollIntervalMinutes is < 5 or > 240 ? [Section + ":PollIntervalMinutes must be between 5 and 240"] : [];
}

/// <summary>
/// All Patch Notes' published RSS feed of a game (<see cref="GameUpdateDefinition.ProviderGameId"/> is the game's slug there,
/// e.g. <c>path-of-exile-2</c>). An independent index of official patch notes — the card names it as the source ("All
/// Patch Notes"), never as the publisher. One GET of the feed per round, whatever the number of guilds; the request itself is
/// <see cref="ProviderHttp.GetXmlAsync"/>. The feed's links are never visited.
/// <para>The feed is a window of the newest posts (38 on 2026-12-14); paging and the full archive are not part of it. When
/// the oldest post of an answer is newer than the module's catch-up point, posts in between may not have been seen: the
/// round says so in its detail (<c>partial: …</c>) instead of claiming full coverage, without guessing how many.</para>
/// </summary>
public sealed class AllPatchNotesUpdateProvider(ProviderHttp http, IOptions<AllPatchNotesOptions> options, TimeProvider clock) : IGameUpdateProvider
{
    public const string ProviderId = "allpatchnotes";
    public const string HttpClientName = "updates-allpatchnotes";

    public string Provider => ProviderId;

    public string DisplayName => "All Patch Notes";

    public string ReadLinkKey => "updates.card.read_patch_notes";

    /// <summary>The feed says notes were published — not that a change is live in the game.</summary>
    public string CardLineKey => "updates.card.line_patch_notes";

    public TimeSpan? MinimumPollInterval => TimeSpan.FromMinutes(options.Value.PollIntervalMinutes);

    public bool IsCanonicalUrl(string url) => AllPatchNotesUrl.IsPostLink(url);

    public Task<UpdateFetchResult> FetchAsync(GameUpdateDefinition game, CancellationToken cancellationToken) => FetchAsync(game, UpdateFetchContext.None, cancellationToken);

    public async Task<UpdateFetchResult> FetchAsync(GameUpdateDefinition game, UpdateFetchContext context, CancellationToken cancellationToken)
    {
        if (!AllPatchNotesUrl.IsSlug(game.ProviderGameId))
            return UpdateFetchResult.Fail(UpdateFetchOutcome.UnexpectedSchema, null, "game has no All Patch Notes slug");

        var answer = await http.GetXmlAsync(HttpClientName, AllPatchNotesUrl.Feed(game.ProviderGameId), cancellationToken);
        if (!answer.Succeeded)
            return answer.AsFailure();

        var parsed = AllPatchNotesParser.Parse(answer.Body, game, clock.GetUtcNow());
        if (parsed.Outcome != UpdateFetchOutcome.Ok)
            return parsed.Outcome == UpdateFetchOutcome.Empty
                ? new UpdateFetchResult(UpdateFetchOutcome.Empty, answer.HttpStatus, [], 0, answer.CacheLifetime, null, parsed.Detail)
                : UpdateFetchResult.Fail(parsed.Outcome, answer.HttpStatus, parsed.Detail ?? "unexpected feed");

        // The feed is a window: if it no longer reaches back to the last complete round, something in between may be unseen.
        var gap = context.Since is { } since && parsed.Oldest is { } oldest && oldest > since;
        var detail = string.Create(CultureInfo.InvariantCulture,
            $"{(gap ? UpdateFetchResult.PartialDetailPrefix + "the feed no longer reaches back to the catch-up point; " : "")}{parsed.Items.Count} posts in the feed{(parsed.Skipped > 0 ? $", {parsed.Skipped} skipped" : "")}");
        return new UpdateFetchResult(UpdateFetchOutcome.Ok, answer.HttpStatus, parsed.Items, parsed.Skipped, answer.CacheLifetime, null, detail);
    }
}
