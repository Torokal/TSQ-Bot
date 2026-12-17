using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ToroSquad.Core;
using ToroSquad.Infrastructure.Persistence;
using ToroSquad.Modules.Sor.Persistence;

namespace ToroSquad.Modules.Sor.Application;

/// <summary>
/// A guild's effective /sor settings: who may ask where, and the limits. <paramref name="Overridden"/> names the limits the
/// guild set itself (/tsq-admin); every other limit is the configured default.
/// </summary>
public sealed record SorGuildSettings(IReadOnlyList<ulong> AllowedChannels, IReadOnlyList<ulong> AllowedRoles, SorLimits Limits,
    IReadOnlyCollection<string>? Overridden = null)
{
    public bool IsOverridden(string limit) => Overridden?.Contains(limit) == true;

    /// <summary>
    /// Access in this channel (a thread follows its parent channel's listing) for a member with these roles. Empty lists mean
    /// no restriction (normal members may use /sor once the module is enabled).
    /// </summary>
    public bool Allows(ulong channel, ulong? parentChannel, IEnumerable<ulong> roles, out string? refusalKey)
    {
        refusalKey = null;
        if (AllowedChannels.Count > 0 && !AllowedChannels.Contains(channel) && !(parentChannel is { } parent && AllowedChannels.Contains(parent)))
            refusalKey = "sor.channel_not_allowed";
        else if (AllowedRoles.Count > 0 && !roles.Any(AllowedRoles.Contains))
            refusalKey = "sor.role_not_allowed";
        return refusalKey is null;
    }

    public static IReadOnlyList<ulong> ParseIds(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0UL)
            .Where(id => id != 0).Distinct().ToList();

    public static string FormatIds(IEnumerable<ulong> ids) => string.Join(",", ids.Distinct().Select(id => id.ToString(CultureInfo.InvariantCulture)));
}

/// <summary>Reads a guild's /sor settings (the configured defaults where the guild set nothing).</summary>
public sealed class SorSettingsReader(ToroDbContext db, IOptions<SorOptions> options)
{
    public const int MaxListedIds = 25;

    public async Task<SorGuildSettings> GetAsync(GuildId guild, CancellationToken ct)
    {
        var row = await db.Set<SorGuildConfigEntity>().AsNoTracking().FirstOrDefaultAsync(c => c.GuildId == guild.Value, ct);
        return From(row, options.Value);
    }

    public static SorGuildSettings From(SorGuildConfigEntity? row, SorOptions options)
    {
        var d = options.DefaultLimits;
        if (row is null)
            return new SorGuildSettings([], [], d);
        var limits = new SorLimits(
            row.UserCooldownSeconds ?? d.UserCooldownSeconds,
            row.UserDailyLimit ?? d.UserDailyLimit,
            row.GuildDailyLimit ?? d.GuildDailyLimit,
            row.MaxContextTurns ?? d.MaxContextTurns,
            row.IdleMinutes ?? d.IdleMinutes,
            Math.Min(row.HistoryHours ?? d.HistoryHours, options.HistoryRetentionHours));
        var overridden = new List<string>();
        if (row.UserCooldownSeconds is not null)
            overridden.Add(nameof(SorLimits.UserCooldownSeconds));
        if (row.UserDailyLimit is not null)
            overridden.Add(nameof(SorLimits.UserDailyLimit));
        if (row.GuildDailyLimit is not null)
            overridden.Add(nameof(SorLimits.GuildDailyLimit));
        if (row.MaxContextTurns is not null)
            overridden.Add(nameof(SorLimits.MaxContextTurns));
        if (row.IdleMinutes is not null)
            overridden.Add(nameof(SorLimits.IdleMinutes));
        if (row.HistoryHours is not null)
            overridden.Add(nameof(SorLimits.HistoryHours));

        // A stored combination that is no longer valid together with new defaults (e.g. a guild limit of 40 kept from
        // before, with the new member default of 50) is NARROWED, never widened: no value grows past what was stored.
        return new SorGuildSettings(SorGuildSettings.ParseIds(row.AllowedChannelIds), SorGuildSettings.ParseIds(row.AllowedRoleIds),
            limits.Clamped(), overridden);
    }
}
