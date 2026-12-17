using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ToroSquad.Ai;
using ToroSquad.Infrastructure.Persistence;
using ToroSquad.Modules.Sor;
using ToroSquad.Modules.Sor.Application;
using ToroSquad.Modules.Sor.Domain;
using ToroSquad.Modules.Sor.Persistence;
using ToroSquad.Tests.Support;
using static ToroSquad.Tests.Integration.SorTestData;

namespace ToroSquad.Tests.Integration;

/// <summary>
/// TSQ Sor end to end with the scripted provider (never the real API): the automatic web path (what a web request may carry,
/// verified sources, the AI notice, a clean history), the quota and concurrency boundaries of the new limits, midnight and
/// old guild settings, and today's usage on the admin screen.
/// </summary>
public sealed class SorWebFlowTests
{
    private const ulong A = 101;
    private const ulong B = 202;
    private const string Patch = "https://www.pathofexile.com/forum/view-thread/3712345";
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    private static AiCitation Cite(string content, string phrase, string url)
    {
        var start = content.IndexOf(phrase, StringComparison.Ordinal);
        var cp = content[..start].EnumerateRunes().Count();
        return new AiCitation(url, cp, cp + phrase.EnumerateRunes().Count());
    }

    [Fact]
    public async Task A_web_question_sends_only_the_public_question_and_shows_verified_sources_with_the_ai_notice()
    {
        await using var kit = await SorKit.CreateAsync();
        // Private context that must never reach a web request: a note, an earlier turn, the asker's name and id.
        await SeedNoteAsync(kit, A, "GIZLI-NOT-7Q oynuyor.", SorMemoryScope.Private);
        kit.Ai.Answer("Tamam, KIRMIZI-77 not edildi.");
        await kit.AskAsync(SorKit.User(A), "Şifre değil ama KIRMIZI-77 kodumu bir cümlede kullan.", name: "Zeynep-Ozel-Ad");

        const string text = "0.4.0d yaması çıktı: Witch güçlendirildi. Ayrıntılar resmî notlarda.";
        kit.Ai.AnswerWeb(text, new AiWebEvidence([new AiWebSearch([Patch]), new AiWebSearch([Patch]), new AiWebSearch([])], 0,
            [Cite(text, "Witch güçlendirildi.", Patch)]));
        var result = await kit.AskAsync(SorKit.User(A), "PoE 2 son yama notları neler?", name: "Zeynep-Ozel-Ad");

        var request = kit.Ai.Requests[^1];
        (request.WebSearch, request.Thinking, request.Timeout).Should().Be((true, AiThinking.Disabled, TimeSpan.FromSeconds(45)));
        request.Messages.Select(m => m.Role).Should().Equal(AiRole.System, AiRole.User);
        var everything = string.Join("\n", request.Messages.Select(m => m.Content));
        everything.Should().Contain("PoE 2 son yama notları neler?").And.Contain("web araması aracın var");
        everything.Should().NotContainAny("KIRMIZI-77", "GIZLI-NOT-7Q", "Zeynep-Ozel-Ad", A.ToString(System.Globalization.CultureInfo.InvariantCulture),
            SorKit.Guild.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), "<baglam>", "HAFIZA");

        var reply = result.Delivered.Should().ContainSingle().Subject;
        reply.Parts.Should().ContainSingle().Which.Should().Be("0.4.0d yaması çıktı: Witch güçlendirildi.¹ Ayrıntılar resmî notlarda.");
        reply.Sources.Should().ContainSingle().Which.Domain.Should().Be("pathofexile.com");
        reply.Disclosure.Should().Be("Yapay zekâ tarafından oluşturuldu; hata içerebilir.");
        reply.Notice.Should().BeNull();

