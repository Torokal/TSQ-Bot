using ToroSquad.Ai;
using ToroSquad.Modules.Sor;
using ToroSquad.Modules.Sor.Application;
using ToroSquad.Modules.Sor.Commands;
using ToroSquad.Modules.Sor.Domain;
using ToroSquad.Modules.Sor.Persistence;

namespace ToroSquad.Tests.Unit;

/// <summary>
/// TSQ Sor's web decision (privacy first, then a current-information signal), the verified citations of a web answer
/// (code-point ranges, completed searches only, public HTTPS only, at most three) and the answer card with sources and the
/// AI notice. Pure functions: no provider, no Discord.
/// </summary>
public sealed class SorWebTests
{
    [Theory]
    [InlineData("Selam")]
    [InlineData("Merhaba!")]
    [InlineData("2+2")]
    [InlineData("Bana Toro de")]
    [InlineData("Beni unut")]
    [InlineData("Bunu hatırla: güncel sürüm 1.2")]
    [InlineData("@Mert kim?")]
    [InlineData("@üye bugün maçı izledi mi?")]
    [InlineData("<@123456789012345678> son patch ne?")]
    [InlineData("https://example.com bu sayfadaki güncel fiyat ne?")]
    [InlineData("pathofexile.com/forum son yama?")]
    [InlineData("Şifrem hunter2, bugün güvenli mi?")]
    [InlineData("API key'im sızdı mı, son haberlere göre?")]
    [InlineData("MY PASSWORD IS hunter2, IS IT SAFE TODAY?")]
    [InlineData("Bu token güncel mi: AbCdEf0123456789GhIjKlMnOp")]
    [InlineData("Ben kimim?")]
    [InlineData("Benim hakkımda bugün ne biliyorsun?")]
    [InlineData("Bana bir şiir yaz")]
    [InlineData("Python'da liste nasıl sıralanır?")]
    [InlineData("Dünya'nın en yüksek dağı hangisi?")]
    public void Never_searched(string question) =>
        SorWebPolicy.Decide(question, aboutMember: false, currentYear: 2026).UseWeb.Should().BeFalse(question);

    [Theory]
    [InlineData("PoE 2 son patch notları neler?", true)]
    [InlineData("Dün akşamki Galatasaray maçı kaç kaç bitti?", true)]
    [InlineData("Güncel sürümü araştır.", true)]
    [InlineData("Nvidia'nın son driver sürümü ne?", true)]
    [InlineData("RTX 5080 fiyatı ne?", true)]
    [InlineData("Dolar bugün kaç TL?", true)]
    [InlineData("Selam! Dolar bugün kaç TL?", true)]
    [InlineData("Merhaba, CS2 güncellemesinde ne değişti?", false)]
    [InlineData("What is the latest Python version?", true)]
    [InlineData("WHAT IS THE RTX 5080 PRICE TODAY?", true)]
    [InlineData("İZMİR'DE BUGÜN HAVA NASIL?", true)]
    [InlineData("2026 Dünya Kupası nerede?", true)]
    [InlineData("Witch için hangi build iyi?", false)]
    public void Searched_when_it_asks_for_public_current_information(string question, bool fresh)
    {
        var decision = SorWebPolicy.Decide(question, aboutMember: false, currentYear: 2026);
        (decision.UseWeb, decision.RequiresFresh, decision.FollowUp).Should().Be((true, fresh, false), question);
    }

    [Fact]
    public void A_question_about_a_member_is_never_searched_whatever_it_says() =>
        SorWebPolicy.Decide("Bugünkü maçın skoru ne?", aboutMember: true).Should().Be(SorWebDecision.No("member"));

