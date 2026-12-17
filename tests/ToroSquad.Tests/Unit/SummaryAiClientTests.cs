using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ToroSquad.Ai;
using ToroSquad.Modules.Summary;
using ToroSquad.Modules.Summary.Application;
using ToroSquad.Modules.Summary.Providers;
using static ToroSquad.Tests.Unit.DeepSeekTransportTests;

namespace ToroSquad.Tests.Unit;

/// <summary>
/// TSQ Özet's DeepSeek client against a scripted HTTP handler (never the real service): each profile's exact request (one
/// model, thinking disabled, content review on, NEVER the web tool), its own deadline, the former provider settings (mapped
/// or the path closed — no request), the explicit failure mapping, and exactly ONE request whatever goes wrong.
/// </summary>
public sealed class SummaryAiClientTests
{
    private const string Key = "test-key-not-a-real-secret-0123456789";

    private const string OkBody = """
        {"id":"x","object":"chat.completion","model":"deepseek-flash",
         "choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"# Son Mesajların Özeti\n\n## Ana konu\nKonu.","reasoning_content":"düşünce"}}],
         "usage":{"prompt_tokens":2986,"completion_tokens":829,"total_tokens":3815,"prompt_cache_hit_tokens":1000,"prompt_cache_miss_tokens":1986,"completion_tokens_details":{"reasoning_tokens":0}}}
        """;

    private static readonly SummaryPromptMessages Prompt = SummaryPrompt.Build("Mert: selam\nAyşe: naber");