        var turns = await TurnsAsync(kit, A);
        turns[^1].Answer.Should().Be(text, "history keeps the clean answer: no markers, no links");
        (await RequestsAsync(kit, A)).Should().HaveCount(2, "three searches inside one request use ONE question of the quota");
        (await UsageAsync(kit)).Single(u => u.GuildId == SorKit.Guild.Value).Requests.Should().Be(2);
        kit.Ai.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_web_answer_never_proposes_memory_and_a_fresh_question_without_a_source_shows_only_the_controlled_reply()
    {
        await using var kit = await SorKit.CreateAsync();
        kit.Ai.AnswerWeb("Kur yaklaşık 40 TL civarında.\n<<<HAFIZA>>>\n" + Memory(Add("ilgi", "Döviz ile ilgileniyor.", "Dolar bugün")), AiWebEvidence.None);

        var result = await kit.AskAsync(SorKit.User(A), "Dolar bugün kaç TL?");

        result.Delivered.Single().Parts.Should().Equal("Güncel bilgiyi şu an doğrulayamadım.");
        result.Delivered.Single().Notice.Should().BeNull();
        result.Delivered.Single().Sources.Should().BeEmpty();
        result.Footers.Should().BeEmpty();
        (await TurnsAsync(kit, A)).Single().Answer.Should().Be("Güncel bilgiyi şu an doğrulayamadım.", "the unverified claim is never history");
        (await NotesAsync(kit, A)).Should().BeEmpty("the web path drops memory proposals");
    }

    [Fact]
    public async Task A_game_note_deleted_or_memory_switched_off_during_a_web_request_stops_the_answer()
    {
        await using var kit = await SorKit.CreateAsync();
        var id = await SeedNoteAsync(kit, A, "Path of Exile 2'de Permafrost Tactician oynuyor.", SorMemoryScope.Channel, SorKit.Channel);
        var stamp = (await NotesAsync(kit, A)).Single().Stamp;
        kit.Ai.AnswerWeb("Tactician bu yamada nerf yedi.", AiWebEvidence.None);
        kit.Ai.During = () => kit.MemoryAsync(m => m.DeleteAsync(SorKit.User(A), id, stamp, CancellationToken.None));

        var result = await kit.AskAsync(SorKit.User(A), "Benim build nerf yedi mi?");

        kit.Ai.Requests.Single().WebSearch.Should().BeTrue();
        kit.Ai.Requests.Single().Messages[1].Content.Should().Contain("Path of Exile 2, Permafrost Tactician");
        result.Delivered.Should().BeEmpty("the topic came from a note deleted meanwhile");
        (await TurnsAsync(kit, A)).Should().BeEmpty();
        (await NotesAsync(kit, A)).Should().BeEmpty();

        // The deleted note never comes back in a later web question.
        await kit.AskAsync(SorKit.User(A), "Benim build nerf yedi mi?");
        kit.Ai.Requests[^1].Messages[1].Content.Should().NotContain("Path of Exile 2").And.NotContain("Oyun bağlamı");
    }

    [Fact]
    public async Task Members_mentions_greetings_and_memory_requests_stay_offline_and_a_switch_turns_the_web_off()
    {
        await using var kit = await SorKit.CreateAsync();
        await kit.AskAsync(kit.Ask(SorKit.User(A), "Mert'in bugünkü maçı kaç kaç bitti?", about: new SorPerson(B, "Mert", false)));
        await kit.AskAsync(SorKit.User(A), "Selam");
        await kit.AskAsync(SorKit.User(A), "Beni unut");
        kit.Ai.Requests.Should().OnlyContain(r => !r.WebSearch);
        var offline = kit.Ai.Requests[0].Messages[0].Content;
        offline.Should().Contain("web araması yapmadan", "a question without the tool keeps the offline prompt");
        offline.Should().Contain("internete erişimin olmadığını", "the model is told not to claim it has no internet")
            .And.NotContain("erişimin yok", "the old line made the model tell members it had no internet");
        offline.Should().Contain("gizlilik nedeniyle", "a person lookup is declined for privacy, not for a missing connection");

        await using var off = await SorKit.CreateAsync(new() { ["Sor:WebSearchEnabled"] = "false" });
        await off.AskAsync(SorKit.User(A), "Dolar bugün kaç TL?");
        off.Ai.Requests.Single().WebSearch.Should().BeFalse();
        off.Ai.Requests.Single().Timeout.Should().Be(TimeSpan.FromSeconds(25));
    }

