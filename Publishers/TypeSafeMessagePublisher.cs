using HartsyRabbit.Configuration;
using HartsyRabbit.Core;
using HartsyRabbit.Infrastructure;
using HartsyRabbit.Logging;
using HartsyRabbit.Serialization;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using System.Text;

namespace HartsyRabbit.Publishers;

public sealed class TypeSafeMessagePublisher : ITypeSafeMessagePublisher, IDisposable
{
    private readonly MessageBusConfiguration _configuration;
    private readonly IRabbitMQConnectionLifecycleManager _connectionManager;
    private readonly IMessageBusLogger _logger;

    private readonly SemaphoreSlim _publishLock = new(1, 1);
    private bool _disposed;

    public TypeSafeMessagePublisher(
        IOptions<MessageBusConfiguration> configuration,
        IRabbitMQConnectionLifecycleManager connectionManager,
        IMessageBusLogger logger)
    {
        _configuration = configuration.Value ?? throw new ArgumentNullException(nameof(configuration));
        _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task PublishAsync<TMessage>(GenericMessageEnvelope<TMessage> envelope, CancellationToken cancellationToken = default) where TMessage : class =>
        PublishAsync(envelope, confirmed: false, cancellationToken);

    /// <summary>Publishes on the confirmed channel: returns once the broker has the message, and throws when it refuses it or returns it as unroutable.</summary>
    /// <remarks>For a message whose loss nothing else would notice, such as the notice that an upload finished. It costs a round
    /// trip to the broker, and it turns "no queue is bound for this" into an exception, which is why it is not the default.</remarks>
    public Task PublishConfirmedAsync<TMessage>(GenericMessageEnvelope<TMessage> envelope, CancellationToken cancellationToken = default) where TMessage : class =>
        PublishAsync(envelope, confirmed: true, cancellationToken);

    private async Task PublishAsync<TMessage>(GenericMessageEnvelope<TMessage> envelope, bool confirmed, CancellationToken cancellationToken) where TMessage : class
    {
        if (envelope == null) throw new ArgumentNullException(nameof(envelope));

        envelope.ValidateScope();
        await _publishLock.WaitAsync(cancellationToken);
        try
        {
            string body = JsonMessageSerializer.Serialize(envelope);
            MessageRoutingInfo routing = DetermineRouting(envelope);

            IChannel channel = confirmed
                ? await _connectionManager.GetConfirmedPublishChannelAsync(cancellationToken)
                : await _connectionManager.GetPublishChannelAsync(cancellationToken);

            BasicProperties props = new BasicProperties
            {
                MessageId = envelope.MessageId,
                ContentType = "application/json",
                ContentEncoding = "utf-8",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(((DateTimeOffset)envelope.Timestamp).ToUnixTimeSeconds()),
                Type = envelope.MessageType,
                CorrelationId = envelope.CorrelationId,
                AppId = envelope.SourceSite
            };

            props.Headers = new Dictionary<string, object?>
            {
                ["x-source-site"] = envelope.SourceSite,
                ["x-target-sites"] = envelope.TargetSites,
                ["x-message-type"] = envelope.MessageType,
                ["x-message-version"] = envelope.Version
            };

            await channel.BasicPublishAsync(
                exchange: routing.Exchange,
                routingKey: routing.RoutingKey,
                mandatory: true,
                basicProperties: props,
                body: Encoding.UTF8.GetBytes(body),
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to publish {envelope.MessageType} ({envelope.MessageId})", ex);
            throw;
        }
        finally
        {
            _publishLock.Release();
        }
    }

    public async Task PublishDirectAsync<TMessage>(GenericMessageEnvelope<TMessage> envelope, string queueName, CancellationToken cancellationToken = default) where TMessage : class
    {
        if (envelope == null) throw new ArgumentNullException(nameof(envelope));
        if (string.IsNullOrWhiteSpace(queueName)) throw new ArgumentException("Queue name cannot be empty", nameof(queueName));

        envelope.ValidateScope();
        // The default exchange uses the queue name directly, bypassing DetermineRouting.
        if (envelope.Site is not null && queueName != CrossSiteQueueTopology.GetInboxQueueForSite(envelope.TargetSites))
        {
            throw new ArgumentException("A scoped upload can only go to the declared site's inbox.", nameof(queueName));
        }

        await _publishLock.WaitAsync(cancellationToken);
        try
        {
            string body = JsonMessageSerializer.Serialize(envelope);
            IChannel channel = await _connectionManager.GetPublishChannelAsync(cancellationToken);

            BasicProperties props = new BasicProperties
            {
                MessageId = envelope.MessageId,
                ContentType = "application/json",
                ContentEncoding = "utf-8",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(((DateTimeOffset)envelope.Timestamp).ToUnixTimeSeconds()),
                Type = envelope.MessageType,
                CorrelationId = envelope.CorrelationId,
                AppId = envelope.SourceSite
            };

            await channel.BasicPublishAsync(
                exchange: "",
                routingKey: queueName,
                mandatory: true,
                basicProperties: props,
                body: Encoding.UTF8.GetBytes(body),
                cancellationToken: cancellationToken);
        }
        finally
        {
            _publishLock.Release();
        }
    }

    private MessageRoutingInfo DetermineRouting<TMessage>(GenericMessageEnvelope<TMessage> envelope) where TMessage : class
    {
        // Training-lifecycle events route by message TYPE onto the training topic exchange, regardless
        // of TargetSites — delivery to the right sites is governed entirely by which sites bound their
        // queue to which routing key (see CrossSiteQueueTopology.GetTrainingRoutingKeysForSite).
        // TrainingModelUploadMessage is deliberately excluded from this map: it stays point-to-point via
        // the TargetSites branches below (published with TargetSites="HartsyStorage" today).
        if (CrossSiteQueueTopology.TryGetTrainingRoutingKey(envelope.MessageType, out string trainingRoutingKey))
        {
            return new MessageRoutingInfo { Exchange = CrossSiteQueueTopology.TRAINING_EVENTS_EXCHANGE, RoutingKey = trainingRoutingKey, IsBroadcast = false };
        }

        if (envelope.TargetSites == "*")
        {
            return new MessageRoutingInfo { Exchange = CrossSiteQueueTopology.BROADCAST_EXCHANGE, RoutingKey = "", IsBroadcast = true };
        }

        string[] targets = envelope.TargetSites.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (targets.Length == 1)
        {
            string site = targets[0].Trim();
            return new MessageRoutingInfo { Exchange = CrossSiteQueueTopology.SITE_ROUTING_EXCHANGE, RoutingKey = CrossSiteQueueTopology.GetRoutingKeyForSite(site), IsBroadcast = false };
        }

        return new MessageRoutingInfo { Exchange = CrossSiteQueueTopology.DOMAIN_EVENTS_EXCHANGE, RoutingKey = CrossSiteQueueTopology.GetRoutingKeyForMessageType(envelope.MessageType), IsBroadcast = false };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _publishLock.Dispose();
    }

    private sealed class MessageRoutingInfo
    {
        public string Exchange { get; set; } = string.Empty;
        public string RoutingKey { get; set; } = string.Empty;
        public bool IsBroadcast { get; set; }
    }
}
