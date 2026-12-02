using System.Security.Cryptography;

namespace QQAntiRecall.Core;

/// <summary>
/// Reports the original and patched match counts of one signature on one target file.
/// </summary>
public sealed record PatchProbeSignature(string Name, int OriginalMatches, int PatchedMatches);

/// <summary>
/// Reports how far one recognized profile is from the supplied file.
/// </summary>
public sealed record PatchProbeProfileEvaluation(
    string ProfileName,
    int SatisfiedSignatures,
    int RequiredSignatures,
    IReadOnlyList<string> Deviations);

/// <summary>
/// Describes one independent classification of a native module, whatever the host operating system is.
/// </summary>
public sealed record PatchProbeResult(
    string FilePath,
    long Length,
    string Sha256,
    ExecutableImageInfo Image,
    QqPlatform Platform,
    QqArchitecture Architecture,
    bool PlanAvailable,
    string ReferenceCatalog,
    TargetPatchState State,
    string Detail,
    IReadOnlyList<PatchProbeSignature> Signatures,
    IReadOnlyList<PatchProbeProfileEvaluation> Profiles,
    IReadOnlyList<string> Notes);

/// <summary>
/// Classifies any QQ native module against a chosen patch plan without modifying it or requiring its platform.
/// </summary>
public static class PatchProbe
{
    /// <summary>
    /// Reads one native module and reports every signature count plus the profile verdict.
    /// </summary>
    /// <param name="filePath">The wrapper.node file to inspect.</param>
    /// <param name="platform">The platform whose plan should interpret the file.</param>
    /// <param name="architecture">The instruction set the file is expected to use.</param>
    /// <param name="version">An optional build hint that lets a named profile win a tie.</param>
    /// <param name="cancellationToken">Cancellation checked around the file read.</param>
    /// <returns>The complete, read-only classification.</returns>
    public static async Task<PatchProbeResult> ProbeAsync(
        string filePath,
        QqPlatform platform,
        QqArchitecture architecture,
        string? version = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("未找到要分析的 wrapper.node。", fullPath);
        }

        var image = await ExecutableImageProbe.ReadAsync(fullPath, cancellationToken).ConfigureAwait(false);
        if (platform == QqPlatform.Unsupported)
        {
            platform = InferPlatform(image);
        }

        var content = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
        var sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var notes = new List<string>();

        var planAvailable = PatchPlans.TryGet(platform, architecture, out var plan);
        if (!planAvailable)
        {
            plan = ResolveReferencePlan(platform, architecture);
            if (plan is null)
            {
                notes.Add("没有可用于该平台/架构的参考目录，无法给出计数。");
                return new PatchProbeResult(
                    fullPath,
                    content.LongLength,
                    sha256,
                    image,
                    platform,
                    architecture,
                    PlanAvailable: false,
                    ReferenceCatalog: "无",
                    TargetPatchState.Unsupported,
                    "没有已验证的补丁计划，也没有同平台参考目录。",
                    [],
                    [],
                    notes);
            }

            notes.Add(
                $"没有 {DescribePlatform(platform)}/{DescribeArchitecture(architecture)} 的已验证计划；"
                + $"下面改用参考目录 {DescribePlan(plan)} 计数，结果只用于评估可移植性，不能据此安装。");
        }

        var signatures = plan.Definitions
            .Select(definition => new PatchProbeSignature(
                definition.Name,
                WildcardPattern.FindAll(content, definition.OriginalPattern).Count,
                WildcardPattern.FindAll(content, definition.PatchedPattern).Count))
            .ToArray();
        var statuses = signatures
            .Select(signature => new PatchSignatureStatus(
                signature.Name,
                signature.OriginalMatches,
                signature.PatchedMatches))
            .ToArray();

        var originalProfile = PatchCatalog.FindOriginalProfile(statuses, plan.Profiles, version);
        var patchedProfile = PatchCatalog.FindPatchedProfile(statuses, plan.Profiles, version);
        var allOriginal = originalProfile is not null && plan.IsOriginalComplete(content, originalProfile);
        var allPatched = patchedProfile is not null && plan.IsPatchedComplete(content, patchedProfile);
        var legacyDetail = plan.DetectLegacy(content);
        var noKnownSignature = statuses.All(status => status.OriginalMatchCount == 0 && status.PatchedMatchCount == 0);
        var state = allOriginal
            ? TargetPatchState.ReadyToInstall
            : allPatched
                ? TargetPatchState.Installed
                : legacyDetail is not null
                    ? TargetPatchState.LegacyInstalled
                    : noKnownSignature
                        ? TargetPatchState.Unsupported
                        : TargetPatchState.Inconsistent;
        var detail = state switch
        {
            TargetPatchState.ReadyToInstall => $"原始签名完整匹配（配置 {originalProfile!.Name}）。",
            TargetPatchState.Installed => $"补丁签名完整匹配（配置 {patchedProfile!.Name}）。",
            TargetPatchState.LegacyInstalled => legacyDetail!,
            TargetPatchState.Unsupported => "未匹配到任何已知签名。",
            _ => "签名缺失、重复，或原始与补丁状态混合。",
        };