    [Fact]
    public async Task A_follow_up_is_searched_with_the_previous_public_question_only()
    {
        await using var kit = await SorKit.CreateAsync();
        kit.Ai.AnswerWeb("Dolar 40 TL.", AiWebEvidence.None).AnswerWeb("Euro 45 TL.", AiWebEvidence.None);
        await kit.AskAsync(SorKit.User(A), "Dolar bugün kaç TL?");
        await kit.AskAsync(SorKit.User(A), "Peki euro?");

        var second = kit.Ai.Requests[1];
        second.WebSearch.Should().BeTrue();
        second.Messages.Should().HaveCount(2, "no history messages on the web path");
        second.Messages[1].Content.Should().Contain("<onceki_soru>\nDolar bugün kaç TL?\n</onceki_soru>").And.NotContain("Dolar 40 TL.");
    }

    [Fact]
    public async Task The_member_limit_admits_the_fiftieth_question_and_refuses_the_fifty_first_without_a_request()
    {
        await using var kit = await SorKit.CreateAsync();
        for (var i = 1; i <= 50; i++)
            (await kit.AskAsync(SorKit.User(A), "Soru " + i + "?")).Delivered.Should().ContainSingle($"question {i}");

        var refused = await kit.AskAsync(SorKit.User(A), "Elli birinci?");
        refused.Refusals.Should().ContainSingle().Which.Should().Contain("50 soru");
        refused.Deferred.Should().BeEmpty();
        kit.Ai.Requests.Should().HaveCount(50);
        (await kit.AskAsync(SorKit.User(B), "Başka üye?", name: "Mert")).Delivered.Should().ContainSingle("the limit is per member");
    }

    private static Task SeedGuildUsageAsync(SorKit kit, int requests, DateTimeOffset? at = null) =>
        kit.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ToroDbContext>();
            db.Add(new SorGuildUsageEntity { GuildId = SorKit.Guild.Value, DayKey = SorStore.DayKey(at ?? kit.Host.Clock.GetUtcNow(), Istanbul), Requests = requests, UpdatedAt = kit.Host.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
            return 0;
        });

    [Fact]
    public async Task The_guild_limit_admits_the_thousandth_question_refuses_the_next_and_resets_at_local_midnight()
    {
        await using var kit = await SorKit.CreateAsync();
        await SeedGuildUsageAsync(kit, 998);

        (await kit.AskAsync(SorKit.User(A), "999?")).Delivered.Should().ContainSingle();
        (await kit.AskAsync(SorKit.User(B), "1000?", name: "Mert")).Delivered.Should().ContainSingle();
        var refused = await kit.AskAsync(SorKit.User(303), "1001?", name: "Can");
        refused.Refusals.Should().ContainSingle().Which.Should().Contain("1000 soru");
        kit.Ai.Requests.Should().HaveCount(2);

        // Midnight in the guild's time zone (Istanbul, UTC+3), not in UTC.
        var local = TimeZoneInfo.ConvertTime(kit.Host.Clock.GetUtcNow(), Istanbul);
        kit.Host.Clock.Advance(local.Date.AddDays(1) - local.DateTime - TimeSpan.FromSeconds(1));
        (await kit.AskAsync(SorKit.User(303), "Hâlâ dün?", name: "Can")).Refusals.Should().ContainSingle();
        kit.Host.Clock.Advance(TimeSpan.FromSeconds(1));
        (await kit.AskAsync(SorKit.User(303), "Yeni gün?", name: "Can")).Delivered.Should().ContainSingle();
    }

    [Fact]
    public async Task Two_members_racing_for_the_last_guild_slot_get_exactly_one_answer()
    {
        await using var kit = await SorKit.CreateAsync();
        await SeedGuildUsageAsync(kit, 999);

        var results = await Task.WhenAll(
            Task.Run(() => kit.AskAsync(SorKit.User(A), "Son hak benim mi?")),
            Task.Run(() => kit.AskAsync(SorKit.User(B), "Yoksa benim mi?", name: "Mert")));

        results.Count(r => r.Delivered.Count == 1).Should().Be(1);
        kit.Ai.Requests.Should().ContainSingle();
        (await UsageAsync(kit)).Single(u => u.GuildId == SorKit.Guild.Value).Requests.Should().Be(1000);
    }

