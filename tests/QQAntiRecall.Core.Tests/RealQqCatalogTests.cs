using System.Security.Cryptography;
using System.Text.Json;

namespace QQAntiRecall.Core.Tests;

/// <summary>
/// Exercises the shipped catalog against a real QQ installation when this machine has one.
/// </summary>
/// <remarks>
/// These checks never write to the real installation: every write path runs on an isolated copy, and any
/// build the catalog cannot fully classify must be left byte for byte unchanged.
/// </remarks>
public sealed class RealQqCatalogTests
{
    private const string RootEnvironmentVariable = "QQANTIRECALL_REAL_QQ_ROOT";
    private const string DefaultWindowsRoot = @"C:\Program Files\Tencent\QQNT";

    /// <summary>
    /// Verifies a real installed build is scanned, classified, and hashed without any write.
    /// </summary>
    [Fact]
    public async Task InstalledBuild_IsScannedWithoutWriting()
    {
        var installRoot = ResolveInstallRoot();
        if (installRoot is null)
        {
            Assert.Skip($"No real QQ installation is available; set {RootEnvironmentVariable} to run this check.");
            return;
        }

        using var workspace = new RealQqWorkspace();
        var service = workspace.CreateService();
        var before = HashRealTargets(installRoot);
        var scan = await service.ScanAsync(installRoot, TestContext.Current.CancellationToken);

        Assert.True(scan.IsPlatformSupported, scan.Summary);
        Assert.NotEmpty(scan.Targets);
        Assert.False(string.IsNullOrWhiteSpace(scan.Summary));
        Assert.All(scan.Targets, target => Assert.False(string.IsNullOrEmpty(target.Sha256)));
        Assert.Equal(before, HashRealTargets(installRoot));
    }

    /// <summary>
    /// Verifies the real bytes survive a complete cycle, and that an unclassifiable build is never modified.
    /// </summary>
    [Fact]
    public async Task CopiedBuild_IsOnlyModifiedAfterACompleteClassification()
    {
        var installRoot = ResolveInstallRoot();
        if (installRoot is null)
        {
            Assert.Skip($"No real QQ installation is available; set {RootEnvironmentVariable} to run this check.");
            return;
        }

        var version = ReadCurrentVersion(installRoot);
        if (version is null)
        {
            Assert.Skip("The real installation has no configured version.");
            return;
        }

        using var workspace = new RealQqWorkspace();
        var copy = workspace.CopyConfiguredVersion(installRoot, version);
        var service = workspace.CreateService();
        var originalBytes = await File.ReadAllBytesAsync(copy.TargetPath, TestContext.Current.CancellationToken);
        var scan = await service.ScanAsync(copy.InstallRoot, TestContext.Current.CancellationToken);
        var target = Assert.Single(scan.Targets);

        switch (target.State)
        {
            case TargetPatchState.ReadyToInstall:
                var installed = await service.InstallAsync(copy.InstallRoot, TestContext.Current.CancellationToken);
                Assert.True(installed.Succeeded, installed.Message);
                var patchedScan = await service.ScanAsync(copy.InstallRoot, TestContext.Current.CancellationToken);
                Assert.Equal(TargetPatchState.Installed, Assert.Single(patchedScan.Targets).State);

                var restored = await service.RestoreAsync(copy.InstallRoot, TestContext.Current.CancellationToken);
                Assert.True(restored.Succeeded, restored.Message);
                Assert.Equal(originalBytes, await File.ReadAllBytesAsync(copy.TargetPath, TestContext.Current.CancellationToken));
                break;

            case TargetPatchState.Installed:
                var repeated = await service.InstallAsync(copy.InstallRoot, TestContext.Current.CancellationToken);
                Assert.True(repeated.Succeeded, repeated.Message);
                Assert.Equal(originalBytes, await File.ReadAllBytesAsync(copy.TargetPath, TestContext.Current.CancellationToken));
                break;

            default:
                var refused = await service.InstallAsync(copy.InstallRoot, TestContext.Current.CancellationToken);
                Assert.False(refused.Succeeded, Describe(scan));
                Assert.Equal(originalBytes, await File.ReadAllBytesAsync(copy.TargetPath, TestContext.Current.CancellationToken));
                break;
        }
    }