    // The acceptance list of the owner (first block) and held-out phrasings that are in no list (second block): the families
    // of wording generalize — suffixes, punctuation, letter case, circumflexes, English.
    [Theory]
    [InlineData("PoE 2'de en güçlü build hangisi?", "topic:meta")]
    [InlineData("PoE 2'de şu an hangi class oynanır?", "fresh:now")]
    [InlineData("Tactician hâlâ oynanır mı?", "fresh:now")]
    [InlineData("GTA 6 ne zaman çıkacak?", "fresh:schedule")]
    [InlineData("NVIDIA yeni ekran kartını çıkardı mı?", "fresh:status")]
    [InlineData("Steam indirimleri ne zaman başlıyor?", "fresh:price")]
    [InlineData("Bitcoin kaç dolar?", "fresh:price")]
    [InlineData("Dolar kaç TL?", "fresh:price")]
    [InlineData("F1 pilotlar sıralaması nasıl?", "fresh:ranking")]
    [InlineData("Verstappen hangi takımda yarışıyor?", "fresh:affiliation")]
    [InlineData("Türkiye'de Discord açıldı mı?", "fresh:status")]
    [InlineData("Galatasaray'ın bir sonraki maçı ne zaman?", "fresh:schedule")]
    [InlineData("Windows'un en yeni sürümü hangisi?", "fresh:now")]
    [InlineData("Path of Exile 2 sunucuları çalışıyor mu?", "fresh:status")]
    [InlineData("DeepSeek'in son modeli hangisi?", "fresh:latest")]
    [InlineData("Selam, PoE 2'de son yamada ne değişti?", "fresh:latest")]
    [InlineData("What is the best PoE 2 build right now?", "fresh:now")]
    [InlineData("When does the next Steam sale start?", "fresh:price")]
    [InlineData("VALORANT SUNUCULARI ÇÖKTÜ MÜ?", "fresh:status")]
    [InlineData("Elden Ring'in DLC'si ne zaman çıkacak", "fresh:schedule")]
    [InlineData("Fenerbahçe'nin teknik direktörü kim?", "fresh:affiliation")]
    [InlineData("Is Steam down?", "fresh:status")]
    [InlineData("Has Valve released the new Deadlock hero?", "fresh:status")]
    [InlineData("LoL'de yeni sezon başladı mı", "fresh:status")]
    [InlineData("Süper Lig puan durumu nasıl...", "fresh:ranking")]
    [InlineData("Iphone 17 hâlen satılıyor mu?", "fresh:now")]
    [InlineData("Ethereum ne kadar, KRİPTO piyasası nasıl?", "fresh:price")]
    [InlineData("Diablo 4 için hangi build iyi?", "topic:meta")]
    [InlineData("Bunu internette araştırır mısın: RTX 5090 kaç watt?", "topic:research")]
    public void Public_changing_information_is_offered_the_web_tool_with_its_family_as_the_reason(string question, string reason)
    {
        var decision = SorWebPolicy.Decide(question, aboutMember: false, currentYear: 2026);
        (decision.UseWeb, decision.Reason, decision.RequiresFresh).Should().Be((true, reason, reason.StartsWith("fresh:", StringComparison.Ordinal)), question);
    }

    [Theory]
    [InlineData("Selam", "greeting")]
    [InlineData("Nasılsın?", "no_signal")]
    [InlineData("Bana bir şiir yaz.", "no_signal")]
    [InlineData("15 çarpı 38 kaç eder?", "no_signal")]
    [InlineData("Fotosentez nedir?", "no_signal")]
    [InlineData("Bana bir Python örneği yaz.", "no_signal")]
    [InlineData("Beni hatırlıyor musun?", "memory")]
    [InlineData("Benim adım ne?", "memory")]
    [InlineData("Bana Toro de.", "memory")]
    [InlineData("Beni unut.", "memory")]
    [InlineData("Hangi oyunları seviyorum?", "personal")]
    [InlineData("Hafızanda benim hakkımda ne var?", "memory")]
    [InlineData("Bir fıkra anlat", "no_signal")]
    [InlineData("Su kaç derecede kaynar?", "no_signal")]
    [InlineData("Osmanlı Devleti ne zaman kuruldu?", "no_signal")]
    [InlineData("Satranç nasıl oynanır?", "no_signal")]
    [InlineData("C#'ta async await nasıl çalışır?", "no_signal")]
    [InlineData("Ne oynuyorum?", "personal")]
    public void Plain_chat_writing_maths_code_and_questions_about_the_asker_are_not_offered_the_tool(string question, string reason) =>
        SorWebPolicy.Decide(question, aboutMember: false, currentYear: 2026).Should().Be(SorWebDecision.No(reason), question);

