using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ToroSquad.Ai;

/// <summary>
/// The DeepSeek API key (<see cref="DeepSeek.ApiKeyVariable"/>), resolved from configuration only — the host's providers
/// decide the source (see <see cref="FromConfiguration"/>). Whitespace is no key. Never printed: <see cref="ToString"/> hides it.
/// </summary>
public sealed class DeepSeekApiKey(string? value)
{
    public string? Value { get; } = string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public bool IsSet => Value is not null;

    /// <summary>
    /// The configuration value <see cref="DeepSeek.ApiKeyVariable"/>, whichever provider the host resolved it from (TSQ Bot:
    /// <c>TOROSQUAD_DEEPSEEK_API_KEY</c> over Development user-secrets over the plain <c>DEEPSEEK_API_KEY</c> environment
    /// variable). There is deliberately no other source: no process-environment fallback (tests and tools never inherit a real
    /// key) and never <c>OPENCODE_GO_API_KEY</c>.
    /// </summary>
    public static DeepSeekApiKey FromConfiguration(string? configured) => new(configured);

    public override string ToString() => IsSet ? "***" : "(not set)";
}

/// <summary>Whether a module's legacy provider setting (base URL or model) can be used with the official API.</summary>
public enum ProviderSettingStatus
{
    /// <summary>Not set, or already the official value.</summary>
    Default = 0,

    /// <summary>A known former TSQ default (the OpenCode Go gateway or its model ids): mapped to the official target, with a warning.</summary>
    Legacy = 1,

    /// <summary>Anything else: never mapped; the module's AI path stays closed until the setting is removed or corrected.</summary>
    Unsupported = 2,
}

/// <summary>
/// The official DeepSeek Chat Completions API — the one provider every TSQ AI feature uses. The endpoint and model are fixed
/// here (a configuration value can never redirect the key); the wire format (<see cref="RequestBody"/>, <see cref="Parse"/>),
/// the error classification and the HTTP client settings live here once. Prompts, history, web decisions, memory, limits and
/// delivery stay in the modules.
/// </summary>
public static class DeepSeek
{
    /// <summary>The server secret shared by TSQ Özet and TSQ Sor.</summary>
    public const string ApiKeyVariable = "DEEPSEEK_API_KEY";

    /// <summary>The official model id ("served by DeepSeek-V4.1-Flash-1214" as of 2026-12-14 — a version the UI never states as fixed).</summary>
    public const string Model = "deepseek-flash";

    /// <summary>The official origin, as a base URL (the request URI is <see cref="ChatCompletionsUri"/>).</summary>
    public const string OfficialBaseUrl = "https://api.deepseek.com/";

    /// <summary>The ONLY URI any request (and so the key) is sent to.</summary>
    public static readonly Uri ChatCompletionsUri = new("https://api.deepseek.com/chat/completions", UriKind.Absolute);

    /// <summary>The largest answer accepted.</summary>
    public const int MaxResponseBytes = 512 * 1024;

    /// <summary>The longest Retry-After passed on; a longer one is shortened to this.</summary>
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(1);

    /// <summary>The former OpenCode Go gateway base URL (the old TSQ default), accepted only as "use the official endpoint".</summary>
    public static readonly IReadOnlyList<string> LegacyBaseUrls = ["https://opencode.ai/zen/go/v1/", "https://opencode.ai/zen/go/v1"];

    /// <summary>The former TSQ default model ids, accepted only as "use <see cref="Model"/>".</summary>
    public static readonly IReadOnlyList<string> LegacyModels = ["deepseek-v4.1-flash", "glm-5.3-flash"];

    /// <summary>A module's base URL setting: unset or official, a known legacy default, or unsupported (never followed).</summary>
    public static ProviderSettingStatus CheckBaseUrl(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return ProviderSettingStatus.Default;
        var value = configured.Trim();
        if (value is OfficialBaseUrl or "https://api.deepseek.com")
            return ProviderSettingStatus.Default;
        return LegacyBaseUrls.Contains(value, StringComparer.Ordinal) ? ProviderSettingStatus.Legacy : ProviderSettingStatus.Unsupported;
    }