    [Fact]
    public async Task The_five_second_cooldown_refuses_at_four_seconds_and_admits_at_five()
    {
        new SorOptions().UserCooldownSeconds.Should().Be(5);
        await using var kit = await SorKit.CreateAsync(new() { ["Sor:UserCooldownSeconds"] = "5" });
        await kit.AskAsync(SorKit.User(A), "Bir?");
        (await kit.AskAsync(SorKit.User(A), "İki?")).Refusals.Should().ContainSingle().Which.Should().Contain("5 saniye");
        kit.Host.Clock.Advance(TimeSpan.FromSeconds(4));
        (await kit.AskAsync(SorKit.User(A), "Üç?")).Refusals.Should().ContainSingle().Which.Should().Contain("1 saniye");
        kit.Host.Clock.Advance(TimeSpan.FromSeconds(1));
        (await kit.AskAsync(SorKit.User(A), "Dört?")).Delivered.Should().ContainSingle();
        kit.Ai.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_guild_that_stored_a_stricter_limit_keeps_it_after_the_upgrade()
    {
        await using var kit = await SorKit.CreateAsync();
        await kit.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ToroDbContext>();
            db.Add(new SorGuildConfigEntity { GuildId = SorKit.Guild.Value, GuildDailyLimit = 2, UpdatedAt = kit.Host.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
            return 0;
        });

        (await kit.AskAsync(SorKit.User(A), "Bir?")).Delivered.Should().ContainSingle();
        (await kit.AskAsync(SorKit.User(B), "İki?", name: "Mert")).Delivered.Should().ContainSingle();
        (await kit.AskAsync(SorKit.User(303), "Üç?", name: "Can")).Refusals.Should().ContainSingle().Which.Should().Contain("2 soru");
    }

    [Fact]
    public async Task The_admin_screen_shows_today_in_the_guild_time_zone_not_the_latest_stored_day()
    {
        await using var kit = await SorKit.CreateAsync();
        await SeedGuildUsageAsync(kit, 7, kit.Host.Clock.GetUtcNow().AddDays(-1));
        var admin = TestHost.Admin(SorKit.Guild);

        (await kit.InScopeAsync(sp => sp.GetRequiredService<SorConfigService>().TodayAsync(admin, CancellationToken.None))).Should().BeNull("yesterday is not today");
        await kit.AskAsync(SorKit.User(A), "Bugün?");
        var today = await kit.InScopeAsync(sp => sp.GetRequiredService<SorConfigService>().TodayAsync(admin, CancellationToken.None));
        (today!.Requests, today.Completed).Should().Be((1, 1));
        (await kit.InScopeAsync(sp => sp.GetRequiredService<SorConfigService>().TodayAsync(SorKit.User(A), CancellationToken.None))).Should().BeNull("members cannot read it");
    }

    [Fact]
    public async Task Unfinished_requests_are_closed_only_after_the_longest_request_could_have_ended()
    {
        var code = File.ReadAllText(Path.Combine(ToroSquad.Tests.Unit.CommandManifestTests.RepoRoot(), "src", "ToroSquad.Modules.Sor", "Application", "SorCleanup.cs"));
        code.Should().Contain("settings.LongestRequestTimeout - TimeSpan.FromMinutes(2)");
        new SorOptions().LongestRequestTimeout.Should().Be(TimeSpan.FromSeconds(45));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Provider_refusals_and_balance_errors_have_their_own_messages_and_count_once()
    {
        await using var kit = await SorKit.CreateAsync();
        kit.Ai.Fail(AiFailure.InsufficientBalance, 402).Fail(AiFailure.ContentRefused, 400).Fail(AiFailure.Incomplete, 200);

        (await kit.AskAsync(SorKit.User(A), "Bir?")).Failures.Single().Detail.Should().Contain("bakiyesi yetersiz").And.NotContain("anahtar hatası değil;x");
        (await kit.AskAsync(SorKit.User(A), "İki?")).Failures.Single().Detail.Should().Contain("içerik denetiminden geçmediği");
        (await kit.AskAsync(SorKit.User(A), "Üç?")).Failures.Single().Detail.Should().Contain("kullanılamadı");
        kit.Ai.Requests.Should().HaveCount(3, "never retried");
        (await RequestsAsync(kit, A)).Should().HaveCount(3).And.OnlyContain(r => r.State == SorRequestState.Failed);
    }
}
