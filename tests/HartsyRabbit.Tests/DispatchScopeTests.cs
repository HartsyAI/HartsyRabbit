using HartsyRabbit.Configuration;
using HartsyRabbit.Core;
using HartsyRabbit.Extensions;
using HartsyRabbit.Infrastructure;
using HartsyRabbit.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Xunit;

namespace HartsyRabbit.Tests;

public sealed class DispatchScopeTests
{
    private delegate Task<MessageConsumeResult> Consumer(string body, Dictionary<string, object?> headers);

    /// <summary>Builds a bus with one probe handler and starts it against the capturing connection manager.</summary>
    private static async Task<(Consumer Deliver, ProbeLog Log)> StartBusAsync(bool scopePerMessage)
    {
        ServiceCollection services = new();
        services.AddSingleton<ProbeLog>();
        services.AddScoped<ScopeMarker>();
        services.AddMessageHandler<ScopeProbeMessage, ScopeProbeHandler>();
        ServiceProvider root = services.BuildServiceProvider();

        MessageBusConfiguration config = new()
        {
            Site = new SiteSettings
            {
                SiteName = CrossSiteQueueTopology.HARTSY,
                SkipQueueSetup = true,
                ScopePerMessage = scopePerMessage
            }
        };

        CapturingConnectionManager connection = new();
        TypeSafeMessageBus bus = new(
            Options.Create(config),
            new SilentLogger(),
            connection,
            new NoOpQueueSetup(),
            new NoOpPublisher(),
            new MessageHandlerRegistrationService(root, root.GetServices<MessageHandlerRegistration>()));

        await bus.StartAsync(CrossSiteQueueTopology.HARTSY);
        Assert.NotNull(connection.Consumer);

        return ((body, headers) => connection.Consumer!(body, headers), root.GetRequiredService<ProbeLog>());
    }

    private static string EnvelopeBody(string text)
    {
        GenericMessageEnvelope<ScopeProbeMessage> envelope = GenericMessageEnvelope<ScopeProbeMessage>.Create(
            new ScopeProbeMessage { Text = text }, sourceSite: "Test");
        return JsonMessageSerializer.Serialize(envelope);
    }

    [Fact]
    public void DefaultSettings_AreOffAndSingleDispatch()
    {
        SiteSettings site = new();

        Assert.False(site.ScopePerMessage);
        Assert.Equal(1, site.ConsumerDispatchConcurrency);
    }

    [Fact]
    public async Task DefaultSettings_TwoMessages_ShareOneScopeAndOneHandlerInstance()
    {
        (Consumer deliver, ProbeLog log) = await StartBusAsync(scopePerMessage: false);

        Assert.Equal(MessageConsumeResult.Ack, await deliver(EnvelopeBody("first"), new()));
        Assert.Equal(MessageConsumeResult.Ack, await deliver(EnvelopeBody("second"), new()));

        IReadOnlyList<ProbeEntry> entries = log.Entries;
        Assert.Equal(2, entries.Count);
        Assert.Equal(entries[0].HandlerInstance, entries[1].HandlerInstance);
        Assert.Equal(entries[0].ScopeId, entries[1].ScopeId);
        Assert.False(entries[0].Marker.Disposed, "The shared scope must not be disposed after a message.");
    }

    [Fact]
    public async Task ScopePerMessageOn_TwoMessages_GetDifferentScopes_AndEarlierScopeIsDisposed()
    {
        (Consumer deliver, ProbeLog log) = await StartBusAsync(scopePerMessage: true);

        Assert.Equal(MessageConsumeResult.Ack, await deliver(EnvelopeBody("first"), new()));
        Assert.Equal(MessageConsumeResult.Ack, await deliver(EnvelopeBody("second"), new()));

        IReadOnlyList<ProbeEntry> entries = log.Entries;
        Assert.Equal(2, entries.Count);
        Assert.NotEqual(entries[0].ScopeId, entries[1].ScopeId);
        Assert.NotEqual(entries[0].HandlerInstance, entries[1].HandlerInstance);
        Assert.True(entries[0].Marker.Disposed, "The first message's scope must be disposed once that message is done.");
    }

    [Fact]
    public void ConcurrencyAboveOne_WithScopeOff_FailsValidation()
    {
        SiteSettings site = new() { SiteName = CrossSiteQueueTopology.HARTSY, ConsumerDispatchConcurrency = 4, ScopePerMessage = false };

        Assert.Throws<InvalidOperationException>(() => site.Validate());
    }

    [Fact]
    public void ConcurrencyAboveOne_WithScopeOn_PassesValidation()
    {
        SiteSettings site = new() { SiteName = CrossSiteQueueTopology.HARTSY, ConsumerDispatchConcurrency = 4, ScopePerMessage = true };

        site.Validate();
    }

    [Fact]
    public void RegisterHandler_WithConcurrencyAboveOne_Throws_EvenWithScopeOn()
    {
        ServiceProvider root = new ServiceCollection().BuildServiceProvider();
        MessageBusConfiguration config = new()
        {
            Site = new SiteSettings { SiteName = CrossSiteQueueTopology.HARTSY, SkipQueueSetup = true, ScopePerMessage = true, ConsumerDispatchConcurrency = 4 }
        };
        TypeSafeMessageBus bus = new(
            Options.Create(config),
            new SilentLogger(),
            new CapturingConnectionManager(),
            new NoOpQueueSetup(),
            new NoOpPublisher(),
            new MessageHandlerRegistrationService(root, root.GetServices<MessageHandlerRegistration>()));

        Assert.Throws<InvalidOperationException>(() => bus.RegisterHandler(new ScopeProbeHandler(new ProbeLog(), new ScopeMarker())));
    }

    [Fact]
    public void RegisterHandler_AtDefaultConcurrency_Succeeds()
    {
        ServiceProvider root = new ServiceCollection().BuildServiceProvider();
        MessageBusConfiguration config = new()
        {
            Site = new SiteSettings { SiteName = CrossSiteQueueTopology.HARTSY, SkipQueueSetup = true }
        };
        TypeSafeMessageBus bus = new(
            Options.Create(config),
            new SilentLogger(),
            new CapturingConnectionManager(),
            new NoOpQueueSetup(),
            new NoOpPublisher(),
            new MessageHandlerRegistrationService(root, root.GetServices<MessageHandlerRegistration>()));

        bus.RegisterHandler(new ScopeProbeHandler(new ProbeLog(), new ScopeMarker()));
    }

    [Fact]
    public void ConsumerChannelOptions_AtDefaultConcurrency_AreNull_SoTheDefaultChannelIsUsed()
    {
        Assert.Null(RabbitMQConnectionLifecycleManager.BuildConsumerChannelOptions(1));
    }

    [Fact]
    public void ConsumerChannelOptions_AboveOne_SetDispatchConcurrency_AndDisableConfirms()
    {
        CreateChannelOptions? options = RabbitMQConnectionLifecycleManager.BuildConsumerChannelOptions(4);

        Assert.NotNull(options);
        Assert.Equal((ushort)4, options!.ConsumerDispatchConcurrency);
        Assert.False(options.PublisherConfirmationsEnabled);
        Assert.False(options.PublisherConfirmationTrackingEnabled);
    }
}