    /// <summary>
    /// Renders every target state so a mismatch explains itself.
    /// </summary>
    private static string Describe(AntiRecallScanResult scan) =>
        scan.Summary
        + Environment.NewLine
        + string.Join(
            Environment.NewLine,
            scan.Targets.Select(target =>
                $"{target.Version} | {target.State} | {target.Detail} | "
                + string.Join(", ", target.Signatures.Select(status =>
                    $"{status.Name}: {status.OriginalMatchCount}/{status.PatchedMatchCount}"))));

    /// <summary>
    /// Hashes every configured wrapper file so a read-only scan can be proven side-effect free.
    /// </summary>
    private static string HashRealTargets(string installRoot)
    {
        var versionsRoot = Path.Combine(installRoot, "versions");
        var hashes = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(versionsRoot).Order(StringComparer.Ordinal))
        {
            var wrapperPath = Path.Combine(directory, "resources", "app", "wrapper.node");
            if (!File.Exists(wrapperPath))
            {
                continue;
            }

            using var stream = File.OpenRead(wrapperPath);
            hashes.Add(Convert.ToHexString(SHA256.HashData(stream)));
        }

        return string.Join(",", hashes);
    }

    /// <summary>
    /// Resolves the QQ installation root this run should inspect.
    /// </summary>
    private static string? ResolveInstallRoot()
    {
        var configured = Environment.GetEnvironmentVariable(RootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured) && HasConfiguration(configured))
        {
            return configured;
        }

        return HasConfiguration(DefaultWindowsRoot) ? DefaultWindowsRoot : null;
    }

    /// <summary>
    /// Reports whether a directory carries the QQ version configuration this tool scans.
    /// </summary>
    private static bool HasConfiguration(string root) =>
        File.Exists(Path.Combine(root, "versions", "config.json"));

    /// <summary>
    /// Reads the version QQ currently runs from its own configuration.
    /// </summary>
    private static string? ReadCurrentVersion(string root)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "versions", "config.json")));
        return document.RootElement.TryGetProperty("curVersion", out var version)
            && version.ValueKind == JsonValueKind.String
                ? version.GetString()
                : null;
    }

    /// <summary>
    /// Owns the isolated copy and backup directory used by one real-binary check.
    /// </summary>
    private sealed class RealQqWorkspace : IDisposable
    {
        private readonly string _root;
        private readonly TestRuntime _runtime;

        /// <summary>
        /// Creates an isolated workspace under the system temporary directory.
        /// </summary>
        internal RealQqWorkspace()
        {
            _root = Path.Combine(Path.GetTempPath(), "qqar-real-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _runtime = new TestRuntime(_root);
        }

        /// <summary>
        /// Creates a service whose backups stay inside this workspace.
        /// </summary>
        internal AntiRecallService CreateService() =>
            new(_runtime, Path.Combine(_root, "backups"));

        /// <summary>
        /// Copies one real configured version into an isolated install root.
        /// </summary>
        internal (string InstallRoot, string TargetPath) CopyConfiguredVersion(string realRoot, string version)
        {
            var installRoot = Path.Combine(_root, "install");
            var versionsRoot = Path.Combine(installRoot, "versions");
            var appDirectory = Path.Combine(versionsRoot, version, "resources", "app");
            Directory.CreateDirectory(appDirectory);
            File.WriteAllText(
                Path.Combine(versionsRoot, "config.json"),
                JsonSerializer.Serialize(new { curVersion = version }));
            File.WriteAllBytes(Path.Combine(installRoot, "QQ.exe"), []);

            var targetPath = Path.Combine(appDirectory, "wrapper.node");
            File.Copy(
                Path.Combine(realRoot, "versions", version, "resources", "app", "wrapper.node"),
                targetPath,
                overwrite: true);
            return (installRoot, targetPath);
        }

        /// <summary>
        /// Removes every file this workspace created.
        /// </summary>
        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A leftover temporary directory never affects the verified result.
            }
        }
    }
}
