namespace QQAntiRecall.Core;

/// <summary>
/// Couples one platform and architecture with the locators, profiles, and state recognizers that apply to it.
/// </summary>
/// <remarks>
/// A plan is the only object the service needs in order to analyse or patch one QQ native module. Adding a
/// platform therefore means adding a plan, not editing the service.
/// </remarks>
internal sealed class PatchPlan
{
    private readonly Func<byte[], PatchProfile, bool> _originalValidator;
    private readonly Func<byte[], PatchProfile, bool> _patchedValidator;
    private readonly Func<byte[], string?> _legacyDetector;

    /// <summary>
    /// Creates a plan whose recognizers describe the exact invariants of one target platform.
    /// </summary>
    internal PatchPlan(
        QqPlatform platform,
        QqArchitecture architecture,
        IReadOnlyList<PatchDefinition> definitions,
        IReadOnlyList<PatchProfile> profiles,
        Func<byte[], PatchProfile, bool> originalValidator,
        Func<byte[], PatchProfile, bool> patchedValidator,
        Func<byte[], string?> legacyDetector,
        bool isVerified = true)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(originalValidator);
        ArgumentNullException.ThrowIfNull(patchedValidator);
        ArgumentNullException.ThrowIfNull(legacyDetector);
        if (definitions.Count == 0 || profiles.Count == 0)
        {
            throw new ArgumentException("A patch plan needs at least one definition and one profile.");
        }

        if (profiles.Any(profile => profile.Platform != platform || profile.Architecture != architecture))
        {
            throw new ArgumentException("Every profile must match the plan platform and architecture.", nameof(profiles));
        }

        Platform = platform;
        Architecture = architecture;
        IsVerified = isVerified;
        Definitions = definitions;
        Profiles = profiles;
        _originalValidator = originalValidator;
        _patchedValidator = patchedValidator;
        _legacyDetector = legacyDetector;
    }

    /// <summary>
    /// Gets the desktop platform whose QQ layout this plan understands.
    /// </summary>
    internal QqPlatform Platform { get; }

    /// <summary>
    /// Gets the instruction set every definition in this plan was verified against.
    /// </summary>
    internal QqArchitecture Architecture { get; }

    /// <summary>
    /// Gets whether this plan has been confirmed against a running client.
    /// </summary>
    internal bool IsVerified { get; }

    /// <summary>
    /// Gets the locators that together describe one complete original target.
    /// </summary>
    internal IReadOnlyList<PatchDefinition> Definitions { get; }

    /// <summary>
    /// Gets the recognized build profiles in publication order.
    /// </summary>
    internal IReadOnlyList<PatchProfile> Profiles { get; }

    /// <summary>
    /// Confirms an unpatched module satisfies every structural invariant for one profile.
    /// </summary>
    internal bool IsOriginalComplete(byte[] content, PatchProfile profile) => _originalValidator(content, profile);

    /// <summary>
    /// Confirms a patched module satisfies every structural invariant for one profile.
    /// </summary>
    internal bool IsPatchedComplete(byte[] content, PatchProfile profile) => _patchedValidator(content, profile);

    /// <summary>
    /// Returns the explanation for a recognized earlier patch state, or <see langword="null"/> when none applies.
    /// </summary>
    internal string? DetectLegacy(byte[] content) => _legacyDetector(content);
}

/// <summary>
/// Holds every verified plan and resolves the one that matches the running platform and CPU.
/// </summary>
internal static class PatchPlans
{
    /// <summary>
    /// Holds the Windows x64 QQ layout verified against 9.9.32 through 9.9.38.
    /// </summary>
    internal static readonly PatchPlan WindowsX64 = new(
        QqPlatform.Windows,
        QqArchitecture.X86_64,
        PatchCatalog.Definitions,
        PatchCatalog.Profiles,
        static (content, profile) => PatchCatalog.HasValidNormalRecallCallTargets(content, profile),
        static (content, _) => PatchCatalog.HasUnmodifiedNormalRecallFunction(content),
        DetectWindowsLegacy);

    /// <summary>
    /// Holds the Intel macOS QQ layout verified against 7.0.2 and 7.0.3.
    /// </summary>
    internal static readonly PatchPlan MacX64 = new(
        QqPlatform.MacOS,
        QqArchitecture.X86_64,
        PatchCatalog.MacDefinitions,
        PatchCatalog.MacProfiles,
        static (content, profile) => PatchCatalog.HasValidMacNormalRecallCallTargets(content, profile),
        static (content, _) => PatchCatalog.HasValidMacNormalRecallAnchor(content),
        DetectMacLegacy);

    /// <summary>
    /// Holds the Linux x64 QQ layout verified against 3.2.35.
    /// </summary>
    internal static readonly PatchPlan LinuxX64 = new(
        QqPlatform.Linux,
        QqArchitecture.X86_64,
        PatchCatalog.LinuxDefinitions,
        PatchCatalog.LinuxProfiles,
        static (content, profile) => PatchCatalog.HasValidLinuxNormalRecallCallTargets(content, profile),
        static (content, _) => PatchCatalog.HasValidLinuxNormalRecallAnchor(content),
        static _ => null);

    /// <summary>
    /// Holds the Apple Silicon macOS QQ layout verified against 7.0.3.
    /// </summary>
    internal static readonly PatchPlan MacArm64 = new(
        QqPlatform.MacOS,
        QqArchitecture.Arm64,
        PatchCatalog.MacArm64Definitions,
        PatchCatalog.MacArm64Profiles,
        static (content, profile) => PatchCatalog.HasValidMacArm64NormalRecallCallTargets(content, profile),
        static (content, _) => PatchCatalog.HasValidMacArm64NormalRecallAnchor(content),
        static _ => null,
        isVerified: false);

    private static readonly PatchPlan[] KnownPlans = [WindowsX64, MacX64, MacArm64, LinuxX64];

    /// <summary>
    /// Gets every plan in publication order.
    /// </summary>
    internal static IReadOnlyList<PatchPlan> All => KnownPlans;

    /// <summary>
    /// Finds the single plan that covers one platform and instruction set.
    /// </summary>
    internal static bool TryGet(QqPlatform platform, QqArchitecture architecture, out PatchPlan plan)
    {
        foreach (var candidate in KnownPlans)
        {
            if (candidate.Platform == platform && candidate.Architecture == architecture)
            {
                plan = candidate;
                return true;
            }
        }

        plan = null!;
        return false;
    }

    /// <summary>
    /// Recognizes both earlier Windows patch generations so they can be upgraded or restored.
    /// </summary>
    private static string? DetectWindowsLegacy(byte[] content)
    {
        if (PatchCatalog.IsPreviousWindowsProfileInstalled(content)
            && PatchCatalog.HasUnmodifiedNormalRecallFunction(content))
        {
            return "检测到旧版 Windows 预览补丁；可从原备份安全升级或恢复。";
        }

        if (PatchCatalog.IsLegacyInstalled(content)
            && PatchCatalog.Profiles.Any(profile => PatchCatalog.HasValidNormalRecallCallTargets(content, profile)))
        {
            return "检测到 0.0.1 旧版补丁；可从原备份安全升级或恢复。";
        }

        return null;
    }

    /// <summary>
    /// Recognizes the incomplete macOS patch set published before the multi-entry-point fix.
    /// </summary>
    private static string? DetectMacLegacy(byte[] content) =>
        PatchCatalog.IsMacLegacyInstalled(content)
            ? "检测到旧版 Mac 预览补丁；可从原备份安全升级或恢复。"
            : null;
}
