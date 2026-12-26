using System.Globalization;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using ToroSquad.Core;
using ToroSquad.Core.Localization;
using ToroSquad.Core.Messaging;
using ToroSquad.Core.Modules;
using ToroSquad.Core.Security;
using ToroSquad.Discord.Admin;
using ToroSquad.Discord.Commands.Manifest;
using ToroSquad.Discord.Interactions;
using EmbedField = ToroSquad.Core.Messaging.EmbedField;

namespace ToroSquad.Discord.Commands.Core;

/// <summary>Connection facts for /bot status (no secrets, no internal error details).</summary>
public interface IBotConnectionStatus
{
    string Mode { get; }
    bool Connected { get; }
    int? LatencyMs { get; }
    DateTimeOffset StartedAt { get; }
}

public sealed class FakeConnectionStatus(TimeProvider clock) : IBotConnectionStatus
{
    public string Mode => "fake";
    public bool Connected => false;
    public int? LatencyMs => null;
    public DateTimeOffset StartedAt { get; } = clock.GetUtcNow();
}

public sealed class GatewayConnectionStatus(DiscordSocketClient client, TimeProvider clock) : IBotConnectionStatus
{
    public string Mode => "gateway";
    public bool Connected => client.ConnectionState == ConnectionState.Connected;
    public int? LatencyMs => client.Latency;
    public DateTimeOffset StartedAt { get; } = clock.GetUtcNow();
}

[ToroModule("core")]
[CommandContextType(InteractionContextType.Guild)]
[IntegrationType(ApplicationIntegrationType.GuildInstall)]
public sealed class HelpCommands(InteractionServices services, InteractionHost host, ModuleRegistry registry, IModuleGate gate, AdminCatalog admin)
    : ToroInteractionModule(services)
{
    [SlashCommand("help", "Show the commands available to you in this server")]
    public async Task HelpAsync()
    {
        await DeferEphemeralAsync();
        var actor = Actor;
        var language = await LangAsync();
        var isAdmin = actor.Has(Authorize.ServerSettings);
        var lines = new List<string>();
        // Slash commands only: a message command has no description and lives in the message's Apps menu.
        foreach (var command in (host.Manifest?.Commands ?? []).Where(c => c.Type == CommandKind.ChatInput).OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            if (command.Name == AdminCatalog.Name)
            {
                // One flat command: the usage and the modules whose operations this admin can run (they work while a module is off).
                if (!isAdmin)
                    continue;
                var modules = admin.Modules.Where(m => m.Operations.Any(o => actor.Has(o.Permission))).Select(m => "`" + m.Id + "`").ToList();
                if (modules.Count > 0)
                    lines.Add(Localizer.Get(language, "help.tsq_admin", string.Join(", ", modules)) + " 🔒");
                continue;
            }

            if (!registry.TryGet(command.OwnerModule, out var module))
                continue;
            if (!await gate.IsEnabledAsync(actor.GuildId, module.Descriptor.Id, CancellationToken.None))
                continue;
            var adminOnly = command.DefaultMemberPermissions is not null;
            if (adminOnly && !isAdmin)
                continue;
            var description = Localizer.HasKey(language, CommandLocalizationKeys.Description(command.Name))
                ? Localizer.Get(language, CommandLocalizationKeys.Description(command.Name))
                : command.Description;
            lines.Add($"`/{command.Name}` — {description}{(adminOnly ? " 🔒" : "")}");
        }

        var embed = new MessageEmbed(
            await T("help.title"),
            string.Join("\n", lines) + "\n\n" + await T(isAdmin ? "help.footer_admin" : "help.footer_user"),
            null, [], null, null, BrandColor);
        await ReplyEmbedAsync(embed);
    }
}

