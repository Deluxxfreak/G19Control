using System;
using System.Collections.Generic;
using System.Linq;

namespace G19Control.Core.Plugins.Python;

/// <summary>
/// Owns the host-side decoder handles of active Python video clips. Every clip has exactly one
/// handle; stopping, replacing, clearing or disposing the owner releases it once. Geometry-only
/// updates reuse the handle so a moving rectangle does not restart the decoder.
/// </summary>
/// <remarks>
/// The transport layer only knows clips and ids, so this class is deliberately independent of WPF
/// and can be checked headlessly with a counting handle in <c>g19macro pluginapitest</c>.
/// </remarks>
/// <typeparam name="THandle">Host resource created per clip, e.g. a video decoder handle.</typeparam>
public sealed class PythonVideoLifetime<THandle> : IDisposable where THandle : class
{
    private readonly object _gate = new();
    private readonly Func<PythonVideoClip, THandle> _open;
    private readonly Action<THandle> _release;
    private readonly SortedDictionary<int, OwnedClip> _clips = [];

    public PythonVideoLifetime(Func<PythonVideoClip, THandle> open, Action<THandle> release)
    {
        _open = open ?? throw new ArgumentNullException(nameof(open));
        _release = release ?? throw new ArgumentNullException(nameof(release));
    }

    /// <summary>Number of clips with a live handle.</summary>
    public int Count
    {
        get { lock (_gate) return _clips.Count; }
    }

    /// <summary>Applies an additive <c>video</c> or <c>video_stop</c> request.</summary>
    public void Apply(PythonVideoRequest request)
    {
        List<THandle>? released = null;

        lock (_gate)
        {
            if (!request.Add)
            {
                released = TakeLocked(request.Id);
            }
            else if (request.Clip is { } clip)
            {
                if (_clips.TryGetValue(clip.Id, out var existing))
                {
                    if (existing.Clip.SameSource(clip))
                    {
                        // Same file and loop flag: only the rectangle changed, keep the decoder.
                        _clips[clip.Id] = existing with { Clip = clip };
                    }
                    else if (TryOpen(clip, out var replacement))
                    {
                        // A new source needs a new handle. Release the old one after the lock,
                        // because Dispose may wait for a decoder thread to finish.
                        (released ??= []).Add(existing.Handle);
                        _clips[clip.Id] = new OwnedClip(clip, replacement);
                    }
                }
                else if (TryOpen(clip, out var opened))
                {
                    _clips.Add(clip.Id, new OwnedClip(clip, opened));
                }
            }
        }

        Release(released);
    }

    /// <summary>Snapshot for the render thread; the handles may be released right afterwards.</summary>
    public (PythonVideoClip Clip, THandle Handle)[] Snapshot()
    {
        lock (_gate)
            return [.. _clips.Values.Select(owned => (owned.Clip, owned.Handle))];
    }

    /// <summary>Releases every handle, e.g. when the page is unloaded.</summary>
    public void Clear()
    {
        List<THandle> handles;
        lock (_gate)
        {
            handles = [.. _clips.Values.Select(owned => owned.Handle)];
            _clips.Clear();
        }

        Release(handles);
    }

    public void Dispose() => Clear();

    private List<THandle>? TakeLocked(int id)
    {
        if (id == 0)
        {
            if (_clips.Count == 0)
                return null;

            List<THandle> all = [.. _clips.Values.Select(owned => owned.Handle)];
            _clips.Clear();
            return all;
        }

        if (!_clips.Remove(id, out var owned))
            return null;

        return new List<THandle> { owned.Handle };
    }

    private bool TryOpen(PythonVideoClip clip, out THandle handle)
    {
        try
        {
            handle = _open(clip);
            return true;
        }
        catch
        {
            // An unusable file must not take down the protocol reader or leave half an entry.
            handle = null!;
            return false;
        }
    }

    private void Release(List<THandle>? handles)
    {
        if (handles is null)
            return;

        foreach (var handle in handles)
        {
            try
            {
                _release(handle);
            }
            catch
            {
                // A broken decoder must not block the protocol reader or page unload.
            }
        }
    }

    private sealed record OwnedClip(PythonVideoClip Clip, THandle Handle);
}