    private sealed class ListLogger : ILogger<DeepSeekSummaryAiClient>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }

    private static (DeepSeekSummaryAiClient Client, Recorder Http, FakeTimeProvider Clock, Factory Factory) Create(
        Func<int, CancellationToken, Task<HttpResponseMessage>> respond, string? key = Key, SummaryOptions? options = null, ILogger<DeepSeekSummaryAiClient>? logger = null)
    {
        var http = new Recorder(respond);
        var factory = new Factory(http, userAgent: SummaryModule.UserAgent("1.4.0+abc123"));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
        return (new DeepSeekSummaryAiClient(factory, Options.Create(options ?? new SummaryOptions()), new DeepSeekApiKey(key), clock, logger), http, clock, factory);
    }

    [Fact]
    public async Task Sends_one_request_to_the_official_api_with_the_summary_profile_and_no_web_tool()
    {
        var (client, http, _, factory) = Create((_, _) => Respond(HttpStatusCode.OK, OkBody));

        var result = await client.SummarizeAsync(Prompt, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        factory.Names.Should().Equal(DeepSeekSummaryAiClient.HttpClientName);
        http.Requests.Should().ContainSingle();
        var (request, body) = http.Requests[0];
        request.RequestUri.Should().Be(DeepSeek.ChatCompletionsUri);
        (request.Headers.Authorization!.Scheme, request.Headers.Authorization.Parameter).Should().Be(("Bearer", Key));
        request.Headers.UserAgent.ToString().Should().Be("TSQBot/1.4.0 SummaryModule (+https://github.com/Torokal/TSQ-Bot)");

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        root.EnumerateObject().Select(p => p.Name).Should().Equal("model", "messages", "thinking", "safety_check", "stream", "max_tokens");
        root.GetProperty("model").GetString().Should().Be("deepseek-flash");
        root.GetProperty("thinking").GetProperty("type").GetString().Should().Be("disabled");
        root.GetProperty("safety_check").GetProperty("level").GetString().Should().Be("high");
        root.GetProperty("max_tokens").GetInt32().Should().Be(1200);
        var messages = root.GetProperty("messages").EnumerateArray().ToList();
        messages.Select(m => m.GetProperty("role").GetString()).Should().Equal("system", "user");
        messages[0].GetProperty("content").GetString().Should().Be(SummaryPrompt.System);
        messages[1].GetProperty("content").GetString().Should().Be(Prompt.User);
        body.Should().NotContain(Key);
    }

    [Fact]
    public void Every_profile_uses_the_same_model_thinking_disabled_and_never_the_web_tool()
    {
        var settings = new SummaryOptions();
        var prompt = new SummaryPromptMessages("sistem", "kullanıcı", 2000);
        var legacy = DeepSeekSummaryAiClient.Request(prompt with { MaxOutputTokens = null }, settings);
        var generator = DeepSeekSummaryAiClient.Request(prompt with { Profile = settings.GroundedGenerator }, settings);
        var reviewer = DeepSeekSummaryAiClient.Request(prompt with { Profile = settings.GroundedReviewer }, settings);

        (legacy.MaxOutputTokens, legacy.Timeout, legacy.Thinking, legacy.WebSearch).Should().Be((1200, TimeSpan.FromSeconds(25), AiThinking.Disabled, false));
        (generator.MaxOutputTokens, generator.Timeout, generator.Thinking, generator.WebSearch).Should().Be((2000, TimeSpan.FromSeconds(35), AiThinking.Disabled, false));
        (reviewer.MaxOutputTokens, reviewer.Timeout, reviewer.Thinking, reviewer.WebSearch).Should().Be((2000, TimeSpan.FromSeconds(25), AiThinking.Disabled, false));
        foreach (var request in new[] { legacy, generator, reviewer })
        {
            using var json = JsonDocument.Parse(DeepSeek.RequestBody(request));
            json.RootElement.GetProperty("model").GetString().Should().Be("deepseek-flash");
            json.RootElement.EnumerateObject().Select(p => p.Name).Should().NotContain(["tools", "tool_choice", "temperature", "top_p", "reasoning_effort", "user"]);
        }

        DeepSeekSummaryAiClient.Request(prompt with { MaxOutputTokens = null }, new SummaryOptions { DisableThinking = false }).Thinking
            .Should().Be(AiThinking.Enabled, "only the legacy request may switch thinking on, by configuration");
        DeepSeekSummaryAiClient.Request(prompt with { Profile = settings.GroundedReviewer }, new SummaryOptions { DisableThinking = false }).Thinking
            .Should().Be(AiThinking.Disabled);
    }

    [Theory]
    [InlineData(null, 25)]
    [InlineData("generator", 35)]
    [InlineData("reviewer", 25)]
    public async Task Each_request_times_out_on_its_own_deadline_after_one_request(string? stage, int seconds)
    {
        var settings = new SummaryOptions();
        var (client, http, clock, _) = Create(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var prompt = stage switch
        {
            "generator" => Prompt with { Profile = settings.GroundedGenerator },
            "reviewer" => Prompt with { Profile = settings.GroundedReviewer },
            _ => Prompt,
        };

        var pending = client.SummarizeAsync(prompt, CancellationToken.None);
        await http.Started.Task;
        clock.Advance(TimeSpan.FromSeconds(seconds - 1));
        pending.IsCompleted.Should().BeFalse();
        clock.Advance(TimeSpan.FromSeconds(1));

        (await pending).Failure.Should().Be(SummaryAiFailure.Timeout);
        http.Requests.Should().ContainSingle("a timeout is not retried");
    }

    [Fact]
    public async Task Reads_text_finish_reason_and_usage()
    {
        var (client, _, _, _) = Create((_, _) => Respond(HttpStatusCode.OK, OkBody));

        var result = await client.SummarizeAsync(Prompt, CancellationToken.None);

        (result.Text, result.FinishReason, result.HttpStatus).Should().Be(("# Son Mesajların Özeti\n\n## Ana konu\nKonu.", "stop", (int?)200));
        result.Usage.Should().Be(new SummaryAiUsage(2986, 829, 0, 1000));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"Content Exists Risk"}}""", SummaryAiFailure.ContentRefused)]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"type":"invalid_request_error"}}""", SummaryAiFailure.Rejected)]
    [InlineData(HttpStatusCode.Unauthorized, "{}", SummaryAiFailure.Unauthorized)]
    [InlineData(HttpStatusCode.PaymentRequired, "{}", SummaryAiFailure.InsufficientBalance)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", SummaryAiFailure.RateLimited)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}", SummaryAiFailure.ServerError)]
    [InlineData(HttpStatusCode.OK, """{"choices":[{"finish_reason":"content_filter","message":{"content":""}}]}""", SummaryAiFailure.ContentRefused)]
    [InlineData(HttpStatusCode.OK, """{"choices":[{"finish_reason":"aborted","message":{"content":"x"}}]}""", SummaryAiFailure.Incomplete)]
    public async Task Provider_outcomes_map_to_summary_categories_after_exactly_one_request(HttpStatusCode status, string body, SummaryAiFailure expected)
    {
        var (client, http, _, _) = Create((_, _) => Respond(status, body));

        (await client.SummarizeAsync(Prompt, CancellationToken.None)).Failure.Should().Be(expected);
        http.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Without_a_key_nothing_is_sent()
    {
        var (client, http, _, _) = Create((_, _) => Respond(HttpStatusCode.OK, OkBody), key: "  ");

        client.IsConfigured.Should().BeFalse();
        client.ProviderProblem.Should().BeNull();
        (await client.SummarizeAsync(Prompt, CancellationToken.None)).Failure.Should().Be(SummaryAiFailure.NotConfigured);
        http.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Former_default_settings_keep_working_against_the_official_api_with_one_warning_by_name()
    {
        var logger = new ListLogger();
        var former = new SummaryOptions
        {
            BaseUrl = "https://opencode.ai/zen/go/v1/",
            Model = "deepseek-v4.1-flash",
            GroundedGeneratorModel = "glm-5.3-flash",
            GroundedReviewerModel = "deepseek-v4.1-flash",
        };
        var (client, http, _, _) = Create((_, _) => Respond(HttpStatusCode.OK, OkBody), options: former, logger: logger);

        client.IsConfigured.Should().BeTrue();
        await client.SummarizeAsync(Prompt with { Profile = former.GroundedGenerator, MaxOutputTokens = 2000 }, CancellationToken.None);

        http.Requests.Should().ContainSingle().Which.Request.RequestUri.Should().Be(DeepSeek.ChatCompletionsUri);
        http.Requests[0].Body.Should().Contain("\"model\":\"deepseek-flash\"").And.NotContain("glm").And.NotContain("v4.1");
        logger.Lines.Should().ContainSingle().Which.Should().Contain("Summary:BaseUrl").And.Contain("Summary:GroundedGeneratorModel").And.NotContain("opencode.ai");
        former.Validate().Should().BeEmpty("former settings never stop the bot");
    }

    [Theory]
    [InlineData("BaseUrl", "https://proxy.example/v1/")]
    [InlineData("Model", "deepseek-v4-pro")]
    [InlineData("GroundedGeneratorModel", "gpt-5")]
    [InlineData("GroundedReviewerModel", "iki kelime")]
    public async Task An_unsupported_provider_setting_closes_the_path_without_a_request_or_a_startup_failure(string name, string value)
    {
        var options = new SummaryOptions();
        typeof(SummaryOptions).GetProperty(name)!.SetValue(options, value);
        var logger = new ListLogger();
        var (client, http, _, _) = Create((_, _) => Respond(HttpStatusCode.OK, OkBody), options: options, logger: logger);

        client.IsConfigured.Should().BeFalse();
        client.ProviderProblem.Should().Be("Summary:" + name);
        (await client.SummarizeAsync(Prompt, CancellationToken.None)).Failure.Should().Be(SummaryAiFailure.NotConfigured);
        http.Requests.Should().BeEmpty("the key never goes to an address or model the bot does not support");
        options.Validate().Should().BeEmpty();
        logger.Lines.Should().ContainSingle().Which.Should().NotContain(value);
    }

    [Fact]
    public void Retired_tuning_settings_are_accepted_and_have_no_effect()
    {
        var module = new SummaryModule();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Summary:Temperature"] = "5",
            ["Summary:TopP"] = "0",
            ["Summary:ReasoningEffort"] = "none",
            ["Summary:GroundedGeneratorReasoningEffort"] = "x",
        }).Build();

        module.ValidateConfiguration(configuration).Should().BeEmpty();
        SummaryOptions.IgnoredSettings.Should().BeEquivalentTo("Temperature", "TopP", "ReasoningEffort", "GroundedGeneratorReasoningEffort");
        Encoding.UTF8.GetString(DeepSeekSummaryAiClient.RequestBody(Prompt, new SummaryOptions())).Should().NotContainAny("temperature", "top_p", "reasoning_effort");
    }
}
