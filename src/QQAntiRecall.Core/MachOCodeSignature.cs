using System.Buffers.Binary;
using System.Security.Cryptography;

namespace QQAntiRecall.Core;

/// <summary>
/// Reports whether one Mach-O image carries a self-consistent code signature.
/// </summary>
/// <param name="HasSignature">Whether an LC_CODE_SIGNATURE load command exists.</param>
/// <param name="PageCount">How many code pages the signature covers.</param>
/// <param name="CodeLimit">How many leading bytes of the image are hashed.</param>
/// <param name="MismatchedPages">Pages whose stored hash does not match their bytes.</param>
/// <param name="Detail">A short human-readable summary.</param>
public sealed record MachOSignatureReport(
    bool HasSignature,
    int PageCount,
    long CodeLimit,
    int MismatchedPages,
    string Detail);

/// <summary>
/// Verifies the ad-hoc code signature of a thin 64-bit Mach-O image without any Apple tooling.
/// </summary>
public static class MachOCodeSignature
{
    private const uint Magic64 = 0xFEEDFACF;
    private const uint CodeSignatureCommand = 0x1D;
    private const uint SuperBlobMagic = 0xFADE0CC0;
    private const uint CodeDirectoryMagic = 0xFADE0C02;
    private const int MaximumLoadCommands = 4096;

    /// <summary>
    /// Reads one image and verifies its embedded code signature.
    /// </summary>
    /// <param name="filePath">The Mach-O image to verify.</param>
    public static MachOSignatureReport Verify(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var content = File.ReadAllBytes(Path.GetFullPath(filePath));
        return Verify(content);
    }

    /// <summary>
    /// Verifies the embedded code signature of one in-memory image.
    /// </summary>
    /// <param name="content">A thin 64-bit Mach-O image.</param>
    public static MachOSignatureReport Verify(ReadOnlySpan<byte> content)
    {
        if (content.Length < 32 || BinaryPrimitives.ReadUInt32LittleEndian(content) != Magic64)
        {
            return new MachOSignatureReport(false, 0, 0, 0, "不是 64 位小端 Mach-O。");
        }

        var commandCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(content[16..]);
        var cursor = 32;
        uint signatureOffset = 0;
        uint signatureSize = 0;
        for (var index = 0; index < Math.Min(commandCount, MaximumLoadCommands) && cursor + 8 <= content.Length; index++)
        {
            var command = BinaryPrimitives.ReadUInt32LittleEndian(content[cursor..]);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(content[(cursor + 4)..]);
            if (size < 8)
            {
                break;
            }

            if (command == CodeSignatureCommand && cursor + 16 <= content.Length)
            {
                signatureOffset = BinaryPrimitives.ReadUInt32LittleEndian(content[(cursor + 8)..]);
                signatureSize = BinaryPrimitives.ReadUInt32LittleEndian(content[(cursor + 12)..]);
            }

            cursor += size;
        }

        if (signatureOffset == 0 || signatureSize == 0 || signatureOffset + (long)signatureSize > content.Length)
        {
            return new MachOSignatureReport(false, 0, 0, 0, "没有可用的代码签名。");
        }

        var blob = content.Slice((int)signatureOffset, (int)signatureSize);
        if (BinaryPrimitives.ReadUInt32BigEndian(blob) != SuperBlobMagic)
        {
            return new MachOSignatureReport(true, 0, 0, 0, "签名超级块无效。");
        }

        var count = (int)BinaryPrimitives.ReadUInt32BigEndian(blob[8..]);
        var directoryOffset = -1;
        for (var index = 0; index < count; index++)
        {
            var entry = 12 + (index * 8);
            if (entry + 8 > blob.Length)
            {
                break;
            }

            var type = BinaryPrimitives.ReadUInt32BigEndian(blob[entry..]);
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(blob[(entry + 4)..]);
            if (type == 0 && offset >= 0 && offset + 8 <= blob.Length)
            {
                directoryOffset = offset;
                break;
            }
        }

        if (directoryOffset < 0)
        {
            return new MachOSignatureReport(true, 0, 0, 0, "签名中没有代码目录。");
        }

        var directory = blob[directoryOffset..];
        if (BinaryPrimitives.ReadUInt32BigEndian(directory) != CodeDirectoryMagic)
        {
            return new MachOSignatureReport(true, 0, 0, 0, "代码目录无效。");
        }

        var hashOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(directory[16..]);
        var specialSlots = (int)BinaryPrimitives.ReadUInt32BigEndian(directory[24..]);
        var codeSlots = (int)BinaryPrimitives.ReadUInt32BigEndian(directory[28..]);
        var codeLimit = BinaryPrimitives.ReadUInt32BigEndian(directory[32..]);
        var hashSize = directory[36];
        var hashType = directory[37];
        var pageShift = directory[39];

        if (hashType != 2 || hashSize != 32 || pageShift is < 9 or > 16 || codeLimit > content.Length)
        {
            return new MachOSignatureReport(true, codeSlots, codeLimit, codeSlots, "不支持的签名哈希类型或页大小。");
        }

        var pageSize = 1 << pageShift;
        var mismatched = 0;
        var buffer = new byte[pageSize];
        for (var slot = 0; slot < codeSlots; slot++)
        {
            var start = slot * pageSize;
            var length = Math.Min(pageSize, (int)codeLimit - start);
            if (length <= 0)
            {
                break;
            }

            var page = content.Slice(start, length);
            Span<byte> digest = stackalloc byte[32];
            SHA256.HashData(page, digest);

            var stored = hashOffset + (slot * hashSize);
            if (stored + hashSize > directory.Length
                || !digest.SequenceEqual(directory.Slice(stored, hashSize)))
            {
                mismatched++;
            }
        }

        _ = specialSlots;
        _ = buffer;
        return new MachOSignatureReport(
            true,
            codeSlots,
            codeLimit,
            mismatched,
            mismatched == 0
                ? $"签名有效：{codeSlots} 页全部匹配。"
                : $"签名失效：{mismatched}/{codeSlots} 页不匹配。");
    }
}