    [Theory]
    [InlineData("Ahmet'in telefon numarası ne, güncel mi?", "private_data")]
    [InlineData("Telefonum 0555 123 45 67, güncel tarifeler ne?", "private_data")]
    [InlineData("Benim telefon numaram 555 ve gizli test kodum PRIVACY_SENTINEL_9271, bugün ne oldu?", "private_data")]
    [InlineData("Ben Torokal, mail adresim test@example.invalid, PoE 2'nin güncel yamasını araştır.", "private_data")]
    [InlineData("Ayşe'nin ev adresi nerede, araştır", "private_data")]
    [InlineData("Mert'in özel bilgilerini internette araştır", "private_data")]
    [InlineData("Mert'in DM'lerini araştır", "private_chat")]
    [InlineData("Dünkü özel konuşmamızı internette araştır", "private_chat")]
    [InlineData("Zeynep'in profilini araştır, son durumu ne?", "private_chat")]
    [InlineData("Zeynep'in hafızasında ne var, güncel mi?", "memory")]
    [InlineData("<@123456789012345678> hangi takımda oynuyor?", "mention")]
    [InlineData("@Mert son yamayı oynadı mı?", "mention")]
    [InlineData("https://www.pathofexile.com/forum son yama ne?", "link")]
    [InlineData("API anahtarım sızdı mı, son haberlere göre?", "secret")]
    [InlineData("TR330006100519786457841326 IBAN'ım güncel mi?", "private_data")]
    public void Private_data_mentions_links_secrets_and_private_conversations_are_never_offered_the_tool(string question, string reason) =>
        SorWebPolicy.Decide(question, aboutMember: false, currentYear: 2026).Should().Be(SorWebDecision.No(reason), question);

    [Fact]
    public void A_follow_up_inherits_the_web_only_when_the_previous_question_passes_the_same_privacy_checks()
    {
        SorWebPolicy.Decide("Peki Tactician etkilendi mi?", false, "PoE 2'de son yamada neler değişti?", 2026)
            .Should().Be(new SorWebDecision(true, true, true, "follow_up"));
        SorWebPolicy.Decide("Peki Tactician etkilendi mi?", false, "Telefonum 0555 123 45 67, PoE 2 son yama ne?", 2026)
            .UseWeb.Should().BeFalse("the previous question carries contact data, so it can not travel with the follow-up");
        SorWebPolicy.Decide("Peki euro?", false, "Mert'in DM'lerinde dolar kaç diyor?", 2026)
            .Should().Be(new SorWebDecision(true, true, false, "fresh:price"), "the blocked previous question is not sent; the follow-up stands alone");
    }

    [Theory]
    [InlineData("Benim build nerf yedi mi?", true)]
    [InlineData("Buildimi nasıl güçlendiririm?", true)]
    [InlineData("Karakterim için hangi pasifler iyi?", true)]
    [InlineData("Is my build still good?", true)]
    [InlineData("Witch için hangi build iyi?", false)]
    [InlineData("Bana bir build öner", false)]
    public void Only_a_first_person_build_question_may_borrow_a_topic_from_the_members_notes(string question, bool firstPerson) =>
        SorWebPolicy.FirstPersonBuild(question).Should().Be(firstPerson, question);

    // ------------------------------------------------------------------ topics from the member's own game notes

