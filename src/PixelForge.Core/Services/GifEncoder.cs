using System.Buffers;
using PixelForge.Core.Models;

namespace PixelForge.Core.Services;

/// <summary>
/// High-performance, zero-external-dependency GIF89a multi-frame animated encoder in pure C#.
/// Supports per-frame durations, transparency keys, Netscape 2.0 loop extension, and adaptive palette quantization.
/// </summary>
public static class GifEncoder
{
    /// <summary>
    /// Encodes a sequence of pixel frames into an animated GIF89a stream.
    /// </summary>
    /// <param name="frames">Collection of animation frames with pixel data, dimensions, and duration in milliseconds.</param>
    /// <param name="outputStream">Destination stream to write GIF data to.</param>
    /// <param name="scale">Integer scaling multiplier applied to frames (nearest-neighbor).</param>
    /// <param name="cancellationToken">Cancellation token to abort the encoding process.</param>
    public static async Task EncodeAsync(
        IEnumerable<(PixelColor[] pixels, int width, int height, int durationMs)> frames,
        Stream outputStream,
        int scale = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(outputStream);

        if (scale < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be >= 1.");
        }

        var frameList = frames as IReadOnlyList<(PixelColor[] pixels, int width, int height, int durationMs)>
            ?? new List<(PixelColor[] pixels, int width, int height, int durationMs)>(frames);

        if (frameList.Count == 0)
        {
            throw new ArgumentException("At least one frame must be provided.", nameof(frames));
        }

        int baseWidth = frameList[0].width;
        int baseHeight = frameList[0].height;

        if (baseWidth <= 0 || baseHeight <= 0)
        {
            throw new ArgumentException("Frame dimensions must be positive.", nameof(frames));
        }

        long scaledWidthLong = (long)baseWidth * scale;
        long scaledHeightLong = (long)baseHeight * scale;
        if (scaledWidthLong > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(scale),
                $"Scaled GIF width ({scaledWidthLong}) exceeds maximum of {ushort.MaxValue}.");
        }
        if (scaledHeightLong > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(scale),
                $"Scaled GIF height ({scaledHeightLong}) exceeds maximum of {ushort.MaxValue}.");
        }

        int scaledWidth = (int)scaledWidthLong;
        int scaledHeight = (int)scaledHeightLong;
        int nativePixelCount = checked(baseWidth * baseHeight);
        int scaledPixelCount = checked(scaledWidth * scaledHeight);

        for (int i = 0; i < frameList.Count; i++)
        {
            var frame = frameList[i];
            if (frame.width != baseWidth || frame.height != baseHeight)
            {
                throw new ArgumentException("All animation frames must share the same canvas dimensions.", nameof(frames));
            }

            if (frame.pixels == null || frame.pixels.Length != nativePixelCount)
            {
                throw new ArgumentException("Frame pixel buffer is null or does not match frame dimensions.", nameof(frames));
            }
        }

        using var memoryStream = new MemoryStream();

        // 1. Header: GIF89a (6 bytes)
        memoryStream.Write("GIF89a"u8);

        // 2. Logical Screen Descriptor (7 bytes)
        WriteUInt16(memoryStream, (ushort)scaledWidth);
        WriteUInt16(memoryStream, (ushort)scaledHeight);
        memoryStream.WriteByte(0x70); // No Global Color Table, 8-bit color resolution
        memoryStream.WriteByte(0x00); // Background Color Index
        memoryStream.WriteByte(0x00); // Pixel Aspect Ratio

        // 3. Netscape 2.0 Application Extension Block (Loop indefinitely)
        memoryStream.WriteByte(0x21);
        memoryStream.WriteByte(0xFF);
        memoryStream.WriteByte(0x0B);
        memoryStream.Write("NETSCAPE2.0"u8);
        memoryStream.WriteByte(0x03);
        memoryStream.WriteByte(0x01);
        WriteUInt16(memoryStream, 0);
        memoryStream.WriteByte(0x00);

        byte[] colorTableBuffer = ArrayPool<byte>.Shared.Rent(256 * 3);
        byte[] nativeIndexedBuffer = ArrayPool<byte>.Shared.Rent(nativePixelCount);
        byte[]? scaledIndexedBuffer = scale > 1 ? ArrayPool<byte>.Shared.Rent(scaledPixelCount) : null;

        try
        {
            // 4. Encode each frame
            for (int frameIdx = 0; frameIdx < frameList.Count; frameIdx++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var frame = frameList[frameIdx];

                // Quantize at native resolution before scaling palette indices
                var (colorTablePower, colorTableLength, transparentIndex, hasTransparency) =
                    QuantizeAndIndexFrame(frame.pixels, nativePixelCount, colorTableBuffer, nativeIndexedBuffer);

                byte[] outputIndexedBuffer;
                if (scale > 1)
                {
                    ScaleIndices(nativeIndexedBuffer, baseWidth, baseHeight, scale, scaledIndexedBuffer!);
                    outputIndexedBuffer = scaledIndexedBuffer!;
                }
                else
                {
                    outputIndexedBuffer = nativeIndexedBuffer;
                }

                // 4.1 Graphic Control Extension (8 bytes)
                memoryStream.WriteByte(0x21);
                memoryStream.WriteByte(0xF9);
                memoryStream.WriteByte(0x04);

                byte gcePacked = (byte)((2 << 2) | (hasTransparency ? 1 : 0));
                memoryStream.WriteByte(gcePacked);

                // Clamp delay time in 1/100ths of a second to [1, ushort.MaxValue]
                ushort delayCs = ClampDelayCentiseconds(frame.durationMs);
                WriteUInt16(memoryStream, delayCs);

                memoryStream.WriteByte(hasTransparency ? (byte)transparentIndex : (byte)0);
                memoryStream.WriteByte(0x00);

                // 4.2 Image Descriptor (10 bytes)
                memoryStream.WriteByte(0x2C);
                WriteUInt16(memoryStream, 0);
                WriteUInt16(memoryStream, 0);
                WriteUInt16(memoryStream, (ushort)scaledWidth);
                WriteUInt16(memoryStream, (ushort)scaledHeight);

                byte idPacked = (byte)(0x80 | (colorTablePower & 0x07));
                memoryStream.WriteByte(idPacked);

                // 4.3 Local Color Table
                memoryStream.Write(colorTableBuffer, 0, colorTableLength);

                // 4.4 Image Data (LZW compressed)
                WriteLzwImageData(memoryStream, outputIndexedBuffer, scaledPixelCount, colorTablePower);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(colorTableBuffer);
            ArrayPool<byte>.Shared.Return(nativeIndexedBuffer);
            if (scaledIndexedBuffer != null)
            {
                ArrayPool<byte>.Shared.Return(scaledIndexedBuffer);
            }
        }

        // 5. GIF Trailer
        memoryStream.WriteByte(0x3B);

        // 6. Write out to destination stream
        memoryStream.Position = 0;
        await memoryStream.CopyToAsync(outputStream, cancellationToken).ConfigureAwait(false);
        await outputStream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static ushort ClampDelayCentiseconds(int durationMs)
    {
        if (durationMs <= 10)
        {
            return 1;
        }

        int centiseconds = durationMs / 10;
        return (ushort)Math.Clamp(centiseconds, 1, ushort.MaxValue);
    }

    private static (int colorTablePower, int colorTableLength, int transparentIndex, bool hasTransparency)
        QuantizeAndIndexFrame(PixelColor[] pixels, int pixelCount, byte[] colorTable, byte[] indexedPixels)
    {
        bool hasTransparency = false;
        var colorCounts = new Dictionary<uint, int>();

        for (int i = 0; i < pixelCount; i++)
        {
            var p = pixels[i];
            if (p.A < 128)
            {
                hasTransparency = true;
            }
            else
            {
                uint rgb = ((uint)p.R << 16) | ((uint)p.G << 8) | p.B;
                colorCounts[rgb] = colorCounts.TryGetValue(rgb, out int count) ? count + 1 : 1;
            }
        }

        int maxOpaque = hasTransparency ? 255 : 256;
        int transparentIndex = hasTransparency ? 0 : -1;
        var colorToIndex = new Dictionary<uint, byte>(colorCounts.Count);

        List<uint> paletteRgbList;

        if (colorCounts.Count <= maxOpaque)
        {
            paletteRgbList = new List<uint>(colorCounts.Count);
            int idx = 0;
            foreach (var key in colorCounts.Keys)
            {
                paletteRgbList.Add(key);
                byte index = (byte)(hasTransparency ? idx + 1 : idx);
                colorToIndex[key] = index;
                idx++;
            }
        }
        else
        {
            // Popularity quantization without LINQ: select top maxOpaque most frequent colors
            var sortedEntries = new List<KeyValuePair<uint, int>>(colorCounts.Count);
            foreach (var kv in colorCounts)
            {
                sortedEntries.Add(kv);
            }
            sortedEntries.Sort(static (a, b) => b.Value.CompareTo(a.Value));

            paletteRgbList = new List<uint>(maxOpaque);
            for (int i = 0; i < maxOpaque; i++)
            {
                uint rgb = sortedEntries[i].Key;
                paletteRgbList.Add(rgb);
                byte index = (byte)(hasTransparency ? i + 1 : i);
                colorToIndex[rgb] = index;
            }

            // Map remaining colors to nearest neighbor by weighted Euclidean distance
            for (int i = maxOpaque; i < sortedEntries.Count; i++)
            {
                uint color = sortedEntries[i].Key;
                int bestDistance = int.MaxValue;
                byte bestIndex = (byte)(hasTransparency ? 1 : 0);

                for (int pIdx = 0; pIdx < paletteRgbList.Count; pIdx++)
                {
                    int dist = CalculateColorDistance(color, paletteRgbList[pIdx]);
                    if (dist < bestDistance)
                    {
                        bestDistance = dist;
                        bestIndex = (byte)(hasTransparency ? pIdx + 1 : pIdx);
                    }
                }

                colorToIndex[color] = bestIndex;
            }
        }

        int totalEntries = (hasTransparency ? 1 : 0) + paletteRgbList.Count;
        totalEntries = Math.Max(2, totalEntries); // GIF spec requires minimum 2 entries

        // Find smallest power N where 2^(N+1) >= totalEntries
        int power = 0;
        while ((1 << (power + 1)) < totalEntries && power < 7)
        {
            power++;
        }

        int tableCapacity = 1 << (power + 1);
        int colorTableLength = tableCapacity * 3;
        Array.Clear(colorTable, 0, colorTableLength);

        if (hasTransparency)
        {
            for (int i = 0; i < paletteRgbList.Count; i++)
            {
                uint rgb = paletteRgbList[i];
                int offset = (i + 1) * 3;
                colorTable[offset] = (byte)((rgb >> 16) & 0xFF);
                colorTable[offset + 1] = (byte)((rgb >> 8) & 0xFF);
                colorTable[offset + 2] = (byte)(rgb & 0xFF);
            }
        }
        else
        {
            for (int i = 0; i < paletteRgbList.Count; i++)
            {
                uint rgb = paletteRgbList[i];
                int offset = i * 3;
                colorTable[offset] = (byte)((rgb >> 16) & 0xFF);
                colorTable[offset + 1] = (byte)((rgb >> 8) & 0xFF);
                colorTable[offset + 2] = (byte)(rgb & 0xFF);
            }
        }

        for (int i = 0; i < pixelCount; i++)
        {
            var p = pixels[i];
            if (p.A < 128)
            {
                indexedPixels[i] = (byte)transparentIndex;
            }
            else
            {
                uint rgb = ((uint)p.R << 16) | ((uint)p.G << 8) | p.B;
                indexedPixels[i] = colorToIndex[rgb];
            }
        }

        return (power, colorTableLength, transparentIndex, hasTransparency);
    }

    private static void ScaleIndices(byte[] source, int width, int height, int scale, byte[] destination)
    {
        int scaledWidth = width * scale;
        for (int srcY = 0; srcY < height; srcY++)
        {
            int srcRowOffset = srcY * width;
            int dstBaseY = srcY * scale;

            // Fill the first row of the scaled band
            int firstDstRowOffset = dstBaseY * scaledWidth;
            for (int srcX = 0; srcX < width; srcX++)
            {
                byte value = source[srcRowOffset + srcX];
                int dstX = srcX * scale;
                destination.AsSpan(firstDstRowOffset + dstX, scale).Fill(value);
            }

            // Duplicate the filled row for remaining scale - 1 scanlines
            ReadOnlySpan<byte> firstRow = destination.AsSpan(firstDstRowOffset, scaledWidth);
            for (int sy = 1; sy < scale; sy++)
            {
                int dstRowOffset = (dstBaseY + sy) * scaledWidth;
                firstRow.CopyTo(destination.AsSpan(dstRowOffset, scaledWidth));
            }
        }
    }

    private static int CalculateColorDistance(uint c1, uint c2)
    {
        int r1 = (int)((c1 >> 16) & 0xFF);
        int g1 = (int)((c1 >> 8) & 0xFF);
        int b1 = (int)(c1 & 0xFF);

        int r2 = (int)((c2 >> 16) & 0xFF);
        int g2 = (int)((c2 >> 8) & 0xFF);
        int b2 = (int)(c2 & 0xFF);

        int dr = r1 - r2;
        int dg = g1 - g2;
        int db = b1 - b2;

        return (dr * dr * 2) + (dg * dg * 4) + (db * db * 3);
    }

    private static void WriteLzwImageData(Stream stream, byte[] indexedPixels, int pixelCount, int colorTablePower)
    {
        int minCodeSize = Math.Max(2, colorTablePower + 1);
        stream.WriteByte((byte)minCodeSize);

        int clearCode = 1 << minCodeSize;
        int eoiCode = clearCode + 1;
        int firstCode = eoiCode + 1;

        int codeSize = minCodeSize + 1;
        int maxCode = (1 << codeSize) - 1;
        int nextCode = firstCode;

        int curAccum = 0;
        int curBits = 0;
        byte[] subBlock = ArrayPool<byte>.Shared.Rent(255);
        int subBlockCount = 0;

        try
        {
            WriteCode(clearCode, codeSize, stream, ref curAccum, ref curBits, subBlock, ref subBlockCount);

            if (pixelCount == 0)
            {
                WriteCode(eoiCode, codeSize, stream, ref curAccum, ref curBits, subBlock, ref subBlockCount);
                FlushSubBlocks(stream, ref curAccum, ref curBits, subBlock, ref subBlockCount);
                return;
            }

            var dict = new Dictionary<int, int>(4096);
            int prefix = indexedPixels[0];

            for (int i = 1; i < pixelCount; i++)
            {
                int k = indexedPixels[i];
                int key = (prefix << 8) | k;

                if (dict.TryGetValue(key, out int code))
                {
                    prefix = code;
                }
                else
                {
                    WriteCode(prefix, codeSize, stream, ref curAccum, ref curBits, subBlock, ref subBlockCount);

                    if (nextCode < 4096)
                    {
                        dict[key] = nextCode++;
                        if (nextCode > maxCode && codeSize < 12)
                        {
                            codeSize++;
                            maxCode = (1 << codeSize) - 1;
                        }
                    }
                    else
                    {
                        WriteCode(clearCode, codeSize, stream, ref curAccum, ref curBits, subBlock, ref subBlockCount);
                        dict.Clear();
                        codeSize = minCodeSize + 1;
                        maxCode = (1 << codeSize) - 1;
                        nextCode = firstCode;
                    }

                    prefix = k;
                }
            }

            WriteCode(prefix, codeSize, stream, ref curAccum, ref curBits, subBlock, ref subBlockCount);
            WriteCode(eoiCode, codeSize, stream, ref curAccum, ref curBits, subBlock, ref subBlockCount);
            FlushSubBlocks(stream, ref curAccum, ref curBits, subBlock, ref subBlockCount);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(subBlock);
        }
    }

    private static void WriteCode(
        int code,
        int bits,
        Stream stream,
        ref int curAccum,
        ref int curBits,
        byte[] subBlock,
        ref int subBlockCount)
    {
        curAccum |= code << curBits;
        curBits += bits;

        while (curBits >= 8)
        {
            subBlock[subBlockCount++] = (byte)(curAccum & 0xFF);
            if (subBlockCount == 255)
            {
                stream.WriteByte(255);
                stream.Write(subBlock, 0, 255);
                subBlockCount = 0;
            }
            curAccum >>= 8;
            curBits -= 8;
        }
    }

    private static void FlushSubBlocks(
        Stream stream,
        ref int curAccum,
        ref int curBits,
        byte[] subBlock,
        ref int subBlockCount)
    {
        if (curBits > 0)
        {
            subBlock[subBlockCount++] = (byte)(curAccum & 0xFF);
            if (subBlockCount == 255)
            {
                stream.WriteByte(255);
                stream.Write(subBlock, 0, 255);
                subBlockCount = 0;
            }
            curAccum = 0;
            curBits = 0;
        }

        if (subBlockCount > 0)
        {
            stream.WriteByte((byte)subBlockCount);
            stream.Write(subBlock, 0, subBlockCount);
            subBlockCount = 0;
        }

        stream.WriteByte(0x00); // 0-length sub-block terminator
    }

    private static void WriteUInt16(Stream stream, ushort value)
    {
        stream.WriteByte((byte)(value & 0xFF));
        stream.WriteByte((byte)((value >> 8) & 0xFF));
    }
}
