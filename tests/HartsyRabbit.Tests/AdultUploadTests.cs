using HartsyRabbit.Configuration;
using HartsyRabbit.Core;
using HartsyRabbit.Publishers;
using HartsyRabbit.Messages;
using HartsyRabbit.Security;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using Xunit;

namespace HartsyRabbit.Tests;

public sealed class AdultUploadTests
{
    private readonly HmacUploadTokenService tokens = new(Options.Create(new UploadTokenOptions { CurrentSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) }));

    private static UploadTokenClaims Claims(AdultUploadScope? scope, bool isPrivate, MediaType type) =>
        new() { UserId = "owner", UploadId = "upload", MaxBytes = 100, MediaType = type, IsPrivate = isPrivate, AdultScope = scope };

    [Theory]
    [InlineData(null, false, MediaType.Image)]
    [InlineData(null, true, MediaType.Model)]
    [InlineData("explicit", true, MediaType.Model)]
    [InlineData("suggestive", true, MediaType.Image)]
    public void ScopeSurvivesBothValidators(string? rating, bool isPrivate, MediaType type)
    {
        AdultUploadScope? scope = rating is null ? null : new("hawtsy", rating);
        string token = tokens.Issue(Claims(scope, isPrivate, type));
        Assert.True(tokens.TryValidate(token, out UploadTokenClaims? create, out _));
        Assert.True(tokens.TryValidateForAcceptedUpload(token, out UploadTokenClaims? complete, out _));
        Assert.Equal(scope, create!.AdultScope);
        Assert.Equal(scope, complete!.AdultScope);
        Assert.Equal(isPrivate, complete.IsPrivate);
    }

    [Fact]
    public async Task DirectPublishValidatesScopeAndActualQueueBeforeOpeningTheChannel()
    {
        using TypeSafeMessagePublisher publisher = new(Options.Create(new MessageBusConfiguration()), new CapturingConnectionManager(), new SilentLogger());
        MediaUploadReceivedMessage message = new() { UploadId = "id", UserId = "owner", MediaType = MediaType.Image, AdultScope = new("hawtsy", "explicit") };
        GenericMessageEnvelope<MediaUploadReceivedMessage> envelope = GenericMessageEnvelope<MediaUploadReceivedMessage>.Create(message, "HartsyStorage", "Hawtsy");
        const string inbox = CrossSiteQueueTopology.HAWTSY_INBOX_QUEUE;
        await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishDirectAsync(envelope with { Rating = null }, inbox));
        await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishDirectAsync(envelope with { TargetSites = "*" }, inbox));
        await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishDirectAsync(envelope, CrossSiteQueueTopology.HARTSY_INBOX_QUEUE));
        await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishDirectAsync(envelope, CrossSiteQueueTopology.HAWTSY_BROADCAST_QUEUE));

        // The fake throws only when the publisher asks for a channel.
        await Assert.ThrowsAsync<NotSupportedException>(() => publisher.PublishDirectAsync(envelope, inbox));
        GenericMessageEnvelope<MediaUploadReceivedMessage> ordinary = GenericMessageEnvelope<MediaUploadReceivedMessage>.Create(message with { AdultScope = null }, "HartsyStorage");
        await Assert.ThrowsAsync<NotSupportedException>(() => publisher.PublishDirectAsync(ordinary, "custom"));
    }

    [Fact]
    public void RefusesInconsistentScopeAndBroadcast()
    {
        AdultUploadScope scope = new("hawtsy", "explicit");
        Assert.Throws<ArgumentException>(() => tokens.Issue(Claims(scope, false, MediaType.Image)));
        Assert.Throws<ArgumentException>(() => tokens.Issue(Claims(new("hartsy", "explicit"), true, MediaType.Image)));
        Assert.Throws<ArgumentException>(() => tokens.Issue(Claims(new("hawtsy", "unknown"), true, MediaType.Model)));
        MediaUploadReceivedMessage message = new() { UploadId = "id", UserId = "owner", MediaType = MediaType.Image, AdultScope = scope };
        Assert.Throws<ArgumentException>(() => GenericMessageEnvelope<MediaUploadReceivedMessage>.Create(message, "HartsyStorage"));
        GenericMessageEnvelope<MediaUploadReceivedMessage> envelope = GenericMessageEnvelope<MediaUploadReceivedMessage>.Create(message, "HartsyStorage", "Hawtsy");
        Assert.Throws<ArgumentException>(() => (envelope with { TargetSites = "*" }).ValidateScope());
        Assert.Throws<ArgumentException>(() => (envelope with { Rating = null }).ValidateScope());
        Assert.Equal(scope.Site, envelope.Site);
        Assert.Equal(scope.Rating, envelope.Rating);
    }
}
