using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ToroSquad.Core;
using ToroSquad.Core.Messaging;
using ToroSquad.Core.Modules;
using ToroSquad.Modules.Updates.Domain.Resets;
using ToroSquad.Modules.Updates.Persistence;
using ToroSquad.Modules.Updates.Providers;

namespace ToroSquad.Tests.Support;

/// <summary>One event as the first source lists it. The texts of the sources are made up; ids, fields and times have the observed layout.</summary>
public sealed record TrackerEvent(string Product, string Post, string Account)
{
    public string Type { get; init; } = "reset";
    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>How exact the source calls its times ("timestamp" in every row observed so far).</summary>
    public string Precision { get; init; } = "timestamp";

    public string? Scope { get; init; }
    public bool BankedGrant { get; init; }

    /// <summary>Related posts besides the event's own one, as account/id.</summary>
    public (string Account, string Id)[] Related { get; init; } = [];

    /// <summary>Overrides the link of the event (broken or foreign links).</summary>
    public string? Source { get; init; }

    public string? Summary { get; init; }
}

public sealed record CatalogGrant(string Scope, string UsableUntil, params string[] Conditions);

/// <summary>One event as the second source lists it; <paramref name="Branch"/> is its provider key.</summary>
public sealed record CatalogEvent(string Branch, string Post, string Account, string Note)
{
    public string? Id { get; init; }
    public DateTimeOffset? Date { get; init; }
    public string Kind { get; init; } = "reset";
    public string? ResetType { get; init; }
    public string Verification { get; init; } = "curated";
    public string? Scope { get; init; }
    public string? Coverage { get; init; }
    public string? UsableUntil { get; init; }
    public string[] Conditions { get; init; } = [];
    public CatalogGrant[] Deadlines { get; init; } = [];
    public string? Url { get; init; }
}

/// <summary>The scheduled reset of a product at the first source.</summary>
public sealed record ScheduledEvent(string Post, string Account, DateTimeOffset Target)
{
    public string Kind { get; init; } = "reset";
    public string Text { get; init; } = "a second reset will land later";
    public string? Url { get; init; }
}

/// <summary>One reset row as the third source lists it: by default one it measured itself.</summary>
public sealed record MonitorEvent(DateTimeOffset? ObservedAt, string? Post = null, string Account = "thsottiaux")
{
    public string? Observation { get; init; } = "reset_observed";
    public string State { get; init; } = "announced";
    public string Type { get; init; } = "reset";
    public string? Scope { get; init; } = "global";
    public bool Confirmed { get; init; } = true;
    public bool Preview { get; init; }
    public bool BankedGrant { get; init; }

    /// <summary>Overrides the link of the row (broken or foreign links).</summary>
    public string? Url { get; init; }
}

/// <summary>One request the provider made.</summary>
public sealed record ResetRequest(Uri Address, DateTimeOffset At, string? IfNoneMatch, string UserAgent, bool HasCredentials);

/// <summary>
/// The scripted sources: answers in their observed layout with their cache headers (the first with an entity tag and 304, the
/// second <c>no-store</c>, the third for a minute), every request recorded, any answer replaceable. Registered as the primary handler of the AI reset
/// client, so the production code runs unchanged.
/// </summary>
public sealed class AiResetServer : HttpMessageHandler
{
    public Func<DateTimeOffset> Now { get; set; } = () => UpdatesRig.Start;

    public List<TrackerEvent> Tracker { get; } = [];
    public List<CatalogEvent> Catalog { get; } = [];
    public List<MonitorEvent> Monitor { get; } = [];
    public Dictionary<string, ScheduledEvent?> Schedule { get; } = new() { ["codex"] = null, ["claude"] = null, ["antigravity"] = null, ["grok"] = null };

    /// <summary>The first source's own last sync; null: just now.</summary>
    public DateTimeOffset? CheckedAt { get; set; }

    /// <summary>When the third source last refreshed its list; null: just now.</summary>
    public DateTimeOffset? MonitorUpdatedAt { get; set; }

