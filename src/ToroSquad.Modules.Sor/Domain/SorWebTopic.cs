using System.Globalization;
using System.Text.RegularExpressions;

namespace ToroSquad.Modules.Sor.Domain;

/// <summary>
/// The game topic a first-person web question may borrow from the member's own game notes: which notes it came from
/// (<paramref name="NoteIndexes"/>, so their versions are checked before delivery), the extracted topic names only
/// (<paramref name="Topics"/>), or <paramref name="NeedsClarification"/> when the notes name more than one game and the
/// question does not say which.
/// </summary>
public sealed record SorGameTopic(IReadOnlyList<string> Topics, IReadOnlyList<int> NoteIndexes, bool NeedsClarification)
{
    public static SorGameTopic None { get; } = new([], [], false);

    public static SorGameTopic Clarify { get; } = new([], [], true);
}

/// <summary>
/// Turns a member's game note into a SAFE search topic, deterministically — no model, no list of games. A note is a short
/// sentence such as "Torokal, Path of Exile 2'de Permafrost Tactician oynuyor. Genellikle akşamları arkadaşlarıyla oynuyor.";
/// only its proper-name phrases leave ("Path of Exile 2", "Permafrost Tactician"), never the sentence. A phrase is a run of
/// capitalized words (digits and "of/the/and/&amp;" may join them; a Turkish suffix after an apostrophe is cut: "2'de" → "2").
/// A phrase is dropped when it
/// <list type="bullet">
/// <item>is a single word at the start of a sentence (an ordinary capitalized word, or a name addressed: "Torokal,", "Genellikle")
/// — unless it carries a suffix, a digit or an inner capital, or the playing verb follows it ("Valorant oynuyor");</item>
/// <item>contains a word of the asker's name, follows a relation word (arkadaşı, kardeşi, friend…), precedes "ile/with" or a
/// "with" suffix ('la/'le/'yla/'yle), or names a nick ("adıyla", "nickiyle", "olarak") — people, not games;</item>
/// <item>is a weekday or a month, or contains an @, a link, three digits in a row or anything secret-looking;</item>
/// <item>is longer than <see cref="MaxPhraseLength"/> characters or <see cref="MaxPhraseWords"/> words.</item>
/// </list>
/// At most <see cref="MaxTopics"/> topics. When nothing safe remains, nothing of the note is used.
/// </summary>
public static partial class SorWebTopic
{
    public const int MaxTopics = 3;
    public const int MaxPhraseLength = 60;
    public const int MaxPhraseWords = 6;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly string[] Connectors = ["of", "the", "and", "&"];

    private static readonly string[] RelationStems =
    [
        "arkadaş", "kardeş", "abi", "abla", "eşi", "eşiyle", "sevgili", "kuzen", "anne", "baba", "oğlu", "kızı", "takım arkadaş",
        "friend", "brother", "sister", "wife", "husband", "girlfriend", "boyfriend", "partner", "teammate", "coworker",
    ];

    /// <summary>Habit and filler words at the front of a phrase ("Akşamları Valorant", "Her Cuma") — cut, never sent.</summary>
    private static readonly string[] LeadingNoise =
    [
        "her", "genellikle", "genelde", "bazen", "sık", "çoğu", "çoğunlukla", "akşam", "sabah", "gece", "öğle", "hafta", "gün", "saat", "şu", "bu",
        "bir", "ayrıca", "özellikle", "sadece", "yalnızca", "usually", "often", "sometimes", "every", "each", "mostly", "also", "only",
    ];

    private static readonly string[] NickWords = ["ile", "with", "adıyla", "adında", "adlı", "ismiyle", "isimli", "nickiyle", "nickli", "nick", "olarak", "as"];

    private static readonly HashSet<string> Calendar = new(StringComparer.Ordinal)
    {
        "pazartesi", "salı", "çarşamba", "perşembe", "cuma", "cumartesi", "pazar", "ocak", "şubat", "mart", "nisan", "mayıs", "haziran",
        "temmuz", "ağustos", "eylül", "ekim", "kasım", "aralık", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday",
        "sunday", "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
    };

    private sealed record Token(string Stem, string? Suffix, bool Breaks, string Lower);

    /// <summary>The safe proper-name phrases of <paramref name="text"/> (see the class summary), at most <see cref="MaxTopics"/>.</summary>
    public static IReadOnlyList<string> Extract(string text, IReadOnlyCollection<string> excludedNames)
    {
        var names = excludedNames.SelectMany(n => NameWord().Matches(n.ToLower(Turkish)).Select(m => m.Value)).Where(w => w.Length >= 2).ToHashSet(StringComparer.Ordinal);
        var found = new List<string>();
        foreach (var sentence in SentenceSplit().Split(text))
        {
            var tokens = sentence.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Read).Where(t => t.Stem.Length > 0).ToList();
            var i = 0;
            while (i < tokens.Count)
            {
                if (!Capital(tokens[i].Stem))
                {
                    i++;
                    continue;
                }

                var start = i;
                var end = i;
                while (tokens[end].Suffix is null && !tokens[end].Breaks)
                {
                    if (end + 1 < tokens.Count && (Capital(tokens[end + 1].Stem) || ShortNumber(tokens[end + 1].Stem)))
                        end++;
                    else if (end + 2 < tokens.Count && Connectors.Contains(tokens[end + 1].Lower) && tokens[end + 1].Suffix is null && Capital(tokens[end + 2].Stem))
                        end += 2;
                    else
                        break;
                }

                i = end + 1;
                while (start <= end && Noise(tokens[start].Lower))
                    start++;
                if (start > end)
                    continue;
                var words = tokens.Skip(start).Take(end - start + 1).ToList();
                var phrase = string.Join(' ', words.Select(w => w.Stem));
                var previous = start > 0 ? tokens[start - 1].Lower : null;
                var next = end + 1 < tokens.Count ? tokens[end + 1].Lower : null;
                if (Keep(words, phrase, start, previous, next, names) && !found.Contains(phrase, StringComparer.OrdinalIgnoreCase))
                    found.Add(phrase);
                if (found.Count == MaxTopics)
                    return found;
            }
        }

