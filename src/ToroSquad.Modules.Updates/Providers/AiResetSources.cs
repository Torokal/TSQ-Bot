using System.Text.Json;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Domain.Resets;

namespace ToroSquad.Modules.Updates.Providers;

/// <summary>
/// The two independent compilers of reset announcements, the independent monitor that measures the resets of one product, and
/// the only four addresses that are ever requested. Links inside their answers are references: they are checked and
/// rewritten, never followed.
/// </summary>
public static class AiResetSources
{
    /// <summary>Shown on a card as the source it was read from.</summary>
    public const string TrackerName = "reset-tracker.com";

    public const string CatalogName = "claude-resets.com";

    /// <summary>Measures on accounts of its own when the limits of Codex are renewed. Its data may be shown with a link to it.</summary>
    public const string MonitorName = "codex-reset.com";

    public const string MonitorHome = "https://" + MonitorName + "/";

    public static readonly Uri TrackerResets = new("https://" + TrackerName + "/api/v1/resets.json");
    public static readonly Uri TrackerStatus = new("https://" + TrackerName + "/api/v1/status.json");
    public static readonly Uri CatalogResets = new("https://" + CatalogName + "/api/resets");
    public static readonly Uri MonitorTimeline = new("https://" + MonitorName + "/api/timeline?group=reset");
}

/// <summary>The first source's event list. <see cref="CheckedAt"/> is its own last sync: an answer can be old although it was just sent.</summary>
public sealed record AiResetTrackerAnswer(DateTimeOffset? CheckedAt, IReadOnlyDictionary<string, IReadOnlyList<TrackerRow>> Products, int Unreadable);

/// <summary>The first source's schedule: at most one scheduled reset per product.</summary>
public sealed record AiResetStatusAnswer(DateTimeOffset? CheckedAt, IReadOnlyDictionary<string, ScheduledRow?> Products);

/// <summary>One product branch of the second source.</summary>
/// <param name="Fresh">The source's own statement that this branch is up to date.</param>
public sealed record AiResetCatalogBranch(IReadOnlyList<CatalogRow> Rows, int Unreadable, bool Fresh);

/// <param name="Provisional">Rows the source itself marks as not settled: left out until it settles them.</param>
public sealed record AiResetCatalogAnswer(IReadOnlyDictionary<string, AiResetCatalogBranch> Products, IReadOnlySet<string> Provisional);

/// <summary>The third source's list. <see cref="UpdatedAt"/> is when it last refreshed it (about every minute).</summary>
public sealed record AiResetMonitorAnswer(DateTimeOffset? UpdatedAt, IReadOnlyList<MonitorRow> Rows, int Unreadable);

/// <summary>A document read, or why it is not what the source documents.</summary>
public sealed record AiResetParse<T>(T? Value, UpdateFetchOutcome Outcome, string? Problem)
    where T : class
{
    public static AiResetParse<T> Ok(T value) => new(value, UpdateFetchOutcome.Ok, null);

    public static AiResetParse<T> Fail(UpdateFetchOutcome outcome, string problem) => new(null, outcome, problem);
}

/// <summary>
/// Reads the four documents into plain rows: strict about the document (it must be the documented shape), forgiving about a
/// single row (an unreadable one is counted and the rest is used). Bounded in depth, rows and field length. Nothing is
/// decided here.
/// </summary>
public static class AiResetParser
{
    public const int MaxDepth = 16;

    /// <summary>More rows than this are not a catalogue of announcements.</summary>
    public const int MaxRows = 5000;

    private const int MaxField = 8000;

    public static AiResetParse<AiResetTrackerAnswer> Tracker(ReadOnlyMemory<byte> body) => Read(body, root =>
    {
        if (!Is(root, "events", JsonValueKind.Array, out var events) || Text(root, "schemaVersion") is not { } version || !version.StartsWith("1.", StringComparison.Ordinal))
            return AiResetParse<AiResetTrackerAnswer>.Fail(UpdateFetchOutcome.UnexpectedSchema, "no version 1 event list");
        if (events.GetArrayLength() > MaxRows)
            return AiResetParse<AiResetTrackerAnswer>.Fail(UpdateFetchOutcome.UnexpectedSchema, "too many events");
        var products = new Dictionary<string, List<TrackerRow>>(StringComparer.Ordinal);
        var unreadable = 0;
        foreach (var row in events.EnumerateArray())
        {
            if (Row(row, TrackerRowOf) is not { } read)
            {
                unreadable++;
                continue;
            }

            if (!products.TryGetValue(read.Product, out var rows))
                products[read.Product] = rows = [];
            rows.Add(read.Row);
        }

        return AiResetParse<AiResetTrackerAnswer>.Ok(new AiResetTrackerAnswer(Time(root, "checkedAt"), products.ToDictionary(p => p.Key, p => (IReadOnlyList<TrackerRow>)p.Value, StringComparer.Ordinal), unreadable));
    });

