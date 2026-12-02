using System.Buffers.Binary;
using System.Text;

namespace QQAntiRecall.Core.Tests;

/// <summary>
/// Verifies the byte scanner used to locate patch sites on any platform.
/// </summary>
public sealed class NativePatternScannerTests
{
    /// <summary>
    /// Verifies a direct call pattern resolves its destination from the rel32 operand.
    /// </summary>
    [Fact]
    public void PatternEndingInACall_ResolvesItsTarget()
    {
        var content = new byte[64];
        var callOffset = 16;
        content[callOffset] = 0xE8;
        var target = callOffset + 5 + 8;
        BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(callOffset + 1), 8);

        var hits = NativePatternScanner.Scan(content, "E8 ?? ?? ?? ??", context: 4);

        var hit = Assert.Single(hits);
        Assert.Equal(callOffset, hit.Offset);
        Assert.Equal(target, hit.CallTarget);
    }

    /// <summary>
    /// Verifies every direct caller of one destination is found.
    /// </summary>
    [Fact]
    public void FindCallers_ReturnsEveryDirectCall()
    {
        var content = new byte[128];
        var destinations = new[] { 100, 100, 60 };
        var offsets = new[] { 10, 40, 80 };
        for (var index = 0; index < offsets.Length; index++)
        {
            content[offsets[index]] = 0xE8;
            BinaryPrimitives.WriteInt32LittleEndian(
                content.AsSpan(offsets[index] + 1),
                destinations[index] - (offsets[index] + 5));
        }

        var callers = NativePatternScanner.FindCallers(content, 100);

        Assert.Equal(new long[] { 10, 40 }, callers);
    }

    /// <summary>
    /// Verifies a universal binary reports both slices and their offsets.
    /// </summary>
    [Fact]
    public async Task ListSlices_ReportsEverySlice()
    {
        var header = new byte[0x100];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0xBEBAFECA);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), 0x01000007);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16), 0x1000);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20), 0x2000);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(28), 0x0100000C);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(36), 0x3000);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(40), 0x4000);

        var path = Path.Combine(Path.GetTempPath(), "qqar-slices-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllBytesAsync(path, header, TestContext.Current.CancellationToken);
        try
        {
            var slices = await NativePatternScanner.ListSlicesAsync(path, TestContext.Current.CancellationToken);

            Assert.Equal(2, slices.Count);
            Assert.Contains("x86_64", slices[0], StringComparison.Ordinal);
            Assert.Contains("arm64", slices[1], StringComparison.Ordinal);
            Assert.Contains("0x00001000", slices[0], StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
