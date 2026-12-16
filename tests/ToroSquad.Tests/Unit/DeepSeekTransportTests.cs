using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ToroSquad.Ai;
using ToroSquad.Modules.Sor;
using ToroSquad.Modules.Summary;
using ToroSquad.Modules.Summary.Application;
using ToroSquad.Modules.Summary.Providers;

namespace ToroSquad.Tests.Unit;

/// <summary>
/// The shared official-DeepSeek transport (ToroSquad.Ai) against a scripted handler — never the real service: the exact
/// request (fixed endpoint, model, thinking, content review, the web tool only when asked, nothing else), the key only in
/// the Authorization header and only for the official URI, the key read from configuration only, the former provider
/// settings (mapped, or the path closed), the defensive answer parser, and the error/usage matrix. One call = one request.
/// </summary>
public sealed class DeepSeekTransportTests
{
    private const string Key = "test-key-not-a-real-secret-0123456789";
    private static readonly Assembly Ai = typeof(IAiChatClient).Assembly;

    private static string[] References(Assembly assembly) => assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

    internal static string Code(string project) => string.Join(Environment.NewLine, Directory.GetFiles(Path.Combine(CommandManifestTests.RepoRoot(), "src", project), "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "bin" or "obj")).Select(File.ReadAllText));

    internal sealed class Recorder(Func<int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            Started.TrySetResult();
            return await respond(Requests.Count, cancellationToken);
        }
    }

    internal sealed class Factory(HttpMessageHandler handler, Uri? baseAddress = null, string userAgent = "TSQBot/1.0 SorModule (+https://github.com/Torokal/TSQ-Bot)") : IHttpClientFactory
    {
        public List<string> Names { get; } = [];

        public HttpClient CreateClient(string name)
        {
            Names.Add(name);
            var client = new HttpClient(handler, disposeHandler: false);
            if (baseAddress is not null)
                client.BaseAddress = baseAddress;
            client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            return client;
        }
    }

    internal static Task<HttpResponseMessage> Respond(HttpStatusCode status, string body) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    internal const string OkBody = """{"choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"Cevap."}}],"usage":{"prompt_tokens":100,"completion_tokens":20}}""";

    private static (DeepSeekChatClient Client, Recorder Http, FakeTimeProvider Clock) Create(Func<int, CancellationToken, Task<HttpResponseMessage>> respond,
        string? key = Key, bool supported = true, Uri? baseAddress = null)
    {
        var http = new Recorder(respond);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
        return (new DeepSeekChatClient(new Factory(http, baseAddress), "sor-deepseek", new DeepSeekApiKey(key), clock, supported), http, clock);
    }

    private static AiChatRequest Request(bool web = false, AiThinking thinking = AiThinking.Disabled, int tokens = 1200, int seconds = 25) =>
        new([new AiMessage(AiRole.System, "S"), new AiMessage(AiRole.User, "U")], tokens, thinking, TimeSpan.FromSeconds(seconds), web);

    [Fact]
    public void The_shared_layer_depends_on_no_tsq_project_sends_the_only_request_and_never_reads_the_environment()
    {
        References(Ai).Should().NotContain(r => r.StartsWith("ToroSquad.", StringComparison.Ordinal));
        References(Ai).Should().NotContain(r => r.StartsWith("Discord", StringComparison.Ordinal) || r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        References(Ai).Should().NotContain(r => Regex.IsMatch(r, "Polly|Resilience|OpenAI|Anthropic|SemanticKernel", RegexOptions.IgnoreCase));
        var code = Code("ToroSquad.Ai");
        Regex.Matches(code, @"\.SendAsync\(").Should().ContainSingle("one HTTP send: one request per call, no retry loop");
        code.Should().NotMatchRegex(@"\b(while|for|foreach|do)\b[^;{]*\{[^}]*SendAsync").And.NotContain("ILogger").And.NotContain("Environment.GetEnvironmentVariable");
        code.Should().NotContain("x-opencode").And.NotContain("OPENCODE_GO_API_KEY\"").And.NotContain("opencode-session");
        code.Should().NotMatchRegex(@"\b(SemaphoreSlim|Interlocked)\b", "no shared limiter: each feature keeps its own concurrency share");
        code.Should().NotContain("deepseek_read_url").And.NotContain("tool_choice\"").And.NotContain("reasoning_effort\"");
    }

    [Fact]
    public void The_request_body_is_exactly_the_official_shape_for_each_kind()
    {
        Encoding.UTF8.GetString(DeepSeek.RequestBody(Request())).Should().Be(
            """{"model":"deepseek-flash","messages":[{"role":"system","content":"S"},{"role":"user","content":"U"}],"thinking":{"type":"disabled"},"safety_check":{"level":"high"},"stream":false,"max_tokens":1200}""");
        Encoding.UTF8.GetString(DeepSeek.RequestBody(Request(thinking: AiThinking.Enabled))).Should().Be(
            """{"model":"deepseek-flash","messages":[{"role":"system","content":"S"},{"role":"user","content":"U"}],"thinking":{"type":"enabled"},"safety_check":{"level":"high"},"stream":false,"max_tokens":1200}""");
        Encoding.UTF8.GetString(DeepSeek.RequestBody(Request(web: true, thinking: AiThinking.Enabled))).Should().Be(
            """{"model":"deepseek-flash","messages":[{"role":"system","content":"S"},{"role":"user","content":"U"}],"thinking":{"type":"disabled"},"safety_check":{"level":"high"},"tools":[{"type":"deepseek_web_search"}],"stream":false,"max_tokens":1200}""",
            "the web tool never runs with thinking on (deep research), and the tool takes no options");
        using var json = JsonDocument.Parse(DeepSeek.RequestBody(Request(web: true)));
        json.RootElement.EnumerateObject().Select(p => p.Name).Should().NotContain(["temperature", "top_p", "reasoning_effort", "tool_choice", "response_format",
            "stop", "user", "user_id", "web_search_options", "allowed_domains", "blocked_domains", "user_location", "n", "seed", "logprobs"]);
    }

    [Fact]
    public async Task Sends_one_post_to_the_official_endpoint_with_the_key_only_in_the_authorization_header()
    {
        var (client, http, _) = Create((_, _) => Respond(HttpStatusCode.OK, OkBody));

        var result = await client.CompleteAsync(Request(web: true), CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        http.Requests.Should().ContainSingle();
        var (request, body) = http.Requests[0];
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri.Should().Be(new Uri("https://api.deepseek.com/chat/completions"));
        (request.Headers.Authorization!.Scheme, request.Headers.Authorization.Parameter).Should().Be(("Bearer", Key));
        request.Content!.Headers.ContentType!.MediaType.Should().Be("application/json");
        request.Headers.Select(h => h.Key).Should().NotContain(h => h.StartsWith("x-", StringComparison.OrdinalIgnoreCase), "no gateway or session header");
        request.Headers.UserAgent.ToString().Should().StartWith("TSQBot/").And.NotContainAny("opencode", "Mozilla", "Chrome", "claude", "OpenAI");
        body.Should().NotContain(Key);
    }

    [Theory]
    [InlineData("https://opencode.ai/zen/go/v1/")]
    [InlineData("https://api.deepseek.com.evil.example/")]
    [InlineData("http://127.0.0.1:8080/")]
    public async Task A_client_aimed_anywhere_else_never_receives_the_key(string baseAddress)
    {
        var (client, http, _) = Create((_, _) => Respond(HttpStatusCode.OK, OkBody), baseAddress: new Uri(baseAddress));

        (await client.CompleteAsync(Request(), CancellationToken.None)).Failure.Should().Be(AiFailure.NotConfigured);
        http.Requests.Should().BeEmpty("the final address is checked before a key is attached");
    }

    [Theory]
    [InlineData("https://api.deepseek.com/chat/completions", true)]
    [InlineData("https://API.deepseek.com/chat/completions", true)]
    [InlineData("http://api.deepseek.com/chat/completions", false)]
    [InlineData("https://api.deepseek.com:8443/chat/completions", false)]
    [InlineData("https://user:pw@api.deepseek.com/chat/completions", false)]
    [InlineData("https://api.deepseek.com/v1/chat/completions", false)]
    [InlineData("https://api.deepseek.com/chat/completions?x=1", false)]
    [InlineData("https://api.deepseek.com/chat/completions#f", false)]
    [InlineData("https://opencode.ai/zen/go/v1/chat/completions", false)]
    public void Only_the_exact_official_endpoint_is_accepted(string uri, bool official) =>
        DeepSeek.IsOfficialEndpoint(new Uri(uri)).Should().Be(official);

    [Theory]
    [InlineData(null, ProviderSettingStatus.Default)]
    [InlineData("", ProviderSettingStatus.Default)]
    [InlineData("https://api.deepseek.com/", ProviderSettingStatus.Default)]
    [InlineData("https://api.deepseek.com", ProviderSettingStatus.Default)]
    [InlineData("https://opencode.ai/zen/go/v1/", ProviderSettingStatus.Legacy)]
    [InlineData("https://opencode.ai/zen/go/v1", ProviderSettingStatus.Legacy)]
    [InlineData("https://proxy.example/v1/", ProviderSettingStatus.Unsupported)]
    [InlineData("http://api.deepseek.com/", ProviderSettingStatus.Unsupported)]
    public void Former_base_urls_are_mapped_or_close_the_path(string? value, ProviderSettingStatus expected) =>
        DeepSeek.CheckBaseUrl(value).Should().Be(expected);

    [Theory]
    [InlineData(null, ProviderSettingStatus.Default)]
    [InlineData("deepseek-flash", ProviderSettingStatus.Default)]
    [InlineData("deepseek-v4.1-flash", ProviderSettingStatus.Legacy)]
    [InlineData("glm-5.3-flash", ProviderSettingStatus.Legacy)]
    [InlineData("deepseek-v4-pro", ProviderSettingStatus.Unsupported)]
    [InlineData("gpt-5", ProviderSettingStatus.Unsupported)]
    public void Former_model_ids_are_mapped_or_close_the_path(string? value, ProviderSettingStatus expected) =>
        DeepSeek.CheckModel(value).Should().Be(expected);

    [Fact]
    public async Task Without_a_key_or_with_unsupported_settings_nothing_is_sent()
    {
        foreach (var (key, supported) in new[] { ((string?)null, true), ("   ", true), (Key, false) })
        {
            var (client, http, _) = Create((_, _) => Respond(HttpStatusCode.OK, OkBody), key, supported);
            client.IsConfigured.Should().BeFalse();
            (await client.CompleteAsync(Request(), CancellationToken.None)).Failure.Should().Be(AiFailure.NotConfigured);
            http.Requests.Should().BeEmpty();
        }

        new DeepSeekApiKey(Key).ToString().Should().Be("***");
        JsonSerializer.Serialize(new DeepSeekApiKey(Key).ToString()).Should().NotContain("test-key");
    }

    private static DeepSeekApiKey KeyFrom(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        new SummaryModule().ConfigureServices(services, configuration);
        new SorModule().ConfigureServices(services, configuration);
        return services.BuildServiceProvider().GetRequiredService<DeepSeekApiKey>();
    }

    [Fact]
    public void The_key_comes_from_configuration_only_and_never_from_the_old_variable()
    {
        KeyFrom(new() { ["DEEPSEEK_API_KEY"] = Key }).Value.Should().Be(Key);
        KeyFrom(new() { ["DEEPSEEK_API_KEY"] = "  " + Key + "  " }).Value.Should().Be(Key);
        KeyFrom(new() { ["DEEPSEEK_API_KEY"] = "   " }).IsSet.Should().BeFalse();
        KeyFrom(new() { ["OPENCODE_GO_API_KEY"] = Key }).IsSet.Should().BeFalse("the retired provider's key is never used for DeepSeek");
        KeyFrom([]).IsSet.Should().BeFalse("the test does not inherit a key from the machine: configuration is the only source");
    }

    [Fact]
    public async Task Caller_cancellation_propagates_and_a_deadline_is_a_timeout_after_one_request()
    {
        var (client, http, clock) = Create(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var pending = client.CompleteAsync(Request(web: true, seconds: 45), CancellationToken.None);
        await http.Started.Task;
        clock.Advance(TimeSpan.FromSeconds(44));
        pending.IsCompleted.Should().BeFalse();
        clock.Advance(TimeSpan.FromSeconds(1));
        (await pending).Failure.Should().Be(AiFailure.Timeout);
        http.Requests.Should().ContainSingle();

        using var cts = new CancellationTokenSource();
        var (client2, http2, _) = Create(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var cancelled = client2.CompleteAsync(Request(), cts.Token);
        await http2.Started.Task;
        await cts.CancelAsync();
        await FluentActions.Awaiting(() => cancelled).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task A_network_error_is_returned_after_one_request()
    {
        var (client, http, _) = Create((_, _) => throw new HttpRequestException("reset"));
        (await client.CompleteAsync(Request(), CancellationToken.None)).Failure.Should().Be(AiFailure.Network);
        http.Requests.Should().ContainSingle();
    }

    [Theory]
    [InlineData(400, """{"error":{"message":"Invalid format","type":"invalid_request_error"}}""", AiFailure.Rejected, "invalid_request_error")]
    [InlineData(400, """{"error":{"message":"Content Exists Risk: secret detail","type":"invalid_request_error"}}""", AiFailure.ContentRefused, "content_risk")]
    [InlineData(401, """{"error":{"message":"Authentication Fails, key sk-abc","type":"authentication_error"}}""", AiFailure.Unauthorized, "authentication_error")]
    [InlineData(402, """{"error":{"message":"Insufficient Balance","type":"insufficient_balance"}}""", AiFailure.InsufficientBalance, "insufficient_balance")]
    [InlineData(403, "{}", AiFailure.Forbidden, null)]
    [InlineData(413, "", AiFailure.Rejected, null)]
    [InlineData(422, """{"error":{"code":"invalid_parameters"}}""", AiFailure.Rejected, "invalid_parameters")]
    [InlineData(429, """{"error":{"type":"rate_limit_reached"}}""", AiFailure.RateLimited, "rate_limit_reached")]
    [InlineData(500, "<html>oops</html>", AiFailure.ServerError, null)]
    [InlineData(503, """{"error":{"type":"server_overloaded"}}""", AiFailure.ServerError, "server_overloaded")]
    [InlineData(504, "", AiFailure.ServerError, null)]
    public async Task Provider_errors_are_classified_once_and_their_messages_are_never_kept(int status, string body, AiFailure expected, string? code)
    {
        var (client, http, _) = Create((_, _) => Respond((HttpStatusCode)status, body));

        var result = await client.CompleteAsync(Request(), CancellationToken.None);

        (result.Failure, result.HttpStatus, result.ProviderError).Should().Be((expected, status, code));
        result.Text.Should().BeNull();
        JsonSerializer.Serialize(result).Should().NotContainAny("secret detail", "sk-abc", "Authentication Fails", "Insufficient Balance");
        http.Requests.Should().ContainSingle("no retry of any kind");
    }

    [Fact]
    public async Task A_429_keeps_a_bounded_retry_after()
    {
        var (client, _, _) = Create((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") };
            response.Headers.TryAddWithoutValidation("Retry-After", "86400");
            return Task.FromResult(response);
        });
        (await client.CompleteAsync(Request(), CancellationToken.None)).RetryAfter.Should().Be(TimeSpan.FromHours(1));
    }

    public static TheoryData<string, AiFailure, string?> Bodies => new()
    {
        { "\n\n\n" + OkBody + "\n", AiFailure.None, null }, // keep-alive blank lines before the JSON
        { "\n\n  \n", AiFailure.InvalidResponse, null },
        { "not json", AiFailure.InvalidResponse, null },
        { "[]", AiFailure.InvalidResponse, null },
        { """{"choices":[]}""", AiFailure.InvalidResponse, null },
        { """{"choices":[],"error":{"message":"generation failed","type":"server_error"},"usage":{"prompt_tokens":5,"completion_tokens":0}}""", AiFailure.Incomplete, "server_error" },
        { """{"choices":[],"error":{"message":"Content Exists Risk"}}""", AiFailure.ContentRefused, "content_risk" },
        { """{"choices":[{"finish_reason":"content_filter","message":{"content":""}}]}""", AiFailure.ContentRefused, "content_filter" },
        { """{"choices":[{"finish_reason":"stop","message":{"content":"x","refusal":"image blocked"}}]}""", AiFailure.ContentRefused, "content_filter" },
        { """{"choices":[{"finish_reason":"tool_calls","message":{"content":null,"tool_calls":[{"id":"1"}]}}]}""", AiFailure.Incomplete, "tool_calls" },
        { """{"choices":[{"finish_reason":"aborted","message":{"content":"yarım"}}]}""", AiFailure.Incomplete, "aborted" },
        { """{"choices":[{"finish_reason":"insufficient_system_resource","message":{"content":"yarım"}}]}""", AiFailure.Incomplete, "insufficient_system_resource" },
        { """{"choices":[{"message":{"content":"bitmedi"}}]}""", AiFailure.Incomplete, "no_finish_reason" },
        { """{"choices":[{"finish_reason":"something_new","message":{"content":"x"}}]}""", AiFailure.Incomplete, "something_new" },
        { """{"choices":[{"finish_reason":"stop","message":{"content":["x"]}}]}""", AiFailure.InvalidResponse, null },
        { """{"choices":[{"finish_reason":"stop","message":{"content":null}}]}""", AiFailure.EmptyOutput, null },
        { """{"choices":[{"finish_reason":"stop","message":{"content":"  \n"}}]}""", AiFailure.EmptyOutput, null },
        { """{"choices":[{"finish_reason":"length","message":{"content":"kesik cev"}}]}""", AiFailure.None, null },
    };

    [Theory]
    [MemberData(nameof(Bodies))]
    public void The_answer_parser_is_defensive(string body, AiFailure expected, string? code)
    {
        var result = DeepSeek.Parse(Encoding.UTF8.GetBytes(body), TimeSpan.Zero, 200);

        result.Failure.Should().Be(expected);
        if (expected != AiFailure.None)
        {
            result.ProviderError.Should().Be(code);
            result.Text.Should().BeNull("a failed answer never carries text to show");
        }

        JsonSerializer.Serialize(result).Should().NotContainAny("generation failed", "image blocked");
    }

    [Fact]
    public void A_cut_answer_is_returned_as_truncated_with_its_text()
    {
        var result = DeepSeek.Parse(Encoding.UTF8.GetBytes("""{"choices":[{"finish_reason":"length","message":{"content":"kesik cev"}}]}"""), TimeSpan.Zero, 200);
        (result.Succeeded, result.Truncated, result.Text).Should().Be((true, true, "kesik cev"));
    }

    [Fact]
    public void Usage_is_read_completely_and_kept_on_failures()
    {
        var full = DeepSeek.Parse(Encoding.UTF8.GetBytes("""
            {"choices":[{"finish_reason":"stop","message":{"content":"x"}}],
             "usage":{"prompt_tokens":1000,"prompt_cache_hit_tokens":600,"prompt_cache_miss_tokens":400,"completion_tokens":300,
                      "completion_tokens_details":{"reasoning_tokens":0,"safety_tokens":12},"server_tool_use":{"tool_search":3}}}
            """), TimeSpan.Zero, 200);
        full.Usage.Should().Be(new AiUsage(1000, 300, 0, 600, 12, 3, 0, 0));

        var hitMiss = DeepSeek.Parse(Encoding.UTF8.GetBytes("""{"choices":[{"finish_reason":"stop","message":{"content":"x"}}],"usage":{"prompt_cache_hit_tokens":6,"prompt_cache_miss_tokens":4,"completion_tokens":2}}"""), TimeSpan.Zero, 200);
        (hitMiss.Usage.InputTokens, hitMiss.Usage.CachedInputTokens, hitMiss.Usage.Searches).Should().Be(((int?)10, (int?)6, (int?)null));

        var failed = DeepSeek.Parse(Encoding.UTF8.GetBytes("""{"choices":[{"finish_reason":"content_filter","message":{"content":""}}],"usage":{"prompt_tokens":50,"completion_tokens":7}}"""), TimeSpan.Zero, 200);
        (failed.Failure, failed.Usage.InputTokens, failed.Usage.OutputTokens).Should().Be((AiFailure.ContentRefused, (int?)50, (int?)7));
    }

    [Fact]
    public void Web_evidence_keeps_completed_searches_counts_the_rest_and_reads_citations()
    {
        var result = DeepSeek.Parse(Encoding.UTF8.GetBytes("""
            {"choices":[{"finish_reason":"stop","message":{"content":"Yama çıktı.",
              "server_tool_calls":[{"index":0,"reasoning_content":"gizli düşünce","calls":[
                 {"index":0,"id":"c1","type":"deepseek_web_search","kind":"search","action":{"type":"search","queries":["poe 2 patch"]},"status":"completed",
                  "sources":[{"type":"web","url":"https://www.pathofexile.com/forum/view-thread/1","title":"Patch","snippet":"s"}]},
                 {"index":1,"id":"c2","type":"deepseek_web_search","kind":"search","status":"failed","error":{"message":"x"}},
                 {"index":2,"id":"c3","type":"deepseek_web_search","kind":"read_link","status":"completed","sources":[{"url":"https://a.example/"}]}]}],
              "annotations":[{"type":"url_citation","url_citation":{"url":"https://www.pathofexile.com/forum/view-thread/1","title":"Patch","start_index":0,"end_index":11}},
                             {"type":"url_citation","url_citation":{"url":"https://bad.example/","start_index":5,"end_index":2}}]}}]}
            """), TimeSpan.Zero, 200);

        var web = result.WebEvidence;
        web.CompletedSearches.Should().ContainSingle().Which.SourceUrls.Should().Equal("https://www.pathofexile.com/forum/view-thread/1");
        web.FailedSearches.Should().Be(2, "a failed search and a link read are not completed searches");
        web.Citations.Should().ContainSingle().Which.Should().Be(new AiCitation("https://www.pathofexile.com/forum/view-thread/1", 0, 11));
        JsonSerializer.Serialize(result).Should().NotContain("gizli düşünce").And.NotContain("poe 2 patch");
    }

    [Fact]
    public void Every_shared_failure_has_an_explicit_summary_category()
    {
        foreach (var failure in Enum.GetValues<AiFailure>())
            DeepSeekSummaryAiClient.Map(failure).ToString().Should().Be(failure.ToString());
        DeepSeekSummaryAiClient.FromShared(AiChatResult.Failed(AiFailure.ContentRefused, TimeSpan.Zero, usage: new AiUsage(5, 1, 0, 2))).Usage
            .Should().Be(new SummaryAiUsage(5, 1, 0, 2), "usage of a refused answer is kept");
    }
}
