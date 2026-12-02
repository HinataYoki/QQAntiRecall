namespace QQAntiRecall.Core.Tests;

/// <summary>
/// Verifies that only layouts confirmed on a running client can be applied.
/// </summary>
public sealed class PlanVerificationTests
{
    /// <summary>
    /// Verifies an unconfirmed arm64 layout is refused instead of guessed.
    /// </summary>
    [Fact]
    public async Task AppleSilicon_IsRefusedWhileTheArm64LayoutIsUnconfirmed()
    {
        using var workspace = new TestWorkspace();
        workspace.Runtime.Platform = QqPlatform.MacOS;
        workspace.Runtime.Architecture = QqArchitecture.Arm64;
        workspace.CreateMacInstall("7.0.3-54395");
        var service = workspace.CreateService();

        var scan = await service.ScanAsync(workspace.InstallRoot, TestContext.Current.CancellationToken);

        Assert.False(scan.IsPlatformSupported);
        Assert.False(scan.CanInstall);
        var install = await service.InstallAsync(workspace.InstallRoot, TestContext.Current.CancellationToken);
        Assert.False(install.Succeeded);
    }

    /// <summary>
    /// Verifies the published plans report the state their release claims.
    /// </summary>
    [Fact]
    public void Plans_ExposeVerificationState()
    {
        Assert.True(PatchPlans.TryGet(QqPlatform.Windows, QqArchitecture.X86_64, out var windows));
        Assert.True(windows.IsVerified);
        Assert.True(PatchPlans.TryGet(QqPlatform.MacOS, QqArchitecture.X86_64, out var mac));
        Assert.True(mac.IsVerified);

        Assert.True(PatchPlans.TryGet(QqPlatform.MacOS, QqArchitecture.Arm64, out var arm64));
        Assert.False(arm64.IsVerified);
    }
}
