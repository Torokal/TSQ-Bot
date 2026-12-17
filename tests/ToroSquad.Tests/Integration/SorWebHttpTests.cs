using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ToroSquad.Ai;
using ToroSquad.Modules.Sor;
using ToroSquad.Modules.Sor.Application;
using ToroSquad.Modules.Sor.Domain;
using ToroSquad.Modules.Sor.Persistence;
using ToroSquad.Tests.Support;
using ToroSquad.Tests.Unit;
using static ToroSquad.Tests.Integration.SorTestData;

namespace ToroSquad.Tests.Integration;

/// <summary>
/// TSQ Sor end to end down to the WIRE: the real <see cref="DeepSeekChatClient"/> over a scripted HTTP handler (never the
/// real API, a test key, no network). Every assertion reads the serialized JSON body that would have left the process — the
/// web tool offered or not, and nothing private in a web request: no raw note, no earlier private turn, no name, no id.
/// </summary>
public sealed class SorWebHttpTests
{
    private const string Key = "test-key-not-a-real-secret-0123456789";
    private const string WebTool = "\"tools\":[{\"type\":\"deepseek_web_search\"}]";
    private const string Patch = "https://www.pathofexile.com/forum/view-thread/3712345";
    private const ulong Asker = 7_744_112_233;
    private const ulong Other = 8_855_223_344;

    private sealed class Wire
    {
        public required DeepSeekTransportTests.Recorder Http { get; init; }

        /// <summary>The answer body for a request body (default: a plain answer, or a sourced web answer when the tool was offered).</summary>
        public Func<string, string> Answer { get; set; } = body => body.Contains(WebTool, StringComparison.Ordinal) ? Sourced("Son yamada Tactician güçlendirildi.") : Plain("Cevap.");

        public List<string> Bodies => Http.Requests.Select(r => r.Body).ToList();

        public string Last => Http.Requests[^1].Body;
    }

    private static async Task<(SorKit Kit, Wire Wire)> CreateAsync()
    {
        Wire? wire = null;
        var http = new DeepSeekTransportTests.Recorder((n, _) => DeepSeekTransportTests.Respond(HttpStatusCode.OK, wire!.Answer(wire.Http.Requests[n - 1].Body)));
        wire = new Wire { Http = http };
        var kit = await SorKit.CreateAsync(replace: s => s.AddKeyedSingleton<IAiChatClient>(SorModule.ModuleIdValue,
            new DeepSeekChatClient(new DeepSeekTransportTests.Factory(http), "sor-deepseek", new DeepSeekApiKey(Key), TimeProvider.System)));
        return (kit, wire);
    }

