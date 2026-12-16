using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ToroSquad.Ai;
using ToroSquad.Modules.Summary.Application;

namespace ToroSquad.Modules.Summary.Providers;

/// <summary>
/// <see cref="ISummaryAiClient"/> over the shared official DeepSeek transport (<see cref="DeepSeekChatClient"/>): this class
/// only turns a summary prompt into its exact request — model <c>deepseek-flash</c>, the two prompt messages, the profile's
/// output budget and deadline, thinking disabled (the legacy request may enable it by configuration), content review on, NO
/// web tool (TSQ Özet never searches) — and maps the answer back with an explicit table. One call = one request: no retry
/// of any kind, no fallback model; a failure is returned and the member may run /ozetle again later. Unsupported former
/// provider settings (<see cref="SummaryOptions.ProviderCheck"/>) close the path before any request. The answer's text is
/// returned to the caller and never logged.
/// </summary>
public sealed class DeepSeekSummaryAiClient : ISummaryAiClient
{
    public const string HttpClientName = "summary-deepseek";

    private readonly IOptions<SummaryOptions> _options;
    private readonly DeepSeekChatClient _transport;
    private readonly DeepSeekApiKey _key;

    public DeepSeekSummaryAiClient(IHttpClientFactory http, IOptions<SummaryOptions> options, DeepSeekApiKey key, TimeProvider clock,
        ILogger<DeepSeekSummaryAiClient>? logger = null, IReadOnlyList<string>? ignoredSettings = null)
    {
        _options = options;
        _key = key;
        var (legacy, unsupported) = options.Value.ProviderCheck();
        ProviderProblem = unsupported.Count == 0 ? null : string.Join(", ", unsupported);
        _transport = new DeepSeekChatClient(http, HttpClientName, key, clock, settingsSupported: unsupported.Count == 0);
        // Once, by setting NAME only (never a value: a wrong URL could even contain a key).
        if (logger is not null && (legacy.Count > 0 || unsupported.Count > 0 || ignoredSettings is { Count: > 0 }))
        {
            logger.LogWarning(
                "Summary provider settings: former defaults used as the official DeepSeek target [{Legacy}]; unsupported, AI path closed [{Unsupported}]; ignored [{Ignored}]",
                string.Join(", ", legacy), string.Join(", ", unsupported), string.Join(", ", ignoredSettings ?? []));
        }
    }

    public string Model => DeepSeek.Model;

    public bool IsConfigured => _transport.IsConfigured;

    public string? ProviderProblem { get; }

    /// <summary>True when the key is set (whatever the provider settings say) — for status lines.</summary>
    public bool HasKey => _key.IsSet;

    public async Task<SummaryAiResult> SummarizeAsync(SummaryPromptMessages prompt, CancellationToken cancellationToken) =>
        FromShared(await _transport.CompleteAsync(Request(prompt, _options.Value), cancellationToken));

    /// <summary>
    /// The request of one summary prompt: system + user message, the profile's (or the legacy) output budget and deadline,
    /// thinking disabled except for a legacy request an operator explicitly switched on. Never the web tool.
    /// </summary>
    public static AiChatRequest Request(SummaryPromptMessages prompt, SummaryOptions settings) => new(
        [new AiMessage(AiRole.System, prompt.System), new AiMessage(AiRole.User, prompt.User)],
        prompt.MaxOutputTokens ?? settings.MaxOutputTokens,
        prompt.Profile is null && !settings.DisableThinking ? AiThinking.Enabled : AiThinking.Disabled,
        prompt.Profile?.RequestTimeout ?? settings.RequestTimeout,
        WebSearch: false);

    /// <summary>The request body exactly as sent (the shared wire format of <see cref="Request"/>).</summary>
    public static byte[] RequestBody(SummaryPromptMessages prompt, SummaryOptions settings) => DeepSeek.RequestBody(Request(prompt, settings));

    /// <summary>The shared result as this module's own: an explicit category table (no numeric casts), usage kept on failures.</summary>
    public static SummaryAiResult FromShared(AiChatResult result) => new(
        Map(result.Failure),
        result.Text,
        result.FinishReason,
        result.Usage.InputTokens is null && result.Usage.OutputTokens is null && result.Usage.ReasoningTokens is null
            ? SummaryAiUsage.None
            : new SummaryAiUsage(result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.ReasoningTokens, result.Usage.CachedInputTokens),
        result.Latency,
        result.HttpStatus,
        result.ProviderError,
        result.RetryAfter);

    public static SummaryAiFailure Map(AiFailure failure) => failure switch
    {
        AiFailure.None => SummaryAiFailure.None,
        AiFailure.NotConfigured => SummaryAiFailure.NotConfigured,
        AiFailure.Timeout => SummaryAiFailure.Timeout,
        AiFailure.Network => SummaryAiFailure.Network,
        AiFailure.RateLimited => SummaryAiFailure.RateLimited,
        AiFailure.ServerError => SummaryAiFailure.ServerError,
        AiFailure.Unauthorized => SummaryAiFailure.Unauthorized,
        AiFailure.Rejected => SummaryAiFailure.Rejected,
        AiFailure.InvalidResponse => SummaryAiFailure.InvalidResponse,
        AiFailure.EmptyOutput => SummaryAiFailure.EmptyOutput,
        AiFailure.Forbidden => SummaryAiFailure.Forbidden,
        AiFailure.InsufficientBalance => SummaryAiFailure.InsufficientBalance,
        AiFailure.ContentRefused => SummaryAiFailure.ContentRefused,
        AiFailure.Incomplete => SummaryAiFailure.Incomplete,
        _ => SummaryAiFailure.Incomplete,
    };
}
