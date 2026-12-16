using System.Text.RegularExpressions;
using ToroSquad.Core.Messaging;

namespace ToroSquad.Modules.Summary.Application;

/// <summary>
/// Light, deterministic clean-up of the model's answer before it is posted — never a second AI call, never a rewrite of the
/// content: code fences are removed, anything before the title goes, the title becomes exactly
/// <see cref="SummaryPrompt.Title"/>, deeper headings become <c>##</c>, and <c>@everyone</c>/<c>@here</c> are defused (the
/// message is also sent without allowed mentions, so nothing in it can ping), and spoilers use Discord's native <c>||…||</c>
/// (<see cref="NativeSpoilers"/>). Then <see cref="Split"/> keeps every part within Discord's 2000 characters without
/// breaking a spoiler.
/// </summary>
public static partial class SummaryOutput
{
    /// <summary>
    /// The answer as Markdown, or null when there is nothing usable in it. <paramref name="cutOff"/>: the model hit the token
    /// limit (finish_reason "length"), so its last line is incomplete and is dropped.
    /// </summary>
    public static string? Normalize(string? raw, bool cutOff = false)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        if (cutOff)
            raw = raw.TrimEnd().LastIndexOf('\n') is var end and > 0 ? raw[..end] : "";

        var lines = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')
            .Where(l => !CodeFence().IsMatch(l))
            .Select(l => l.TrimEnd())
            .ToList();

        // Everything before the title (a preamble like "İşte özet:") goes; without a title, everything before the first section.
        var title = lines.FindIndex(l => TitleLine().IsMatch(l));
        if (title >= 0)
            lines.RemoveRange(0, title + 1);
        else if (lines.FindIndex(l => l.TrimStart().StartsWith('#')) is var first and >= 0)
            lines.RemoveRange(0, first);

        for (var i = 0; i < lines.Count; i++)
        {
            var heading = Heading().Match(lines[i]);
            if (heading.Success)
                lines[i] = "## " + heading.Groups["text"].Value.Trim();
        }

        var body = string.Join("\n", lines).Trim();
        body = ExtraBlankLines().Replace(body, "\n\n");
        body = NativeSpoilers(body);
        body = MassMention().Replace(body, "@\u200B$1");
        return body.Length == 0 ? null : SummaryPrompt.Title + "\n\n" + body;
    }

    /// <summary>
    /// The AI-generated notice, added for display only after normalization and validation: one small line directly UNDER the
    /// title, so the first line stays <see cref="SummaryPrompt.Title"/> (the earlier-summary marker <see cref="SummaryHistory"/>
    /// looks for) and the notice never enters a prompt, a check or a later summary's input.
    /// </summary>
    public static string WithDisclosure(string summary, string notice)
    {
        if (!summary.StartsWith(SummaryPrompt.Title, StringComparison.Ordinal))
            return summary;
        var rest = summary[SummaryPrompt.Title.Length..].TrimStart('\n');
        return SummaryPrompt.Title + "\n-# " + notice.Replace("\n", " ", StringComparison.Ordinal) + "\n\n" + rest;
    }

    /// <summary>
    /// Discord's native spoiler syntax only: the transcript's <c>&lt;spoiler&gt;</c> tags and escaped <c>\|\|</c> the model may
    /// echo become <c>||</c>, and an unclosed spoiler is closed at the end — hidden text is never shown by mistake.
    /// </summary>
    public static string NativeSpoilers(string body)
    {
        body = SpoilerTag().Replace(body, SpoilerMark);
        body = body.Replace(@"\|\|", SpoilerMark, StringComparison.Ordinal);
        return SpoilerMarks(body) % 2 == 1 ? body + SpoilerMark : body;
    }

    /// <summary>
    /// Parts of at most <paramref name="limit"/> characters, cut at a section (<c>##</c>), then a bullet, then a line, then a
    /// space — never inside a word unless one word alone is longer than the limit, and never inside a spoiler span
    /// (<c>||…||</c>). A single spoiler longer than a part is closed at the end of one part and reopened at the start of the
    /// next, so its content always stays hidden. The first part starts with the title.
    /// </summary>
    public static IReadOnlyList<string> Split(string text, int limit = DiscordLimits.ContentMax)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 100);
        var parts = new List<string>();
        var rest = text.Trim();
        while (rest.Length > limit)
        {
            if ((LastBoundary(rest, limit, "\n## ") ?? LastBoundary(rest, limit, "\n- ") ?? LastBoundary(rest, limit, "\n")
                    ?? LastBoundary(rest, limit, " ")) is { } cut)
            {
                parts.Add(rest[..cut].TrimEnd());
                rest = rest[cut..].TrimStart();
                continue;
            }

            // No boundary outside a spoiler: cut at a space (room for the closing mark) and carry the spoiler over.
            var room = limit - SpoilerMark.Length;
            var space = rest.LastIndexOf(' ', room - 1, room);
            var at = space > room / 4 ? space : room;
            var part = rest[..at].TrimEnd();
            var next = rest[at..].TrimStart();
            if (SpoilerMarks(part) % 2 == 1)
            {
                part += SpoilerMark;
                next = SpoilerMark + next;
            }

            parts.Add(part);
            rest = next;
        }

        if (rest.Length > 0)
            parts.Add(rest);
        return parts;
    }

    /// <summary>
    /// The start of the last <paramref name="separator"/> that leaves a non-trivial first part within the limit and is not
    /// inside a spoiler span.
    /// </summary>
    private static int? LastBoundary(string text, int limit, string separator)
    {
        for (var at = text.LastIndexOf(separator, limit - 1, limit, StringComparison.Ordinal);
             at > limit / 4;
             at = text.LastIndexOf(separator, at - 1, at, StringComparison.Ordinal))
        {
            if (SpoilerMarks(text.AsSpan(0, at)) % 2 == 0)
                return at;
        }

        return null;
    }

    private const string SpoilerMark = "||";

    private static int SpoilerMarks(ReadOnlySpan<char> text)
    {
        var count = 0;
        for (var at = text.IndexOf(SpoilerMark, StringComparison.Ordinal); at >= 0;)
        {
            count++;
            var next = text[(at + SpoilerMark.Length)..].IndexOf(SpoilerMark, StringComparison.Ordinal);
            at = next < 0 ? -1 : at + SpoilerMark.Length + next;
        }

        return count;
    }

    [GeneratedRegex(@"<\s*/?\s*spoiler\s*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SpoilerTag();

    [GeneratedRegex(@"^\s*(```|~~~)")]
    private static partial Regex CodeFence();

    /// <summary>"# Son Mesajların Özeti", "📝 Son Mesajların Özeti", "**Son Mesajların Özeti**" and similar.</summary>
    [GeneratedRegex(@"^\s*(#{1,6}\s*)?[\p{So}\p{Sk}\p{Mn}\p{Cf}\p{Cs}\s*_]*Son\s+Mesajlar[ıi]n\s+[ÖöOo]zeti[\s*_:.]*$", RegexOptions.CultureInvariant)]
    private static partial Regex TitleLine();

    /// <summary>Any heading below the title: "# X", "### X" … → "## X".</summary>
    [GeneratedRegex(@"^\s*#{1,6}\s+(?<text>\S.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExtraBlankLines();

    [GeneratedRegex(@"@(everyone|here)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MassMention();
}
