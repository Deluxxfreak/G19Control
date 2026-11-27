using G19Control.Core.Keys;

namespace G19Control.App.Input;

/// <summary>
/// Swallows the virtual F1-F12 key that the G19 keyboard collection sends in parallel with a
/// G-key press, but only when the active profile binds a macro to that G-key. An ordinary F key
/// is not armed at all and therefore passes through unchanged.
/// </summary>
/// <remarks>
/// Measured 2026-11-19: the HID vendor report for G11/G12 arrives about 16 ms before the F11/F12
/// key event on <c>C229 MI_01</c>, and the G-key release about 8 ms before the F-key release.
/// Both events carry the same virtual key, scan code and flags as a normal F key, so the device
/// cannot be identified in the low-level hook. The short correlation window is the only
/// discriminator. Injected keys are never swallowed, so a macro may still send F keys itself.
/// </remarks>
internal sealed class GKeyFunctionKeyGuard
{
    // The G report arrives first; the F key follows within ~16 ms. Keep enough room for a busy UI
    // thread, but refresh while the G key is held so its auto-repeat cannot leak through either.
    private const long HoldTimeoutMs = 2000;
    private const long ReleaseTimeoutMs = 150;

    private readonly object _gate = new();
    private readonly Dictionary<int, PendingKey> _pending = [];
    private readonly Func<int, bool> _shouldSuppress;

    public GKeyFunctionKeyGuard(Func<int, bool> shouldSuppress) => _shouldSuppress = shouldSuppress;

    /// <summary>Armed by the G-key report before the parallel F-key event reaches the hook.</summary>
    public void Arm(G19Key key)
    {
        var virtualKey = G19KeyMap.ToFunctionKeyVirtualKey(key);
        if (virtualKey == 0)
            return;

        lock (_gate)
        {
            _pending[virtualKey] = new PendingKey
            {
                Deadline = Environment.TickCount64 + HoldTimeoutMs,
                GKeyHeld = true,
            };
        }
    }

    /// <summary>
    /// Called on G-key release. The F-key release follows a few milliseconds later and must be
    /// swallowed as well, otherwise the focused application sees a key-down without a key-up.
    /// </summary>
    public void Release(G19Key key)
    {
        var virtualKey = G19KeyMap.ToFunctionKeyVirtualKey(key);
        if (virtualKey == 0)
            return;

        lock (_gate)
        {
            if (!_pending.TryGetValue(virtualKey, out var pending))
                return;

            pending.GKeyHeld = false;
            var releaseDeadline = Environment.TickCount64 + ReleaseTimeoutMs;
            if (releaseDeadline > pending.Deadline)
                pending.Deadline = releaseDeadline;
        }
    }

    /// <summary>True when this event belongs to an armed G-key and must not reach applications.</summary>
    public bool ShouldSwallow(KeyboardHookKeyEvent key)
    {
        // Macro playback uses SendInput; those F keys are deliberate and must stay untouched.
        if (key.IsInjected)
            return false;

        lock (_gate)
        {
            if (!_pending.TryGetValue(key.VirtualKey, out var pending))
                return false;

            var now = Environment.TickCount64;
            if (now > pending.Deadline)
            {
                _pending.Remove(key.VirtualKey);
                return false;
            }

            bool suppress;
            try
            {
                suppress = _shouldSuppress(key.VirtualKey);
            }
            catch
            {
                // A hook callback must never throw into the input stack.
                suppress = false;
            }

            if (!suppress)
            {
                _pending.Remove(key.VirtualKey);
                return false;
            }

            if (!key.IsDown)
            {
                // Never swallow a key-up on its own: if the key-down passed through, swallowing
                // the release would leave the key stuck in the focused application.
                var swallow = pending.DownSwallowed;
                _pending.Remove(key.VirtualKey);
                return swallow;
            }

            pending.DownSwallowed = true;

            if (pending.GKeyHeld)
                pending.Deadline = now + HoldTimeoutMs;

            return true;
        }
    }

    private sealed class PendingKey
    {
        public long Deadline;
        public bool GKeyHeld;
        public bool DownSwallowed;
    }
}
