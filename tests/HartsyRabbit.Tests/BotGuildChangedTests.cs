using HartsyRabbit.Messages;
using System.Text.Json;
using Xunit;

namespace HartsyRabbit.Tests;

public class BotGuildChangedTests
{
    [Fact]
    public void RoundTripKeepsGuildAndOrigin()
    {
        BotGuildChangedMessage sent = new() { GuildId = 1096616347590471681, Revision = 81, HartsyOrigin = "https://example.invalid" };
        BotGuildChangedMessage? received = JsonSerializer.Deserialize<BotGuildChangedMessage>(JsonSerializer.Serialize(sent));
        Assert.Equal(sent, received);
    }
}
