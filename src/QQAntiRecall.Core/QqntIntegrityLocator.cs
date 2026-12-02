using System.Buffers.Binary;

namespace QQAntiRecall.Core;

/// <summary>
/// Identifies one located integrity-check patch site inside a QQNT.dll image.
/// </summary>
internal sealed record QqntIntegritySite(
    long SkipFileOffset,
    long SkipVirtualAddress,
    long JumpFileOffset,
    long JumpVirtualAddress,
    QqntIntegrityByteState State,
    QqntIntegrityLayout Layout);

/// <summary>
/// Finds the delayed integrity-check site without relying on version-specific hard-coded offsets.
/// </summary>
internal static class QqntIntegrityLocator
{
    private const int ChunkSize = 4 * 1024 * 1024;

    /// <summary>
    /// Locates the unique integrity-check patch site in a QQNT.dll image.
    /// </summary>
    /// <param name="stream">Seekable image stream; the stream is left open.</param>
    /// <param name="filePath">Path used only for diagnostics.</param>
    /// <returns>The unique located site.</returns>
    /// <exception cref="InvalidDataException">The site is missing, ambiguous, or the image is not a PE file.</exception>
    internal static QqntIntegritySite Locate(Stream stream, string filePath)
    {
        if (TryLocate(stream, out var site, out var failure))
        {
            return site!;
        }

        throw new InvalidDataException(failure.Replace("{file}", Path.GetFileName(filePath), StringComparison.Ordinal));
    }

    /// <summary>
    /// Attempts to locate the unique integrity-check patch site in a QQNT.dll image.
    /// </summary>
    /// <param name="stream">Seekable image stream; the stream is left open.</param>
    /// <param name="site">The located site, or <see langword="null"/> on failure.</param>
    /// <param name="failure">A localized explanation when the site could not be determined.</param>
    /// <returns><see langword="true"/> when exactly one verified site was found.</returns>
    /// <exception cref="InvalidDataException">The image is not a supported PE file.</exception>
    internal static bool TryLocate(Stream stream, out QqntIntegritySite? site, out string failure)
    {
        ArgumentNullException.ThrowIfNull(stream);

        site = null;
        failure = string.Empty;
        PeImageLayout layout = PeImageLayout.Read(stream);
        var candidates = new List<(long SignatureOffset, QqntIntegrityLayout Layout, QqntIntegrityByteState State)>();

        foreach (var offset in FindPatternOffsets(stream, QqntIntegrityCatalog.AnchorBytes))
        {
            var window = ReadAt(stream, offset, QqntIntegrityCatalog.WindowLength);
            if (!QqntIntegrityCatalog.IsPlausibleCandidate(window))
            {
                continue;
            }

            var state = QqntIntegrityCatalog.ClassifyBytes(window);
            if (state == QqntIntegrityByteState.Unknown)
            {
                continue;
            }

            if (state != QqntIntegrityByteState.SkipPatched
                && !CallTargetsValidationFunction(
                    stream,
                    layout,
                    offset + QqntIntegrityCatalog.AnchorCallRelativeOffset))
            {
                continue;
            }

            candidates.Add((offset, QqntIntegrityLayout.Legacy, state));
        }

        AddModernCandidates(
            stream,
            layout,
            QqntIntegrityCatalog.ModernOriginalBytes,
            candidates);
        AddModernCandidates(
            stream,
            layout,
            QqntIntegrityCatalog.ModernPatchedBytes,
            candidates);

        if (candidates.Count == 0)
        {
            failure = "{file} 中未找到可识别的完整性校验点，QQ 可能已更换布局。";
            return false;
        }

        if (candidates.Count > 1)
        {
            var described = string.Join(
                ", ",
                candidates
                    .OrderBy(candidate => candidate.SignatureOffset)
                    .Select(candidate => $"0x{candidate.SignatureOffset:X}"));
            failure = $"{{file}} 中命中了 {candidates.Count} 处候选校验点（{described}），无法唯一定位。";
            return false;
        }

        var match = candidates[0];
        var skipOffset = match.SignatureOffset + (match.Layout == QqntIntegrityLayout.Modern
            ? QqntIntegrityCatalog.ModernCallOffset
            : QqntIntegrityCatalog.AnchorSkipOffset);
        var jumpOffset = match.SignatureOffset + (match.Layout == QqntIntegrityLayout.Modern
            ? QqntIntegrityCatalog.ModernBranchOffset
            : QqntIntegrityCatalog.AnchorJumpOffset);
        var skipVirtualAddress = layout.ToVirtualAddress(skipOffset);
        var jumpVirtualAddress = layout.ToVirtualAddress(jumpOffset);
        if (skipVirtualAddress is null || jumpVirtualAddress is null)
        {
            failure = "{file} 的补丁点没有对应的映像地址，文件可能已被截断。";
            return false;
        }

        site = new QqntIntegritySite(
            skipOffset,
            skipVirtualAddress.Value,
            jumpOffset,
            jumpVirtualAddress.Value,
            match.State,
            match.Layout);
        return true;
    }