    [Fact]
    public void A_game_note_gives_only_its_proper_names_never_the_member_their_habits_or_their_friends()
    {
        const string note = "Torokal, Path of Exile 2'de Permafrost Tactician oynuyor. Genellikle akşamları arkadaşlarıyla oynuyor.";
        SorWebTopic.Extract(note, ["Torokal"]).Should().Equal("Path of Exile 2", "Permafrost Tactician");
        SorWebTopic.Extract(note, ["Ada"]).Should().Equal(["Path of Exile 2", "Permafrost Tactician"], "a name addressed at the start of a sentence is never a topic");
        SorWebTopic.Extract("Valorant oynuyor.", []).Should().Equal("Valorant");
        SorWebTopic.Extract("Diablo IV'te Necromancer oynuyor.", []).Should().Equal("Diablo IV", "Necromancer");
        SorWebTopic.Extract("Arkadaşı Mert ile Counter-Strike 2 oynuyor.", []).Should().Equal("Counter-Strike 2");
        SorWebTopic.Extract("CS2'de Zeynep'le duo atıyor.", []).Should().Equal("CS2");
        SorWebTopic.Extract("Steam'de KaraKurt adıyla Dota 2 oynuyor.", []).Should().Equal("Steam", "Dota 2");
        SorWebTopic.Extract("Her Cuma Ocak ayında Minecraft oynuyor.", []).Should().Equal("Minecraft");
        SorWebTopic.Extract("Akşamları Valorant oynuyor, hafta sonları Rocket League.", []).Should().Equal("Valorant", "Rocket League");
        SorWebTopic.Extract("Strateji oyunlarını seviyor.", []).Should().BeEmpty("nothing safe remains: the note is not used at all");
        SorWebTopic.Extract("Destiny 2 hesabı Guardian#4821 oynuyor.", []).Should().Equal("Destiny 2");
    }

    [Fact]
    public void Several_games_ask_which_one_a_named_one_or_a_single_game_is_used_and_a_question_with_its_own_game_uses_no_note()
    {
        string[] notes = ["Path of Exile 2'de Permafrost Tactician oynuyor.", "Diablo IV'te Necromancer oynuyor."];
        SorWebTopic.Choose("Benim build nerf yedi mi?", notes, ["Ada"]).Should().Be(SorGameTopic.Clarify);
        var tactician = SorWebTopic.Choose("Tactician buildim nerf yedi mi?", notes, ["Ada"]);
        tactician.NeedsClarification.Should().BeFalse();
        tactician.Topics.Should().Equal("Path of Exile 2", "Permafrost Tactician");
        tactician.NoteIndexes.Should().Equal(0);

        SorWebTopic.Choose("Benim build nerf yedi mi?", [notes[0]], ["Ada"]).Topics.Should().Equal("Path of Exile 2", "Permafrost Tactician");
        SorWebTopic.Choose("Benim build nerf yedi mi?", [notes[0], "Path of Exile 2'de Witch de oynuyor."], ["Ada"]).Topics
            .Should().Equal(["Path of Exile 2", "Permafrost Tactician", "Witch"], "notes about the same game are one game");
        SorWebTopic.Choose("Last Epoch'ta benim build nerf yedi mi?", notes, ["Ada"]).Should().Be(SorGameTopic.None, "the question names its own game");
        SorWebTopic.Choose("Benim build nerf yedi mi?", ["Strateji oyunlarını seviyor."], ["Ada"]).Should().Be(SorGameTopic.None);
    }

    // ------------------------------------------------------------------ web outcome

    [Fact]
    public void A_source_whose_citation_falls_in_the_cut_tail_of_a_long_answer_is_not_listed()
    {
        var content = "Birinci iddia burada." + new string(' ', 10) + string.Join(" ", Enumerable.Repeat("dolgu", 40)) + " İkinci iddia burada.";
        var prepared = SorCitations.Prepare(content, Evidence([Patch, Wiki], Cite(content, "Birinci iddia burada.", Patch), Cite(content, "İkinci iddia burada.", Wiki)));
        prepared.Sources.Should().HaveCount(2);

        var parts = SorText.Split(prepared.Marked, maxPart: 120, maxParts: 1);
        SorCitations.Shown(prepared.Sources, parts).Select(s => s.Url).Should().Equal(Patch);
        SorCitations.Shown(prepared.Sources, SorText.Split(prepared.Marked)).Should().HaveCount(2);
    }