    /// <summary>Branches the second source calls not fresh / does not list at all.</summary>
    public HashSet<string> Stale { get; } = [];
    public HashSet<string> Missing { get; } = [];
    public List<string> Provisional { get; } = [];

    /// <summary>Replaces the answer of one address; null: the scripted data.</summary>
    public Func<HttpResponseMessage>? TrackerAnswer { get; set; }
    public Func<HttpResponseMessage>? CatalogAnswer { get; set; }
    public Func<HttpResponseMessage>? StatusAnswer { get; set; }
    public Func<HttpResponseMessage>? MonitorAnswer { get; set; }

    /// <summary>The first source sends no entity tag.</summary>
    public bool WithoutETag { get; set; }

    /// <summary>Lists the rows of both sources in the opposite order.</summary>
    public bool Reversed { get; set; }

    public List<ResetRequest> Requests { get; } = [];

    public int RequestsTo(Uri address) => Requests.Count(r => r.Address == address);

    /// <summary>A post id made at <paramref name="at"/> (X's layout), different for each <paramref name="n"/>.</summary>
    public static string PostId(DateTimeOffset at, int n = 1) => (((at.ToUnixTimeMilliseconds() - 1_288_834_974_657) << 22) + n).ToString(CultureInfo.InvariantCulture);

    public static string PostUrl(string account, string id) => "https://x.com/" + account + "/status/" + id;

    /// <summary>One old completed event per product in every source that covers it, so every product has rows from the start.</summary>
    public void Seed(DateTimeOffset now)
    {
        foreach (var product in ResetProducts.All)
        {
            var post = PostId(now.AddDays(-10), 7);
            var account = product.Accounts[0];
            Tracker.Add(new TrackerEvent(product.Id, post, account) { CompletedAt = now.AddDays(-10) });
            Catalog.Add(new CatalogEvent(product.CatalogId, post, account, "We have reset the limits. (synthetic, antigravity)"));
            if (product.Monitored)
                Monitor.Add(new MonitorEvent(now.AddDays(-10), post, account));
        }
    }