    /// <summary>
    /// Adds every modern-layout signature whose call and branch targets remain structurally valid.
    /// </summary>
    private static void AddModernCandidates(
        Stream stream,
        PeImageLayout layout,
        byte?[] pattern,
        ICollection<(long SignatureOffset, QqntIntegrityLayout Layout, QqntIntegrityByteState State)> candidates)
    {
        foreach (var offset in FindPatternOffsets(stream, pattern))
        {
            var window = ReadAt(stream, offset, QqntIntegrityCatalog.ModernWindowLength);
            var state = QqntIntegrityCatalog.ClassifyModernBytes(window);
            if (state == QqntIntegrityByteState.Unknown
                || !CallTargetsValidationFunction(
                    stream,
                    layout,
                    offset + QqntIntegrityCatalog.ModernCallRelativeOffset)
                || !BranchTargetStaysInsideImage(
                    stream,
                    layout,
                    offset + QqntIntegrityCatalog.ModernBranchOffset))
            {
                continue;
            }

            candidates.Add((offset, QqntIntegrityLayout.Modern, state));
        }
    }

    /// <summary>
    /// Confirms that the call whose rel32 starts at the supplied file offset reaches the shared verifier.
    /// </summary>
    private static bool CallTargetsValidationFunction(
        Stream stream,
        PeImageLayout layout,
        long callOperandOffset)
    {
        var nextInstruction = layout.ToVirtualAddress(callOperandOffset + 4);
        if (nextInstruction is null)
        {
            return false;
        }

        var relative = BinaryPrimitives.ReadInt32LittleEndian(ReadAt(stream, callOperandOffset, 4));
        var targetOffset = layout.ToFileOffset(nextInstruction.Value + relative);
        if (targetOffset is null
            || targetOffset < 0
            || targetOffset + QqntIntegrityCatalog.PrologueLength > stream.Length)
        {
            return false;
        }

        return QqntIntegrityCatalog.IsValidationFunctionPrologue(
            ReadAt(stream, targetOffset.Value, QqntIntegrityCatalog.PrologueLength));
    }

    /// <summary>
    /// Rejects a modern candidate whose long jump points outside a mapped image section.
    /// </summary>
    private static bool BranchTargetStaysInsideImage(
        Stream stream,
        PeImageLayout layout,
        long branchOffset)
    {
        var nextInstruction = layout.ToVirtualAddress(branchOffset + 6);
        if (nextInstruction is null)
        {
            return false;
        }

        var relative = BinaryPrimitives.ReadInt32LittleEndian(ReadAt(stream, branchOffset + 2, 4));
        var targetOffset = layout.ToFileOffset(nextInstruction.Value + relative);
        return targetOffset is >= 0 && targetOffset < stream.Length;
    }

    /// <summary>
    /// Scans the image in bounded chunks and reports every pattern start exactly once.
    /// </summary>
    private static List<long> FindPatternOffsets(Stream stream, byte?[] pattern)
    {
        var overlap = pattern.Length - 1;
        var matches = new List<long>();
        var buffer = new byte[ChunkSize + overlap];
        var length = stream.Length;
        long position = 0;
        var carried = 0;
        stream.Position = 0;
        while (position < length)
        {
            var wanted = (int)Math.Min(ChunkSize, length - position);
            stream.ReadExactly(buffer.AsSpan(carried, wanted));
            var filled = carried + wanted;

            // The carried prefix is shorter than the pattern, so a match can never sit entirely inside
            // it: nothing is reported twice and nothing is dropped at a chunk boundary.
            foreach (var match in WildcardPattern.FindAll(buffer.AsSpan(0, filled), pattern))
            {
                matches.Add(position - carried + match);
            }

            carried = Math.Min(overlap, filled);
            Buffer.BlockCopy(buffer, filled - carried, buffer, 0, carried);
            position += wanted;
        }

        return matches;
    }

    /// <summary>
    /// Reads exactly the requested bytes from an absolute file offset.
    /// </summary>
    private static byte[] ReadAt(Stream stream, long offset, int count)
    {
        var buffer = new byte[count];
        stream.Position = offset;
        stream.ReadExactly(buffer);
        return buffer;
    }
}