[ToroModule("core")]
[Group("bot", $"About {ProductInfo.ProductName}: status, version, source code")]
[CommandContextType(InteractionContextType.Guild)]
[IntegrationType(ApplicationIntegrationType.GuildInstall)]
public sealed class BotCommands(
    InteractionServices services,
    ProductInfo product,
    DeploymentPolicy deployment,
    IBotConnectionStatus connection,
    ModuleManagementService modules,
    IEnumerable<IModuleHealthCheck> healthChecks) : ToroInteractionModule(services)
{
    [SlashCommand("status", "Safe, public health overview of the bot")]
    public async Task StatusAsync()
    {
        await DeferEphemeralAsync();
        var language = await LangAsync();
        var fields = new List<EmbedField>
        {
            new(await T("status.connection"), connection.Connected
                ? await T("status.connected", connection.LatencyMs ?? 0)
                : await T(connection.Mode == "fake" ? "status.fake_mode" : "status.disconnected"), true),
            new(await T("status.uptime"), DiscordText.Timestamp(connection.StartedAt, 'R'), true),
            new(await T("status.deployment"), await T("status.deployment_value", deployment.Hosting,
                deployment.SingleGuild ? await T("status.single_guild")
                : deployment.GuildRestricted ? await T("status.guild_restricted", deployment.AllowedGuildIds!.Count)
                : await T("status.unrestricted")), true),
        };

        var states = new List<(string Name, string State)>();
        foreach (var status in await modules.ListAsync(Actor.GuildId, CancellationToken.None))
            states.Add((Localizer.Get(language, status.Descriptor.NameKey), await T(status.Enabled ? "modules.state_on" : "modules.state_off")));

        var health = new List<EmbedField>();
        foreach (var check in healthChecks)
        {
            var report = await check.CheckAsync(CancellationToken.None);
            foreach (var entry in report.Entries)
                health.Add(HealthField(Localizer, language, entry));
        }

        var all = StatusFields(fields, await T("modules.title"), states, health);
        if (all.Count > MaxEmbedFields)
            Services.LoggerFactory.CreateLogger<BotCommands>().LogWarning(
                "bot_status_fields_cut total={Total} shown={Shown}", all.Count, MaxEmbedFields);
        var footer = product.Commit is { Length: > 0 } commit ? $"{product.Version} ({commit[..Math.Min(7, commit.Length)]})" : product.Version;
        await ReplyEmbedAsync(new MessageEmbed(await T("status.title"), null, null, all.Take(MaxEmbedFields).ToList(), footer, null, NeutralColor));
    }

    /// <summary>Discord allows at most 25 fields in one embed.</summary>
    public const int MaxEmbedFields = 25;

    /// <summary>
    /// The /bot status fields: the overview, ONE field listing every module's on/off state, then every health line. With one
    /// field per module (16 modules) the overview, the states and the health lines came to 35 fields, so the last health lines
    /// — TSQ Özet's among them — were silently cut at Discord's 25. When there are still too many, the lines of one component
    /// (one per followed game, for example) share a field instead of pushing another module's lines out.
    /// </summary>
    public static List<EmbedField> StatusFields(IReadOnlyList<EmbedField> overview, string modulesTitle, IReadOnlyList<(string Name, string State)> modules,
        IReadOnlyList<EmbedField> health)
    {
        var fields = new List<EmbedField>(overview);
        if (modules.Count > 0)
            fields.Add(new(modulesTitle, string.Join("\n", modules.Select(m => m.Name + ": " + m.State)), false));
        fields.AddRange(fields.Count + health.Count <= MaxEmbedFields ? health : Joined(health));
        return fields;
    }

    /// <summary>Health lines with the same name in one field, as far as a field's length allows; the order stays that of the first line.</summary>
    private static List<EmbedField> Joined(IReadOnlyList<EmbedField> health)
    {
        var fields = new List<EmbedField>();
        foreach (var line in health)
        {
            var i = fields.FindLastIndex(f => f.Name == line.Name && f.Value.Length + 1 + line.Value.Length <= DiscordLimits.EmbedFieldValueMax);
            if (i >= 0)
                fields[i] = fields[i] with { Value = fields[i].Value + "\n" + line.Value };
            else
                fields.Add(line);
        }

        return fields;
    }

    /// <summary>One health line as /bot status shows it: the component's name and the icon + localized detail.</summary>
    public static EmbedField HealthField(ILocalizer localizer, string language, HealthEntry entry) =>
        new(LocalizedOrRaw(localizer, language, entry.Component), $"{HealthIcon(entry.State)} {localizer.Get(language, entry.DetailKey, entry.Args?.ToArray() ?? [])}", false);

    [SlashCommand("about", $"What {ProductInfo.ProductName} is, its version and attributions")]
    public async Task AboutAsync()
    {
        var fields = new List<EmbedField>
        {
            new(await T("about.version"), Inv($"`{product.Version}`{(product.Commit is null ? "" : $" (`{product.Commit[..Math.Min(12, product.Commit.Length)]}`)")}"), true),
            new(await T("about.license"), product.License, true),
        };
        if (!string.IsNullOrWhiteSpace(product.OperatorContact))
            fields.Add(new(await T("about.operator"), DiscordText.Untrusted(product.OperatorContact, 200), false));
        var lang = await LangAsync();
        foreach (var a in product.Attributions)
            fields.Add(new(a.Name, $"{LocalizedOrRaw(lang, a.Note)}\n{LocalizedOrRaw(lang, a.License)} — {a.Url}", false));

        await ReplyEmbedAsync(new MessageEmbed(
            ProductInfo.ProductName,
            await T("about.description"),
            product.SourceUrl, fields.Take(25).ToList(), await T("about.not_official"), null, BrandColor));
    }

    [SlashCommand("source", "Where to get the source code of the exact version running here")]
    public async Task SourceAsync()
    {
        var commit = product.Commit ?? await T("source.commit_unknown");
        var description = product.SourceConfigured
            ? await T("source.available", product.SourceUrl!, product.Version, commit)
            : await T("source.not_configured", product.Version, commit);
        await ReplyEmbedAsync(new MessageEmbed(
            await T("source.title"),
            description + "\n\n" + await T("source.license_note", product.License),
            product.SourceConfigured ? product.SourceUrl : null, [], null, null, product.SourceConfigured ? NeutralColor : WarningColor));
    }

    /// <summary>Component names and attribution texts may be localization keys; plain text is shown as-is.</summary>
    private string LocalizedOrRaw(string language, string keyOrText) => LocalizedOrRaw(Localizer, language, keyOrText);

    private static string LocalizedOrRaw(ILocalizer localizer, string language, string keyOrText) =>
        localizer.HasKey(language, keyOrText) || localizer.HasKey(Languages.Fallback, keyOrText) ? localizer.Get(language, keyOrText) : keyOrText;

    private static string HealthIcon(HealthState state) => state switch
    {
        HealthState.Healthy => "🟢",
        HealthState.Degraded => "🟡",
        HealthState.NotConfigured => "⚪",
        _ => "🔴",
    };
}

internal static class FormatExtensions
{
    public static string Inv(this int value) => value.ToString(CultureInfo.InvariantCulture);
}
