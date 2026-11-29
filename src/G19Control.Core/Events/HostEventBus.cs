using System.Threading.Channels;

namespace G19Control.Core.Events;

/// <summary>
/// Host-owned fan-out bus. Publishers only enqueue a snapshot; subscribers run on one background
/// worker, so a slow receiver never blocks input, rendering or an applet frame callback.
/// </summary>
public sealed class HostEventBus : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<object, Action<LcdHostEvent>> _subscribers =
        new(ReferenceEqualityComparer.Instance);
    private readonly Channel<LcdHostEvent> _queue = Channel.CreateBounded<LcdHostEvent>(
        new BoundedChannelOptions(512)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
    private readonly Task _worker;
    private Action<string>? _error;
    private bool _disposed;
    private int _dropped;

    public HostEventBus() => _worker = Task.Run(RunAsync);

    /// <summary>Reports subscriber failures without changing event delivery to other receivers.</summary>
    public Action<string>? Error
    {
        get => Volatile.Read(ref _error);
        set => Volatile.Write(ref _error, value);
    }

    public int SubscriberCount
    {
        get { lock (_gate) return _subscribers.Count; }
    }

    public int DroppedCount => Volatile.Read(ref _dropped);

    /// <summary>Registers one handler per owner. Use the same owner on unsubscribe.</summary>
    public void Subscribe(object owner, Action<LcdHostEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(handler);

        lock (_gate)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(HostEventBus));
            _subscribers[owner] = handler;
        }
    }

    public void Unsubscribe(object owner)
    {
        lock (_gate)
            _subscribers.Remove(owner);
    }

    /// <summary>Enqueues an event. The call never runs receiver code on the publisher thread.</summary>
    public void Publish(LcdHostEvent evt)
    {
        if (!_queue.Writer.TryWrite(evt))
            Interlocked.Increment(ref _dropped);
    }

    private async Task RunAsync()
    {
        await foreach (var evt in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            KeyValuePair<object, Action<LcdHostEvent>>[] receivers;
            lock (_gate)
                receivers = [.. _subscribers];

            foreach (var (owner, handler) in receivers)
            {
                try
                {
                    handler(evt);
                }
                catch (Exception ex)
                {
                    Report($"{owner.GetType().Name}: {ex.Message}");
                }
            }
        }
    }

    private void Report(string message)
    {
        var report = Error;
        if (report is null)
            return;

        try
        {
            report(message);
        }
        catch (Exception)
        {
            // A broken error sink must never kill the event worker.
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _subscribers.Clear();
        }

        _queue.Writer.TryComplete();
        try
        {
            _worker.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch (AggregateException)
        {
            // Shutdown must stay best-effort; the worker isolates receiver exceptions itself.
        }
    }
}
