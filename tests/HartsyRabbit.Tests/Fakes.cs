using HartsyRabbit.Configuration;
using HartsyRabbit.Core;
using HartsyRabbit.Infrastructure;
using HartsyRabbit.Logging;
using HartsyRabbit.Publishers;
using RabbitMQ.Client;

namespace HartsyRabbit.Tests;

public sealed class SilentLogger : IMessageBusLogger
{
    public void Verbose(string message) { }
    public void Debug(string message) { }
    public void Info(string message) { }
    public void Warning(string message) { }
    public void Error(string message) { }
    public void Error(string message, Exception exception) { }
}

/// <summary>Captures the consume callback the bus hands to the connection manager, so a test can deliver messages without a broker.</summary>
public sealed class CapturingConnectionManager : IRabbitMQConnectionLifecycleManager
{
    public Func<string, Dictionary<string, object?>, Task<MessageConsumeResult>>? Consumer { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
    public Task<IChannel> GetPublishChannelAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IChannel> GetConfirmedPublishChannelAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task StartConsumingAsync(
        string queueName,
        Func<string, Dictionary<string, object?>, Task<MessageConsumeResult>> messageHandler,
        CancellationToken cancellationToken = default)
    {
        Consumer ??= messageHandler;
        return Task.CompletedTask;
    }
}

public sealed class NoOpQueueSetup : IRabbitMQQueueSetupService
{
    public Task SetupInfrastructureAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DeclareAndBindQueueAsync(QueueDefinition queue, IEnumerable<QueueBinding> bindings, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class NoOpPublisher : ITypeSafeMessagePublisher
{
    public Task PublishAsync<TMessage>(GenericMessageEnvelope<TMessage> envelope, CancellationToken cancellationToken = default) where TMessage : class => Task.CompletedTask;
    public Task PublishDirectAsync<TMessage>(GenericMessageEnvelope<TMessage> envelope, string queueName, CancellationToken cancellationToken = default) where TMessage : class => Task.CompletedTask;
    public Task PublishConfirmedAsync<TMessage>(GenericMessageEnvelope<TMessage> envelope, CancellationToken cancellationToken = default) where TMessage : class => Task.CompletedTask;
}
