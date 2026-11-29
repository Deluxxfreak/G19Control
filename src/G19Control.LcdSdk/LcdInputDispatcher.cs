using G19Control.Localization;
using System.Threading.Channels;

namespace G19Control.LcdSdk;

/// <summary>
/// Host-owned fan-out of <see cref="LcdInputSnapshot"/> batches to plugin receivers. Each plugin
/// gets its own bounded queue and worker thread, so a slow or throwing receiver cannot block the
/// device reader, the UI thread or any other plugin. Only the owner of the active page receives
/// ordinary input batches; a page change sends an empty deactivation/activation snapshot.
/// </summary>
public sealed class LcdInputDispatcher : IDisposable
{
    private sealed class Registration
    {
        public required object Owner { get; init; }

        public required ILcdInputReceiver Receiver { get; init; }

        public required Channel<LcdInputSnapshot> Queue { get; init; }

        public required Thread Worker { get; init; }

        public int Pending;

        public int Failures;

        public bool Disabled;
    }

    private readonly object _gate = new();
    private readonly Dictionary<object, Registration> _byOwner =
        new(ReferenceEqualityComparer.Instance);

    private object? _activeOwner;
    private bool _disposed;

    /// <summary>Creates a dispatcher with safe defaults for pending batches and failures.</summary>
    public LcdInputDispatcher(int maxPendingBatches = 256, int maxReceiverFailures = 3)
    {
        if (maxPendingBatches < 1)
            throw new ArgumentOutOfRangeException(nameof(maxPendingBatches));
        if (maxReceiverFailures < 1)
            throw new ArgumentOutOfRangeException(nameof(maxReceiverFailures));

        MaxPendingBatches = maxPendingBatches;
        MaxReceiverFailures = maxReceiverFailures;
    }

    /// <summary>Queue length at which a stalled receiver is disabled instead of growing forever.</summary>
    public int MaxPendingBatches { get; }

    /// <summary>Consecutive handler exceptions after which a receiver is disabled.</summary>
    public int MaxReceiverFailures { get; }

    /// <summary>Diagnostic sink for disabled receivers and handler exceptions.</summary>
    public Action<string>? Error { get; set; }

    /// <summary>Number of receivers that are still eligible for delivery.</summary>
    public int RegisteredCount
    {
        get
        {
            lock (_gate)
                return _byOwner.Values.Count(r => !r.Disabled);
        }
    }

    /// <summary>Registers a receiver. Calling again for the same owner replaces the receiver.</summary>
    public void Register(object owner, ILcdInputReceiver receiver)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(receiver);

        Unregister(owner);

        var queue = Channel.CreateUnbounded<LcdInputSnapshot>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

        Registration? registration = null;
        registration = new Registration
        {
            Owner = owner,
            Receiver = receiver,
            Queue = queue,
            Worker = new Thread(() => Run(registration!))
            {
                IsBackground = true,
                Name = $"lcd-input-{receiver.GetType().Name}",
            },
        };