        var evaluations = plan.Profiles
            .Select(profile => Evaluate(profile, plan.Definitions, signatures))
            .ToArray();

        AddArchitectureNote(notes, image, architecture);
        if (state == TargetPatchState.Unsupported && signatures.Length > 0)
        {
            notes.Add("所有签名均为 0：可能是新版本布局，或该文件与参考目录不是同一编译器产物。");
        }

        return new PatchProbeResult(
            fullPath,
            content.LongLength,
            sha256,
            image,
            platform,
            architecture,
            planAvailable,
            DescribePlan(plan),
            state,
            detail,
            signatures,
            evaluations,
            notes);
    }

    /// <summary>
    /// Measures one profile against the counted signatures.
    /// </summary>
    private static PatchProbeProfileEvaluation Evaluate(
        PatchProfile profile,
        IReadOnlyList<PatchDefinition> definitions,
        IReadOnlyList<PatchProbeSignature> signatures)
    {
        var deviations = new List<string>();
        var satisfied = 0;
        for (var index = 0; index < definitions.Count; index++)
        {
            var signature = signatures[index];
            var expected = profile.ExpectedMatchCounts[index];
            var originalMatches = signature.OriginalMatches == expected && signature.PatchedMatches == 0;
            var patchedMatches = signature.OriginalMatches == 0 && signature.PatchedMatches == expected;
            if (originalMatches || patchedMatches)
            {
                satisfied++;
                continue;
            }

            deviations.Add(
                $"{signature.Name}: 期望 {expected}，实测 原版 {signature.OriginalMatches} / 补丁 {signature.PatchedMatches}");
        }

        return new PatchProbeProfileEvaluation(
            profile.Name,
            satisfied,
            definitions.Count,
            deviations);
    }

    /// <summary>
    /// Chooses the platform whose catalog should interpret one image when the caller did not say.
    /// </summary>
    private static QqPlatform InferPlatform(ExecutableImageInfo image) => image.Format switch
    {
        "PE" => QqPlatform.Windows,
        "Mach-O" => QqPlatform.MacOS,
        "ELF" => QqPlatform.Linux,
        _ => QqPlatform.Windows,
    };

    /// <summary>
    /// Renders one plan as the stable {@code platform/architecture} label used in reports.
    /// </summary>
    private static string DescribePlan(PatchPlan plan) =>
        $"{DescribePlatform(plan.Platform)}/{DescribeArchitecture(plan.Architecture)}";

    /// <summary>
    /// Renders one platform as a stable lower-case name.
    /// </summary>
    internal static string DescribePlatform(QqPlatform platform) => platform switch
    {
        QqPlatform.Windows => "windows",
        QqPlatform.MacOS => "macos",
        QqPlatform.Linux => "linux",
        _ => "unsupported",
    };

    /// <summary>
    /// Renders one instruction set as a stable lower-case name.
    /// </summary>
    internal static string DescribeArchitecture(QqArchitecture architecture) => architecture switch
    {
        QqArchitecture.X86_64 => "x86_64",
        QqArchitecture.Arm64 => "arm64",
        _ => "unknown",
    };

    /// <summary>
    /// Picks the closest published catalog when no plan exists for the requested pair.
    /// </summary>
    private static PatchPlan? ResolveReferencePlan(QqPlatform platform, QqArchitecture architecture)
    {
        var samePlatform = PatchPlans.All.FirstOrDefault(candidate => candidate.Platform == platform);
        if (samePlatform is not null)
        {
            return samePlatform;
        }

        return PatchPlans.All.FirstOrDefault(candidate => candidate.Architecture == architecture)
            ?? PatchPlans.All.FirstOrDefault();
    }

    /// <summary>
    /// Warns when the file header disagrees with the requested instruction set.
    /// </summary>
    private static void AddArchitectureNote(List<string> notes, ExecutableImageInfo image, QqArchitecture architecture)
    {
        var expected = architecture switch
        {
            QqArchitecture.X86_64 => "x86_64",
            QqArchitecture.Arm64 => "arm64",
            _ => null,
        };
        if (expected is null || image.Architecture.Contains(expected, StringComparison.Ordinal))
        {
            return;
        }

        notes.Add($"文件头识别为 {image.Format} / {image.Architecture}，与请求的 {expected} 不一致；签名通常不会跨架构命中。");
    }
}