        return found;
    }

    /// <summary>
    /// Which notes a first-person build question may use (<paramref name="notes"/> are the member's own game notes, already
    /// filtered by owner and scope). A note whose topic shares a word with the question wins; otherwise a question that names
    /// its own topic uses no note; otherwise the notes must all be about one game (same first topic) — several games mean a
    /// clarifying question instead of a guess.
    /// </summary>
    public static SorGameTopic Choose(string question, IReadOnlyList<string> notes, IReadOnlyCollection<string> excludedNames)
    {
        var candidates = notes.Select((text, index) => (Index: index, Topics: Extract(text, excludedNames))).Where(c => c.Topics.Count > 0).ToList();
        if (candidates.Count == 0)
            return SorGameTopic.None;

        var questionWords = SorMemoryRules.ContentWords(SorMemoryRules.Normalize(question));
        var matching = candidates.Where(c => c.Topics.Any(t => SorMemoryRules.ContentWords(SorMemoryRules.Normalize(t)).Any(w => questionWords.Any(q => SorMemoryRules.SameWord(q, w)))))
            .ToList();
        var pool = matching.Count > 0 ? matching : Extract(question, excludedNames).Count > 0 ? [] : candidates;
        if (pool.Count == 0)
            return SorGameTopic.None;
        if (pool.Select(c => c.Topics[0].ToLower(Turkish)).Distinct(StringComparer.Ordinal).Count() > 1)
            return SorGameTopic.Clarify;
        var topics = pool.SelectMany(c => c.Topics).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxTopics).ToList();
        return new SorGameTopic(topics, pool.Select(c => c.Index).ToList(), false);
    }

    private static bool Keep(List<Token> words, string phrase, int start, string? previous, string? next, HashSet<string> names)
    {
        var last = words[^1];
        if (start == 0 && words.Count == 1)
        {
            var stem = words[0].Stem;
            var marked = (last.Suffix is not null && !Comitative(last.Suffix)) || stem.Skip(1).Any(char.IsUpper) || stem.Any(char.IsDigit) ||
                         next is not null && (next.StartsWith("oyn", StringComparison.Ordinal) || next.StartsWith("play", StringComparison.Ordinal));
            if (!marked)
                return false;
        }

        if (words.Any(w => names.Contains(w.Lower) || Calendar.Contains(w.Lower)))
            return false;
        if (previous is not null && RelationStems.Any(r => previous.StartsWith(r, StringComparison.Ordinal)))
            return false;
        if ((last.Suffix is { } suffix && Comitative(suffix)) || (next is not null && NickWords.Contains(next)))
            return false;
        if (phrase.Length > MaxPhraseLength || words.Count > MaxPhraseWords || phrase.Contains('@', StringComparison.Ordinal) ||
            phrase.Contains("http", StringComparison.OrdinalIgnoreCase) || ThreeDigits().IsMatch(phrase) || SorMemoryRules.ContainsSecret(phrase))
            return false;
        return true;
    }

    /// <summary>A habit or filler word: a short one exactly ("her", "bu"), a longer one also with a suffix ("akşamları", "geceleri").</summary>
    private static bool Noise(string lower) =>
        LeadingNoise.Any(n => lower == n || (n.Length >= 4 && lower.StartsWith(n, StringComparison.Ordinal) && lower.Length <= n.Length + 4));

    /// <summary>A Turkish "with" suffix after the apostrophe: 'la, 'le, 'yla, 'yle, 'ile.</summary>
    private static bool Comitative(string suffix)
    {
        var s = suffix.ToLower(Turkish);
        return s is "la" or "le" or "ile" || s.EndsWith("yla", StringComparison.Ordinal) || s.EndsWith("yle", StringComparison.Ordinal);
    }

    private static Token Read(string raw)
    {
        var breaks = raw.Length > 0 && raw[^1] is ',' or ';' or ':' or '(' or ')';
        var core = raw.Trim('"', '“', '”', '«', '»', '(', ')', '[', ']', '.', ',', ';', ':', '!', '?', '*', '_', '~', '|');
        var apostrophe = core.IndexOfAny(['\'', '’']);
        var stem = apostrophe > 0 ? core[..apostrophe] : core;
        var suffix = apostrophe > 0 ? core[(apostrophe + 1)..] : null;
        return new Token(stem, suffix, breaks, stem.ToLower(Turkish));
    }

    private static bool Capital(string stem) => stem.Length > 0 && char.IsUpper(stem[0]) && stem.All(c => char.IsLetterOrDigit(c) || c is '-' or '.' or ':');

    private static bool ShortNumber(string stem) => stem.Length is > 0 and <= 2 && stem.All(char.IsAsciiDigit);

    [GeneratedRegex(@"(?<=[.!?;])\s+|\n")]
    private static partial Regex SentenceSplit();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex NameWord();

    [GeneratedRegex(@"\d{3,}")]
    private static partial Regex ThreeDigits();
}
