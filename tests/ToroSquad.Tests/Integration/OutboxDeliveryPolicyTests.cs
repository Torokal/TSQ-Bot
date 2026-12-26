using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ToroSquad.Core;
using ToroSquad.Core.Messaging;
using ToroSquad.Core.Modules;
using ToroSquad.Core.Notifications;
using ToroSquad.Infrastructure.Delivery;
using ToroSquad.Infrastructure.Persistence;
using ToroSquad.Modules.Esports;
using ToroSquad.Modules.Esports.Application;
using ToroSquad.Tests.Support;

namespace ToroSquad.Tests.Integration;

/// <summary>
/// The last-moment check of the shared outbox when a module answers with content of its own
/// (<see cref="DeliveryDecision.Replace"/>): the same row and the same message, never a second one, nothing older over
/// something newer — and a module that only knows the older check keeps working as before.
/// </summary>
public sealed class OutboxDeliveryPolicyTests : IAsyncLifetime
{
    private static readonly GuildId Guild = new(111);
    private static readonly ChannelId Channel = new(1110);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ScriptedPolicy _policy = new();
    private TestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.CreateAsync(replace: services =>
        {
            foreach (var esports in services.Where(d => d.ServiceType == typeof(IDeliveryPolicy) && d.ImplementationType == typeof(EsportsDeliveryPolicy)).ToList())
                services.Remove(esports);
            services.AddSingleton<IDeliveryPolicy>(_policy);
        });
        await _host.SetUpEsportsGuildAsync(Guild, Channel);
    }

    public async ValueTask DisposeAsync() => await _host.DisposeAsync();

    private static OutgoingMessage Message(string title) => new(null, new MessageEmbed(title, "body", null, [], "footer", null, null), MentionPolicy.None);

    private Task<StageOutcome> StageAsync(string title, bool dryRun = false) => _host.InScopeAsync(async sp =>
    {
        var outcome = await sp.GetRequiredService<INotificationOutbox>().StageAsync(
            new NotificationRequest(Guild, EsportsModule.ModuleIdTyped, "source:1", Channel, NotificationPlanner.KindResult, Message(title), TestHost.T0.AddHours(6), dryRun), Ct);
        await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return outcome;
    });

    private Task ProcessAsync() => _host.Services.GetRequiredService<OutboxProcessor>().ProcessOnceAsync(Ct);

    private Task<OutboxMessageEntity> RowAsync() => _host.InScopeAsync(sp => sp.GetRequiredService<ToroDbContext>().Outbox.AsNoTracking().SingleAsync(Ct));

    [Fact]
    public async Task The_replacement_is_what_is_sent_and_stored()
    {
        _policy.Answer = _ => new DeliveryDecision.Replace(Message("now"));
        await StageAsync("then");
        await ProcessAsync();
        await ProcessAsync();
        _host.Transport.Messages.Should().ContainSingle().Which.Message.Embed!.Title.Should().Be("now");
        var row = await RowAsync();
        row.Status.Should().Be(OutboxStatus.Sent);
        row.PayloadJson.Should().Contain("now").And.NotContain("then");
        row.DeliveredPayloadHash.Should().Be(row.PayloadHash);
        _policy.Asked.Should().Equal(new DeliveryRequest(Guild, Channel, NotificationPlanner.KindResult, "source:1", false));
        (await StageAsync("now")).Should().Be(StageOutcome.Unchanged, "later corrections compare with what was really sent");
    }

    [Fact]
    public async Task An_edit_that_would_show_what_is_already_shown_is_not_made()
    {
        await StageAsync("first");
        await ProcessAsync();
        (await StageAsync("second")).Should().Be(StageOutcome.EditScheduled);
        _policy.Answer = _ => new DeliveryDecision.Replace(Message("first"));
        await ProcessAsync();
        await ProcessAsync();
        _host.Transport.Messages.Single().Edits.Should().BeEmpty();
        var row = await RowAsync();
        (row.EditPending, row.Status, row.NextAttemptAt).Should().Be((false, OutboxStatus.Sent, null));

        (await StageAsync("third")).Should().Be(StageOutcome.EditScheduled);
        _policy.Answer = _ => new DeliveryDecision.Replace(Message("third, corrected"));
        await ProcessAsync();
        _host.Transport.Messages.Single().Edits.Should().ContainSingle().Which.Embed!.Title.Should().Be("third, corrected");
        _policy.Asked[^1].IsEdit.Should().BeTrue();
        _host.Transport.SendCalls.Should().Be(1);
    }

    [Fact]
    public async Task A_correction_staged_while_the_policy_answers_is_not_overwritten()
    {
        await StageAsync("old");
        var raced = false;
        _policy.AnswerAsync = async _ =>
        {
            if (raced)
                return DeliveryDecision.Allowed;
            raced = true;
            await StageAsync("newer");
            return new DeliveryDecision.Replace(Message("old, rendered again"));
        };
        await ProcessAsync();
        _host.Clock.Advance(TimeSpan.FromMinutes(5));
        await ProcessAsync();
        await ProcessAsync();
        _host.Transport.Messages.Should().ContainSingle().Which.Message.Embed!.Title.Should().Be("newer");
    }

    [Fact]
    public async Task A_dry_run_shows_the_replacement_and_sends_nothing()
    {
        _policy.Answer = _ => new DeliveryDecision.Replace(Message("now"));
        await StageAsync("then", dryRun: true);
        await ProcessAsync();
        _host.Transport.Messages.Should().BeEmpty();
        (await RowAsync()).Should().Match<OutboxMessageEntity>(r => r.Status == OutboxStatus.Simulated && r.PayloadJson.Contains("now"));
    }

    [Fact]
    public async Task A_replacement_discord_would_refuse_is_not_sent()
    {
        _policy.Answer = _ => new DeliveryDecision.Replace(Message(new string('x', 300)));
        await StageAsync("then");
        try
        {
            await ProcessAsync();
        }
        catch (InvalidOperationException)
        {
        }

        _host.Transport.SendCalls.Should().Be(0);
        (await RowAsync()).PayloadJson.Should().Contain("then");
    }

    [Fact]
    public async Task A_module_that_only_knows_the_older_check_is_asked_through_it()
    {
        IDeliveryPolicy old = new OldPolicy();
        (await old.CanDeliverAsync(new DeliveryRequest(Guild, Channel, "kind", "source:1", true), Ct)).Should().Be(new DeliveryDecision.Cancel("111/1110/kind"));
    }

    private sealed class ScriptedPolicy : IDeliveryPolicy
    {
        public List<DeliveryRequest> Asked { get; } = [];
        public Func<DeliveryRequest, Task<DeliveryDecision>> AnswerAsync { get; set; } = _ => Task.FromResult(DeliveryDecision.Allowed);
        public Func<DeliveryRequest, DeliveryDecision> Answer { set => AnswerAsync = r => Task.FromResult(value(r)); }

        public ModuleId Module => EsportsModule.ModuleIdTyped;

        public Task<DeliveryDecision> CanDeliverAsync(GuildId guild, ChannelId channel, string kind, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("the dispatcher asks with the message's identity");

        public Task<DeliveryDecision> CanDeliverAsync(DeliveryRequest request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            return AnswerAsync(request);
        }

        public Task ReportChannelProblemAsync(GuildId guild, ChannelId channel, PermanentFailureKind kind, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class OldPolicy : IDeliveryPolicy
    {
        public ModuleId Module => EsportsModule.ModuleIdTyped;

        public Task<DeliveryDecision> CanDeliverAsync(GuildId guild, ChannelId channel, string kind, CancellationToken cancellationToken) =>
            Task.FromResult<DeliveryDecision>(new DeliveryDecision.Cancel($"{guild.Value}/{channel.Value}/{kind}"));

        public Task ReportChannelProblemAsync(GuildId guild, ChannelId channel, PermanentFailureKind kind, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
