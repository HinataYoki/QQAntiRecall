using System.Buffers.Binary;

namespace QQAntiRecall.Core.Tests;

/// <summary>
/// Exercises the Linux layout end to end through the public service surface.
/// </summary>
public sealed class LinuxPlatformTests
{
    /// <summary>
    /// Verifies a Linux install scans, installs, and restores byte for byte.
    /// </summary>
    [Fact]
    public async Task InstallAndRestore_RoundTripsOnTheLinuxLayout()
    {
        using var workspace = new TestWorkspace();
        workspace.Runtime.Platform = QqPlatform.Linux;
        var targetPath = workspace.CreateLinuxInstall("3.2.35-261103");
        var service = workspace.CreateService();
        var original = await File.ReadAllBytesAsync(targetPath);

        var scan = await service.ScanAsync(workspace.InstallRoot);
        Assert.True(scan.IsPlatformSupported, scan.Summary);
        Assert.Equal(TargetPatchState.ReadyToInstall, Assert.Single(scan.Targets).State);

        var installed = await service.InstallAsync(workspace.InstallRoot);
        Assert.True(installed.Succeeded, installed.Message);
        var patchedScan = await service.ScanAsync(workspace.InstallRoot);
        Assert.Equal(TargetPatchState.Installed, Assert.Single(patchedScan.Targets).State);

        var restored = await service.RestoreAsync(workspace.InstallRoot);
        Assert.True(restored.Succeeded, restored.Message);
        Assert.Equal(original, await File.ReadAllBytesAsync(targetPath));
    }

    /// <summary>
    /// Verifies a notification call that no longer reaches the helper is refused instead of patched.
    /// </summary>
    [Fact]
    public async Task Scan_RejectsACallThatDoesNotReachTheHelper()
    {
        using var workspace = new TestWorkspace();
        workspace.Runtime.Platform = QqPlatform.Linux;
        var targetPath = workspace.CreateLinuxInstall("3.2.35-261103");

        var content = await File.ReadAllBytesAsync(targetPath);
        var definition = PatchCatalog.LinuxNormalRecallCallDefinitions[0];
        var match = Assert.Single(WildcardPattern.FindAll(content, definition.OriginalPattern));
        BinaryPrimitives.WriteInt32LittleEndian(
            content.AsSpan(match + definition.PatchOffset + 1, sizeof(int)),
            0);
        await File.WriteAllBytesAsync(targetPath, content);

        var service = workspace.CreateService();
        var scan = await service.ScanAsync(workspace.InstallRoot);

        Assert.True(scan.IsPlatformSupported, scan.Summary);
        Assert.Equal(TargetPatchState.Inconsistent, Assert.Single(scan.Targets).State);
        Assert.False(scan.CanInstall);

        var refused = await service.InstallAsync(workspace.InstallRoot);
        Assert.False(refused.Succeeded);
        Assert.Equal(content, await File.ReadAllBytesAsync(targetPath));
    }

    /// <summary>
    /// Verifies the real Linux package installs and restores byte for byte when a sample is supplied.
    /// </summary>
    [Fact]
    public async Task RealLinuxPackage_InstallsAndRestores()
    {
        var samplePath = Environment.GetEnvironmentVariable("QQANTIRECALL_LINUX_SAMPLE");
        if (string.IsNullOrWhiteSpace(samplePath) || !File.Exists(samplePath))
        {
            Assert.Skip("Set QQANTIRECALL_LINUX_SAMPLE to a real Linux wrapper.node to run this check.");
            return;
        }

        using var workspace = new TestWorkspace();
        workspace.Runtime.Platform = QqPlatform.Linux;
        var targetPath = workspace.CreateLinuxInstall("3.2.35-261103");
        var original = await File.ReadAllBytesAsync(samplePath);
        await File.WriteAllBytesAsync(targetPath, original);

        var service = workspace.CreateService();
        var scan = await service.ScanAsync(workspace.InstallRoot);
        Assert.True(scan.IsPlatformSupported, scan.Summary);
        Assert.Equal(TargetPatchState.ReadyToInstall, Assert.Single(scan.Targets).State);

        var installed = await service.InstallAsync(workspace.InstallRoot);
        Assert.True(installed.Succeeded, installed.Message);
        var patchedScan = await service.ScanAsync(workspace.InstallRoot);
        Assert.Equal(TargetPatchState.Installed, Assert.Single(patchedScan.Targets).State);

        var restored = await service.RestoreAsync(workspace.InstallRoot);
        Assert.True(restored.Succeeded, restored.Message);
        Assert.Equal(original, await File.ReadAllBytesAsync(targetPath));
    }
}

