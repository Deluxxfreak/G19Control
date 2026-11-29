namespace G19Control.Core.Lcd;

/// <summary>
/// Common surface of the LCD writers: the direct LGPBTDD/libusbK frame pumps and the LGS SDK
/// client. Producers only need <see cref="Submit(LcdFrame)"/>; the owner handles connection
/// loss and disposal.
/// </summary>
public interface ILcdOutput : IDisposable
{
    /// <summary>Transfer counters of the writer.</summary>
    LcdDisplayStats Stats { get; }

    /// <summary>Last transfer error, or null after a successful frame.</summary>
    string? LastError { get; }

    /// <summary>True once <see cref="Lost"/> has been raised without a later success.</summary>
    bool IsLost { get; }

    /// <summary>Raised after several consecutive failed frame transfers.</summary>
    event Action<ILcdOutput>? Lost;

    /// <summary>Queues a frame. Returns false when an identical frame is already pending.</summary>
    bool Submit(LcdFrame frame);

    /// <summary>Queues a complete raw LCD frame.</summary>
    bool Submit(ReadOnlySpan<byte> frame);
}
