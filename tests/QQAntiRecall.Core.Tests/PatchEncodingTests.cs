using System.Buffers.Binary;

namespace QQAntiRecall.Core.Tests;

/// <summary>
/// Pins the architecture-neutral patch vocabulary and the plans that bind it to a target.
/// </summary>
public sealed class PatchEncodingTests
{
    /// <summary>
    /// Verifies every shipped locator still emits exactly the bytes earlier releases wrote.
    /// </summary>
    [Fact]
    public void EveryShippedLocator_KeepsItsPublishedPayload()
    {
        foreach (var plan in PatchPlans.All)
        {
            foreach (var definition in plan.Definitions)
            {
                byte[] expected = definition.Primitive switch
                {
                    PatchPrimitive.NeutralizeCall when plan.Architecture == QqArchitecture.X86_64 =>
                        [0x90, 0x90, 0x90, 0x90, 0x90],
                    PatchPrimitive.NeutralizeCall when plan.Architecture == QqArchitecture.Arm64 =>
                        [0x1F, 0x20, 0x03, 0xD5],
                    PatchPrimitive.ForceCompareOneEqual when plan.Architecture == QqArchitecture.X86_64 =>
                        [0x38, 0xC0],
                    PatchPrimitive.ForceBranchTaken when definition.PatchLength == 5 =>
                        [0x48, 0x31, 0xC0, 0x90, 0x90],
                    PatchPrimitive.ForceBranchTaken when definition.PatchLength == 3 =>
                        [0x48, 0x31, 0xC9],
                    _ => throw new InvalidOperationException(
                        $"Unexpected payload for {definition.Name} on {plan.Architecture}."),
                };

                Assert.Equal(expected, definition.Replacement);
            }
        }
    }

    /// <summary>
    /// Verifies each supported x86-64 target resolves to its published catalog without copying it.
    /// </summary>
    [Fact]
    public void Plans_ReuseThePublishedX86_64Catalogs()
    {
        Assert.True(PatchPlans.TryGet(QqPlatform.Windows, QqArchitecture.X86_64, out var windows));
        Assert.Same(PatchCatalog.Definitions, windows.Definitions);
        Assert.Same(PatchCatalog.Profiles, windows.Profiles);

        Assert.True(PatchPlans.TryGet(QqPlatform.MacOS, QqArchitecture.X86_64, out var mac));
        Assert.Same(PatchCatalog.MacDefinitions, mac.Definitions);
        Assert.Same(PatchCatalog.MacProfiles, mac.Profiles);

        Assert.True(PatchPlans.TryGet(QqPlatform.Linux, QqArchitecture.X86_64, out var linux));
        Assert.Same(PatchCatalog.LinuxDefinitions, linux.Definitions);
        Assert.Same(PatchCatalog.LinuxProfiles, linux.Profiles);
    }

    /// <summary>
    /// Verifies a target without verified bytes is refused instead of guessed.
    /// </summary>
    [Fact]
    public void Plans_RejectTargetsWithoutVerifiedBytes()
    {
        Assert.True(PatchPlans.TryGet(QqPlatform.MacOS, QqArchitecture.Arm64, out var arm64));
        Assert.Same(PatchCatalog.MacArm64Definitions, arm64.Definitions);
        Assert.Same(PatchCatalog.MacArm64Profiles, arm64.Profiles);

        Assert.False(PatchPlans.TryGet(QqPlatform.Linux, QqArchitecture.Arm64, out _));
        Assert.False(PatchPlans.TryGet(QqPlatform.Windows, QqArchitecture.Arm64, out _));
        Assert.False(PatchPlans.TryGet(QqPlatform.Unsupported, QqArchitecture.X86_64, out _));
    }

    /// <summary>
    /// Verifies AArch64 call neutralisation writes a real NOP instruction.
    /// </summary>
    [Fact]
    public void NeutralizeCall_WritesTheArchitectureNop()
    {
        Assert.True(PatchEncoding.TryEncode(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.Arm64,
            Word(0x94000002),
            out var payload));

        Assert.Equal(new byte[] { 0x1F, 0x20, 0x03, 0xD5 }, payload);
    }

    /// <summary>
    /// Verifies the AArch64 compare rewrite only accepts the exact instruction it replaces.
    /// </summary>
    [Fact]
    public void ForceCompareOneEqual_RequiresTheVerifiedArm64Compare()
    {
        Assert.True(PatchEncoding.TryEncode(
            PatchPrimitive.ForceCompareOneEqual,
            QqArchitecture.Arm64,
            Word(0x7100041F),
            out var payload));
        Assert.Equal(new byte[] { 0x1F, 0x00, 0x00, 0x6B }, payload);

        Assert.False(PatchEncoding.TryEncode(
            PatchPrimitive.ForceCompareOneEqual,
            QqArchitecture.Arm64,
            Word(0x7100081F),
            out _));
    }

    /// <summary>
    /// Verifies conditional AArch64 branches keep their destination when they lose their condition.
    /// </summary>
    [Theory]
    [InlineData(0x34000049u, 0x14000002u)]
    [InlineData(0xB5FFFFE0u, 0x17FFFFFFu)]
    [InlineData(0x54000060u, 0x14000003u)]
    public void ForceBranchTaken_RetargetsArm64ConditionalBranches(uint original, uint expected)
    {
        Assert.True(PatchEncoding.TryEncode(
            PatchPrimitive.ForceBranchTaken,
            QqArchitecture.Arm64,
            Word(original),
            out var payload));

        Assert.Equal(expected, BinaryPrimitives.ReadUInt32LittleEndian(payload));
    }

    /// <summary>
    /// Verifies site-sensitive encodings refuse spans that are not the instruction they expect.
    /// </summary>
    [Fact]
    public void SiteSensitiveEncodings_RejectUnexpectedInstructions()
    {
        Assert.False(PatchEncoding.TryEncode(
            PatchPrimitive.ForceBranchTaken,
            QqArchitecture.Arm64,
            Word(0xD503201F),
            out _));

        Assert.False(PatchEncoding.TryEncode(
            PatchPrimitive.ForceBranchTaken,
            QqArchitecture.X86_64,
            new byte?[] { 0x48, 0x89, 0xC9 },
            out _));
    }

    /// <summary>
    /// Verifies an intent that was never verified for a span length is refused rather than padded.
    /// </summary>
    [Fact]
    public void Encodings_RejectUnknownSpanLengths()
    {
        Assert.False(PatchEncoding.TryEncode(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            new byte?[] { 0x90, 0x90 },
            out _));

        Assert.False(PatchEncoding.TryEncode(
            PatchPrimitive.ForceCompareOneEqual,
            QqArchitecture.X86_64,
            new byte?[] { 0x3C, 0x01, 0x00 },
            out _));
    }

    /// <summary>
    /// Expands one AArch64 instruction word into a locator span.
    /// </summary>
    private static byte?[] Word(uint instruction)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, instruction);
        return [.. bytes.Select(value => (byte?)value)];
    }
}
