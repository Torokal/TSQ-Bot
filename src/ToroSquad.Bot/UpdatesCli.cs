using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ToroSquad.Core;
using ToroSquad.Modules.Updates.Application;
using ToroSquad.Modules.Updates.Domain;

namespace ToroSquad.Bot;

public static partial class Cli
{
    /// <summary>
    /// updates check [--game KEY]: READ-ONLY. One round per registered game (or only the named one) at its provider, then
    /// every post's id, publication time, classification and reason, and title. No post text is printed. Nothing is stored,
    /// staged or sent: a throw-away data directory, fake Discord transport, dry-run delivery, the bot database is never
    /// opened, and no API key is used. The configuration is bound exactly as the bot binds it (same host builder), so the
    /// source shown here (id, watched threads) is the one the bot reads. <c>--threads</c> names up to five more threads of a
    /// provider that follows threads; they are read exactly as the bot reads a followed thread (a thread of a post a recovery
    /// names is read the same way), so an older announcement can be checked without waiting for it in the newest threads.
    /// </summary>
    private static async Task<int> UpdatesAsync(string[] args)
    {
        if (args.Length == 0 || args[0] != "check")
            return PrintUsage();
        var options = ParseOptions(args.Skip(1).ToArray());
        var threads = options.TryGetValue("threads", out var listed)
            ? listed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            : [];
        if (threads.Count > 5 || threads.Any(t => !long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0))
        {
            await Console.Error.WriteLineAsync("--threads takes at most 5 positive thread ids, comma separated");
            return Usage;
        }

        var temp = Path.Combine(Path.GetTempPath(), "tsq-updates-check-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        Environment.SetEnvironmentVariable("TOROSQUAD_Bot__DataDirectory", temp);
        Environment.SetEnvironmentVariable("TOROSQUAD_Discord__Transport", "Fake");
        Environment.SetEnvironmentVariable("TOROSQUAD_Delivery__Mode", "DryRun");
        try
        {
            var builder = ToroHost.CreateBuilder([], longRunning: false);
            using var host = builder.Build();
            var catalog = host.Services.GetRequiredService<GameUpdateCatalog>();
            var games = catalog.Games;
            if (options.TryGetValue("game", out var wanted))
            {
                if (catalog.Find(wanted) is not { } only)
                {
                    await Console.Error.WriteLineAsync($"Unknown game '{wanted}'. Registered: {string.Join(", ", catalog.Games.Select(g => g.Key))}");
                    return Usage;
                }

                games = [only];
            }

            Console.WriteLine($"{ProductInfo.ProductName} — READ-ONLY updates check (no database, no Discord, no API key, nothing stored or sent)");
            var failed = false;
            foreach (var game in games)
            {
                var provider = catalog.ProviderOf(game);
                Console.WriteLine();
                Console.WriteLine($"Game: {game.DisplayName} ({game.Key}) — provider {provider.DisplayName}, id {game.ProviderGameId}");
                var result = threads.Count > 0 && provider.ThreadFollow is not null
                    ? await provider.FetchAsync(game, new UpdateFetchContext(threads), CancellationToken.None)
                    : await provider.FetchAsync(game, CancellationToken.None);
                Console.WriteLine($"Result: {result.Outcome} HTTP {result.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? "-"}{(result.Detail is null ? "" : " — " + result.Detail)}");
                if (game.WatchedThreadIds.Count > 0)
                    Console.WriteLine($"Watched threads: {string.Join(", ", game.WatchedThreadIds)}");
                if (game.OutboxScope is { } scope)
                    Console.WriteLine($"Card identity: {game.Provider}:{scope}:<post> (stays the same when the source moves)");
                // A provider that reads several sources: each by itself, so one that cannot be used is not hidden by the other.
                var parts = provider.Describe(result.ProviderState);
                foreach (var part in parts)
                {
                    Console.WriteLine($"Source {part.Name}: " + (part.Usable ? "usable" : "NOT USABLE — " + part.Problem) +
                                      $"; current as of {Utc(part.GoodAt)}; newest event {Utc(part.NewestAt)}; {part.Rows} usable row(s), {part.Skipped} skipped; source cache {Minutes(part.CacheLifetime)}");
                }

                if (!result.Succeeded)
                {
                    failed = true;
                    continue;
                }

                Console.WriteLine($"Posts: {result.Items.Count} usable, {result.SkippedItems} skipped" + (parts.Count > 0 ? "" : "; source cache " + Minutes(result.CacheLifetime)));
                var idWidth = Math.Max(20, result.Items.Select(i => i.ExternalId.Length).DefaultIfEmpty(0).Max());
                Console.WriteLine($"  {"ID".PadRight(idWidth)} | Published (UTC)  | Classification (reason)                 | Title");
                var counts = new Dictionary<UpdateClassification, int>();
                foreach (var item in result.Items.OrderByDescending(i => i.PublishedAt ?? DateTimeOffset.MinValue))
                {
                    var verdict = game.Classifier.Classify(item);
                    counts[verdict.Classification] = counts.GetValueOrDefault(verdict.Classification) + 1;
                    var published = item.PublishedAt?.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "-";
                    // Version, build and the size of the change list when the provider supplies them — never the text itself.
                    var facts = item.Highlights is { IsEmpty: false } h
                        ? "  [" + string.Join(" · ", new[] { h.Version, h.Build is null ? null : "Build " + h.Build, h.ChangeCount + " changes" }.Where(p => p is not null)) + "]"
                        : item.Notice is { } notice ? "  [" + Facts(notice) + "]"
                        : "";
                    Console.WriteLine($"  {item.ExternalId.PadRight(idWidth)} | {published,-16} | {verdict.Classification + " (" + verdict.Reason + ")",-39} | {item.Title}{facts}");
                }

                Console.WriteLine($"{counts.GetValueOrDefault(UpdateClassification.Update)} update(s), {counts.GetValueOrDefault(UpdateClassification.Ambiguous)} ambiguous, " +
                                  $"{counts.GetValueOrDefault(UpdateClassification.NotUpdate)} not an update" +
                                  (counts.GetValueOrDefault(UpdateClassification.Withdrawn) is > 0 and var withdrawn ? $", {withdrawn} called off or unconfirmed" : "") + ". On first activation every current post is baseline (never posted); " +
                                  "only updates published afterwards are posted.");
            }

            return failed ? Blocked : Ok;
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static string Minutes(TimeSpan? lifetime) => lifetime is { } l ? l.TotalMinutes.ToString("0", CultureInfo.InvariantCulture) + " min" : "not declared";

    private static string Utc(DateTimeOffset? at) => at?.UtcDateTime.ToString("yyyy-MM-dd HH:mm'Z'", CultureInfo.InvariantCulture) ?? "-";

    /// <summary>What a card would say of a notice, in its own fixed words: kind, stage, who, which models, times and the sources that list it.</summary>
    private static string Facts(UpdateNotice notice) => string.Join("; ", notice.Offers.Select(o =>
        string.Join(" ", new[]
        {
            o.Kind.ToString(), o.Stage.ToString(), o.Factor is null ? null : (o.FactorUpTo ? "up to " : "") + o.Factor, o.Audience.Count > 0 ? "for " + string.Join("+", o.Audience) : null,
            o.Models.Count > 0 || o.OtherModels ? "models " + string.Join("+", o.OtherModels ? o.Models.Append("others") : o.Models) : null, o.At is null ? null : "at " + Utc(o.At),
            o.Until is null ? null : (o.UntilDay ? "until the end of the day, " : "until ") + Utc(o.Until), o.Conditions.Count == 0 ? null : "if " + string.Join("+", o.Conditions.Select(c => c.Term)),
        }.Where(p => p is not null)))) + (notice.MeasuredAt is { } measured ? " · measured " + Utc(measured) : "") + (notice.Via.Count > 0 ? " · via " + string.Join(" + ", notice.Via) : "");
}
