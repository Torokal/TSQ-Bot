using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ToroSquad.Modules.Updates.Application;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Providers;
using ToroSquad.Tests.Support;

namespace ToroSquad.Tests.Unit;

/// <summary>Conditional requests of the module's one HTTP gateway: only with a tag the caller holds, and never a 304 as an answer to a plain GET.</summary>
public sealed class UpdatesProviderHttpTests
{
    private static readonly Uri Address = new("https://source.example/data.json");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Script(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private static (ProviderHttp Http, Script Script) Create(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var script = new Script(answer);
        return (new ProviderHttp(new SingleHandlerFactory(script), Options.Create(new UpdatesOptions()), new FakeTimeProvider(), NullLogger<ProviderHttp>.Instance), script);
    }

    private static HttpResponseMessage Json(string? tag, bool noStore = false)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        if (tag is not null)
            response.Headers.TryAddWithoutValidation("ETag", tag);
        response.Headers.CacheControl = new CacheControlHeaderValue { NoStore = noStore };
        return response;
    }

    [Theory]
    [InlineData("\"abc\"")]
    [InlineData("W/\"abc\"")]
    public async Task A_tag_is_returned_and_sent_back_as_it_was(string tag)
    {
        var (http, script) = Create(r => r.Headers.Contains("If-None-Match") ? new HttpResponseMessage(HttpStatusCode.NotModified) : Json(tag));
        var first = await http.GetJsonAsync("x", Address, null, Ct);
        (first.Succeeded, first.NotModified, first.ETag).Should().Be((true, false, tag));
        var second = await http.GetJsonAsync("x", Address, first.ETag, Ct);
        (second.Succeeded, second.NotModified, second.ETag, second.Body.Length).Should().Be((true, true, tag, 0));
        script.Requests[0].Headers.Contains("If-None-Match").Should().BeFalse();
        script.Requests[1].Headers.GetValues("If-None-Match").Should().Equal(tag);
    }

    [Fact]
    public async Task An_answer_that_must_not_be_kept_offers_no_tag()
    {
        var (http, _) = Create(_ => Json("\"abc\"", noStore: true));
        var answer = await http.GetJsonAsync("x", Address, null, Ct);
        (answer.Succeeded, answer.NoStore, answer.ETag).Should().Be((true, true, null));
    }

    [Fact]
    public async Task A_304_nobody_asked_for_is_a_failure_as_it_always_was()
    {
        var (http, script) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotModified));
        foreach (var answer in new[] { await http.GetJsonAsync("x", Address, Ct), await http.GetJsonAsync("x", Address, null, Ct), await http.GetXmlAsync("x", Address, Ct) })
            (answer.Outcome, answer.NotModified).Should().Be((UpdateFetchOutcome.HttpError, false));
        script.Requests.Should().OnlyContain(r => !r.Headers.Contains("If-None-Match"));
    }
}
