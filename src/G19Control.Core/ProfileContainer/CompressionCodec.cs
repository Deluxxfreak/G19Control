using System.Buffers;
using System.IO.Compression;

namespace G19Control.Core.ProfileContainer;

/// <summary>Brotli from the BCL only; no package reference is needed for v1.</summary>
public static class CompressionCodec
{
    public static byte[] Compress(ReadOnlySpan<byte> data, byte compressionId)
    {
        if (compressionId == ContainerConstants.CompressionNone)
            return data.ToArray();

        if (compressionId != ContainerConstants.CompressionBrotli)
            throw new ArgumentException("Unsupported compression id: " + compressionId, nameof(compressionId));

        var buffer = new byte[BrotliEncoder.GetMaxCompressedLength(data.Length)];
        if (!BrotliEncoder.TryCompress(
                data, buffer, out var written,
                ContainerConstants.BrotliQuality, ContainerConstants.BrotliWindow))
        {
            throw new InvalidOperationException("Brotli compression failed");
        }

        return buffer[..written];
    }

    public static bool TryDecompress(
        ReadOnlySpan<byte> stored,
        byte compressionId,
        int expectedSize,
        int upperBound,
        out byte[] result,
        out string? error)
    {
        result = [];
        if (!ContainerConstants.IsValidCompression(compressionId))
        {
            error = "Unsupported compression id: " + compressionId;
            return false;
        }

        if (expectedSize < 0 || expectedSize > upperBound)
        {
            error = $"Uncompressed size {expectedSize} exceeds the limit of {upperBound}";
            return false;
        }

        if (compressionId == ContainerConstants.CompressionNone)
        {
            if (stored.Length != expectedSize)
            {
                error = $"Stored size {stored.Length} does not match uncompressed size {expectedSize}";
                return false;
            }

            result = stored.ToArray();
            error = null;
            return true;
        }

        var destination = new byte[expectedSize];
        var decoder = new BrotliDecoder();
        var status = decoder.Decompress(stored, destination, out var consumed, out var written);

        if (status != OperationStatus.Done || consumed != stored.Length || written != expectedSize)
        {
            error = status == OperationStatus.DestinationTooSmall
                ? "Decompressed data is longer than UncompressedSize"
                : "Brotli data is invalid, truncated, or has the wrong length";
            return false;
        }

        result = destination;
        error = null;
        return true;
    }
}