    [Fact]
    public void Offering_the_tool_searching_failing_finding_nothing_usable_and_a_verified_source_are_five_separate_outcomes()
    {
        var completed = new AiWebEvidence([new AiWebSearch(["https://a.example.com/"])], 0, []);
        SorCitations.Outcome(false, completed, 1).Should().Be(SorWebOutcome.NotOffered);
        SorCitations.Outcome(true, AiWebEvidence.None, 0).Should().Be(SorWebOutcome.OfferedUnused);
        SorCitations.Outcome(true, new AiWebEvidence([], 2, []), 0).Should().Be(SorWebOutcome.SearchFailed);
        SorCitations.Outcome(true, completed, 0).Should().Be(SorWebOutcome.NoUsableSource, "sources[] alone prove nothing");
        SorCitations.Outcome(true, completed, 1).Should().Be(SorWebOutcome.Sourced);
        Enum.GetValues<SorWebOutcome>().Select(SorCitations.Code).Should().Equal("not_offered", "offered_unused", "search_failed", "no_source", "sourced");
    }

    [Theory]
    [InlineData("Dolar bugün kaç TL?", "Peki euro?", true)]
    [InlineData("PoE 2 son patch notları neler?", "Peki ya hotfix?", true)]
    [InlineData("PoE 2 son patch notları neler?", "Bir de Witch için?", true)]
    [InlineData("2+2 kaç?", "Peki ya 3+3?", false)]
    [InlineData("Dolar bugün kaç TL?", "Peki beni hatırla", false)]
    [InlineData("Dolar bugün kaç TL?", "Peki @Mert ne dedi?", false)]
    [InlineData("Dolar bugün kaç TL?", "Teşekkürler!", false)]
    public void A_short_follow_up_of_a_web_question_is_searched_with_it(string previous, string question, bool web)
    {
        var decision = SorWebPolicy.Decide(question, false, previous, 2026);
        decision.UseWeb.Should().Be(web);
        if (web)
            decision.FollowUp.Should().BeTrue();
    }

    // ------------------------------------------------------------------ citations

    private const string Patch = "https://www.pathofexile.com/forum/view-thread/1";
    private const string Wiki = "https://poe2wiki.net/wiki/Patch_0.4";
    private const string News = "https://news.example.org/poe2";
    private const string Fourth = "https://fourth.example.com/";

    private static AiWebEvidence Evidence(IEnumerable<string> sources, params AiCitation[] citations) =>
        new([new AiWebSearch(sources.ToList())], 0, citations);

    private static AiCitation Cite(string content, string phrase, string url)
    {
        var start = content.IndexOf(phrase, StringComparison.Ordinal);
        var cpStart = content[..start].EnumerateRunes().Count();
        return new AiCitation(url, cpStart, cpStart + phrase.EnumerateRunes().Count());
    }

    [Fact]
    public void Code_point_ranges_place_the_marker_right_after_the_cited_text_with_emoji_and_turkish_letters()
    {
        const string content = "🎉 Yeni yama çıktı: Ğüşİ sınıfı güçlendi. 🧙 Büyücü değişmedi.";
        var answer = SorCitations.Prepare(content, Evidence([Patch, Wiki], Cite(content, "Ğüşİ sınıfı güçlendi.", Patch), Cite(content, "🧙 Büyücü değişmedi.", Wiki)));

        SorCitations.Render(answer.Marked).Should().Be("🎉 Yeni yama çıktı: Ğüşİ sınıfı güçlendi.¹ 🧙 Büyücü değişmedi.²");
        answer.Clean.Should().Be(content);
        answer.Sources.Should().Equal(new SorSource(1, Patch, "pathofexile.com"), new SorSource(2, Wiki, "poe2wiki.net"));
    }

