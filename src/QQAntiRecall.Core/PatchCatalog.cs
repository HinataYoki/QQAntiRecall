using System.Buffers.Binary;

namespace QQAntiRecall.Core;

/// <summary>
/// Describes one independently verified wrapper.node signature and its replacement bytes.
/// </summary>
internal sealed class PatchDefinition
{
    /// <summary>
    /// Creates a locator from one architecture-neutral intent and the exact span it rewrites.
    /// </summary>
    internal PatchDefinition(
        PatchPrimitive primitive,
        QqArchitecture architecture,
        string name,
        string originalPattern,
        int patchOffset,
        int patchLength,
        bool targetsNormalRecallCall = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(patchOffset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(patchLength);
        Name = name;
        Primitive = primitive;
        Architecture = architecture;
        OriginalPattern = WildcardPattern.Parse(originalPattern);
        PatchOffset = patchOffset;
        PatchLength = patchLength;
        TargetsNormalRecallCall = targetsNormalRecallCall;

        if (patchOffset + patchLength > OriginalPattern.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(patchLength));
        }

        var site = OriginalPattern.AsSpan(patchOffset, patchLength);
        if (!PatchEncoding.TryEncode(primitive, architecture, site, out var replacement))
        {
            throw new ArgumentException(
                $"{primitive} has no verified {architecture} encoding for a {patchLength}-byte span.",
                nameof(primitive));
        }

        Replacement = replacement;
        ReplacementPattern = replacement.Select(value => (byte?)value).ToArray();
        PatchedPattern = (byte?[])OriginalPattern.Clone();
        for (var index = 0; index < ReplacementPattern.Length; index++)
        {
            PatchedPattern[PatchOffset + index] = ReplacementPattern[index];
        }
    }

    internal PatchPrimitive Primitive { get; }

    internal QqArchitecture Architecture { get; }

    internal string Name { get; }

    internal byte?[] OriginalPattern { get; }

    internal byte?[] PatchedPattern { get; }

    internal int PatchOffset { get; }

    internal int PatchLength { get; }

    internal byte[] Replacement { get; }

    internal byte?[] ReplacementPattern { get; }

    internal bool TargetsNormalRecallCall { get; }
}

/// <summary>
/// Couples one complete patch definition set with the exact match counts verified for a QQ code layout.
/// </summary>
internal sealed class PatchProfile
{
    /// <summary>
    /// Creates an immutable profile whose requirement order matches its definition order.
    /// </summary>
    internal PatchProfile(
        string name,
        QqPlatform platform,
        QqArchitecture architecture,
        IReadOnlyList<PatchDefinition> definitions,
        IReadOnlyList<int> expectedMatchCounts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(expectedMatchCounts);
        if (definitions.Count == 0 || definitions.Count != expectedMatchCounts.Count)
        {
            throw new ArgumentException("Definitions and expected match counts must have the same non-zero length.");
        }

        if (expectedMatchCounts.Any(count => count <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(expectedMatchCounts));
        }

        if (definitions.Any(definition => definition.Architecture != architecture))
        {
            throw new ArgumentException("Every definition must target the profile architecture.", nameof(definitions));
        }

        Name = name;
        Platform = platform;
        Architecture = architecture;
        Definitions = definitions.ToArray();
        ExpectedMatchCounts = expectedMatchCounts.ToArray();
    }

    internal string Name { get; }

    internal QqPlatform Platform { get; }

    internal QqArchitecture Architecture { get; }

    internal IReadOnlyList<PatchDefinition> Definitions { get; }

    internal IReadOnlyList<int> ExpectedMatchCounts { get; }

    /// <summary>
    /// Returns the exact required count for one definition owned by this profile.
    /// </summary>
    internal int GetExpectedMatchCount(PatchDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        for (var index = 0; index < Definitions.Count; index++)
        {
            if (ReferenceEquals(Definitions[index], definition))
            {
                return ExpectedMatchCounts[index];
            }
        }

        throw new ArgumentException("The definition does not belong to this patch profile.", nameof(definition));
    }
}