        bool wasActive;
        lock (_gate)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(LcdInputDispatcher));

            _byOwner[owner] = registration;
            wasActive = ReferenceEquals(_activeOwner, owner);
        }

        registration.Worker.Start();

        // A receiver that registers after its owner was already selected must still learn that it
        // is the active page. Otherwise it stays silent until the owner is changed away and back.
        if (wasActive)
            Enqueue(registration, new LcdInputSnapshot { IsActivePage = true });
    }

    /// <summary>Removes every receiver registered for <paramref name="owner"/>.</summary>
    public void Unregister(object owner)
    {
        Registration? registration;
        lock (_gate)
        {
            if (!_byOwner.Remove(owner, out registration))
                return;
        }

        Stop(registration);
    }

    /// <summary>
    /// Selects the plugin page that receives input. Passing <see langword="null"/> means no plugin
    /// page is visible (built-in screen, mirror, applet, ...).
    /// </summary>
    public void SetActiveOwner(object? owner, LcdInputSnapshot? current = null)
    {
        Registration? previous = null;
        Registration? next = null;

        lock (_gate)
        {
            if (_disposed)
                return;
            if (ReferenceEquals(_activeOwner, owner))
                return;

            if (_activeOwner is not null)
                _byOwner.TryGetValue(_activeOwner, out previous);
            if (owner is not null)
                _byOwner.TryGetValue(owner, out next);

            _activeOwner = owner;
        }

        var notification = current ?? new LcdInputSnapshot();
        if (previous is not null)
            Enqueue(previous, notification with { Events = [], IsActivePage = false });
        if (next is not null)
            Enqueue(next, notification with { Events = [], IsActivePage = true });
    }

    /// <summary>Publishes one batch to the active receiver. Never blocks on plugin code.</summary>
    public void Publish(LcdInputSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        Registration? active;
        lock (_gate)
        {
            if (_disposed || _activeOwner is null)
                return;
            if (!_byOwner.TryGetValue(_activeOwner, out active) || active.Disabled)
                return;
        }

        Enqueue(active, snapshot with { IsActivePage = true });
    }

    private void Enqueue(Registration registration, LcdInputSnapshot snapshot)
    {
        if (!registration.Queue.Writer.TryWrite(snapshot))
            return;

        if (Interlocked.Increment(ref registration.Pending) <= MaxPendingBatches)
            return;

        Disable(registration, Translator.TFormat($"Empfänger {registration.Receiver.GetType().Name} blockiert ")
            + Translator.TFormat($"(> {MaxPendingBatches} ausstehende Eingaben); Zustellung deaktiviert."));
    }

    private void Run(Registration registration)
    {
        var reader = registration.Queue.Reader;

        while (true)
        {
            LcdInputSnapshot snapshot;
            try
            {
                if (!reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                    return;
                if (!reader.TryRead(out snapshot!))
                    continue;
            }
            catch (ChannelClosedException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            Interlocked.Decrement(ref registration.Pending);

            try
            {
                registration.Receiver.OnInput(snapshot);
                registration.Failures = 0;
            }
            catch (Exception ex)
            {
                registration.Failures++;
                Report(Translator.TFormat($"Eingabeempfänger {registration.Receiver.GetType().Name}: {ex.Message}"));

                if (registration.Failures >= MaxReceiverFailures)
                {
                    Disable(registration, Translator.TFormat($"Empfänger {registration.Receiver.GetType().Name} nach ")
                        + Translator.TFormat($"{registration.Failures} Ausnahmen deaktiviert."));
                    return;
                }
            }
        }
    }

    private void Disable(Registration registration, string message)
    {
        lock (_gate)
        {
            if (registration.Disabled)
                return;

            registration.Disabled = true;
            if (_byOwner.TryGetValue(registration.Owner, out var current)
                && ReferenceEquals(current, registration))
            {
                _byOwner.Remove(registration.Owner);
                if (ReferenceEquals(_activeOwner, registration.Owner))
                    _activeOwner = null;
            }
        }

        Report(message);
        Stop(registration);
    }

    private static void Stop(Registration registration)
    {
        registration.Queue.Writer.TryComplete();

        while (registration.Queue.Reader.TryRead(out _))
            Interlocked.Decrement(ref registration.Pending);

        if (registration.Worker.ThreadState == ThreadState.Unstarted)
            return;
        if (Environment.CurrentManagedThreadId == registration.Worker.ManagedThreadId)
            return;

        try
        {
            registration.Worker.Join(TimeSpan.FromMilliseconds(250));
        }
        catch (Exception)
        {
            // A receiver may block forever in its own thread. The process must still be able to
            // shut down; worker threads are background threads and die with the process.
        }
    }

    private void Report(string message)
    {
        Action<string>? sink;
        lock (_gate)
            sink = Error;

        try
        {
            sink?.Invoke(message);
        }
        catch (Exception)
        {
            // A broken diagnostic sink must not break input delivery.
        }
    }

    public void Dispose()
    {
        List<Registration> registrations;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _activeOwner = null;
            registrations = [.. _byOwner.Values];
            _byOwner.Clear();
        }

        foreach (var registration in registrations)
            Stop(registration);
    }
}