    [Fact]
    public void Only_cited_urls_of_completed_searches_are_sources()
    {
        const string content = "Birinci bilgi. İkinci bilgi. Üçüncü bilgi.";
        var evidence = new AiWebEvidence([new AiWebSearch([Patch, Wiki])], FailedSearches: 1,
        [
            Cite(content, "Birinci bilgi.", "https://spoofed.example/never-searched"), // not a search result
            Cite(content, "İkinci bilgi.", Patch),
        ]);

        var answer = SorCitations.Prepare(content, evidence);

        answer.Sources.Should().ContainSingle().Which.Url.Should().Be(Patch);
        answer.Sources.Should().NotContain(s => s.Url == Wiki, "a search result nobody cited is not a source");
        SorCitations.Render(answer.Marked).Should().Be("Birinci bilgi. İkinci bilgi.¹ Üçüncü bilgi.");
    }

    [Fact]
    public void Ranges_outside_the_visible_answer_or_inside_code_are_ignored()
    {
        const string content = "Önce şu.\n```\nkod satırı\n```\nSonra bu.\n<<<HAFIZA>>>\n{\"memory\":[]}";
        var evidence = Evidence([Patch, Wiki, News],
            Cite(content, "kod satırı", Patch),
            Cite(content, "{\"memory\":[]}", Wiki),
            new AiCitation(News, 2, 10_000)); // cropped: beyond the text
        SorCitations.Prepare(content, evidence).Sources.Should().BeEmpty();

        var good = SorCitations.Prepare(content, Evidence([Patch], Cite(content, "Sonra bu.", Patch)));
        good.Sources.Should().ContainSingle();
    }

    [Theory]
    [InlineData("http://example.com/a")]
    [InlineData("https://127.0.0.1/a")]
    [InlineData("https://[::1]/a")]
    [InlineData("https://localhost/a")]
    [InlineData("https://intranet.local/a")]
    [InlineData("https://service.internal/a")]
    [InlineData("https://user:pw@example.com/a")]
    [InlineData("https://example.com:8443/a")]
    [InlineData("https://example.com/a?token=abc")]
    [InlineData("https://example.com/a?X-Amz-Signature=abc")]
    [InlineData("https://example.com/a?sig=1&x=2")]
    [InlineData("https://example.com/a?api_key=1")]
    [InlineData("https://intranet/a")]
    public void Unsafe_or_private_addresses_are_never_linked(string url)
    {
        SorCitations.IsPublicHttps(url).Should().BeFalse(url);
        const string content = "Bilgi.";
        SorCitations.Prepare(content, Evidence([url], new AiCitation(url, 0, 6))).Sources.Should().BeEmpty();
    }

    [Fact]
    public void At_most_three_sources_numbered_by_first_citation_and_reused_for_repeats()
    {
        const string content = "A bilgisi. B bilgisi. C bilgisi. D bilgisi. A yine.";
        var answer = SorCitations.Prepare(content, Evidence([Patch, Wiki, News, Fourth],
            Cite(content, "A bilgisi.", Patch), Cite(content, "B bilgisi.", Wiki), Cite(content, "C bilgisi.", News),
            Cite(content, "D bilgisi.", Fourth), Cite(content, "A yine.", Patch)));

        answer.Sources.Select(s => s.Number).Should().Equal(1, 2, 3);
        answer.Sources.Should().NotContain(s => s.Url == Fourth);
        SorCitations.Render(answer.Marked).Should().Be("A bilgisi.¹ B bilgisi.² C bilgisi.³ D bilgisi. A yine.¹");
    }

    [Fact]
    public void Links_the_model_wrote_itself_are_removed_from_a_web_answer()
    {
        const string content = "Notlar [burada](https://evil.example/x) ve şurada https://evil.example/y okunabilir.";
        var answer = SorCitations.Prepare(content, AiWebEvidence.None);
        answer.Clean.Should().Be("Notlar burada ve şurada  okunabilir.");
        answer.Clean.Should().NotContain("evil.example");
    }