    /// <summary>A module's model setting: unset or <see cref="Model"/>, a known legacy default, or unsupported (never sent).</summary>
    public static ProviderSettingStatus CheckModel(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured) || configured.Trim() == Model)
            return ProviderSettingStatus.Default;
        return LegacyModels.Contains(configured.Trim(), StringComparer.Ordinal) ? ProviderSettingStatus.Legacy : ProviderSettingStatus.Unsupported;
    }

    /// <summary>
    /// The exact official endpoint: https, host api.deepseek.com, default port, no user info, path /chat/completions, no query or
    /// fragment. Checked before the key is attached to any request.
    /// </summary>
    public static bool IsOfficialEndpoint(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.Scheme == Uri.UriSchemeHttps && string.Equals(uri.Host, "api.deepseek.com", StringComparison.OrdinalIgnoreCase) &&
        uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) && uri.AbsolutePath == "/chat/completions" && string.IsNullOrEmpty(uri.Query) &&
        string.IsNullOrEmpty(uri.Fragment);

    /// <summary>
    /// Registers a named HTTP client for one feature: no base address (requests carry <see cref="ChatCompletionsUri"/>), no
    /// redirects (a moved endpoint is a visible failure, and a redirect can never carry the key elsewhere), no cookies, a bounded
    /// answer size, pooled connections, a connect timeout and an honest User-Agent naming the TSQ module. The per-request
    /// deadline is applied by <see cref="DeepSeekChatClient"/> on the injected clock; <c>BackstopTimeout</c> only has to be longer.
    /// </summary>
    public static IHttpClientBuilder AddDeepSeekHttpClient(this IServiceCollection services, string name,
        Func<IServiceProvider, (TimeSpan BackstopTimeout, string UserAgent)> settings) =>
        services.AddHttpClient(name, (sp, client) =>
            {
                var (backstopTimeout, userAgent) = settings(sp);
                client.Timeout = backstopTimeout;
                client.MaxResponseContentBufferSize = MaxResponseBytes;
                client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                ConnectTimeout = TimeSpan.FromSeconds(10),
            });

    /// <summary>Registers the one key (shared by every feature that uses DeepSeek).</summary>
    public static IServiceCollection AddDeepSeekApiKey(this IServiceCollection services, string? configured)
    {
        services.TryAddSingleton(DeepSeekApiKey.FromConfiguration(configured));
        return services;
    }

    /// <summary>
    /// 400 "Content Exists Risk" is the content review; other 400, 413 and 422 the request; 401 the key; 402 the balance; 403
    /// permissions; 408 a timeout; 429 a limit; 5xx the provider.
    /// </summary>
    public static AiFailure Classify(HttpStatusCode status, byte[]? body = null) => (int)status switch
    {
        400 when IsContentRisk(body) => AiFailure.ContentRefused,
        401 => AiFailure.Unauthorized,
        402 => AiFailure.InsufficientBalance,
        403 => AiFailure.Forbidden,
        408 => AiFailure.Timeout,
        429 => AiFailure.RateLimited,
        >= 500 => AiFailure.ServerError,
        _ => AiFailure.Rejected,
    };

    /// <summary>A 429's Retry-After (seconds or an HTTP date) as a wait from now; null when absent, invalid or already past.</summary>
    public static TimeSpan? RetryAfterOf(RetryConditionHeaderValue? header, DateTimeOffset now)
    {
        var wait = header?.Delta ?? (header?.Date is { } at ? at - now : null);
        return wait is { } w && w > TimeSpan.Zero ? (w > MaxRetryAfter ? MaxRetryAfter : w) : null;
    }

    /// <summary>
    /// The request body, in a stable field order: model, messages, thinking (always explicit: the API defaults to thinking ON),
    /// <c>safety_check: high</c> (a community bot), the web search tool only when the request offers it, <c>stream: false</c>,
    /// <c>max_tokens</c>. Never sent: temperature/top_p (ignored with the content review), reasoning_effort, tool_choice,
    /// response_format, stop, logprobs, user_id, title, domain or location options, or any gateway header.
    /// </summary>
    public static byte[] RequestBody(AiChatRequest request)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("model", Model);
            json.WriteStartArray("messages");
            foreach (var message in request.Messages)
            {
                json.WriteStartObject();
                json.WriteString("role", message.Role switch
                {
                    AiRole.System => "system",
                    AiRole.Assistant => "assistant",
                    _ => "user",
                });
                json.WriteString("content", message.Content);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteStartObject("thinking");
            // The web tool never runs with thinking on (that is the provider's multi-step deep-research mode).
            json.WriteString("type", request.Thinking == AiThinking.Enabled && !request.WebSearch ? "enabled" : "disabled");
            json.WriteEndObject();
            json.WriteStartObject("safety_check");
            json.WriteString("level", "high");
            json.WriteEndObject();
            if (request.WebSearch)
            {
                json.WriteStartArray("tools");
                json.WriteStartObject();
                json.WriteString("type", "deepseek_web_search");
                json.WriteEndObject();
                json.WriteEndArray();
            }

            json.WriteBoolean("stream", false);
            json.WriteNumber("max_tokens", request.MaxOutputTokens);
            json.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// Reads a 200 answer defensively. Leading/trailing whitespace (the provider's keep-alive blank lines) is allowed; a body
    /// that is only whitespace is not an answer. An <c>error</c> object or a refusal wins over any text; client tool calls, an
    /// aborted or resource-limited answer and a missing or unknown finish reason are <see cref="AiFailure.Incomplete"/>; a cut
    /// answer (<c>length</c>) is returned with its text for the module to judge. Reported usage is kept in every case.
    /// </summary>
    public static AiChatResult Parse(byte[] body, TimeSpan latency, int status)
    {
        var span = body.AsSpan().Trim(" \t\r\n"u8);
        if (span.IsEmpty)
            return AiChatResult.Failed(AiFailure.InvalidResponse, latency, status);
        try
        {
            using var document = JsonDocument.Parse(span.ToArray());
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return AiChatResult.Failed(AiFailure.InvalidResponse, latency, status);

            var usage = Usage(root);
            if (root.TryGetProperty("error", out var error) && error.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                var failure = IsContentRisk(error) ? AiFailure.ContentRefused : AiFailure.Incomplete;
                return AiChatResult.Failed(failure, latency, status, ErrorCode(error), usage: usage);
            }

            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0 ||
                choices[0].ValueKind != JsonValueKind.Object ||
                !choices[0].TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
                return AiChatResult.Failed(AiFailure.InvalidResponse, latency, status, usage: usage);

            var choice = choices[0];
            var finish = choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String ? reason.GetString() : null;
            if (finish == "content_filter" || (message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.String &&
                                               !string.IsNullOrWhiteSpace(refusal.GetString())))
                return AiChatResult.Failed(AiFailure.ContentRefused, latency, status, "content_filter", usage: usage, finishReason: finish);

            if (finish == "tool_calls" || (message.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array &&
                                           toolCalls.GetArrayLength() > 0))
                return AiChatResult.Failed(AiFailure.Incomplete, latency, status, "tool_calls", usage: usage, finishReason: finish);

            if (finish is not ("stop" or "length"))
                return AiChatResult.Failed(AiFailure.Incomplete, latency, status, finish is null ? "no_finish_reason" : Code(finish), usage: usage, finishReason: finish);

            string? text;
            if (!message.TryGetProperty("content", out var content) || content.ValueKind == JsonValueKind.Null)
                text = null;
            else if (content.ValueKind == JsonValueKind.String)
                text = content.GetString();
            else
                return AiChatResult.Failed(AiFailure.InvalidResponse, latency, status, usage: usage, finishReason: finish);

            if (string.IsNullOrWhiteSpace(text))
                return AiChatResult.Failed(AiFailure.EmptyOutput, latency, status, usage: usage, finishReason: finish);
            return new AiChatResult(AiFailure.None, text, finish, usage, latency, status, Web: Web(message));
        }
        catch (JsonException)
        {
            return AiChatResult.Failed(AiFailure.InvalidResponse, latency, status);
        }
    }

    private static AiWebEvidence Web(JsonElement message)
    {
        var searches = new List<AiWebSearch>();
        var failed = 0;
        if (message.TryGetProperty("server_tool_calls", out var steps) && steps.ValueKind == JsonValueKind.Array)
        {
            foreach (var step in steps.EnumerateArray().Take(50))
            {
                if (step.ValueKind != JsonValueKind.Object || !step.TryGetProperty("calls", out var calls) || calls.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var call in calls.EnumerateArray().Take(50))
                {
                    if (call.ValueKind != JsonValueKind.Object || String(call, "type") != "deepseek_web_search")
                        continue;
                    if (String(call, "kind") != "search" || String(call, "status") != "completed")
                    {
                        failed++;
                        continue;
                    }

                    var urls = new List<string>();
                    if (call.TryGetProperty("sources", out var sources) && sources.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var source in sources.EnumerateArray().Take(50))
                        {
                            if (source.ValueKind == JsonValueKind.Object && String(source, "url") is { Length: > 0 and <= 2048 } url)
                                urls.Add(url);
                        }
                    }

                    searches.Add(new AiWebSearch(urls));
                }
            }
        }

        var citations = new List<AiCitation>();
        if (message.TryGetProperty("annotations", out var annotations) && annotations.ValueKind == JsonValueKind.Array)
        {
            foreach (var annotation in annotations.EnumerateArray().Take(200))
            {
                if (annotation.ValueKind != JsonValueKind.Object || String(annotation, "type") != "url_citation" ||
                    !annotation.TryGetProperty("url_citation", out var cite) || cite.ValueKind != JsonValueKind.Object)
                    continue;
                if (String(cite, "url") is { Length: > 0 and <= 2048 } url && Int(cite, "start_index") is { } start && Int(cite, "end_index") is { } end &&
                    start >= 0 && end > start)
                    citations.Add(new AiCitation(url, start, end));
            }
        }

        return searches.Count == 0 && failed == 0 && citations.Count == 0 ? AiWebEvidence.None : new AiWebEvidence(searches, failed, citations);
    }

    private static AiUsage Usage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
            return AiUsage.None;
        var hit = Int(usage, "prompt_cache_hit_tokens");
        var miss = Int(usage, "prompt_cache_miss_tokens");
        var input = Int(usage, "prompt_tokens") ?? (hit is { } h && miss is { } m ? h + m : null);
        var cached = hit ?? (usage.TryGetProperty("prompt_tokens_details", out var prompt) && prompt.ValueKind == JsonValueKind.Object ? Int(prompt, "cached_tokens") : null);
        var details = usage.TryGetProperty("completion_tokens_details", out var d) && d.ValueKind == JsonValueKind.Object ? d : (JsonElement?)null;
        var tools = usage.TryGetProperty("server_tool_use", out var t) && t.ValueKind == JsonValueKind.Object ? t : (JsonElement?)null;
        return new AiUsage(input, Int(usage, "completion_tokens"), details is { } r ? Int(r, "reasoning_tokens") : null, cached,
            details is { } s ? Int(s, "safety_tokens") : null,
            tools is { } a ? Int(a, "tool_search") ?? 0 : null, tools is { } b ? Int(b, "tool_fetch") ?? 0 : null, tools is { } c ? Int(c, "tool_image_search") ?? 0 : null);
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Int(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= 0 ? number : null;

    /// <summary>The content review's input refusal: HTTP 400 whose message says "Content Exists Risk" (the message is read, never kept).</summary>
    private static bool IsContentRisk(byte[]? body)
    {
        if (body is null || body.Length == 0)
            return false;
        try
        {
            using var document = JsonDocument.Parse(body.AsMemory().Trim(" \t\r\n"u8.ToArray()));
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && IsContentRisk(root.TryGetProperty("error", out var e) ? e : root);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsContentRisk(JsonElement error) =>
        (error.ValueKind == JsonValueKind.String && error.GetString()?.Contains("Content Exists Risk", StringComparison.OrdinalIgnoreCase) == true) ||
        (error.ValueKind == JsonValueKind.Object && String(error, "message")?.Contains("Content Exists Risk", StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>
    /// A short, fixed-alphabet error code from an error body — <c>error.code</c> or <c>error.type</c> — or "content_risk" for the
    /// content review. Never the provider's message text.
    /// </summary>
    public static string? ProviderErrorCode(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body.AsMemory().Trim(" \t\r\n"u8.ToArray()));
            var root = document.RootElement;
            return root.ValueKind != JsonValueKind.Object ? null : ErrorCode(root.TryGetProperty("error", out var e) ? e : root);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ErrorCode(JsonElement error)
    {
        if (IsContentRisk(error))
            return "content_risk";
        if (error.ValueKind != JsonValueKind.Object)
            return null;
        var code = String(error, "code") ?? String(error, "type");
        return code is null ? null : Code(code);
    }

    private static string Code(string value) =>
        new(value.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.').Take(40).ToArray());
}

/// <summary>
/// <see cref="IAiChatClient"/> over the official DeepSeek API: one POST to <see cref="DeepSeek.ChatCompletionsUri"/> per call,
/// <c>stream: false</c>, the key only in the Authorization header and only after the final URI is verified to be the official
/// endpoint. No limiter here (each feature keeps its own concurrency share), no session header, no retry of any kind: a 4xx,
/// 429, 5xx, a network error or a timeout is returned as a failure. (The only resend .NET itself does is a request that never
/// left on a pooled connection the server had already closed — not a second inference.) Nothing is logged here.
/// </summary>
/// <param name="httpClientName">The feature's named client (<see cref="DeepSeek.AddDeepSeekHttpClient"/>): its own User-Agent.</param>
/// <param name="settingsSupported">False when the module's legacy provider settings are unsupported: the path stays closed.</param>
public sealed class DeepSeekChatClient(IHttpClientFactory http, string httpClientName, DeepSeekApiKey key, TimeProvider clock, bool settingsSupported = true)
    : IAiChatClient
{
    public bool IsConfigured => key.IsSet && settingsSupported;

    public async Task<AiChatResult> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            return AiChatResult.Failed(AiFailure.NotConfigured, TimeSpan.Zero);

        var started = clock.GetTimestamp();
        using var deadline = new CancellationTokenSource(request.Timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, DeepSeek.ChatCompletionsUri)
            {
                Content = new ByteArrayContent(DeepSeek.RequestBody(request)),
            };
            message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            var client = http.CreateClient(httpClientName);
            if (!DeepSeek.IsOfficialEndpoint(message.RequestUri) || client.BaseAddress is { } baseAddress && baseAddress.Host != DeepSeek.ChatCompletionsUri.Host)
                return AiChatResult.Failed(AiFailure.NotConfigured, TimeSpan.Zero); // the key never goes anywhere else
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Value);

            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseContentRead, linked.Token);
            var body = await response.Content.ReadAsByteArrayAsync(linked.Token);
            var latency = clock.GetElapsedTime(started);
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                var failure = DeepSeek.Classify(response.StatusCode, body);
                return AiChatResult.Failed(failure, latency, status, DeepSeek.ProviderErrorCode(body),
                    failure == AiFailure.RateLimited ? DeepSeek.RetryAfterOf(response.Headers.RetryAfter, clock.GetUtcNow()) : null);
            }

            return DeepSeek.Parse(body, latency, status);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return AiChatResult.Failed(AiFailure.Timeout, clock.GetElapsedTime(started));
        }
        catch (HttpRequestException ex)
        {
            // DNS, connect, TLS, reset, or an answer over the client's buffer limit.
            return AiChatResult.Failed(AiFailure.Network, clock.GetElapsedTime(started), ex.StatusCode is { } s ? (int)s : null);
        }
    }
}
