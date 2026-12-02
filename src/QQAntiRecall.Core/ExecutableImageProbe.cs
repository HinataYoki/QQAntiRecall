using System.Buffers.Binary;

namespace QQAntiRecall.Core;

/// <summary>
/// Describes the container format and instruction set of one native module.
/// </summary>
/// <param name="Format">The container format name.</param>
/// <param name="Architecture">The instruction set, or a universal-binary summary.</param>
/// <param name="Detail">A short explanation of how the value was derived.</param>
public sealed record ExecutableImageInfo(string Format, string Architecture, string Detail);

/// <summary>
/// Identifies a native module from its header alone, independent of the host operating system.
/// </summary>
internal static class ExecutableImageProbe
{
    private const int HeaderWindow = 8192;
    private const int MaximumFatSliceCount = 64;

    /// <summary>
    /// Reads the leading header of one file and classifies it.
    /// </summary>
    internal static async Task<ExecutableImageInfo> ReadAsync(string filePath, CancellationToken cancellationToken)
    {
        var header = new byte[HeaderWindow];
        int read;
        await using (var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            HeaderWindow,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            read = await stream.ReadAtLeastAsync(header, HeaderWindow, throwOnEndOfStream: false, cancellationToken)
                .ConfigureAwait(false);
        }

        return Read(header.AsSpan(0, read));
    }

    /// <summary>
    /// Classifies one header window without touching the file system.
    /// </summary>
    internal static ExecutableImageInfo Read(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 2 && header[0] == (byte)'M' && header[1] == (byte)'Z')
        {
            return ReadPe(header);
        }

        if (header.Length >= 4
            && header[0] == 0x7F
            && header[1] == (byte)'E'
            && header[2] == (byte)'L'
            && header[3] == (byte)'F')
        {
            return ReadElf(header);
        }

        return ReadMachO(header);
    }

    /// <summary>
    /// Reads the COFF machine type of a Windows PE image.
    /// </summary>
    private static ExecutableImageInfo ReadPe(ReadOnlySpan<byte> header)
    {
        if (header.Length < 0x40)
        {
            return new ExecutableImageInfo("PE", "未知", "DOS 头不完整。");
        }

        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(header[0x3C..]);
        if (peOffset <= 0 || peOffset + 6 > header.Length)
        {
            return new ExecutableImageInfo("PE", "未知", "PE 头超出识别窗口。");
        }

        var coff = header[peOffset..];
        if (coff[0] != (byte)'P' || coff[1] != (byte)'E' || coff[2] != 0 || coff[3] != 0)
        {
            return new ExecutableImageInfo("PE", "未知", "PE 签名无效。");
        }

        var machine = BinaryPrimitives.ReadUInt16LittleEndian(coff[4..]);
        var architecture = machine switch
        {
            0x8664 => "x86_64",
            0xAA64 => "arm64",
            0x014C => "x86",
            0x01C4 => "arm",
            _ => "未知",
        };
        return new ExecutableImageInfo("PE", architecture, $"COFF 机器类型 0x{machine:X4}");
    }

    /// <summary>
    /// Reads the machine type of a Linux ELF image.
    /// </summary>
    private static ExecutableImageInfo ReadElf(ReadOnlySpan<byte> header)
    {
        if (header.Length < 0x14)
        {
            return new ExecutableImageInfo("ELF", "未知", "ELF 头不完整。");
        }

        var is64 = header[4] == 2;
        var littleEndian = header[5] != 2;
        var machineBytes = header.Slice(0x12, 2);
        var machine = littleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(machineBytes)
            : BinaryPrimitives.ReadUInt16BigEndian(machineBytes);
        var architecture = machine switch
        {
            62 => "x86_64",
            183 => "arm64",
            3 => "x86",
            40 => "arm",
            _ => "未知",
        };
        return new ExecutableImageInfo(
            "ELF",
            architecture,
            $"{(is64 ? 64 : 32)} 位，{(littleEndian ? "小端" : "大端")}，e_machine 0x{machine:X4}");
    }

    /// <summary>
    /// Reads the CPU type of a thin Mach-O image or every slice of a universal binary.
    /// </summary>
    private static ExecutableImageInfo ReadMachO(ReadOnlySpan<byte> header)
    {
        if (header.Length < 8)
        {
            return new ExecutableImageInfo("未知", "未知", "文件过小，无法识别格式。");
        }

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(header);
        switch (magic)
        {
            case 0xFEEDFACF:
            case 0xCEFAEDFE:
                return ReadThinMachO(header);
            case 0xCAFEBABE:
            case 0xBEBAFECA:
                return ReadFatMachO(header, sliceWidth: 20);
            case 0xCAFEBABF:
            case 0xBFBAFECA:
                return ReadFatMachO(header, sliceWidth: 32);
            default:
                return new ExecutableImageInfo("未知", "未知", $"未识别的文件头 0x{magic:X8}。");
        }
    }

    /// <summary>
    /// Reads the CPU type of one thin 64-bit Mach-O image.
    /// </summary>
    private static ExecutableImageInfo ReadThinMachO(ReadOnlySpan<byte> header)
    {
        var cpuType = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        return new ExecutableImageInfo("Mach-O", DescribeMachOProcessor(cpuType), $"CPU 类型 0x{cpuType:X8}");
    }

    /// <summary>
    /// Reads every slice of a universal Mach-O binary.
    /// </summary>
    private static ExecutableImageInfo ReadFatMachO(ReadOnlySpan<byte> header, int sliceWidth)
    {
        var sliceCount = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        if (sliceCount == 0 || sliceCount > MaximumFatSliceCount || 8 + (sliceCount * sliceWidth) > header.Length)
        {
            return new ExecutableImageInfo("Mach-O", "未知", $"通用二进制切片表无效（{sliceCount} 个）。");
        }

        var architectures = new List<string>((int)sliceCount);
        for (var index = 0; index < sliceCount; index++)
        {
            var entry = header[(8 + (index * sliceWidth))..];
            architectures.Add(DescribeMachOProcessor(BinaryPrimitives.ReadUInt32BigEndian(entry)));
        }

        var distinct = architectures.Distinct(StringComparer.Ordinal).ToArray();
        var architecture = distinct.Length == 1
            ? distinct[0]
            : $"通用二进制（{string.Join(" + ", distinct)}）";
        return new ExecutableImageInfo(
            "Mach-O",
            architecture,
            $"通用二进制，{sliceCount} 个切片：{string.Join(", ", architectures)}");
    }

    /// <summary>
    /// Maps one Mach-O CPU type onto a readable instruction set.
    /// </summary>
    private static string DescribeMachOProcessor(uint cpuType) => cpuType switch
    {
        0x01000007 => "x86_64",
        0x0100000C => "arm64",
        0x01000012 => "arm64e",
        0x00000007 => "x86",
        0x0000000C => "arm",
        _ => "未知",
    };
}