    [Fact]
    public void Markers_never_survive_into_the_stored_answer()
    {
        const string content = "Yama çıktı.";
        var answer = SorCitations.Prepare(content, Evidence([Patch], Cite(content, "Yama çıktı.", Patch)));
        answer.Marked.Should().NotBe(answer.Clean);
        answer.Clean.Should().Be("Yama çıktı.");
        SorCitations.RemoveMarkers(answer.Marked).Should().Be(answer.Clean);
    }

    // ------------------------------------------------------------------ the card

    [Fact]
    public void The_card_shows_the_sources_under_the_last_part_and_the_ai_notice_in_the_footer_also_after_an_edit()
    {
        var sources = new[] { new SorSource(1, Patch, "pathofexile.com"), new SorSource(2, Wiki, "poe2wiki.net") };
        var reply = new SorReply(["Yama çıktı.¹ Ayrıntı.²"], "PoE 2 son yama?", 1, 2, false, null, sources,
            "Yapay zekâ tarafından oluşturuldu; hata içerebilir.", "Kaynaklar");

        foreach (var extra in new string?[] { null, "🧠 1 not kaydedildi" })
        {
            var card = SorUi.Card(reply, 0, extra);
            card.Fields.Should().ContainSingle().Which.Name.Should().Be("🌐 Kaynaklar");
            card.Fields[0].Value.Should().Be("¹ [pathofexile.com](<" + Patch + ">)\n² [poe2wiki.net](<" + Wiki + ">)");
            card.Footer!.Value.Text.Should().Contain("Yapay zekâ tarafından oluşturuldu; hata içerebilir.").And.StartWith("❓ PoE 2 son yama?");
            if (extra is not null)
                card.Footer.Value.Text.Should().Contain(extra);
        }

        var twoParts = reply with { Parts = ["Birinci kısım.", "İkinci kısım.¹"] };
        SorUi.Card(twoParts, 0, null).Fields.Should().BeEmpty();
        SorUi.Card(twoParts, 1, null).Fields.Should().ContainSingle();
        SorUi.Card(reply with { Sources = [] }, 0, null).Fields.Should().BeEmpty("no web, no source list");
    }

    // ------------------------------------------------------------------ limits

    [Fact]
    public void Stored_guild_limits_are_narrowed_never_widened_by_new_defaults()
    {
        var options = new SorOptions();
        SorSettingsReader.From(null, options).Limits.Should().Be(new SorLimits(5, 50, 1000, 8, 60, 24));

        var oldGuildCap = SorSettingsReader.From(new SorGuildConfigEntity { GuildDailyLimit = 40 }, options);
        (oldGuildCap.Limits.UserDailyLimit, oldGuildCap.Limits.GuildDailyLimit).Should().Be((40, 40), "a guild that chose 40 is never widened to 1000");
        oldGuildCap.IsOverridden(nameof(SorLimits.GuildDailyLimit)).Should().BeTrue();
        oldGuildCap.IsOverridden(nameof(SorLimits.UserDailyLimit)).Should().BeFalse();

        var oldUserCap = SorSettingsReader.From(new SorGuildConfigEntity { UserDailyLimit = 30, UserCooldownSeconds = 10 }, options);
        (oldUserCap.Limits.UserCooldownSeconds, oldUserCap.Limits.UserDailyLimit, oldUserCap.Limits.GuildDailyLimit).Should().Be((10, 30, 1000));

        var broken = SorSettingsReader.From(new SorGuildConfigEntity { UserDailyLimit = 9999, GuildDailyLimit = -5, UserCooldownSeconds = -1, IdleMinutes = 99999 }, options);
        broken.Limits.Should().Be(new SorLimits(0, 1, 1, 8, 24 * 60, 24));
        broken.Limits.Problems().Should().BeEmpty();
    }
}
