namespace HartsyRabbit.Messages;

/// <summary>Prompts the bot to reload a guild from its configured site. The site remains authoritative, even for delayed deliveries.</summary>
public sealed record BotGuildChangedMessage : ISystemMessage
{
    public string SystemEventType { get; init; } = "BotGuildChanged";
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public Dictionary<string, object>? Metadata { get; init; }

    public required string HartsyOrigin { get; init; }
    public required ulong GuildId { get; init; }
    public required long Revision { get; init; }
}
