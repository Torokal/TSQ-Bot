namespace ToroSquad.Ai;

/// <summary>
/// Why a chat request produced no usable answer. A category for logs and member messages; never retried here. Each module
/// maps it to its own categories explicitly (no numeric casts between enums).
/// </summary>
public enum AiFailure
{
    None = 0,

    /// <summary>No API key, or the module's provider settings point somewhere unsupported: no request was sent.</summary>
    NotConfigured = 1,

    /// <summary>No answer within the request's own deadline, or HTTP 408 from the provider.</summary>
    Timeout = 2,

    /// <summary>DNS, connect, TLS, a dropped connection or an answer over the size limit.</summary>
    Network = 3,

    /// <summary>HTTP 429: a rate or concurrency limit (with the provider's Retry-After when it sent one). Not a key problem.</summary>
    RateLimited = 4,

    /// <summary>HTTP 5xx: a provider error or overload.</summary>
    ServerError = 5,

    /// <summary>HTTP 401: authentication refused — the key is wrong, expired or revoked.</summary>
    Unauthorized = 6,

    /// <summary>Another 4xx (400 invalid format, 413, 422 invalid parameters, …): the request or its settings.</summary>
    Rejected = 7,

    /// <summary>A success status whose body is not the expected JSON (or only whitespace).</summary>
    InvalidResponse = 8,

    /// <summary>A valid answer without any visible text (null, empty, whitespace or only reasoning).</summary>
    EmptyOutput = 9,

    /// <summary>HTTP 403: outside the key's permissions or an account/provider policy.</summary>
    Forbidden = 10,

    /// <summary>HTTP 402: the provider account has no balance left. Not a wrong key.</summary>
    InsufficientBalance = 11,

    /// <summary>
    /// The content review refused it: HTTP 400 "Content Exists Risk" (input), or a 200 answer that ended in
    /// <c>content_filter</c> or carried a refusal (output). Input tokens may still be billed.
    /// </summary>
    ContentRefused = 12,

    /// <summary>
    /// A 200 answer that did not finish normally: an <c>error</c> object in the body, <c>aborted</c>,
    /// <c>insufficient_system_resource</c>, unexpected client <c>tool_calls</c>, or a missing/unknown finish reason.
    /// </summary>
    Incomplete = 13,
}

/// <summary>
/// Token counts as the provider reported them (null when it did not report a value — never assumed to be zero).
/// <paramref name="InputTokens"/> is <c>prompt_tokens</c> (= cache hit + cache miss); <paramref name="CachedInputTokens"/> the
/// cache hits (<c>prompt_cache_hit_tokens</c> or <c>prompt_tokens_details.cached_tokens</c> — two views of the same tokens);
/// <paramref name="OutputTokens"/> is <c>completion_tokens</c>, which already includes <paramref name="ReasoningTokens"/> and
/// <paramref name="SafetyTokens"/> (never added twice). <paramref name="Searches"/>, <paramref name="Fetches"/> and
/// <paramref name="ImageSearches"/> are the <c>usage.server_tool_use</c> counts (null when the object was omitted).
/// </summary>
public sealed record AiUsage(
    int? InputTokens,
    int? OutputTokens,
    int? ReasoningTokens,
    int? CachedInputTokens = null,
    int? SafetyTokens = null,
    int? Searches = null,
    int? Fetches = null,
    int? ImageSearches = null)
{
    public static AiUsage None { get; } = new(null, null, null);

    /// <summary>True when the provider reported at least the input and output counts.</summary>
    public bool IsKnown => InputTokens is not null && OutputTokens is not null;

    /// <summary>Input + output when both are known (reasoning and safety are already part of the output).</summary>
    public int? TotalTokens => IsKnown ? InputTokens + OutputTokens : null;
}

/// <summary>One completed web search the provider ran for the answer, with the URLs it returned.</summary>
public sealed record AiWebSearch(IReadOnlyList<string> SourceUrls);

/// <summary>
/// A citation the provider attached to the answer: <paramref name="Url"/> and the cited range of the raw <c>content</c> in
/// Unicode CODE POINTS (<paramref name="Start"/> inclusive, <paramref name="End"/> exclusive) — not UTF-16 indices.
/// </summary>
public sealed record AiCitation(string Url, int Start, int End);

/// <summary>
/// What the provider reported about its server-side web search in one answer: completed searches with their sources, how
/// many search calls did not complete, and the citations. Untrusted data: a module decides what, if anything, it shows.
/// </summary>
public sealed record AiWebEvidence(IReadOnlyList<AiWebSearch> CompletedSearches, int FailedSearches, IReadOnlyList<AiCitation> Citations)
{
    public static AiWebEvidence None { get; } = new([], 0, []);
}

/// <summary>
/// The outcome of ONE request. <paramref name="ProviderError"/> is a short fixed-alphabet code (never a provider message);
/// <paramref name="HttpStatus"/> the status when there was one; <paramref name="RetryAfter"/> the wait a 429 asked for (shown
/// or honoured by the caller — nothing here retries). <paramref name="Usage"/> is kept on failures too when it was reported.
/// </summary>
public sealed record AiChatResult(
    AiFailure Failure,
    string? Text,
    string? FinishReason,
    AiUsage Usage,
    TimeSpan Latency,
    int? HttpStatus = null,
    string? ProviderError = null,
    TimeSpan? RetryAfter = null,
    AiWebEvidence? Web = null)
{
    public bool Succeeded => Failure == AiFailure.None;

    /// <summary>The provider stopped because of the output limit (<c>finish_reason</c> "length"): the text is cut.</summary>
    public bool Truncated => string.Equals(FinishReason, "length", StringComparison.Ordinal);

    public AiWebEvidence WebEvidence => Web ?? AiWebEvidence.None;

    public static AiChatResult Failed(AiFailure failure, TimeSpan latency, int? status = null, string? providerError = null, TimeSpan? retryAfter = null,
        AiUsage? usage = null, string? finishReason = null) =>
        new(failure, null, finishReason, usage ?? AiUsage.None, latency, status, providerError, retryAfter);
}

/// <summary>Hidden reasoning on or off. TSQ profiles use <see cref="Disabled"/>; the web tool is never sent with thinking on.</summary>
public enum AiThinking
{
    /// <summary><c>thinking: {"type": "disabled"}</c> (no <c>reasoning_effort</c>).</summary>
    Disabled = 0,

    /// <summary><c>thinking: {"type": "enabled"}</c> (no <c>reasoning_effort</c>).</summary>
    Enabled = 1,
}

/// <summary>A chat message role on the wire.</summary>
public enum AiRole
{
    System = 0,
    User = 1,
    Assistant = 2,
}

public sealed record AiMessage(AiRole Role, string Content);

/// <summary>
/// One complete chat request: the messages, the output budget, hidden reasoning, that request's own deadline, and whether the
/// provider's server-side web search tool is OFFERED (default: no tool at all). The model, endpoint and content review are
/// fixed by the transport. Nothing here is a fallback: a request is sent once.
/// </summary>
public sealed record AiChatRequest(
    IReadOnlyList<AiMessage> Messages,
    int MaxOutputTokens,
    AiThinking Thinking,
    TimeSpan Timeout,
    bool WebSearch = false);

/// <summary>
/// One chat completion. Implementations send exactly one inference request per call — no retry, no fallback model — and never
/// throw for provider problems (every failure is an <see cref="AiChatResult"/>). A caller's own cancellation still throws.
/// </summary>
public interface IAiChatClient
{
    /// <summary>False when no API key is configured: callers answer "not configured" without any request.</summary>
    bool IsConfigured { get; }

    Task<AiChatResult> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken);
}
