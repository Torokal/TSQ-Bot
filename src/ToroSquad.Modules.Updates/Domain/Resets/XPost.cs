using System.Globalization;

namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>
/// A post on X as a reference: an account and a numeric post id, kept as text. Nothing here is ever requested. The id also
/// carries the moment the post was made, so a source cannot give an old post a new date.
/// </summary>
public static class XPost
{
    /// <summary>Id layout of X: milliseconds since this moment, above 22 bits of machine and sequence.</summary>
    private const long EpochMilliseconds = 1_288_834_974_657;

    private const string Prefix = "https://x.com/";

    private static readonly string[] Hosts = ["x.com", "www.x.com", "mobile.x.com", "twitter.com", "www.twitter.com", "mobile.twitter.com"];

    /// <summary>
    /// Reads a post link in any of its usual spellings (old and new host, trailing parts, query) — https only, no user
    /// info or port, exactly the /account/status/id path.
    /// </summary>
    public static bool TryParse(string? url, out string account, out string id)
    {
        account = id = "";
        if (url is not { Length: > 0 and <= 300 } || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length > 0 || !uri.IsDefaultPort || !Hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts[1] != "status" || !IsAccount(parts[0]) || !IsId(parts[2]))
            return false;
        account = parts[0];
        id = parts[2];
        return true;
    }

    public static bool IsId(string? value) =>
        value is { Length: >= 15 and <= 19 } && value[0] != '0' && value.All(char.IsAsciiDigit) && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    private static bool IsAccount(string value) => value.Length is > 0 and <= 15 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    /// <summary>When the post was made (UTC), from its id.</summary>
    public static DateTimeOffset TimeOf(string id) =>
        DateTimeOffset.FromUnixTimeMilliseconds((long.Parse(id, NumberStyles.None, CultureInfo.InvariantCulture) >> 22) + EpochMilliseconds);

    /// <summary>The one spelling TSQ writes.</summary>
    public static string Url(string account, string id) => Prefix + account + "/status/" + id;

    /// <summary>True for exactly what <see cref="Url"/> writes for one of <paramref name="accounts"/>.</summary>
    public static bool IsCanonical(string url, IEnumerable<string> accounts) =>
        TryParse(url, out var account, out var id) && accounts.Contains(account, StringComparer.Ordinal) && string.Equals(url, Url(account, id), StringComparison.Ordinal);
}
