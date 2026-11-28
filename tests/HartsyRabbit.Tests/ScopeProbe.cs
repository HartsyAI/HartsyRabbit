using HartsyRabbit.Core;

namespace HartsyRabbit.Tests;

public sealed class ScopeProbeMessage
{
    public string Text { get; set; } = string.Empty;
}

/// <summary>Scoped service: its Id shows which DI scope resolved the handler, and Disposed shows that scope was disposed.</summary>
public sealed class ScopeMarker : IDisposable
{
    public Guid Id { get; } = Guid.NewGuid();
    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
}

/// <summary>Singleton that records one entry per handled message: which handler instance and which scope ran it.</summary>
public sealed class ProbeLog
{
    private readonly object _lock = new();
    private readonly List<ProbeEntry> _entries = new();

    public void Record(Guid handlerInstance, ScopeMarker marker)
    {
        lock (_lock)
        {
            _entries.Add(new ProbeEntry(handlerInstance, marker.Id, marker));
        }
    }

    public IReadOnlyList<ProbeEntry> Entries
    {
        get
        {
            lock (_lock)
            {
                return _entries.ToList();
            }
        }
    }
}

public sealed record ProbeEntry(Guid HandlerInstance, Guid ScopeId, ScopeMarker Marker);

public sealed class ScopeProbeHandler : ITypeSafeMessageHandler<ScopeProbeMessage>
{
    private readonly ProbeLog _log;
    private readonly ScopeMarker _marker;

    public ScopeProbeHandler(ProbeLog log, ScopeMarker marker)
    {
        _log = log;
        _marker = marker;
    }

    public Guid InstanceId { get; } = Guid.NewGuid();

    public Task<MessageHandlerResult> HandleAsync(GenericMessageEnvelope<ScopeProbeMessage> envelope, CancellationToken cancellationToken)
    {
        _log.Record(InstanceId, _marker);
        return Task.FromResult(MessageHandlerResult.Success());
    }

    public bool CanHandle(string messageType, int version) => messageType == nameof(ScopeProbeMessage);
}
