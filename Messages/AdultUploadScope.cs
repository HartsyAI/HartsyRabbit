namespace HartsyRabbit.Messages;

/// <summary>The content scope is independent of the service that publishes an upload event.</summary>
public sealed record AdultUploadScope(string Site, string Rating)
{
    public const string Hawtsy = "hawtsy";

    public bool IsValid() => Site == Hawtsy && Rating is "suggestive" or "explicit";
}

public interface IScopedUpload
{
    AdultUploadScope? AdultScope { get; }
}
