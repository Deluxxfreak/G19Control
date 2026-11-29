using G19Control.Localization;
using System;
using System.Collections.Generic;
using System.Linq;

namespace G19Control.Core.Capture;

/// <summary>
/// Small least-recently-used container for host-owned resources such as decoded images and video
/// decoders. A caller that invents new keys cannot grow it without bound: the oldest entry is
/// released when the capacity is reached. WPF-independent so the policy can be checked headlessly.
/// </summary>
/// <typeparam name="TValue">Disposable resource kept per key.</typeparam>
public sealed class BoundedResourceCache<TValue> : IDisposable where TValue : class, IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Slot> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _recent = new();

    public BoundedResourceCache(int capacity)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity), Translator.T("Die Kapazität muss positiv sein."));

        Capacity = capacity;
    }

    public int Capacity { get; }

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    /// <summary>
    /// Returns the live value for a key. A stale value is replaced; an overfull cache releases
    /// the least recently used value. Successful lookups count as use and protect active entries.
    /// </summary>
    public TValue Get(string key, Func<TValue> factory, Func<TValue, bool>? isValid = null)
    {
        TValue value;
        List<TValue>? released = null;

        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                if (isValid is null || isValid(existing.Value))
                {
                    Touch(existing.Node);
                    return existing.Value;
                }

                RemoveLocked(key, existing, ref released);
            }

            value = factory() ?? throw new InvalidOperationException(Translator.T("Der Cache-Eintrag ist null."));
            _entries[key] = new Slot(value, _recent.AddFirst(key));

            while (_entries.Count > Capacity && _recent.Last is { } oldest)
                RemoveLocked(oldest.Value, _entries[oldest.Value], ref released);
        }

        Release(released);
        return value;
    }

    /// <summary>Releases every value, e.g. when a layout or plugin is reloaded.</summary>
    public void Clear()
    {
        List<TValue> values;
        lock (_gate)
        {
            values = [.. _entries.Values.Select(slot => slot.Value)];
            _entries.Clear();
            _recent.Clear();
        }

        Release(values);
    }

    public void Dispose() => Clear();

    private void Touch(LinkedListNode<string> node)
    {
        if (node.List != _recent)
            return;

        _recent.Remove(node);
        _recent.AddFirst(node);
    }

    private void RemoveLocked(string key, Slot slot, ref List<TValue>? released)
    {
        // Another caller may have replaced this key while we were waiting for the gate.
        if (!_entries.TryGetValue(key, out var current) || !ReferenceEquals(current.Value, slot.Value))
            return;

        _entries.Remove(key);
        _recent.Remove(slot.Node);
        (released ??= []).Add(slot.Value);
    }

    private static void Release(List<TValue>? values)
    {
        if (values is null)
            return;

        foreach (var value in values)
        {
            try
            {
                value.Dispose();
            }
            catch
            {
                // A broken decoder must not block the renderer or the protocol reader.
            }
        }
    }

    private sealed record Slot(TValue Value, LinkedListNode<string> Node);
}
