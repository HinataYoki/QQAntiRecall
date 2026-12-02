using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace QQAntiRecall.Core;

/// <summary>
/// Reports one byte-pattern hit with the surrounding context.
/// </summary>
public sealed record PatternHit(long Offset, string Bytes, string Text, long? CallTarget);

/// <summary>
/// Finds wildcard byte patterns in a native module and shows what surrounds each hit.
/// </summary>
public static class NativePatternScanner
{
    /// <summary>
    /// Scans one module for a wildcard pattern.
    /// </summary>
    /// <param name="filePath">The module to scan.</param>
    /// <param name="pattern">Space-delimited hexadecimal bytes; question marks are wildcards.</param>
    /// <param name="context">Bytes of context to include on each side of a hit.</param>
    /// <param name="limit">The maximum number of hits to return.</param>
    /// <param name="cancellationToken">Cancellation checked around the file read.</param>
    public static async Task<IReadOnlyList<PatternHit>> ScanFileAsync(
        string filePath,
        string pattern,
        int context = 16,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentOutOfRangeException.ThrowIfNegative(context);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("未找到要扫描的 wrapper.node。", fullPath);
        }

        var content = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
        return Scan(content, pattern, context, limit);
    }

    /// <summary>
    /// Scans one in-memory module for a wildcard pattern.
    /// </summary>
    public static IReadOnlyList<PatternHit> Scan(
        ReadOnlySpan<byte> content,
        string pattern,
        int context = 16,
        int limit = 20)
    {
        var parsed = WildcardPattern.Parse(pattern);
        var hits = new List<PatternHit>();
        foreach (var offset in WildcardPattern.FindAll(content, parsed))
        {
            var start = Math.Max(0, offset - context);
            var end = Math.Min(content.Length, offset + parsed.Length + context);
            var window = content[start..end];
            hits.Add(new PatternHit(
                offset,
                Convert.ToHexString(window).Chunk(2).Aggregate(
                    new StringBuilder(),
                    (builder, pair) => builder.Append(pair).Append(' ')).ToString().TrimEnd(),
                ToAscii(window),
                ResolveCallTarget(content, offset, parsed)));
            if (hits.Count >= limit)
            {
                break;
            }
        }

        return hits;
    }

    /// <summary>
    /// Resolves the rel32 destination when a pattern ends with one direct call instruction.
    /// </summary>
    private static long? ResolveCallTarget(ReadOnlySpan<byte> content, int offset, byte?[] pattern)
    {
        if (pattern.Length < 5 || pattern[^5] != 0xE8)
        {
            return null;
        }

        for (var index = pattern.Length - 4; index < pattern.Length; index++)
        {
            if (pattern[index].HasValue)
            {
                return null;
            }
        }

        var callOffset = offset + pattern.Length - 5;
        if (callOffset + 5 > content.Length)
        {
            return null;
        }

        var displacement = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(content[(callOffset + 1)..]);
        return callOffset + 5L + displacement;
    }

    /// <summary>
    /// Renders one byte window as printable ASCII with dots for unprintable values.
    /// </summary>
    private static string ToAscii(ReadOnlySpan<byte> window)
    {
        var builder = new StringBuilder(window.Length);
        foreach (var value in window)
        {
            builder.Append(value is >= 0x20 and < 0x7F ? (char)value : '.');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Finds AArch64 call sites that set the sixth argument to one immediately before branching.
    /// </summary>
    /// <param name="content">A thin AArch64 image.</param>
    /// <param name="windowBytes">How far after the flag move a branch may still appear.</param>
    /// <param name="limit">The maximum number of grouped destinations to return.</param>
    public static IReadOnlyList<(long Target, int Count, string Sites, string Prologue)> GroupFlaggedCalls(
        ReadOnlySpan<byte> content,
        int windowBytes = 32,
        int limit = 30)
    {
        var sites = new Dictionary<long, List<long>>();
        for (var index = 0; index + 4 <= content.Length; index += 4)
        {
            var word = BinaryPrimitives.ReadUInt32LittleEndian(content[index..]);
            if (word is not (0x52800025 or 0xD2800025))
            {
                continue;
            }

            var end = Math.Min(content.Length - 3, index + 4 + windowBytes);
            for (var cursor = index + 4; cursor < end; cursor += 4)
            {
                var candidate = BinaryPrimitives.ReadUInt32LittleEndian(content[cursor..]);
                if ((candidate & 0xFC000000) != 0x94000000)
                {
                    continue;
                }

                var immediate = (int)(candidate & 0x03FFFFFF);
                immediate = (immediate << 6) >> 6;
                var target = cursor + (immediate * 4L);
                if (target < 0 || target >= content.Length)
                {
                    break;
                }

                if (!sites.TryGetValue(target, out var list))
                {
                    list = [];
                    sites[target] = list;
                }

                list.Add(index);
                break;
            }
        }

        var ordered = new List<KeyValuePair<long, List<long>>>(sites);
        ordered.Sort((left, right) => right.Value.Count.CompareTo(left.Value.Count));
        var groups = new List<(long Target, int Count, string Sites, string Prologue)>();
        foreach (var pair in ordered)
        {
            if (groups.Count >= limit)
            {
                break;
            }

            var length = (int)Math.Min(16, content.Length - pair.Key);
            var addresses = new List<string>(pair.Value.Count);
            foreach (var site in pair.Value)
            {
                addresses.Add($"0x{site:X}");
            }

            groups.Add((
                pair.Key,
                pair.Value.Count,
                string.Join(",", addresses),
                Convert.ToHexString(content.Slice((int)pair.Key, length))));
        }

        return groups;
    }

    /// <summary>
    /// Counts direct AArch64 branches per destination so a candidate helper can be found by its fan-in.
    /// </summary>
    /// <param name="content">A thin AArch64 image.</param>
    /// <param name="minCount">The minimum number of callers a destination needs to be reported.</param>
    /// <param name="limit">The maximum number of groups to return.</param>
    public static IReadOnlyList<(long Target, int Count, string Prologue)> GroupArm64Calls(
        ReadOnlySpan<byte> content,
        int minCount = 3,
        int limit = 40)
    {
        var counts = new Dictionary<long, int>();
        for (var index = 0; index + 4 <= content.Length; index += 4)
        {
            var word = BinaryPrimitives.ReadUInt32LittleEndian(content[index..]);
            if ((word & 0xFC000000) != 0x94000000)
            {
                continue;
            }

            var immediate = (int)(word & 0x03FFFFFF);
            immediate = (immediate << 6) >> 6;
            var target = index + (immediate * 4L);
            if (target < 0 || target >= content.Length)
            {
                continue;
            }

            counts[target] = counts.TryGetValue(target, out var count) ? count + 1 : 1;
        }

        var groups = new List<(long Target, int Count, string Prologue)>();
        foreach (var pair in counts
                     .Where(entry => entry.Value >= minCount)
                     .OrderByDescending(entry => entry.Value)
                     .Take(limit))
        {
            var length = (int)Math.Min(16, content.Length - pair.Key);
            groups.Add((pair.Key, pair.Value, Convert.ToHexString(content.Slice((int)pair.Key, length))));
        }

        return groups;
    }

    /// <summary>
    /// Summarizes the load commands of one thin Mach-O image, including any code signature.
    /// </summary>
    /// <param name="filePath">The image to inspect.</param>
    /// <param name="cancellationToken">Cancellation checked around the file read.</param>
    public static async Task<IReadOnlyList<string>> DescribeMachOAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var header = new byte[16384];
        int read;
        await using (var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            16384,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken)
                .ConfigureAwait(false);
        }

        var span = header.AsSpan(0, read);
        var notes = new List<string>();
        if (span.Length < 32 || BinaryPrimitives.ReadUInt32LittleEndian(span) != 0xFEEDFACF)
        {
            return ["不是 64 位小端 Mach-O。"];
        }

        var cpuType = BinaryPrimitives.ReadUInt32LittleEndian(span[4..]);
        var commandCount = BinaryPrimitives.ReadUInt32LittleEndian(span[16..]);
        var commandBytes = BinaryPrimitives.ReadUInt32LittleEndian(span[20..]);
        notes.Add($"cpu=0x{cpuType:X8} ncmds={commandCount} sizeofcmds={commandBytes}");

        var cursor = 32;
        var hasSignature = false;
        for (var index = 0; index < commandCount && cursor + 8 <= span.Length; index++)
        {
            var command = BinaryPrimitives.ReadUInt32LittleEndian(span[cursor..]);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(span[(cursor + 4)..]);
            if (size < 8)
            {
                notes.Add("损坏的 load command。");
                break;
            }

            switch (command)
            {
                case 0x1D:
                    hasSignature = true;
                    var dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[(cursor + 8)..]);
                    var dataSize = BinaryPrimitives.ReadUInt32LittleEndian(span[(cursor + 12)..]);
                    notes.Add($"LC_CODE_SIGNATURE offset=0x{dataOffset:X8} size=0x{dataSize:X8}");
                    break;
                case 0x32:
                    var platform = BinaryPrimitives.ReadUInt32LittleEndian(span[(cursor + 8)..]);
                    var minimumOs = BinaryPrimitives.ReadUInt32LittleEndian(span[(cursor + 12)..]);
                    notes.Add($"LC_BUILD_VERSION platform={platform} minos={minimumOs >> 16}.{(minimumOs >> 8) & 0xFF}");
                    break;
                case 0x24:
                    var version = BinaryPrimitives.ReadUInt32LittleEndian(span[(cursor + 8)..]);
                    notes.Add($"LC_VERSION_MIN_MACOSX {version >> 16}.{(version >> 8) & 0xFF}");
                    break;
            }

            cursor += (int)size;
        }

        notes.Add(hasSignature ? "已包含代码签名" : "没有代码签名");
        return notes;
    }

    /// <summary>
    /// Lists every slice of a universal Mach-O binary with its file offset and size.
    /// </summary>
    /// <param name="filePath">The universal binary to inspect.</param>
    /// <param name="cancellationToken">Cancellation checked around the file read.</param>
    public static async Task<IReadOnlyList<string>> ListSlicesAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var header = new byte[8192];
        int read;
        await using (var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken)
                .ConfigureAwait(false);
        }

        var span = header.AsSpan(0, read);
        var magic = span.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(span) : 0;
        if (magic is not (0xBEBAFECA or 0xBFBAFECA or 0xCAFEBABE or 0xCAFEBABF))
        {
            return ["不是通用二进制。"];
        }

        var isWide = magic is 0xCAFEBABF or 0xBFBAFECA;
        var width = isWide ? 32 : 20;
        var count = BinaryPrimitives.ReadUInt32BigEndian(span[4..]);
        var slices = new List<string>((int)Math.Min(count, 16));
        for (var index = 0; index < count && 8 + ((index + 1) * width) <= span.Length; index++)
        {
            var entry = span[(8 + (index * width))..];
            var cpuType = BinaryPrimitives.ReadUInt32BigEndian(entry);
            var offset = isWide
                ? (long)BinaryPrimitives.ReadUInt64BigEndian(entry[8..])
                : BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            var size = isWide
                ? (long)BinaryPrimitives.ReadUInt64BigEndian(entry[16..])
                : BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
            var name = cpuType switch
            {
                0x01000007 => "x86_64",
                0x0100000C => "arm64",
                0x01000012 => "arm64e",
                _ => $"0x{cpuType:X8}",
            };
            slices.Add($"{name} offset=0x{offset:X8} size=0x{size:X8} ({size:N0} bytes)");
        }

        return slices;
    }

    /// <summary>
    /// Finds every direct relative call whose destination is the supplied file offset.
    /// </summary>
    /// <param name="content">The module to scan.</param>
    /// <param name="target">The destination file offset a call must resolve to.</param>
    /// <param name="limit">The maximum number of callers to return.</param>
    public static IReadOnlyList<long> FindCallers(ReadOnlySpan<byte> content, long target, int limit = 64)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var callers = new List<long>();
        for (var index = 0; index + 5 <= content.Length; index++)
        {
            if (content[index] != 0xE8)
            {
                continue;
            }

            var displacement = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(content[(index + 1)..]);
            if (index + 5L + displacement == target)
            {
                callers.Add(index);
                if (callers.Count >= limit)
                {
                    break;
                }
            }
        }

        return callers;
    }

    /// <summary>
    /// Finds every direct AArch64 branch whose destination is the supplied file offset.
    /// </summary>
    /// <param name="content">A thin AArch64 image.</param>
    /// <param name="target">The destination file offset a branch must resolve to.</param>
    /// <param name="limit">The maximum number of callers to return.</param>
    public static IReadOnlyList<long> FindArm64Callers(ReadOnlySpan<byte> content, long target, int limit = 128)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var callers = new List<long>();
        for (var index = 0; index + 4 <= content.Length; index += 4)
        {
            var word = BinaryPrimitives.ReadUInt32LittleEndian(content[index..]);
            if ((word & 0xFC000000) != 0x94000000)
            {
                continue;
            }

            var immediate = (int)(word & 0x03FFFFFF);
            immediate = (immediate << 6) >> 6;
            if (index + (immediate * 4L) == target)
            {
                callers.Add(index);
                if (callers.Count >= limit)
                {
                    break;
                }
            }
        }

        return callers;
    }

    /// <summary>
    /// Reads one window of a module so a located site can be inspected directly.
    /// </summary>
    /// <param name="filePath">The module to read.</param>
    /// <param name="offset">The file offset to start at.</param>
    /// <param name="length">The number of bytes to return.</param>
    /// <param name="cancellationToken">Cancellation checked around the file read.</param>
    public static async Task<string> DumpAsync(
        string filePath,
        long offset,
        int length,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("未找到要读取的 wrapper.node。", fullPath);
        }

        await using var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (offset >= stream.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "偏移超出文件长度。");
        }

        var buffer = new byte[Math.Min(length, stream.Length - offset)];
        stream.Position = offset;
        await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(buffer).Chunk(2).Aggregate(
            new StringBuilder(),
            (builder, pair) => builder.Append(pair).Append(' ')).ToString().TrimEnd();
    }
}