/// <summary>
/// Holds the complete QQ anti-recall patch set; all entries must transition together.
/// </summary>
internal static class PatchCatalog
{
    private const int NormalRecallSignatureOffsetFromFunctionStart = 0x26;

    internal static readonly IReadOnlyList<PatchDefinition> Definitions =
    [
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "Normal recall notification",
            "48 8D 86 A8 00 00 00 44 8B 4E 78 48 83 EE 80 48 8B 55 ?? 48 8B 0A 48 89 4D ?? 48 8B 4A 08 48 89 4D ?? 48 85 C9 74 04 F0 FF 41 08 48 89 44 24 20 C6 44 24 28 01 48 8D 55 ?? 48 89 F9 49 89 F0 E8 ?? ?? ?? ??",
            63,
            5),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "Normal recall notification batch",
            "44 8B 4D ?? 49 8B 46 10 48 89 85 ?? ?? ?? ?? 49 8B 46 18 48 89 85 ?? ?? ?? ?? 48 85 C0 74 04 F0 FF 40 08 48 8D 45 ?? 48 89 44 24 20 C6 44 24 28 01 48 8D 95 ?? ?? ?? ?? 4C 8D 45 ?? E8 ?? ?? ?? ?? 48 8B 85 ?? ?? ?? ?? C6 80 F0 00 00 00 01",
            60,
            5),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "Normal recall notification batch fallback",
            "49 8B 8E 00 01 00 00 48 8B 41 10 48 89 85 ?? ?? ?? ?? 48 8B 49 18 48 89 8D ?? ?? ?? ?? 48 85 C9 74 0D F0 FF 41 08 48 8B 95 ?? ?? ?? ?? EB 02 31 D2 48 8B 8D ?? ?? ?? ?? 44 8B 4D ?? 48 89 85 ?? ?? ?? ?? 48 89 95 ?? ?? ?? ?? 48 85 D2 74 04 F0 FF 42 08 48 8D 45 ?? 48 89 44 24 20 C6 44 24 28 01 48 8D 95 ?? ?? ?? ?? 4C 8D 45 ?? E8 ?? ?? ?? ??",
            108,
            5),
        new(
            PatchPrimitive.ForceCompareOneEqual,
            QqArchitecture.X86_64,
            "Traceless recall",
            "48 8B 01 FF 50 28 3C 01 0F 84 ?? ?? ?? ?? 48 8B 85 ?? ?? ?? ?? 48 8B 08 48 8B 01 FF 50 30 4C 8B 73 30",
            6,
            2),
        new(
            PatchPrimitive.ForceBranchTaken,
            QqArchitecture.X86_64,
            "Group recall notification update",
            "48 83 7A 10 00 0F 84 ?? ?? ?? ?? 4C 89 C3 48 89 D7 48 89 CE 48 8D 45 ?? 48 89 00 48 89 40 08 48 83 60 10 00",
            0,
            5),
    ];

    internal static readonly IReadOnlyList<PatchProfile> Profiles =
    [
        new("9.9.32-51246", QqPlatform.Windows, QqArchitecture.X86_64, Definitions, [1, 1, 2, 1, 1]),
        new("9.9.33-51728", QqPlatform.Windows, QqArchitecture.X86_64, Definitions, [1, 2, 2, 1, 1]),
        new("9.9.38-55173", QqPlatform.Windows, QqArchitecture.X86_64, Definitions, [1, 2, 2, 1, 1]),
    ];

    internal static PatchProfile DefaultProfile => Profiles[^1];

    /// <summary>
    /// Matches the verified x86_64 macOS entry point of the normal recall conversion helper.
    /// </summary>
    internal static readonly byte?[] MacNormalRecallFunctionAnchor = WildcardPattern.Parse(
        "55 48 89 E5 41 57 41 56 41 55 41 54 53 48 81 EC C8 01 00 00 89 8D 4C FF FF FF");

    /// <summary>
    /// Holds the verified macOS patch set for every server-notification entry point and traceless recall.
    /// </summary>
    internal static readonly IReadOnlyList<PatchDefinition> MacDefinitions =
    [
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "macOS offline recall notification",
            "4C 89 F6 48 8B 55 B8 4C 8B 45 B0 6A 01 41 59 E8 ?? ?? ?? ??",
            15,
            5,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "macOS offline recall fallback",
            "6A 01 41 59 48 8B 7D C8 48 8B 55 B8 4C 8B 45 B0 E8 ?? ?? ?? ??",
            16,
            5,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "macOS recall notification with local record",
            "7D C0 6A 01 41 59 48 8B 7D D0 4C 89 FE 49 89 D8 E8 ?? ?? ?? ??",
            16,
            5,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "macOS cached recall notification",
            "95 90 FE FF FF 4C 8D 85 B8 FE FF FF 6A 01 41 59 E8 ?? ?? ?? ??",
            16,
            5,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "macOS cached recall fallback",
            "95 F0 FE FF FF 4C 8D 85 18 FF FF FF 6A 01 41 59 E8 ?? ?? ?? ??",
            16,
            5,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.ForceCompareOneEqual,
            QqArchitecture.X86_64,
            "macOS traceless recall",
            "48 8B 07 FF 50 28 3C 01 0F 84 ?? ?? ?? ??",
            6,
            2),
    ];

    /// <summary>
    /// Collects every macOS signature that calls the shared normal-recall implementation.
    /// </summary>
    internal static readonly IReadOnlyList<PatchDefinition> MacNormalRecallCallDefinitions =
        MacDefinitions.Where(definition => definition.TargetsNormalRecallCall).ToArray();

    /// <summary>
    /// Holds the verified macOS QQ 7.0.2 build 53644 signature counts.
    /// </summary>
    internal static readonly IReadOnlyList<PatchProfile> MacProfiles =
    [
        new("7.0.2-53644", QqPlatform.MacOS, QqArchitecture.X86_64, MacDefinitions, [1, 1, 1, 2, 2, 5]),
        new("7.0.3-54395", QqPlatform.MacOS, QqArchitecture.X86_64, MacDefinitions, [1, 1, 1, 2, 2, 5]),
    ];

    /// <summary>
    /// Recognizes the incomplete macOS patch set published before the multi-entry-point fix.
    /// </summary>
    internal static readonly IReadOnlyList<PatchDefinition> MacLegacyDefinitions =
    [
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "macOS legacy normal recall notification",
            "48 8B 7D C8 4C 89 F6 4C 89 EA 44 89 F9 4C 8B 45 10 45 31 C9 E8 ?? ?? ?? ??",
            20,
            5),
        MacDefinitions[^1],
    ];

    /// <summary>
    /// Defines the exact previous macOS patch state so it can be restored or upgraded safely.
    /// </summary>
    internal static readonly PatchProfile MacLegacyProfile = new(
        "0.0.4 macOS preview",
        QqPlatform.MacOS,
        QqArchitecture.X86_64,
        MacLegacyDefinitions,
        [1, 5]);

    /// <summary>
    /// Matches the verified arm64 entry point of the normal recall conversion helper.
    /// </summary>
    internal static readonly byte?[] MacArm64NormalRecallFunctionAnchor = WildcardPattern.Parse(
        "FF C3 04 D1 FC 6F 0D A9 FA 67 0E A9 F8 5F 0F A9 F6 57 10 A9 F4 4F 11 A9 FD 7B 12 A9 FD 83 04 91 E3 0F 00 F9");

    /// <summary>
    /// Holds the verified arm64 patch set for every server-notification entry point.
    /// </summary>
    internal static readonly IReadOnlyList<PatchDefinition> MacArm64Definitions =
    [
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.Arm64,
            "macOS arm64 recall notification (stack)",
            "A1 E3 00 D1 E2 63 00 91 E3 03 00 91 E0 03 14 AA 24 00 80 52 25 00 80 52 ?? ?? ?? 94",
            24,
            4,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.Arm64,
            "macOS arm64 recall notification (page)",
            "E1 63 04 91 E2 83 00 91 E3 23 00 91 E0 03 13 AA 24 00 80 52 25 00 80 52 ?? ?? ?? 94",
            24,
            4,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.Arm64,
            "macOS arm64 cached recall notification",
            "E1 C3 00 91 E2 63 00 91 E3 03 00 91 E0 03 13 AA 24 00 80 52 25 00 80 52 ?? ?? ?? 94",
            24,
            4,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.Arm64,
            "macOS arm64 cached recall fallback",
            "A1 63 01 D1 E2 63 00 91 E3 03 00 91 E0 03 13 AA 24 00 80 52 25 00 80 52 ?? ?? ?? 94",
            24,
            4,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.Arm64,
            "macOS arm64 recall notification with local record",
            "E2 63 00 91 E3 03 00 91 E0 03 14 AA E1 03 13 AA 24 00 80 52 25 00 80 52 ?? ?? ?? 94",
            24,
            4,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.Arm64,
            "macOS arm64 offline recall notification",
            "E2 63 00 91 E3 03 00 91 E0 03 17 AA E1 03 15 AA E4 03 14 AA E5 03 13 AA ?? ?? ?? 94",
            24,
            4,
            targetsNormalRecallCall: true),
    ];

    /// <summary>
    /// Collects every arm64 signature that calls the shared normal-recall implementation.
    /// </summary>
    internal static readonly IReadOnlyList<PatchDefinition> MacArm64CallDefinitions =
        MacArm64Definitions.Where(definition => definition.TargetsNormalRecallCall).ToArray();

    /// <summary>
    /// Holds the verified arm64 QQ 7.0.3 build signature counts.
    /// </summary>
    internal static readonly IReadOnlyList<PatchProfile> MacArm64Profiles =
    [
        new("7.0.3-54395", QqPlatform.MacOS, QqArchitecture.Arm64, MacArm64Definitions, [1, 1, 2, 1, 1, 1]),
    ];

    /// <summary>
    /// Gets the only supported arm64 macOS profile used for scan and install operations.
    /// </summary>
    internal static PatchProfile DefaultMacArm64Profile => MacArm64Profiles[^1];

    /// <summary>
    /// Gets the only supported macOS profile used for scan and install operations.
    /// </summary>
    internal static PatchProfile DefaultMacProfile => MacProfiles[^1];

    /// <summary>
    /// Matches the verified x86_64 Linux entry point of the normal recall conversion helper.
    /// </summary>
    internal static readonly byte?[] LinuxNormalRecallFunctionAnchor = WildcardPattern.Parse(
        "55 41 57 41 56 41 55 41 54 53 48 81 EC B8 01 00 00 44 89 4C 24 38");

    /// <summary>
    /// Holds the verified Linux patch set for every server-notification entry point and traceless recall.
    /// </summary>
    internal static readonly IReadOnlyList<PatchDefinition> LinuxDefinitions =
    [
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "Linux recall notification",
            "45 0F B6 CD 4C 8D 44 24 38 4C 89 E7 48 89 DE 89 EA 31 C9 E8 ?? ?? ?? ??",
            19,
            5,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "Linux cached recall notification",
            "49 89 E0 4C 89 FF 4C 89 F6 31 D2 B9 02 00 00 00 41 B9 01 00 00 00 E8 ?? ?? ?? ??",
            22,
            5,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.NeutralizeCall,
            QqArchitecture.X86_64,
            "Linux recall notification with local record",
            "4C 8D 44 24 08 4C 89 FF 4C 89 F6 31 D2 B9 01 00 00 00 41 B9 01 00 00 00 E8 ?? ?? ?? ??",
            24,
            5,
            targetsNormalRecallCall: true),
        new(
            PatchPrimitive.ForceCompareOneEqual,
            QqArchitecture.X86_64,
            "Linux traceless recall",
            "48 8B 07 FF 50 28 3C 01 0F 84 ?? ?? ?? ??",
            6,
            2),
    ];

    /// <summary>
    /// Collects every Linux signature that calls the shared normal-recall implementation.
    /// </summary>
    internal static readonly IReadOnlyList<PatchDefinition> LinuxNormalRecallCallDefinitions =
        LinuxDefinitions.Where(definition => definition.TargetsNormalRecallCall).ToArray();

    /// <summary>
    /// Holds the verified Linux QQ 3.2.35 build signature counts.
    /// </summary>
    internal static readonly IReadOnlyList<PatchProfile> LinuxProfiles =
    [
        new("3.2.35-261103", QqPlatform.Linux, QqArchitecture.X86_64, LinuxDefinitions, [1, 1, 1, 4]),
    ];

    /// <summary>
    /// Gets the only supported Linux profile used for scan and install operations.
    /// </summary>
    internal static PatchProfile DefaultLinuxProfile => LinuxProfiles[^1];

    private static readonly PatchDefinition PreviousRecallNotificationUpdate = new(
        PatchPrimitive.ForceBranchTaken,
        QqArchitecture.X86_64,
        "Previous recall notification update",
        "48 83 7A 10 00 0F 84 ?? ?? ?? ?? 4C 89 C3 48 89 D7 48 89 CE 48 8D 45 ?? 48 89 00 48 89 40 08 48 83 60 10 00",
        0,
        5);

    internal static readonly IReadOnlyList<PatchDefinition> LegacyDefinitions =
    [
        new(
            PatchPrimitive.ForceBranchTaken,
            QqArchitecture.X86_64,
            "Legacy normal recall",
            "48 89 CF 48 8B 0A 48 85 C9 0F 84 ?? ?? ?? ?? 44 89 CB 4D 89 C4 48 89 95 ?? ?? ?? ?? 48 8D 95 ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 8D 8D ?? ?? ?? ?? 48 8B 31",
            6,
            3),
        Definitions[3],
        PreviousRecallNotificationUpdate,
    ];

    internal static readonly PatchProfile LegacyProfile = new(
        "0.0.1 legacy",
        QqPlatform.Windows,
        QqArchitecture.X86_64,
        LegacyDefinitions,
        [1, 1, 1]);

    /// <summary>
    /// Recognizes the immediately previous Windows bypass so it can be upgraded transactionally.
    /// </summary>
    internal static readonly PatchProfile PreviousWindowsProfile = new(
        "0.0.5 Windows preview",
        QqPlatform.Windows,
        QqArchitecture.X86_64,
        [
            Definitions[0],
            Definitions[1],
            Definitions[2],
            Definitions[3],
            PreviousRecallNotificationUpdate,
        ],
        [1, 2, 2, 1, 1]);

    /// <summary>
    /// Finds the single current profile whose complete original signature counts match.
    /// </summary>
    internal static PatchProfile? FindOriginalProfile(IReadOnlyList<PatchSignatureStatus> statuses)
    {
        return FindOriginalProfile(statuses, Profiles);
    }

    /// <summary>
    /// Finds the unique supplied profile whose complete original signature counts match.
    /// </summary>
    internal static PatchProfile? FindOriginalProfile(
        IReadOnlyList<PatchSignatureStatus> statuses,
        IReadOnlyList<PatchProfile> profiles,
        string? version = null)
    {
        return FindNamedOrUniqueProfile(statuses, profiles, version, static (status, expectedCount) =>
            status.OriginalMatchCount == expectedCount && status.PatchedMatchCount == 0);
    }

    /// <summary>
    /// Finds the single current profile whose complete patched signature counts match.
    /// </summary>
    internal static PatchProfile? FindPatchedProfile(IReadOnlyList<PatchSignatureStatus> statuses)
    {
        return FindPatchedProfile(statuses, Profiles);
    }

    /// <summary>
    /// Finds the unique supplied profile whose complete patched signature counts match.
    /// </summary>
    internal static PatchProfile? FindPatchedProfile(
        IReadOnlyList<PatchSignatureStatus> statuses,
        IReadOnlyList<PatchProfile> profiles,
        string? version = null)
    {
        return FindNamedOrUniqueProfile(statuses, profiles, version, static (status, expectedCount) =>
            status.OriginalMatchCount == 0 && status.PatchedMatchCount == expectedCount);
    }

    /// <summary>
    /// Detects a complete legacy Windows patch set so it can be restored or upgraded from its verified backup.
    /// </summary>
    internal static bool IsLegacyInstalled(ReadOnlySpan<byte> content)
    {
        return IsExactPatchedProfile(content, LegacyProfile);
    }

    /// <summary>
    /// Detects the immediately previous Windows patch set so it can be upgraded from its verified backup.
    /// </summary>
    internal static bool IsPreviousWindowsProfileInstalled(ReadOnlySpan<byte> content)
    {
        return IsExactPatchedProfile(content, PreviousWindowsProfile);
    }

    private static bool IsExactPatchedProfile(ReadOnlySpan<byte> content, PatchProfile profile)
    {
        for (var index = 0; index < profile.Definitions.Count; index++)
        {
            var definition = profile.Definitions[index];
            var expectedCount = profile.ExpectedMatchCounts[index];
            if (WildcardPattern.FindAll(content, definition.OriginalPattern).Count != 0
                || WildcardPattern.FindAll(content, definition.PatchedPattern).Count != expectedCount)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Detects the previous macOS patch set while verifying its unique normal-recall anchor.
    /// </summary>
    internal static bool IsMacLegacyInstalled(ReadOnlySpan<byte> content)
    {
        var normalRecallDefinition = MacLegacyDefinitions[0];
        var normalRecallMatches = WildcardPattern.FindAll(content, normalRecallDefinition.PatchedPattern);
        if (WildcardPattern.FindAll(content, normalRecallDefinition.OriginalPattern).Count != 0
            || normalRecallMatches.Count != MacLegacyProfile.GetExpectedMatchCount(normalRecallDefinition))
        {
            return false;
        }

        var anchorMatches = WildcardPattern.FindAll(content, MacNormalRecallFunctionAnchor);
        if (anchorMatches.Count != 1)
        {
            return false;
        }

        var traceless = MacLegacyDefinitions[1];
        return WildcardPattern.FindAll(content, traceless.OriginalPattern).Count == 0
            && WildcardPattern.FindAll(content, traceless.PatchedPattern).Count
                == MacLegacyProfile.GetExpectedMatchCount(traceless);
    }

    /// <summary>
    /// Confirms the current patch leaves QQ's shared normal-recall function unchanged for local operations.
    /// </summary>
    internal static bool HasUnmodifiedNormalRecallFunction(ReadOnlySpan<byte> content)
    {
        var normalRecall = LegacyDefinitions[0];
        return WildcardPattern.FindAll(content, normalRecall.OriginalPattern).Count == 1
            && WildcardPattern.FindAll(content, normalRecall.PatchedPattern).Count == 0;
    }

    /// <summary>
    /// Confirms every unpatched notification call resolves to the uniquely identified normal-recall function.
    /// </summary>
    internal static bool HasValidNormalRecallCallTargets(ReadOnlySpan<byte> content, PatchProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var normalRecall = LegacyDefinitions[0];
        var originalTargets = WildcardPattern.FindAll(content, normalRecall.OriginalPattern);
        var patchedTargets = WildcardPattern.FindAll(content, normalRecall.PatchedPattern);
        if (originalTargets.Count + patchedTargets.Count != 1)
        {
            return false;
        }

        var signatureOffset = originalTargets.Count == 1 ? originalTargets[0] : patchedTargets[0];
        var expectedFunctionOffset = signatureOffset - NormalRecallSignatureOffsetFromFunctionStart;
        for (var definitionIndex = 0; definitionIndex < 3; definitionIndex++)
        {
            var definition = profile.Definitions[definitionIndex];
            var matches = WildcardPattern.FindAll(content, definition.OriginalPattern);
            if (matches.Count != profile.ExpectedMatchCounts[definitionIndex])
            {
                return false;
            }

            foreach (var match in matches)
            {
                var callOffset = match + definition.PatchOffset;
                if (content[callOffset] != 0xE8)
                {
                    return false;
                }

                var displacement = BinaryPrimitives.ReadInt32LittleEndian(content[(callOffset + 1)..]);
                if (callOffset + 5 + displacement != expectedFunctionOffset)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Confirms the macOS server-notification call resolves to the uniquely identified normal-recall helper.
    /// </summary>
    internal static bool HasValidMacNormalRecallCallTargets(
        ReadOnlySpan<byte> content,
        PatchProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!MacProfiles.Contains(profile))
        {
            return false;
        }

        var anchorMatches = WildcardPattern.FindAll(content, MacNormalRecallFunctionAnchor);
        if (anchorMatches.Count != 1)
        {
            return false;
        }

        foreach (var definition in MacNormalRecallCallDefinitions)
        {
            var matches = WildcardPattern.FindAll(content, definition.OriginalPattern);
            if (matches.Count != profile.GetExpectedMatchCount(definition))
            {
                return false;
            }

            foreach (var match in matches)
            {
                var callOffset = match + definition.PatchOffset;
                if (content[callOffset] != 0xE8)
                {
                    return false;
                }

                var displacement = BinaryPrimitives.ReadInt32LittleEndian(content[(callOffset + 1)..]);
                if (callOffset + 5 + displacement != anchorMatches[0])
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Validates the one macOS normal-recall anchor while allowing its notification call to be original or patched.
    /// </summary>
    internal static bool HasValidMacNormalRecallAnchor(ReadOnlySpan<byte> content)
    {
        return WildcardPattern.FindAll(content, MacNormalRecallFunctionAnchor).Count == 1;
    }

    /// <summary>
    /// Confirms the arm64 server-notification calls resolve to the uniquely identified normal-recall helper.
    /// </summary>
    internal static bool HasValidMacArm64NormalRecallCallTargets(ReadOnlySpan<byte> content, PatchProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!MacArm64Profiles.Contains(profile))
        {
            return false;
        }

        var anchorMatches = WildcardPattern.FindAll(content, MacArm64NormalRecallFunctionAnchor);
        if (anchorMatches.Count != 1)
        {
            return false;
        }

        foreach (var definition in MacArm64CallDefinitions)
        {
            var matches = WildcardPattern.FindAll(content, definition.OriginalPattern);
            if (matches.Count != profile.GetExpectedMatchCount(definition))
            {
                return false;
            }

            foreach (var match in matches)
            {
                var callOffset = match + definition.PatchOffset;
                var word = BinaryPrimitives.ReadUInt32LittleEndian(content[callOffset..]);
                if ((word & 0xFC000000) != 0x94000000)
                {
                    return false;
                }

                var immediate = (int)(word & 0x03FFFFFF);
                immediate = (immediate << 6) >> 6;
                if (callOffset + (immediate * 4L) != anchorMatches[0])
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Validates the one arm64 anchor while allowing its notification calls to be original or patched.
    /// </summary>
    internal static bool HasValidMacArm64NormalRecallAnchor(ReadOnlySpan<byte> content)
    {
        return WildcardPattern.FindAll(content, MacArm64NormalRecallFunctionAnchor).Count == 1;
    }

    /// <summary>
    /// Confirms the Linux server-notification calls resolve to the uniquely identified normal-recall helper.
    /// </summary>
    internal static bool HasValidLinuxNormalRecallCallTargets(ReadOnlySpan<byte> content, PatchProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!LinuxProfiles.Contains(profile))
        {
            return false;
        }

        var anchorMatches = WildcardPattern.FindAll(content, LinuxNormalRecallFunctionAnchor);
        if (anchorMatches.Count != 1)
        {
            return false;
        }

        foreach (var definition in LinuxNormalRecallCallDefinitions)
        {
            var matches = WildcardPattern.FindAll(content, definition.OriginalPattern);
            if (matches.Count != profile.GetExpectedMatchCount(definition))
            {
                return false;
            }

            foreach (var match in matches)
            {
                var callOffset = match + definition.PatchOffset;
                if (content[callOffset] != 0xE8)
                {
                    return false;
                }

                var displacement = BinaryPrimitives.ReadInt32LittleEndian(content[(callOffset + 1)..]);
                if (callOffset + 5 + displacement != anchorMatches[0])
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Validates the one Linux anchor while allowing its notification calls to be original or patched.
    /// </summary>
    internal static bool HasValidLinuxNormalRecallAnchor(ReadOnlySpan<byte> content)
    {
        return WildcardPattern.FindAll(content, LinuxNormalRecallFunctionAnchor).Count == 1;
    }

    /// <summary>
    /// Returns one profile only when its complete count vector uniquely satisfies the supplied predicate.
    /// </summary>
    private static PatchProfile? FindUniqueProfile(
        IReadOnlyList<PatchSignatureStatus> statuses,
        IReadOnlyList<PatchProfile> profiles,
        Func<PatchSignatureStatus, int, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(matches);
        PatchProfile? matchedProfile = null;
        foreach (var profile in profiles)
        {
            if (statuses.Count != profile.ExpectedMatchCounts.Count)
            {
                continue;
            }

            var matchesProfile = true;
            for (var index = 0; index < statuses.Count; index++)
            {
                if (!matches(statuses[index], profile.ExpectedMatchCounts[index]))
                {
                    matchesProfile = false;
                    break;
                }
            }

            if (!matchesProfile)
            {
                continue;
            }

            if (matchedProfile is not null)
            {
                return HaveEquivalentDefinitions(matchedProfile, profile)
                    ? profile
                    : null;
            }

            matchedProfile = profile;
        }

        return matchedProfile;
    }

    private static bool HaveEquivalentDefinitions(PatchProfile left, PatchProfile right)
    {
        return left.Definitions.Count == right.Definitions.Count
            && left.ExpectedMatchCounts.SequenceEqual(right.ExpectedMatchCounts)
            && left.Definitions
                .Zip(right.Definitions)
                .All(pair => ReferenceEquals(pair.First, pair.Second));
    }

    /// <summary>
    /// Prefers the profile named by the discovered QQ version, then falls back to a unique count match.
    /// </summary>
    private static PatchProfile? FindNamedOrUniqueProfile(
        IReadOnlyList<PatchSignatureStatus> statuses,
        IReadOnlyList<PatchProfile> profiles,
        string? version,
        Func<PatchSignatureStatus, int, bool> matches)
    {
        if (!string.IsNullOrWhiteSpace(version))
        {
            var namedProfile = profiles.FirstOrDefault(profile =>
                string.Equals(profile.Name, version, StringComparison.OrdinalIgnoreCase));
            if (profileMatches(namedProfile))
            {
                return namedProfile;
            }
        }

        return FindUniqueProfile(statuses, profiles, matches);

        bool profileMatches(PatchProfile? profile)
        {
            if (profile is null || statuses.Count != profile.ExpectedMatchCounts.Count)
            {
                return false;
            }

            for (var index = 0; index < statuses.Count; index++)
            {
                if (!matches(statuses[index], profile.ExpectedMatchCounts[index]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}

/// <summary>
/// Parses and searches byte patterns whose unknown positions are represented by question marks.
/// </summary>
internal static class WildcardPattern
{
    /// <summary>
    /// Parses space-delimited hexadecimal bytes and question-mark wildcards.
    /// </summary>
    internal static byte?[] Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => token == "??" ? (byte?)null : Convert.ToByte(token, 16))
            .ToArray();
    }

    /// <summary>
    /// Returns every start offset that satisfies the supplied wildcard pattern.
    /// </summary>
    internal static IReadOnlyList<int> FindAll(ReadOnlySpan<byte> content, byte?[] pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        var matches = new List<int>();
        if (pattern.Length == 0 || content.Length < pattern.Length)
        {
            return matches;
        }

        var start = 0;
        while (start <= content.Length - pattern.Length)
        {
            if (pattern[0].HasValue)
            {
                var next = content[start..].IndexOf(pattern[0]!.Value);
                if (next < 0)
                {
                    break;
                }

                start += next;
                if (start > content.Length - pattern.Length)
                {
                    break;
                }
            }

            var matched = true;
            for (var patternIndex = 0; patternIndex < pattern.Length; patternIndex++)
            {
                var expected = pattern[patternIndex];
                if (expected.HasValue && content[start + patternIndex] != expected.Value)
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                matches.Add(start);
            }

            start++;
        }

        return matches;
    }
}