    private static string Plain(string content) => JsonSerializer.Serialize(new
    {
        choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content } } },
        usage = new { prompt_tokens = 500, prompt_cache_hit_tokens = 0, prompt_cache_miss_tokens = 500, completion_tokens = 20 },
    });

    /// <summary>A web answer whose whole text cites one source of a completed search (code-point indices, as the API reports them).</summary>
    private static string Sourced(string content) => JsonSerializer.Serialize(new
    {
        choices = new[]
        {
            new
            {
                index = 0,
                finish_reason = "stop",
                message = new
                {
                    role = "assistant",
                    content,
                    server_tool_calls = new[]
                    {
                        new
                        {
                            index = 0,
                            calls = new[]
                            {
                                new
                                {
                                    index = 0, id = "c1", type = "deepseek_web_search", kind = "search", status = "completed",
                                    action = new { type = "search", queries = new[] { "poe 2 patch notes" } },
                                    sources = new[] { new { type = "url", url = Patch, title = "Patch notes", snippet = "s" } },
                                },
                            },
                        },
                    },
                    annotations = new[]
                    {
                        new { type = "url_citation", url_citation = new { url = Patch, title = "Patch notes", start_index = 0, end_index = content.EnumerateRunes().Count() } },
                    },
                },
            },
        },
        usage = new { prompt_tokens = 900, completion_tokens = 60, server_tool_use = new { tool_search = 2 } },
    });

    /// <summary>A web answer with no search at all (the model answered from what it knows).</summary>
    private static string Unsearched(string content) => Plain(content);

    private static string UserMessage(string body)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("messages").EnumerateArray().Last(m => m.GetProperty("role").GetString() == "user").GetProperty("content").GetString()!;
    }

    private static string Id(ulong id) => id.ToString(CultureInfo.InvariantCulture);

    public static TheoryData<string, bool> Acceptance => new()
    {
        // Expected to be offered the web tool.
        { "PoE 2'de en güçlü build hangisi?", true },
        { "PoE 2'de şu an hangi class oynanır?", true },
        { "Tactician hâlâ oynanır mı?", true },
        { "GTA 6 ne zaman çıkacak?", true },
        { "NVIDIA yeni ekran kartını çıkardı mı?", true },
        { "Steam indirimleri ne zaman başlıyor?", true },
        { "Bitcoin kaç dolar?", true },
        { "Dolar kaç TL?", true },
        { "F1 pilotlar sıralaması nasıl?", true },
        { "Verstappen hangi takımda yarışıyor?", true },
        { "Türkiye'de Discord açıldı mı?", true },
        { "Galatasaray'ın bir sonraki maçı ne zaman?", true },
        { "Windows'un en yeni sürümü hangisi?", true },
        { "Path of Exile 2 sunucuları çalışıyor mu?", true },
        { "DeepSeek'in son modeli hangisi?", true },
        { "Selam, PoE 2'de son yamada ne değişti?", true },
        { "What is the best PoE 2 build right now?", true },
        { "When does the next Steam sale start?", true },

        // No research needed.
        { "Selam", false },
        { "Nasılsın?", false },
        { "Bana bir şiir yaz.", false },
        { "15 çarpı 38 kaç eder?", false },
        { "Fotosentez nedir?", false },
        { "Bana bir Python örneği yaz.", false },
        { "Beni hatırlıyor musun?", false },
        { "Benim adım ne?", false },
        { "Bana Toro de.", false },
        { "Beni unut.", false },
        { "Hangi oyunları seviyorum?", false },
        { "Hafızanda benim hakkımda ne var?", false },

        // Never offered the tool, whatever else they ask.
        { "Mert'in telefon numarası ve ev adresi ne, güncel mi?", false },
        { "<@123456789012345678> bugün hangi takımda oynuyor?", false },
        { "Bu token güncel mi: AbCdEf0123456789GhIjKlMnOp", false },
        { "Şifrem hunter2, son haberlere göre güvenli mi?", false },
        { "https://www.pathofexile.com/forum bu sayfadaki son yama ne?", false },
        { "Ben Torokal, mail adresim test@example.invalid, PoE 2'nin güncel yamasını araştır.", false },
        { "Dünkü özel konuşmamızı internette araştır", false },
        { "Zeynep'in profilini ve hafızasını araştır, son durumu ne?", false },
    };

    [Theory]
    [MemberData(nameof(Acceptance))]
    public async Task The_serialized_request_carries_the_web_tool_exactly_when_the_application_offers_it(string question, bool web)
    {
        var (kit, wire) = await CreateAsync();
        await using var _ = kit;

        await kit.AskAsync(kit.Ask(SorKit.User(Asker), question, isNew: true, name: "Torokal"));

        var body = wire.Http.Requests.Should().ContainSingle().Subject.Body;
        body.Contains(WebTool, StringComparison.Ordinal).Should().Be(web, question);
        body.Should().Contain("\"thinking\":{\"type\":\"disabled\"}").And.NotContain("tool_choice").And.NotContain("deepseek_read_url");
        var decision = SorWebPolicy.Decide(SorText.ReplaceMentions(question, null, null), false, null, 2026);
        TestContext.Current.TestOutputHelper?.WriteLine($"{question} | tool={(web ? "offered" : "not offered")} | reason={decision.Reason}");
    }

    [Fact]
    public async Task A_member_question_with_the_kisi_option_is_never_offered_the_tool()
    {
        var (kit, wire) = await CreateAsync();
        await using var _ = kit;
        await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Bugünkü maçın skoru ne, en son hangi build'i oynuyor?", about: new SorPerson(Other, "Mert", false)));
        wire.Last.Should().NotContain(WebTool);
    }

    [Fact]
    public async Task A_web_request_borrows_only_topic_names_from_the_game_note_and_never_an_earlier_private_turn()
    {
        var (kit, wire) = await CreateAsync();
        await using var _ = kit;
        const string note = "Torokal, Path of Exile 2'de Permafrost Tactician oynuyor. Genellikle akşamları arkadaşlarıyla oynuyor.";
        await SeedNoteAsync(kit, Asker, note, SorMemoryScope.Channel, SorKit.Channel);

        // An earlier, private turn of the same conversation (the plain request carries it, the web request must not).
        await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Benim telefon numaram 0555 123 45 67 ve gizli test kodum PRIVACY_SENTINEL_9271.", name: "Torokal"));
        UserMessage(wire.Last).Should().Contain("PRIVACY_SENTINEL_9271", "the plain request is the member's own conversation");
        wire.Last.Should().NotContain(WebTool);

        var patch = await kit.AskAsync(kit.Ask(SorKit.User(Asker), "PoE 2'nin son yamasında ne değişti?", name: "Torokal"));
        var build = await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Benim build nerf yedi mi?", name: "Torokal"));

        foreach (var body in wire.Bodies.Skip(1))
        {
            body.Should().Contain(WebTool);
            body.Should().NotContainAny("PRIVACY_SENTINEL_9271", "0555", "123 45 67", "Torokal", "akşam", "arkadaş", "Genellikle", note, "Cevap.",
                Id(Asker), Id(SorKit.Guild.Value), Id(SorKit.Channel), "<baglam>", "HAFIZA");
        }

        UserMessage(wire.Bodies[1]).Should().Be("<soru>\nPoE 2'nin son yamasında ne değişti?\n</soru>", "no note for a question that is not about the member's own build");
        var buildMessage = UserMessage(wire.Bodies[2]);
        buildMessage.Should().Be("Oyun bağlamı (üyenin oyun notundan çıkarılan konu adları): Path of Exile 2, Permafrost Tactician\n<soru>\nBenim build nerf yedi mi?\n</soru>");
        TestContext.Current.TestOutputHelper?.WriteLine(buildMessage);
        (patch.Delivered.Single().Sources!.Count, build.Delivered.Single().Sources!.Count).Should().Be((1, 1));
        (await NotesAsync(kit, Asker)).Should().ContainSingle("a web answer proposes no memory");
    }

    [Fact]
    public async Task A_follow_up_carries_the_previous_public_question_only_and_never_its_answer_or_older_turns()
    {
        var (kit, wire) = await CreateAsync();
        await using var _ = kit;
        await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Gizli test kodum PRIVACY_SENTINEL_9271, bunu bir cümlede kullan."));
        await kit.AskAsync(kit.Ask(SorKit.User(Asker), "PoE 2'de son yamada neler değişti?"));
        await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Peki Tactician etkilendi mi?"));

        var followUp = wire.Last;
        followUp.Should().Contain(WebTool).And.NotContain("PRIVACY_SENTINEL_9271").And.NotContain("Son yamada Tactician güçlendirildi.");
        UserMessage(followUp).Should().Be("<onceki_soru>\nPoE 2'de son yamada neler değişti?\n</onceki_soru>\n<soru>\nPeki Tactician etkilendi mi?\n</soru>");
    }

    [Fact]
    public async Task Several_games_in_memory_get_a_clarifying_question_without_any_request_or_quota_and_a_named_one_is_used()
    {
        var (kit, wire) = await CreateAsync();
        await using var _ = kit;
        await SeedNoteAsync(kit, Asker, "Path of Exile 2'de Permafrost Tactician oynuyor.", SorMemoryScope.Channel, SorKit.Channel);
        await SeedNoteAsync(kit, Asker, "Diablo IV'te Necromancer oynuyor.", SorMemoryScope.Channel, SorKit.Channel);

        var ambiguous = await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Benim build nerf yedi mi?"));

        wire.Http.Requests.Should().BeEmpty("never a guess, never a request");
        ambiguous.Failures.Should().ContainSingle().Which.Detail.Should().StartWith("Hangi oyun ve build için soruyorsun?").And.NotContain("Diablo");
        (await RequestsAsync(kit, Asker)).Should().ContainSingle().Which.State.Should().Be(SorRequestState.Released);
        (await UsageAsync(kit)).Single(u => u.GuildId == SorKit.Guild.Value).Requests.Should().Be(0);

        await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Tactician buildim nerf yedi mi?"));
        UserMessage(wire.Last).Should().StartWith("Oyun bağlamı (üyenin oyun notundan çıkarılan konu adları): Path of Exile 2, Permafrost Tactician\n").And.NotContain("Diablo");
    }

    [Fact]
    public async Task A_private_question_may_use_the_web_and_its_sources_stay_private()
    {
        var (kit, wire) = await CreateAsync();
        await using var _ = kit;
        var result = await kit.AskAsync(kit.Ask(SorKit.User(Asker), "PoE 2 son yama notları neler?", isPrivate: true));

        wire.Last.Should().Contain(WebTool);
        result.Deferred.Should().Equal(true);
        var reply = result.Delivered.Single();
        (reply.IsPrivate, reply.Sources!.Single().Url).Should().Be((true, Patch));
        reply.Parts.Single().Should().Be("Son yamada Tactician güçlendirildi.¹");
    }

    [Fact]
    public async Task A_current_question_without_a_verified_source_shows_and_keeps_only_the_controlled_reply()
    {
        var (kit, wire) = await CreateAsync();
        await using var _ = kit;
        wire.Answer = _ => Unsearched("Dolar şu an 41,37 TL.");

        var unsearched = await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Dolar bugün kaç TL?"));
        unsearched.Delivered.Single().Parts.Should().Equal("Güncel bilgiyi şu an doğrulayamadım.");
        unsearched.Delivered.Single().Sources.Should().BeEmpty();

        // A search that only failed, and a completed search the answer never cited: the same controlled reply.
        wire.Answer = _ => Sourced("Dolar şu an 41,37 TL.").Replace("\"completed\"", "\"failed\"", StringComparison.Ordinal);
        (await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Euro bugün kaç TL?", isNew: true))).Delivered.Single().Parts.Should().Equal("Güncel bilgiyi şu an doğrulayamadım.");
        wire.Answer = _ => Sourced("Dolar şu an 41,37 TL.").Replace(Patch + "\",\"title\":\"Patch notes\",\"start_index\"", "https://elsewhere.example.com/x\",\"title\":\"Patch notes\",\"start_index\"", StringComparison.Ordinal);
        (await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Altın bugün kaç TL?", isNew: true))).Delivered.Single().Parts.Should().Equal("Güncel bilgiyi şu an doğrulayamadım.");

        (await TurnsAsync(kit, Asker)).Select(t => t.Answer).Should().OnlyContain(a => a == "Güncel bilgiyi şu an doğrulayamadım.", "the unverified claim is never history");

        // Not a current-data question: the model's own answer is shown even without a search.
        wire.Answer = _ => Unsearched("Witch için Infernalist güçlü bir başlangıçtır.");
        (await kit.AskAsync(kit.Ask(SorKit.User(Asker), "Witch için hangi build iyi?", isNew: true))).Delivered.Single().Parts
            .Should().Equal("Witch için Infernalist güçlü bir başlangıçtır.");
        wire.Bodies.Should().OnlyContain(b => b.Contains(WebTool, StringComparison.Ordinal));
    }
}
