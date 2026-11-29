using G19Control.Localization;
namespace G19Control.Core.Plugins.Python;

/// <summary>
/// Binary framing between the host and a Python plugin. Every message is one type byte, a
/// little-endian 32-bit payload length and the payload itself. stdout carries frames and JSON
/// status; stdin carries host commands.
/// </summary>
public static class PythonFrameProtocol
{
    public const int Width = 320;
    public const int Height = 240;
    public const int FrameByteCount = Width * Height * 4;

    public const byte Frame = (byte)'F';
    public const byte Json = (byte)'J';
    public const byte Input = (byte)'I';
    public const byte Host = (byte)'H';
    public const byte Audio = (byte)'A';
    public const byte Shutdown = (byte)'S';

    /// <summary>Upper bound for one payload; protects the host against a broken child process.</summary>
    public const int MaxPayload = 4 * 1024 * 1024;

    public static byte[] Build(byte type, byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Length > MaxPayload)
            throw new ArgumentException(Translator.T("Nachricht zu groß."), nameof(payload));

        var message = new byte[5 + payload.Length];
        message[0] = type;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(1), payload.Length);
        payload.CopyTo(message, 5);
        return message;
    }

    /// <summary>Reads one message. Returns false on a clean end of stream.</summary>
    public static bool TryRead(Stream stream, out byte type, out byte[] payload)
    {
        type = 0;
        payload = [];

        var header = new byte[5];
        if (!ReadExactly(stream, header))
            return false;

        type = header[0];
        var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
        if (length < 0 || length > MaxPayload)
            throw new InvalidDataException(Translator.TFormat($"Ungültige Python-Nachrichtenlänge: {length}"));

        payload = new byte[length];
        if (!ReadExactly(stream, payload))
            throw new EndOfStreamException(Translator.T("Python-Nachricht unvollständig."));

        return true;
    }

    private static bool ReadExactly(Stream stream, byte[] buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer, offset, buffer.Length - offset);
            if (read == 0)
                return offset == 0 ? false : throw new EndOfStreamException("Python-Nachricht abgeschnitten.");

            offset += read;
        }

        return true;
    }
}