    public static HttpResponseMessage Json(string json, string contentType = "application/json") =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, contentType) };

    public static HttpResponseMessage Status(HttpStatusCode status, TimeSpan? retryAfter = null) => SteamNews.Status(status, retryAfter);

    public string TrackerJson()
    {
        var events = new JsonArray();
        foreach (var e in Order(Tracker.OrderByDescending(e => e.Post, StringComparer.Ordinal)))
        {
            var url = e.Source ?? PostUrl(e.Account, e.Post);
            var at = Iso(XPost.IsId(e.Post) ? XPost.TimeOf(e.Post) : Now());
            events.Add(new JsonObject
            {
                ["provider"] = e.Product,
                ["type"] = e.Type,
                ["at"] = at,
                ["announcedAt"] = at,
                ["completedAt"] = e.CompletedAt is { } done ? Iso(done) : null,
                ["precision"] = e.Precision,
                ["scope"] = e.Scope ?? "Not stated in the available post",
                ["summary"] = e.Summary ?? "Synthetic summary that must never reach a card.",
                ["source"] = url,
                ["sourceName"] = "Synthetic display name",
                ["originalPosts"] = new JsonArray([Post(e.Account, url, at), .. e.Related.Select(r => Post(r.Account, PostUrl(r.Account, r.Id), Iso(XPost.TimeOf(r.Id))))]),
                ["bankedGrant"] = e.BankedGrant,
            });
        }

        return new JsonObject { ["schemaVersion"] = "1.0", ["source"] = "synthetic", ["checkedAt"] = Iso(CheckedAt ?? Now()), ["count"] = events.Count, ["events"] = events }.ToJsonString();

        static JsonNode Post(string author, string url, string at) => new JsonObject { ["author"] = author, ["url"] = url, ["publishedAt"] = at };
    }

    public string CatalogJson()
    {
        var providers = new JsonObject();
        foreach (var branch in new[] { "claude", "codex", "gemini", "grok", "muse" }.Where(b => !Missing.Contains(b)))
        {
            var events = new JsonArray();
            foreach (var e in Order(Catalog.Where(e => e.Branch == branch).OrderBy(e => e.Post, StringComparer.Ordinal)))
            {
                var row = new JsonObject
                {
                    ["id"] = e.Id ?? e.Post,
                    ["date"] = Iso(e.Date ?? XPost.TimeOf(e.Post)),
                    ["kind"] = e.Kind,
                    ["note"] = e.Note,
                    ["url"] = e.Url ?? PostUrl(e.Account, e.Post),
                    ["verification"] = e.Verification,
                    ["account"] = e.Account,
                };
                if (e.ResetType is { } type)
                    row["resetType"] = type;
                if (e.Scope is { } scope)
                    row["scope"] = scope;
                if (e.Coverage is { } coverage)
                    row["resetCoverage"] = coverage;
                if (e.UsableUntil is { } until)
                    row["usableUntil"] = until;
                if (e.Conditions.Length > 0)
                    row["conditions"] = new JsonArray(e.Conditions.Select(c => (JsonNode)c).ToArray());
                if (e.Deadlines.Length > 0)
                    row["bankedDeadlines"] = new JsonArray(e.Deadlines.Select(d => (JsonNode)new JsonObject
                    {
                        ["scope"] = d.Scope,
                        ["usableUntil"] = d.UsableUntil,
                        ["conditions"] = new JsonArray(d.Conditions.Select(c => (JsonNode)c).ToArray()),
                    }).ToArray());
                events.Add(row);
            }

            providers[branch] = new JsonObject { ["events"] = events };
        }

        JsonObject Sync(string branch) => new() { ["status"] = Stale.Contains(branch) ? "stale" : "fresh", ["checkedAt"] = Iso(Now()) };
        return new JsonObject
        {
            ["providers"] = providers,
            ["meta"] = new JsonObject
            {
                ["detector"] = Sync("claude"),
                ["codexSync"] = Sync("codex"),
                ["geminiSync"] = Sync("gemini"),
                ["provisionalEventIds"] = new JsonArray(Provisional.Select(p => (JsonNode)p).ToArray()),
                ["provisionalPolicyIds"] = new JsonArray(),
            },
        }.ToJsonString();
    }

    /// <summary>The documented fields and those a measurement was observed to have, next to some that must not matter.</summary>
    public string MonitorJson()
    {
        var events = new JsonArray();
        foreach (var e in Order(Monitor.OrderByDescending(e => e.ObservedAt)))
        {
            events.Add(new JsonObject
            {
                ["id"] = e.Post ?? "synthetic-row",
                ["author"] = e.Account,
                ["text"] = "Synthetic text that must never reach a card.",
                ["url"] = e.Url ?? (e.Post is { } post ? PostUrl(e.Account, post) : null),
                ["type"] = e.Type,
                ["group"] = e.Type,
                ["scope"] = e.Scope,
                ["confirmed"] = e.Confirmed,
                ["preview"] = e.Preview,
                ["banked_grant"] = e.BankedGrant,
                ["announcement_state"] = e.State,
                ["observation_result"] = e.Observation,
                ["source"] = e.Observation is null ? "live" : "operator-observed",
                ["announced_at"] = Iso(e.ObservedAt ?? Now()),
                ["observed_at"] = e.ObservedAt is { } at ? Iso(at) : null,
                ["reset_verification_status"] = "pending",
            });
        }

        return new JsonObject { ["updated_at"] = Iso(MonitorUpdatedAt ?? Now()), ["events"] = events }.ToJsonString();
    }

    public string StatusJson()
    {
        var products = new JsonObject();
        foreach (var (product, next) in Schedule)
        {
            products[product] = new JsonObject
            {
                ["scheduledReset"] = next is null ? null : new JsonObject
                {
                    ["kind"] = next.Kind,
                    ["scheduledAt"] = Iso(next.Target),
                    ["author"] = next.Account,
                    ["publishedAt"] = Iso(XPost.TimeOf(next.Post)),
                    ["url"] = next.Url ?? PostUrl(next.Account, next.Post),
                    ["text"] = next.Text,
                },
            };
        }

        return new JsonObject { ["schemaVersion"] = "1.0", ["source"] = "synthetic", ["checkedAt"] = Iso(CheckedAt ?? Now()), ["products"] = products }.ToJsonString();
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var known = request.Headers.IfNoneMatch.FirstOrDefault()?.ToString();
        lock (Requests)
            Requests.Add(new ResetRequest(request.RequestUri!, Now(), known, request.Headers.UserAgent.ToString(), request.Headers.Authorization is not null || request.Headers.Contains("Cookie")));
        cancellationToken.ThrowIfCancellationRequested();
        if (request.RequestUri == AiResetSources.TrackerResets)
            return Task.FromResult(TrackerAnswer?.Invoke() ?? Cacheable(TrackerJson(), known));
        if (request.RequestUri == AiResetSources.TrackerStatus)
            return Task.FromResult(StatusAnswer?.Invoke() ?? Cacheable(StatusJson(), known));
        if (request.RequestUri == AiResetSources.MonitorTimeline)
        {
            var monitor = MonitorAnswer?.Invoke() ?? Json(MonitorJson());
            monitor.Headers.CacheControl ??= new CacheControlHeaderValue { Public = true, MaxAge = TimeSpan.FromMinutes(1) };
            return Task.FromResult(monitor);
        }

        if (request.RequestUri != AiResetSources.CatalogResets)
            throw new InvalidOperationException("an address outside the fixed ones was requested: " + request.RequestUri);
        if (CatalogAnswer?.Invoke() is { } replaced)
            return Task.FromResult(replaced);
        var catalog = Json(CatalogJson());
        catalog.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
        return Task.FromResult(catalog);
    }

    private HttpResponseMessage Cacheable(string json, string? known)
    {
        if (WithoutETag)
            return Json(json);
        var tag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..16] + "\"";
        var response = known == tag ? new HttpResponseMessage(HttpStatusCode.NotModified) { Content = new ByteArrayContent([]) } : Json(json);
        response.Headers.ETag = new EntityTagHeaderValue(tag);
        response.Headers.CacheControl = new CacheControlHeaderValue { Public = true, MaxAge = TimeSpan.FromMinutes(5) };
        return response;
    }

    private IEnumerable<T> Order<T>(IEnumerable<T> rows) => Reversed ? rows.Reverse() : rows;

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}

