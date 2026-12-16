namespace ToroSquad.Modules.Summary.Application;

/// <summary>Why an AI request produced no summary. Logged as a category; never retried.</summary>
public enum SummaryAiFailure
{
    None = 0,

    /// <summary>No API key configured, or a provider setting is unsupported: no request was sent.</summary>
    NotConfigured = 1,

    /// <summary>No answer within <see cref="SummaryOptions.RequestTimeoutSeconds"/>, or HTTP 408 from the provider.</summary>
    Timeout = 2,

    /// <summary>DNS, connect, TLS or a dropped connection.</summary>
    Network = 3,

    /// <summary>HTTP 429: a request or usage limit (with the provider's Retry-After when it sent one). Not a key problem.</summary>
    RateLimited = 4,

    /// <summary>HTTP 5xx.</summary>
    ServerError = 5,

    /// <summary>HTTP 401: authentication refused — the key is invalid, expired or revoked.</summary>
    Unauthorized = 6,

    /// <summary>Any other 4xx (400 invalid format, 422 invalid parameters, …): the request or its settings.</summary>
    Rejected = 7,

    /// <summary>A success status whose body is not the expected JSON.</summary>
    InvalidResponse = 8,

    /// <summary>A valid answer without any text.</summary>
    EmptyOutput = 9,

    /// <summary>HTTP 403: the request is outside the key's permissions or an account/provider policy — not necessarily a bad key.</summary>
    Forbidden = 10,

    /// <summary>HTTP 402: the provider account has no balance left. Not a wrong key.</summary>
    InsufficientBalance = 11,

    /// <summary>The provider's content review refused the input (400 "Content Exists Risk") or the answer (<c>content_filter</c>).</summary>
    ContentRefused = 12,

    /// <summary>A 200 answer that did not finish normally (an error object, aborted, out of resources, unknown finish reason).</summary>
    Incomplete = 13,
}

/// <summary>Token counts as the provider reported them (null when it did not).</summary>
/// <param name="InputTokens"><c>usage.prompt_tokens</c> (cache hits + misses).</param>
/// <param name="OutputTokens"><c>usage.completion_tokens</c> (includes reasoning and safety-review tokens).</param>
/// <param name="ReasoningTokens"><c>usage.completion_tokens_details.reasoning_tokens</c>.</param>
/// <param name="CachedInputTokens">The cache hits among the input tokens.</param>
public sealed record SummaryAiUsage(int? InputTokens, int? OutputTokens, int? ReasoningTokens, int? CachedInputTokens = null)
{
    public static SummaryAiUsage None { get; } = new(null, null, null);
}

/// <summary>
/// The outcome of the one request. <paramref name="ProviderError"/> is a short provider error code (never the message text of
/// a request or answer); <paramref name="HttpStatus"/> the status when there was one; <paramref name="RetryAfter"/> the wait a
/// 429 asked for (only shown to the member — nothing retries).
/// </summary>
public sealed record SummaryAiResult(
    SummaryAiFailure Failure,
    string? Text,
    string? FinishReason,
    SummaryAiUsage Usage,
    TimeSpan Latency,
    int? HttpStatus = null,
    string? ProviderError = null,
    TimeSpan? RetryAfter = null)
{
    public bool Succeeded => Failure == SummaryAiFailure.None;

    public static SummaryAiResult Failed(SummaryAiFailure failure, TimeSpan latency, int? status = null, string? providerError = null, TimeSpan? retryAfter = null,
        SummaryAiUsage? usage = null) =>
        new(failure, null, null, usage ?? SummaryAiUsage.None, latency, status, providerError, retryAfter);
}

/// <summary>
/// A grounded-mode request that is not the legacy request: the generator (writes the draft) or the reviewer (checks it). Both
/// use the same model with thinking disabled — different tasks, prompts, deadlines and checks, NOT two independent models.
/// <paramref name="RequestTimeout"/> is that request's own deadline. Nothing here is a fallback: a request is sent once.
/// </summary>
public sealed record SummaryAiProfile(string Stage, TimeSpan RequestTimeout);

/// <summary>
/// One summary request to the official DeepSeek API. Implementations send exactly one inference request per call — no retry,
/// no fallback model — and never throw for provider problems (every failure is a <see cref="SummaryAiResult"/>).
/// </summary>
public interface ISummaryAiClient
{
    /// <summary>The model id (for logs).</summary>
    string Model { get; }

    /// <summary>
    /// False when no API key is configured or a provider setting is unsupported: /ozetle answers "not configured" without any
    /// request (and without reading the channel).
    /// </summary>
    bool IsConfigured { get; }

    /// <summary>Why the path is closed although a key is set (the names of unsupported settings), or null.</summary>
    string? ProviderProblem { get; }

    Task<SummaryAiResult> SummarizeAsync(SummaryPromptMessages prompt, CancellationToken cancellationToken);
}
