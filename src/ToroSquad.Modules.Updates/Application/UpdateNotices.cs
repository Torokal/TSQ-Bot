using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Persistence;

namespace ToroSquad.Modules.Updates.Application;

/// <summary>
/// How a notice is kept with its post, in the same bounded column as an excerpt (<see cref="UpdateHighlightsJson"/>):
/// <c>{"notice": …, "memo": …}</c>. Reading is forgiving: anything else is "no notice". A version of TSQ that knows only
/// excerpts reads it as "no excerpt".
/// </summary>
public static class UpdateNoticeJson
{
    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, MaxDepth = 16 };

    /// <summary>The stored form, or null when it would not fit: then the post has no notice and is never announced.</summary>
    public static string? Serialize(UpdateNotice notice)
    {
        var root = new JsonObject { ["notice"] = JsonSerializer.SerializeToNode(notice, Options) };
        if (notice.Memo is { } memo)
            root["memo"] = JsonNode.Parse(memo);
        var json = root.ToJsonString();
        return json.Length <= UpdateHighlightsJson.MaxLength ? json : null;
    }

    public static UpdateNotice? Parse(string? json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > UpdateHighlightsJson.MaxLength)
            return null;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("notice", out var value) || value.Deserialize<UpdateNotice>(Options) is not { Offers: not null } notice)
                return null;
            return notice with { Memo = root.TryGetProperty("memo", out var memo) && memo.ValueKind == JsonValueKind.Object ? memo.GetRawText() : null };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>
/// What may be announced of a stored notice at a given moment. The planner asks when it stages a card and the delivery
/// policy asks again right before the card is sent, so a card that waited never announces what has ended meanwhile.
/// </summary>
public static class UpdateNotices
{
    /// <summary>A second card of one event: its confirmation, when the card that announced the plan can no longer be edited.</summary>
    public const string ConfirmationSuffix = ":r";

    /// <summary>The post an outbox or delivery id belongs to.</summary>
    public static string BaseId(string externalId) => externalId.EndsWith(ConfirmationSuffix, StringComparison.Ordinal) ? externalId[..^ConfirmationSuffix.Length] : externalId;

    public static UpdateNotice? Of(UpdatesItemEntity item) => UpdateNoticeJson.Parse(item.Highlights);

    /// <summary>
    /// The notice reduced to the rows a new card may announce at <paramref name="now"/>, or null when there is none: called off
    /// or unconfirmed, everything ended (from the very second of the deadline on), or a kind that is not switched on.
    /// </summary>
    public static UpdateNotice? Live(UpdateNotice? notice, IGameUpdateProvider provider, DateTimeOffset now)
    {
        if (notice is not { State: NoticeState.Active })
            return null;
        var offers = notice.Offers.Where(o => provider.Announces(o) && !o.EndedAt(now)).ToList();
        return offers.Count == 0 ? null : notice with { Offers = offers };
    }

    /// <summary>
    /// The notice as a card that was sent at <paramref name="sentAt"/> shows it: without rows that had already ended then. A
    /// correction never removes a row that ended later — its deadline is on the card.
    /// </summary>
    public static UpdateNotice AsSent(UpdateNotice notice, DateTimeOffset sentAt)
    {
        var offers = notice.Offers.Where(o => !o.EndedAt(sentAt)).ToList();
        return offers.Count == 0 ? notice : notice with { Offers = offers };
    }

    /// <summary>How long a new card is worth sending: until its last row ends, never longer than the module's own limit.</summary>
    public static DateTimeOffset ExpiresAt(UpdateNotice live, DateTimeOffset limit)
    {
        var ends = live.Offers.Select(o => o.Stage == NoticeStage.Planned ? o.At : o.Until).ToList();
        return ends.All(e => e is not null) && ends.Max() is { } last && last < limit ? last : limit;
    }
}