/// <summary>A card as the channel shows it now.</summary>
public sealed record ShownCard(ChannelId Channel, string Title, string Text, MessageEmbed Embed, int Edits, bool Pinged);

/// <summary>
/// The Updates rig with the three AI services in their own channel (the requested one) next to Counter-Strike 2 in the guild's
/// common Updates channel. Everything runs on the fake clock, the scripted sources and the fake Discord.
/// </summary>
public sealed class AiResetRig : IAsyncDisposable
{
    public const string Codex = "codex-limits";
    public const string Claude = "claude-limits";
    public const string Antigravity = "antigravity";

    /// <summary>The channel the owner asked for. It is test data: the application does not know it.</summary>
    public static readonly ChannelId Target = new(987667902280912926);

    public static readonly GuildId Guild = UpdatesRig.Guild;
    public static readonly ChannelId Common = UpdatesRig.Channel;
    private static readonly CancellationToken Ct = CancellationToken.None;

    private AiResetRig(UpdatesRig updates) => Updates = updates;

    public UpdatesRig Updates { get; }

    public AiResetServer Server => Updates.AiResets;

    public DateTimeOffset Now => Updates.Now;

    /// <param name="products">The products to turn on (all three by default).</param>
    /// <param name="shareWith">Reopens that rig's database and sources at its time: a restart.</param>
    public static async Task<AiResetRig> CreateAsync(DateTimeOffset? at = null, string mode = "Live", bool plans = false, bool boosts = false, string[]? products = null, AiResetRig? shareWith = null,
        bool baseline = true, Dictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?>(extra ?? [])
        {
            ["Updates:AiResets:Announcements"] = plans ? "true" : "false",
            ["Updates:AiResets:Boosts"] = boosts ? "true" : "false",
        };
        var updates = await UpdatesRig.CreateAsync(mode, settings, configure: false, shareWith: shareWith?.Updates, aiResets: shareWith?.Server, start: at,
            replace: shareWith is null ? null : services =>
            {
                // Discord keeps its messages when the bot restarts.
                services.AddSingleton(shareWith.Updates.Host.Transport);
                services.AddSingleton<IMessageTransport>(shareWith.Updates.Host.Transport);
            });
        var rig = new AiResetRig(updates);
        updates.AllowChannel(Guild, Common);
        updates.AllowChannel(Guild, Target);
        rig.Server.Now = () => updates.Now;
        updates.Steam.Serve([SteamNews.Announcement(1, UpdatesRig.Start.AddDays(-3))]);
        if (shareWith is not null)
            return rig;

        rig.Server.Seed(rig.Now);
        await updates.ConfigureGuildAsync(Guild, Common, true, "cs2");
        await rig.FollowAsync(Guild, Target, products ?? [Codex, Claude, Antigravity]);
        if (baseline)
            await rig.TickAsync();
        return rig;
    }