    private sealed record ProductRow(string Product, TrackerRow Row);

    private static ProductRow? TrackerRowOf(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object || Text(row, "provider") is not { } product || !NullOrText(row, "completedAt"))
            return null;
        var posts = Is(row, "originalPosts", JsonValueKind.Array, out var list)
            ? list.EnumerateArray().Take(ResetRows.MaxPostsPerRow).Where(p => p.ValueKind == JsonValueKind.Object).Select(p => Text(p, "url")).OfType<string>().ToList()
            : [];
        return new ProductRow(product, new TrackerRow(Text(row, "type"), Text(row, "source"), posts, Text(row, "completedAt"), Text(row, "scope"),
            True(row, "bankedGrant"), Text(row, "precision")));
    }

    public static AiResetParse<AiResetStatusAnswer> Status(ReadOnlyMemory<byte> body) => Read(body, root =>
    {
        if (!Is(root, "products", JsonValueKind.Object, out var products) || Text(root, "schemaVersion") is not { } version || !version.StartsWith("1.", StringComparison.Ordinal))
            return AiResetParse<AiResetStatusAnswer>.Fail(UpdateFetchOutcome.UnexpectedSchema, "no version 1 product status");
        var rows = new Dictionary<string, ScheduledRow?>(StringComparer.Ordinal);
        foreach (var product in products.EnumerateObject().Take(50))
        {
            if (product.Value.ValueKind != JsonValueKind.Object || !Is(product.Value, "scheduledReset", JsonValueKind.Object, out var next))
                rows[product.Name] = null;
            else if (Row(next, n => new ScheduledRow(Text(n, "kind"), Text(n, "scheduledAt"), Text(n, "url"), Text(n, "text"))) is { } scheduled)
                rows[product.Name] = scheduled;
            // One that cannot be read is not "nothing is scheduled": the product is missing then.
        }

        return AiResetParse<AiResetStatusAnswer>.Ok(new AiResetStatusAnswer(Time(root, "checkedAt"), rows));
    });

    public static AiResetParse<AiResetCatalogAnswer> Catalog(ReadOnlyMemory<byte> body) => Read(body, root =>
    {
        if (!Is(root, "providers", JsonValueKind.Object, out var providers) || !Is(root, "meta", JsonValueKind.Object, out var meta))
            return AiResetParse<AiResetCatalogAnswer>.Fail(UpdateFetchOutcome.UnexpectedSchema, "no providers with their sync state");
        var products = new Dictionary<string, AiResetCatalogBranch>(StringComparer.Ordinal);
        foreach (var branch in providers.EnumerateObject().Take(50))
        {
            if (branch.Value.ValueKind != JsonValueKind.Object || !Is(branch.Value, "events", JsonValueKind.Array, out var events) || events.GetArrayLength() > MaxRows)
                continue; // a missing or broken branch is that product's problem alone
            var rows = new List<CatalogRow>();
            var unreadable = 0;
            foreach (var row in events.EnumerateArray())
            {
                if (Row(row, CatalogRowOf) is { } read)
                    rows.Add(read);
                else
                    unreadable++;
            }

            var product = ResetProducts.All.FirstOrDefault(p => p.CatalogId == branch.Name);
            var fresh = product is not null && Is(meta, product.CatalogFreshness, JsonValueKind.Object, out var sync) && Text(sync, "status") == "fresh";
            products[branch.Name] = new AiResetCatalogBranch(rows, unreadable, fresh);
        }

        if (products.Count == 0)
            return AiResetParse<AiResetCatalogAnswer>.Fail(UpdateFetchOutcome.UnexpectedSchema, "no provider with events");
        // Without these lists nobody can tell which rows are settled.
        if (!Is(meta, "provisionalEventIds", JsonValueKind.Array, out _) || !Is(meta, "provisionalPolicyIds", JsonValueKind.Array, out _))
            return AiResetParse<AiResetCatalogAnswer>.Fail(UpdateFetchOutcome.UnexpectedSchema, "no list of provisional rows");
        return AiResetParse<AiResetCatalogAnswer>.Ok(new AiResetCatalogAnswer(products,
            Texts(meta, "provisionalEventIds", MaxRows).Concat(Texts(meta, "provisionalPolicyIds", MaxRows)).ToHashSet(StringComparer.Ordinal)));
    });

    public static AiResetParse<AiResetMonitorAnswer> Monitor(ReadOnlyMemory<byte> body) => Read(body, root =>
    {
        if (!Is(root, "events", JsonValueKind.Array, out var events) || events.GetArrayLength() > MaxRows)
            return AiResetParse<AiResetMonitorAnswer>.Fail(UpdateFetchOutcome.UnexpectedSchema, "no event list");
        var rows = new List<MonitorRow>();
        var unreadable = 0;
        foreach (var row in events.EnumerateArray())
        {
            if (Row(row, MonitorRowOf) is { } read)
                rows.Add(read);
            else
                unreadable++;
        }

        return AiResetParse<AiResetMonitorAnswer>.Ok(new AiResetMonitorAnswer(Time(root, "updated_at"), rows, unreadable));
    });

    private static MonitorRow? MonitorRowOf(JsonElement row) =>
        row.ValueKind == JsonValueKind.Object && NullOrText(row, "url") && NullOrText(row, "observed_at") && NullOrText(row, "scope")
            ? new MonitorRow(Text(row, "type"), Text(row, "group"), Text(row, "url"), Text(row, "announcement_state"), Text(row, "observation_result"), Text(row, "observed_at"), Text(row, "scope"),
                True(row, "confirmed"), True(row, "preview"), True(row, "banked_grant"))
            : null;

    private static CatalogRow? CatalogRowOf(JsonElement row) =>
        row.ValueKind == JsonValueKind.Object && NullOrText(row, "resetType") && NullOrText(row, "usableUntil") && NullOrArray(row, "bankedDeadlines") && NullOrArray(row, "conditions")
            ? new CatalogRow(Text(row, "id"), Text(row, "date"), Text(row, "kind"), Text(row, "resetType"), Text(row, "note"), Text(row, "url"), Text(row, "verification"),
                Text(row, "scope"), Text(row, "resetCoverage"), Text(row, "usableUntil"), Texts(row, "conditions"), Deadlines(row))
            : null;

    /// <summary>
    /// One row, or null when it cannot be read. A string can be valid JSON and still no text (half of an emoji, broken UTF-8);
    /// the row is given up then instead of being read without it.
    /// </summary>
    private static T? Row<T>(JsonElement row, Func<JsonElement, T?> read)
        where T : class
    {
        try
        {
            return read(row);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static List<CatalogDeadline> Deadlines(JsonElement row) =>
        Is(row, "bankedDeadlines", JsonValueKind.Array, out var list)
            ? list.EnumerateArray().Take(ResetRows.MaxGrantsPerRow + 1)
                .Select(d => d.ValueKind == JsonValueKind.Object ? new CatalogDeadline(Text(d, "scope"), Text(d, "usableUntil"), Texts(d, "conditions")) : new CatalogDeadline(null, null, [])).ToList()
            : [];

    private static AiResetParse<T> Read<T>(ReadOnlyMemory<byte> body, Func<JsonElement, AiResetParse<T>> read)
        where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = MaxDepth });
            return document.RootElement.ValueKind == JsonValueKind.Object ? read(document.RootElement) : AiResetParse<T>.Fail(UpdateFetchOutcome.UnexpectedSchema, "not an object");
        }
        catch (JsonException)
        {
            return AiResetParse<T>.Fail(UpdateFetchOutcome.Malformed, "not valid JSON");
        }
        catch (InvalidOperationException)
        {
            return AiResetParse<T>.Fail(UpdateFetchOutcome.Malformed, "a name or list is not valid text");
        }
    }

    private static bool Is(JsonElement element, string name, JsonValueKind kind, out JsonElement value) => element.TryGetProperty(name, out value) && value.ValueKind == kind;

    private static bool True(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool NullOrText(JsonElement element, string name) => !element.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.String;

    private static bool NullOrArray(JsonElement element, string name) => !element.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Array;

    private static string? Text(JsonElement element, string name)
    {
        if (!Is(element, name, JsonValueKind.String, out var value))
            return null;
        var text = value.GetString()!;
        return text.Length <= MaxField ? text : text[..MaxField];
    }

    private static List<string> Texts(JsonElement element, string name, int max = 8) =>
        Is(element, name, JsonValueKind.Array, out var list)
            ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!).Where(i => i.Length <= MaxField).Take(max).ToList()
            : [];

    private static DateTimeOffset? Time(JsonElement element, string name) => ResetRows.TryTime(Text(element, name), out var at) ? at : null;
}
