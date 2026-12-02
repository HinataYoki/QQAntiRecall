using System.Buffers.Binary;

namespace QQAntiRecall.Core;

/// <summary>
/// Identifies the instruction set that a QQ native module was built for.
/// </summary>
public enum QqArchitecture
{
    /// <summary>No verified patch encoding exists for this CPU.</summary>
    Unknown = 0,

    /// <summary>x86-64 code, independent of the MSVC or SysV calling convention.</summary>
    X86_64 = 1,

    /// <summary>AArch64 (AAPCS64) code used by Apple Silicon and ARM Linux builds.</summary>
    Arm64 = 2,
}

/// <summary>
/// Names one architecture-neutral patch intent so that only its byte encoding stays instruction-set specific.
/// </summary>
internal enum PatchPrimitive
{
    /// <summary>
    /// Replaces a call instruction so the callee never runs while every surrounding byte keeps its place.
    /// </summary>
    NeutralizeCall,

    /// <summary>
    /// Rewrites a "compare against the integer one" test so the condition always holds.
    /// </summary>
    ForceCompareOneEqual,

    /// <summary>
    /// Rewrites a conditional branch so control always enters the guarded block.
    /// </summary>
    ForceBranchTaken,
}

/// <summary>
/// Maps each patch intent to the exact bytes one instruction set requires at its patch site.
/// </summary>
/// <remarks>
/// Every encoding below is byte for byte identical to the value earlier releases wrote, so a file patched by an
/// older build still matches its installed profile. An encoding is only ever produced for the architecture it
/// was verified against; equal intents never share bytes across instruction sets.
/// </remarks>
internal static class PatchEncoding
{
    private const uint Arm64Nop = 0xD503201F;
    private const uint Arm64CompareSelf = 0x6B00001F;
    private const uint Arm64CompareImmediateOne = 0x7100041F;
    private const uint Arm64CompareBranchMask = 0x7E000000;
    private const uint Arm64CompareBranchValue = 0x34000000;
    private const uint Arm64ConditionalBranchMask = 0xFF000010;
    private const uint Arm64ConditionalBranchValue = 0x54000000;
    private const uint Arm64BranchImmediateMask = 0x03FFFFFF;
    private const uint Arm64UnconditionalBranchBase = 0x14000000;

    /// <summary>
    /// Produces the replacement bytes for one intent at one concrete patch site.
    /// </summary>
    /// <param name="primitive">The architecture-neutral intent that must be expressed.</param>
    /// <param name="architecture">The instruction set the enclosing module was built for.</param>
    /// <param name="site">
    /// The original span the patch rewrites. Unknown positions stay <see langword="null"/> when the locator
    /// wildcards them; an encoding that must read the original instruction refuses such a site.
    /// </param>
    /// <param name="payload">The verified replacement bytes, or an empty array when none exist.</param>
    /// <returns><see langword="true"/> only when a verified encoding exists for this intent and site.</returns>
    internal static bool TryEncode(
        PatchPrimitive primitive,
        QqArchitecture architecture,
        ReadOnlySpan<byte?> site,
        out byte[] payload)
    {
        switch (primitive)
        {
            case PatchPrimitive.NeutralizeCall:
                if (architecture == QqArchitecture.X86_64 && site.Length == 5)
                {
                    payload = [0x90, 0x90, 0x90, 0x90, 0x90];
                    return true;
                }

                if (architecture == QqArchitecture.Arm64 && site.Length == 4)
                {
                    payload = ToBytes(Arm64Nop);
                    return true;
                }

                break;

            case PatchPrimitive.ForceCompareOneEqual:
                if (architecture == QqArchitecture.X86_64 && site.Length == 2)
                {
                    // cmp al, 1 becomes cmp al, al so the following branch always succeeds.
                    payload = [0x38, 0xC0];
                    return true;
                }

                if (architecture == QqArchitecture.Arm64
                    && site.Length == 4
                    && TryReadInstruction(site, out var compare)
                    && compare == Arm64CompareImmediateOne)
                {
                    // cmp w0, #1 becomes cmp w0, w0 so the following branch always succeeds.
                    payload = ToBytes(Arm64CompareSelf);
                    return true;
                }

                break;

            case PatchPrimitive.ForceBranchTaken:
                if (architecture == QqArchitecture.X86_64 && StartsX86_64Comparison(site))
                {
                    // Both variants zero a register, which sets ZF for the untouched conditional jump that follows.
                    payload = site.Length == 3
                        ? [0x48, 0x31, 0xC9]
                        : [0x48, 0x31, 0xC0, 0x90, 0x90];
                    return true;
                }

                if (architecture == QqArchitecture.Arm64
                    && site.Length == 4
                    && TryEncodeUnconditionalBranch(site, out payload))
                {
                    return true;
                }

                break;
        }

        payload = [];
        return false;
    }

    /// <summary>
    /// Reports whether an x86-64 span starts a comparison whose result only the flags carry.
    /// </summary>
    private static bool StartsX86_64Comparison(ReadOnlySpan<byte?> site)
    {
        return site.Length switch
        {
            3 => site[0] == 0x48 && site[1] == 0x85,
            5 => site[0] == 0x48 && site[1] == 0x83 && site[4] == 0x00,
            _ => false,
        };
    }

    /// <summary>
    /// Reads one fully known AArch64 instruction word from a locator span.
    /// </summary>
    private static bool TryReadInstruction(ReadOnlySpan<byte?> site, out uint instruction)
    {
        if (site.Length != 4
            || site[0] is null
            || site[1] is null
            || site[2] is null
            || site[3] is null)
        {
            instruction = 0;
            return false;
        }

        instruction = (uint)(site[0]!.Value
            | (site[1]!.Value << 8)
            | (site[2]!.Value << 16)
            | (site[3]!.Value << 24));
        return true;
    }

    /// <summary>
    /// Converts a conditional AArch64 branch into the unconditional branch with the same destination.
    /// </summary>
    private static bool TryEncodeUnconditionalBranch(ReadOnlySpan<byte?> site, out byte[] payload)
    {
        payload = [];
        if (!TryReadInstruction(site, out var instruction))
        {
            return false;
        }

        if ((instruction & Arm64CompareBranchMask) != Arm64CompareBranchValue
            && (instruction & Arm64ConditionalBranchMask) != Arm64ConditionalBranchValue)
        {
            return false;
        }

        // Both encodings scale their branch by four, so the signed imm19 offset carries over unchanged.
        var relative = (int)(instruction >> 5) & 0x7FFFF;
        relative = (relative << 13) >> 13;
        if (relative < -(1 << 25) || relative >= 1 << 25)
        {
            return false;
        }

        payload = ToBytes(Arm64UnconditionalBranchBase | ((uint)relative & Arm64BranchImmediateMask));
        return true;
    }

    /// <summary>
    /// Writes one AArch64 instruction word in the little-endian order it appears in an image.
    /// </summary>
    private static byte[] ToBytes(uint instruction)
    {
        var payload = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, instruction);
        return payload;
    }
}