    /// <summary>Exactly the documented steps: the channel first, then the product.</summary>
    public async Task FollowAsync(GuildId guild, ChannelId channel, params string[] products)
    {
        Updates.AllowChannel(guild, channel);
        foreach (var product in products)
        {
            (await Updates.ConfigAsync(c => c.SetGameChannelAsync(TestHost.Admin(guild), product, channel.Value, Ct))).Succeeded.Should().BeTrue();
            (await Updates.ConfigAsync(c => c.SetGameEnabledAsync(TestHost.Admin(guild), product, true, Ct))).Succeeded.Should().BeTrue();
        }
    }

    /// <summary>One poller tick and the delivery of what it staged.</summary>
    public async Task TickAsync(bool deliver = true)
    {
        await Updates.Poller.TickAsync(Ct);
        if (deliver)
            await Updates.DeliverAsync();
    }

    /// <summary>The clock moves on (one round by default), then a tick.</summary>
    public async Task NextAsync(TimeSpan? after = null, bool deliver = true)
    {
        Updates.Host.Clock.Advance(after ?? TimeSpan.FromMinutes(5));
        await TickAsync(deliver);
    }

    public Task AtAsync(DateTimeOffset at, bool deliver = true) => NextAsync(at - Now, deliver);

    /// <summary>What the fake Discord shows, in send order, each card in its latest version.</summary>
    public IReadOnlyList<ShownCard> Cards => Updates.Host.Transport.Messages.Select(m =>
    {
        var embed = (m.Edits.LastOrDefault() ?? m.Message).Embed!;
        return new ShownCard(m.Channel, embed.Title!, embed.Description!, embed, m.Edits.Count, m.Pinged);
    }).ToList();

    public async Task<UpdatesItemEntity> ItemAsync(string product, string id) => (await Updates.ItemsAsync()).Single(i => i.GameKey == product && i.ExternalId == id);

    public async Task<IReadOnlyList<string>> CheckTextsAsync(string product) =>
        (await Updates.ConfigAsync(c => c.DoctorAsync(TestHost.Admin(Guild), Ct))).Checks
        .Select(c => Updates.Host.Services.GetRequiredService<ToroSquad.Core.Localization.ILocalizer>().Get("tr", c.DetailKey, c.Args.ToArray()))
        .Where(t => t.Contains(product, StringComparison.Ordinal)).ToList();

    public ValueTask DisposeAsync() => Updates.DisposeAsync();
}
