using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ToroSquad.Core.Messaging;
using ToroSquad.Core.Modules;
using ToroSquad.Infrastructure.Persistence;
using ToroSquad.Modules.Updates.Persistence;

namespace ToroSquad.Modules.Updates.Application;

/// <summary>/bot status: each polled game's last source result and freshness (from the database; never a request).</summary>
public sealed class UpdatesHealthCheck(IServiceScopeFactory scopes, GameUpdateCatalog catalog, IOptions<UpdatesOptions> options, TimeProvider clock) : IModuleHealthCheck
{
    public ModuleId Module => UpdatesModule.ModuleIdTyped;

    public async Task<ModuleHealthReport> CheckAsync(CancellationToken cancellationToken)
    {
        var o = options.Value;
        if (o.Mode == UpdatesMode.Off)
            return new ModuleHealthReport(Module, [new HealthEntry("updates.health.source", HealthState.NotConfigured, "updates.health.off")]);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ToroDbContext>();
        var states = await db.Set<UpdatesSourceStateEntity>().AsNoTracking().OrderBy(s => s.GameKey).ToListAsync(cancellationToken);
        var followed = await db.Set<UpdatesSubscriptionEntity>().AsNoTracking().Where(s => s.Enabled).Select(s => s.GameKey).Distinct().ToListAsync(cancellationToken);
        var entries = new List<HealthEntry>();
        var now = clock.GetUtcNow();
        foreach (var game in catalog.Games)
        {
            var state = states.FirstOrDefault(s => s.Provider == game.Provider && s.GameKey == game.Key);
            if (state?.LastAttemptAt is null || (game.NoticeCard is not null && !followed.Contains(game.Key)))
                continue; // not followed by any guild (yet, or any more): nothing is requested, nothing to report
            var name = game.ShortName;
            var fresh = state.LastSuccessAt is { } ok && now - ok <= TimeSpan.FromHours(o.CatchUpHours);
            if (state.ConsecutiveFailures == 0 && fresh && catalog.ProviderOf(game).Describe(state.ProviderState).FirstOrDefault(p => !p.Usable) is { } part)
            {
                // One of several sources is missing: the game is still followed, with less behind it.
                entries.Add(new HealthEntry("updates.health.source", HealthState.Degraded, "updates.health.part", [name, part.Name, DiscordText.Timestamp(state.LastSuccessAt!.Value, 'R')]));
                continue;
            }

            entries.Add(state.ConsecutiveFailures == 0 && fresh
                ? new HealthEntry("updates.health.source", HealthState.Healthy, "updates.health.ok", [name, DiscordText.Timestamp(state.LastSuccessAt!.Value, 'R')])
                : new HealthEntry("updates.health.source", fresh ? HealthState.Degraded : HealthState.Unavailable, "updates.health.failing",
                    [name, UpdatesConfigService.OutcomeName(state), state.ConsecutiveFailures, state.LastSuccessAt is { } s ? DiscordText.Timestamp(s, 'R') : "—"]));
        }

        if (entries.Count == 0)
            entries.Add(new HealthEntry("updates.health.source", HealthState.NotConfigured, "updates.health.no_data"));
        return new ModuleHealthReport(Module, entries);
    }
}
