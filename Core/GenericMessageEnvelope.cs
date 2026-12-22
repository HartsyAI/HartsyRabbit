namespace HartsyRabbit.Core;

public record GenericMessageEnvelope<TMessage> where TMessage : class
{
    public string MessageId { get; init; } = Guid.NewGuid().ToString();
    public string MessageType { get; init; } = typeof(TMessage).Name;
    public string SourceSite { get; init; } = string.Empty;
    public string? Site { get; init; }
    public string? Rating { get; init; }
    public string TargetSites { get; init; } = "*";
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public int Version { get; init; } = 1;
    public string? CorrelationId { get; init; }
    public TMessage Payload { get; init; } = default!;
    public Dictionary<string, object>? Metadata { get; init; }

    public static GenericMessageEnvelope<TMessage> Create(TMessage payload, string sourceSite, string targetSites = "*", string? correlationId = null)
    {
        Messages.AdultUploadScope? scope = (payload as Messages.IScopedUpload)?.AdultScope;
        GenericMessageEnvelope<TMessage> envelope = new()
        {
            Payload = payload,
            Site = scope?.Site,
            Rating = scope?.Rating,
            SourceSite = sourceSite,
            TargetSites = targetSites,
            CorrelationId = correlationId
        };
        envelope.ValidateScope();
        return envelope;
    }

    internal void ValidateScope()
    {
        Messages.AdultUploadScope? scope = (Payload as Messages.IScopedUpload)?.AdultScope;
        if (Site != scope?.Site || Rating != scope?.Rating || scope is not null &&
            (!scope.IsValid() || MessageType != typeof(TMessage).Name || TargetSites is not (Configuration.CrossSiteQueueTopology.HAWTSY or Configuration.CrossSiteQueueTopology.HARTSY)))
        {
            throw new ArgumentException("A scoped upload needs a matching scope and an explicit destination.");
        }
    }

    public bool IsTargetedAt(string siteName)
    {
        if (string.IsNullOrWhiteSpace(siteName))
        {
            return false;
        }

        if (TargetSites == "*")
        {
            return true;
        }

        string[] targets = TargetSites.Split(',', StringSplitOptions.RemoveEmptyEntries);
        return targets.Any(target => target.Trim().Equals(siteName, StringComparison.OrdinalIgnoreCase));
    }

    public GenericMessageEnvelope<TResponse> CreateResponse<TResponse>(TResponse responsePayload, string respondingSite) where TResponse : class
        => GenericMessageEnvelope<TResponse>.Create(responsePayload, respondingSite, SourceSite, MessageId);
}
