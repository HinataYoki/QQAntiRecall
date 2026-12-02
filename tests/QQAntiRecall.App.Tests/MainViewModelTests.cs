using QQAntiRecall.App.Services;
using QQAntiRecall.App.ViewModels;
using QQAntiRecall.Core;

namespace QQAntiRecall.App.Tests;

public sealed class MainViewModelTests
{
    /// <summary>
    /// Verifies that production startup discovers, scans, and maps actionable targets.
    /// </summary>
    [Fact]
    public async Task Initialization_DiscoversAndScansInstallRoot()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());

        await viewModel.Initialization;

        Assert.Equal(@"D:\Tencent\QQNT", viewModel.InstallPath);
        Assert.Single(viewModel.Targets);
        Assert.True(viewModel.HasTargets);
        Assert.False(viewModel.HasNoTargets);
        Assert.True(viewModel.CanInstall);
        Assert.True(viewModel.IsStatusSuccess);
        Assert.Equal("版本已核验，安装前会自动备份。", viewModel.StatusDetail);
        Assert.Contains("原始 1 / 已补丁 0", Assert.Single(viewModel.Targets).SignatureSummary);
        Assert.Equal(1, core.ScanCallCount);
    }

    /// <summary>
    /// Verifies returning to the window refreshes QQ process state changed outside the application.
    /// </summary>
    [Fact]
    public async Task RefreshFromHostAsync_WhenQqStartedExternally_UpdatesRunningState()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());
        await viewModel.Initialization;

        Assert.False(viewModel.IsQqRunning);
        Assert.True(viewModel.ShowStandardInstallAction);

        core.ScanResult = CreateScan(isQqRunning: true);
        await viewModel.RefreshFromHostAsync();

        Assert.Equal(2, core.ScanCallCount);
        Assert.True(viewModel.IsQqRunning);
        Assert.True(viewModel.ShowCloseQqAndInstall);
        Assert.False(viewModel.ShowStandardInstallAction);
        Assert.Equal("QQ 正在运行", viewModel.StatusTitle);
    }

    /// <summary>
    /// Verifies a recognized 0.0.1 target is presented as an actionable upgrade instead of an error.
    /// </summary>
    [Fact]
    public async Task Initialization_LegacyPatchIsPresentedAsUpgrade()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(
                canInstall: true,
                canRestore: true,
                state: TargetPatchState.LegacyInstalled),
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());

        await viewModel.Initialization;

        var target = Assert.Single(viewModel.Targets);
        Assert.Equal("可升级", target.StatusLabel);
        Assert.True(target.IsReady);
        Assert.True(viewModel.CanInstall);
        Assert.True(viewModel.CanRestore);
        Assert.Equal("检测到可升级的旧版补丁", viewModel.StatusTitle);
        Assert.True(viewModel.IsStatusWarning);
    }

    /// <summary>
    /// Verifies that declining installation leaves the core service untouched.
    /// </summary>
    [Fact]
    public async Task InstallCommand_WhenConfirmationDeclined_DoesNotInstall()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        FakeUserInteractionService interaction = new() { ConfirmInstallResult = false };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), interaction);
        await viewModel.Initialization;

        await viewModel.InstallCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.InstallConfirmationCount);
        Assert.Equal(0, core.InstallCallCount);
        Assert.True(viewModel.CanInstall);
    }

    /// <summary>
    /// Verifies a core safety refusal is not presented as a successful installation.
    /// </summary>
    [Fact]
    public async Task InstallCommand_WhenCoreRefuses_PreservesWarningStatus()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
            InstallSucceeded = false,
            InstallMessage = "安装已拒绝：预检后目标状态发生变化。",
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());
        await viewModel.Initialization;

        await viewModel.InstallCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsStatusSuccess);
        Assert.True(viewModel.IsStatusWarning);
        Assert.Contains("安装已拒绝", viewModel.StatusDetail);
    }

    /// <summary>
    /// Verifies a successful closed-QQ installation exposes the launch action instead of restarting automatically.
    /// </summary>
    [Fact]
    public async Task InstallCommand_WhenSucceeded_OffersLaunchAndKeepsQqStopped()
    {
        AntiRecallScanResult installedScan = CreateScan(
            state: TargetPatchState.Installed,
            canLaunchQq: true);
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
            InstallResult = new PatchOperationResult(
                installedScan,
                "防撤回已安装。",
                Succeeded: true),
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());
        await viewModel.Initialization;

        await viewModel.InstallCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsQqRunning);
        Assert.True(viewModel.IsPatchInstalled);
        Assert.True(viewModel.ShowLaunchQqAction);
        Assert.True(viewModel.CanLaunchQqAction);
        Assert.False(viewModel.ShowStandardInstallAction);
        Assert.Equal("安装完成", viewModel.StatusTitle);
    }

    /// <summary>
    /// Verifies a running QQ exposes the dedicated action and completes the confirmed close-install workflow.
    /// </summary>
    [Fact]
    public async Task CloseQqAndInstallCommand_WhenQqIsRunning_LeavesQqStoppedAndOffersLaunch()
    {
        AntiRecallScanResult runningScan = CreateScan(isQqRunning: true);
        AntiRecallScanResult installedScan = CreateScan(
            state: TargetPatchState.Installed,
            canLaunchQq: true);
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = runningScan,
            CloseQqAndInstallResult = new PatchOperationResult(
                installedScan,
                "防撤回已安装。QQ 已保持关闭，可点击“启动 QQ”。",
                Succeeded: true),
        };
        FakeUserInteractionService interaction = new();
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), interaction);
        await viewModel.Initialization;

        Assert.True(viewModel.IsQqRunning);
        Assert.True(viewModel.ShowCloseQqAndInstall);
        Assert.False(viewModel.ShowStandardInstallAction);
        Assert.True(viewModel.CanCloseQqAndInstall);
        Assert.False(viewModel.CanInstall);
        Assert.Equal("QQ 正在运行", viewModel.StatusTitle);
        Assert.Contains("完成后保持关闭", viewModel.StatusDetail);
        Assert.True(viewModel.IsStatusWarning);

        await viewModel.CloseQqAndInstallCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.CloseQqAndInstallConfirmationCount);
        Assert.Equal(1, core.CloseQqAndInstallCallCount);
        Assert.True(viewModel.IsStatusSuccess);
        Assert.Equal("安装完成，QQ 已关闭", viewModel.StatusTitle);
        Assert.False(viewModel.IsQqRunning);
        Assert.True(viewModel.ShowLaunchQqAction);
        Assert.True(viewModel.CanLaunchQqAction);
        Assert.Equal("历史备份可用", viewModel.BackupStatus);
    }

    /// <summary>
    /// Verifies declining the process-close confirmation never reaches the core workflow.
    /// </summary>
    [Fact]
    public async Task CloseQqAndInstallCommand_WhenConfirmationDeclined_DoesNotCloseOrInstall()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(isQqRunning: true),
        };
        FakeUserInteractionService interaction = new() { ConfirmCloseQqAndInstallResult = false };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), interaction);
        await viewModel.Initialization;

        await viewModel.CloseQqAndInstallCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.CloseQqAndInstallConfirmationCount);
        Assert.Equal(0, core.CloseQqAndInstallCallCount);
        Assert.True(viewModel.IsQqRunning);
        Assert.True(viewModel.ShowCloseQqAndInstall);
    }

    /// <summary>
    /// Verifies the post-install launch action starts QQ once and immediately refreshes the process UI.
    /// </summary>
    [Fact]
    public async Task LaunchQqCommand_WhenPatchIsInstalled_LaunchesAndHidesAction()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(
                state: TargetPatchState.Installed,
                canLaunchQq: true),
            LaunchResult = new QqLaunchResult("QQ 已启动。", Succeeded: true),
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());
        await viewModel.Initialization;

        Assert.True(viewModel.ShowLaunchQqAction);
        Assert.True(viewModel.CanLaunchQqAction);

        await viewModel.LaunchQqCommand.ExecuteAsync(null);

        Assert.Equal(1, core.LaunchQqCallCount);
        Assert.True(viewModel.IsQqRunning);
        Assert.False(viewModel.ShowLaunchQqAction);
        Assert.Equal("QQ 已启动", viewModel.StatusTitle);
        Assert.True(viewModel.IsStatusSuccess);
        Assert.True(viewModel.ShowIdleFooter);
    }

    /// <summary>
    /// Verifies a launch failure remains actionable and never pretends the process was started.
    /// </summary>
    [Fact]
    public async Task LaunchQqCommand_WhenLaunchFails_KeepsActionAvailable()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(
                state: TargetPatchState.Installed,
                canLaunchQq: true),
            LaunchResult = new QqLaunchResult("QQ 启动失败：访问被拒绝。"),
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());
        await viewModel.Initialization;

        await viewModel.LaunchQqCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsQqRunning);
        Assert.True(viewModel.ShowLaunchQqAction);
        Assert.Equal("QQ 未能启动", viewModel.StatusTitle);
        Assert.True(viewModel.IsStatusError);
    }

    /// <summary>
    /// Verifies a running QQ is closed before the pending integrity self-check is disabled.
    /// </summary>
    [Fact]
    public async Task CloseQqApplyIntegrityCommand_WhenQqIsRunning_ClosesThenAppliesIntegrity()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true, isQqRunning: true),
            CloseQqResult = new QqCloseResult(
                CreateScan(canInstall: true),
                "QQ 已完全关闭，未修改任何 QQ 文件。",
                Succeeded: true),
        };
        QqntIntegrityScanResult patchedScan = FakeQqntIntegrityService.CreateIntegrityScan(
            QqntIntegrityState.Patched,
            canApply: false,
            canRestore: true);
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(
                isQqRunning: true),
            ApplyResult = new QqntIntegrityOperationResult(
                patchedScan,
                "已关闭 1 个 QQNT.dll 的完整性自检。",
                Succeeded: true),
        };
        FakeUserInteractionService interaction = new();
        MainViewModel viewModel = new(core, integrity, interaction);
        await viewModel.Initialization;

        Assert.True(viewModel.ShowCloseQqApplyIntegrityAction);
        Assert.True(viewModel.CanCloseQqApplyIntegrity);
        Assert.False(viewModel.ShowApplyIntegrityAction);

        await viewModel.CloseQqApplyIntegrityCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.CloseQqForIntegrityConfirmationCount);
        Assert.Equal(1, core.CloseQqCallCount);
        Assert.Equal(1, integrity.ApplyCallCount);
        Assert.False(viewModel.IsQqRunning);
        Assert.Equal("自检已关闭，QQ 保持关闭", viewModel.StatusTitle);
        Assert.True(viewModel.ShowStandardInstallAction);
    }

    /// <summary>
    /// Verifies declining the close-for-integrity confirmation leaves QQ running and files untouched.
    /// </summary>
    [Fact]
    public async Task CloseQqApplyIntegrityCommand_WhenConfirmationDeclined_DoesNotClose()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true, isQqRunning: true),
        };
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(
                isQqRunning: true),
        };
        FakeUserInteractionService interaction = new() { ConfirmCloseQqForIntegrityResult = false };
        MainViewModel viewModel = new(core, integrity, interaction);
        await viewModel.Initialization;

        await viewModel.CloseQqApplyIntegrityCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.CloseQqForIntegrityConfirmationCount);
        Assert.Equal(0, core.CloseQqCallCount);
        Assert.Equal(0, integrity.ApplyCallCount);
        Assert.True(viewModel.IsQqRunning);
    }

    /// <summary>
    /// Verifies that declining restore leaves the verified backup untouched.
    /// </summary>
    [Fact]
    public async Task RestoreCommand_WhenConfirmationDeclined_DoesNotRestore()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canRestore: true, state: TargetPatchState.Installed),
        };
        FakeUserInteractionService interaction = new() { ConfirmRestoreResult = false };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), interaction);
        await viewModel.Initialization;

        await viewModel.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.RestoreConfirmationCount);
        Assert.Equal(0, core.RestoreCallCount);
        Assert.True(viewModel.CanRestore);
    }

    /// <summary>
    /// Verifies that scan exceptions become actionable Chinese error state and never escape the command.
    /// </summary>
    [Fact]
    public async Task ScanError_IsCapturedAsActionableStatus()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanException = new UnauthorizedAccessException("denied"),
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());

        await viewModel.Initialization;

        Assert.True(viewModel.IsStatusError);
        Assert.Equal("自动检测失败", viewModel.StatusTitle);
        Assert.Contains("管理员", viewModel.StatusDetail);
        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.CanInstall);
        Assert.False(viewModel.CanRestore);
    }

    /// <summary>
    /// Verifies command availability and public action flags while a scan is in flight.
    /// </summary>
    [Fact]
    public async Task ScanCommand_WhileBusy_DisablesAllMutatingCommands()
    {
        TaskCompletionSource<AntiRecallScanResult> pendingScan =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeAntiRecallService core = new() { PendingScan = pendingScan.Task };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService())
        {
            InstallPath = @"D:\Tencent\QQNT",
        };
        await viewModel.Initialization;

        Task commandTask = viewModel.ScanCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.BrowseCommand.CanExecute(null));
        Assert.False(viewModel.ScanCommand.CanExecute(null));
        Assert.False(viewModel.InstallCommand.CanExecute(null));
        Assert.False(viewModel.RestoreCommand.CanExecute(null));

        pendingScan.SetResult(CreateScan(canInstall: true));
        await commandTask;

        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.ScanCommand.CanExecute(null));
        Assert.True(viewModel.InstallCommand.CanExecute(null));
    }

    /// <summary>
    /// Verifies that selecting a directory updates the path and immediately scans it.
    /// </summary>
    [Fact]
    public async Task BrowseCommand_WhenDirectorySelected_ScansSelection()
    {
        FakeAntiRecallService core = new()
        {
            ScanResult = CreateScan(canInstall: true, installRoot: @"E:\Apps\QQ"),
        };
        FakeUserInteractionService interaction = new() { SelectedPath = @"E:\Apps\QQ" };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), interaction);
        await viewModel.Initialization;

        await viewModel.BrowseCommand.ExecuteAsync(null);

        Assert.Equal(@"E:\Apps\QQ", viewModel.InstallPath);
        Assert.Equal(1, core.ScanCallCount);
        Assert.True(viewModel.CanInstall);
    }

    /// <summary>
    /// Verifies the backup directory command delegates the exact core-owned path to the platform launcher.
    /// </summary>
    [Fact]
    public async Task OpenBackupDirectoryCommand_OpensCoreBackupPath()
    {
        FakeAntiRecallService core = new() { BackupDirectoryPath = @"C:\Data\QQAntiRecall\backups" };
        FakeUserInteractionService interaction = new();
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), interaction);
        await viewModel.Initialization;

        await viewModel.OpenBackupDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(core.BackupDirectoryPath, interaction.OpenedDirectoryPath);
    }

    /// <summary>
    /// Verifies cleanup previews exact identifiers, confirms their count and size, and passes only those identifiers for deletion.
    /// </summary>
    [Fact]
    public async Task CleanupBackupsCommand_WhenConfirmed_DeletesPreviewedIdentifiers()
    {
        string[] backupIds = ["old-backup", "duplicate-backup"];
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(),
            CleanupPreview = new BackupCleanupPreview(backupIds, 4096, 1, 0),
            CleanupResult = new BackupCleanupResult(
                2,
                4096,
                0,
                "已清理 2 个旧备份。当前版本可用备份已保留。",
                Succeeded: true),
        };
        FakeUserInteractionService interaction = new();
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), interaction);
        await viewModel.Initialization;

        await viewModel.CleanupBackupsCommand.ExecuteAsync(null);

        Assert.Equal(1, core.CleanupPreviewCallCount);
        Assert.Equal(1, interaction.BackupCleanupConfirmationCount);
        Assert.Equal(2, interaction.LastBackupCleanupCount);
        Assert.Equal(4096, interaction.LastBackupCleanupBytes);
        Assert.Equal(backupIds, core.ApprovedBackupIds);
        Assert.Equal("备份清理完成", viewModel.StatusTitle);
        Assert.False(viewModel.IsBusy);
    }

    /// <summary>
    /// Verifies declining the exact cleanup preview never invokes the destructive core operation.
    /// </summary>
    [Fact]
    public async Task CleanupBackupsCommand_WhenConfirmationDeclined_DoesNotDelete()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(),
            CleanupPreview = new BackupCleanupPreview(["old-backup"], 1024, 1, 0),
        };
        FakeUserInteractionService interaction = new() { ConfirmBackupCleanupResult = false };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), interaction);
        await viewModel.Initialization;

        await viewModel.CleanupBackupsCommand.ExecuteAsync(null);

        Assert.Equal(0, core.CleanupCallCount);
        Assert.False(viewModel.IsBusy);
    }

    /// <summary>
    /// Verifies startup maps the QQNT.dll integrity state into its own section without touching patch state.
    /// </summary>
    [Fact]
    public async Task Initialization_MapsIntegrityStateIntoSeparateSection()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(),
        };
        MainViewModel viewModel = new(core, integrity, new FakeUserInteractionService());

        await viewModel.Initialization;

        var target = Assert.Single(viewModel.IntegrityTargets);
        Assert.Equal("检测有效", target.StatusLabel);
        Assert.Equal("检测有效", target.StateLabel);
        Assert.True(target.IsReady);
        Assert.False(target.IsPatched);
        Assert.False(target.HasBackup);
        Assert.Equal("操作前自动备份", target.BackupLabel);
        Assert.True(viewModel.HasIntegrityTargets);
        Assert.False(viewModel.HasNoIntegrityTargets);
        Assert.Equal("检测有效，等待处理", viewModel.IntegrityStatus);
        Assert.True(viewModel.IsIntegrityWarning);
        Assert.False(viewModel.IsIntegritySuccess);
        Assert.True(viewModel.CanApplyIntegrity);
        Assert.False(viewModel.CanRestoreIntegrity);
        Assert.Equal("先关闭完整性自检", viewModel.StatusTitle);
        Assert.True(viewModel.IntegrityBlocksPatch);
        Assert.False(viewModel.CanInstall);
        Assert.Equal(1, integrity.ScanCallCount);
    }

    /// <summary>
    /// Verifies a confirmed integrity apply reaches the core service and reports success.
    /// </summary>
    [Fact]
    public async Task ApplyIntegrityCommand_WhenConfirmed_DisablesSelfCheck()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        QqntIntegrityScanResult patchedScan = FakeQqntIntegrityService.CreateIntegrityScan(
            QqntIntegrityState.Patched,
            canApply: false,
            canRestore: true);
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(),
            ApplyResult = new QqntIntegrityOperationResult(
                patchedScan,
                "已关闭 1 个 QQNT.dll 的完整性自检，QQ 不会再因补丁而自动退出。",
                Succeeded: true),
        };
        FakeUserInteractionService interaction = new();
        MainViewModel viewModel = new(core, integrity, interaction);
        await viewModel.Initialization;

        Assert.True(viewModel.CanApplyIntegrity);

        await viewModel.ApplyIntegrityCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.IntegrityApplyConfirmationCount);
        Assert.Equal(1, integrity.ApplyCallCount);
        var target = Assert.Single(viewModel.IntegrityTargets);
        Assert.Equal("已关闭", target.StatusLabel);
        Assert.True(target.IsPatched);
        Assert.True(target.HasBackup);
        Assert.Equal("原始字节可还原", target.BackupLabel);
        Assert.True(viewModel.IsIntegritySuccess);
        Assert.Equal("完整性自检已关闭", viewModel.IntegrityStatus);
        Assert.Contains("完整性自检", viewModel.IntegrityDetail);
        Assert.False(viewModel.CanApplyIntegrity);
        Assert.True(viewModel.CanRestoreIntegrity);
        Assert.False(viewModel.IsBusy);
        Assert.Equal("自检已关闭，可以安装防撤回", viewModel.StatusTitle);
    }

    /// <summary>
    /// Verifies declining the integrity confirmation never invokes the core operation.
    /// </summary>
    [Fact]
    public async Task ApplyIntegrityCommand_WhenConfirmationDeclined_DoesNotModify()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(),
        };
        FakeUserInteractionService interaction = new() { ConfirmIntegrityApplyResult = false };
        MainViewModel viewModel = new(core, integrity, interaction);
        await viewModel.Initialization;

        await viewModel.ApplyIntegrityCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.IntegrityApplyConfirmationCount);
        Assert.Equal(0, integrity.ApplyCallCount);
        Assert.True(viewModel.CanApplyIntegrity);
    }

    /// <summary>
    /// Verifies the integrity restore path reaches the core service and reports its refreshed state.
    /// </summary>
    [Fact]
    public async Task RestoreIntegrityCommand_WhenConfirmed_RestoresOriginalBytes()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canRestore: true, state: TargetPatchState.Installed),
        };
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(
                QqntIntegrityState.Patched,
                canApply: false,
                canRestore: true),
            RestoreResult = new QqntIntegrityOperationResult(
                FakeQqntIntegrityService.CreateIntegrityScan(),
                "已从备份还原 1 个 QQNT.dll。",
                Succeeded: true),
        };
        FakeUserInteractionService interaction = new();
        MainViewModel viewModel = new(core, integrity, interaction);
        await viewModel.Initialization;

        Assert.True(viewModel.CanRestoreIntegrity);

        await viewModel.RestoreIntegrityCommand.ExecuteAsync(null);

        Assert.Equal(1, interaction.IntegrityRestoreConfirmationCount);
        Assert.Equal(1, integrity.RestoreCallCount);
        var target = Assert.Single(viewModel.IntegrityTargets);
        Assert.Equal("检测有效", target.StatusLabel);
        Assert.True(viewModel.IsIntegrityWarning);
        Assert.Equal("已从备份还原 1 个 QQNT.dll。", viewModel.IntegrityDetail);
    }

    /// <summary>
    /// Verifies a running QQ plus a pending integrity check offers only the safe close-and-repair action.
    /// </summary>
    [Fact]
    public async Task Initialization_WhenQqIsRunningAndIntegrityIsPending_OffersCloseAndRepair()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true, isQqRunning: true),
        };
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(
                QqntIntegrityState.ReadyToPatch,
                canApply: false,
                isQqRunning: true),
        };
        MainViewModel viewModel = new(core, integrity, new FakeUserInteractionService());

        await viewModel.Initialization;

        Assert.True(viewModel.IsQqRunning);
        Assert.True(viewModel.IsIntegrityPending);
        Assert.True(viewModel.IntegrityBlocksPatch);
        Assert.False(viewModel.CanInstall);
        Assert.False(viewModel.CanCloseQqAndInstall);
        Assert.False(viewModel.CanApplyIntegrity);
        Assert.False(viewModel.ShowStandardInstallAction);
        Assert.False(viewModel.ShowCloseQqAndInstall);
        Assert.True(viewModel.ShowCloseQqApplyIntegrityAction);
        Assert.True(viewModel.CanCloseQqApplyIntegrity);
        Assert.False(viewModel.ShowApplyIntegrityAction);
        Assert.Equal("QQ 正在运行 · 先处理自检", viewModel.StatusTitle);
    }

    /// <summary>
    /// Verifies an idle QQ requires the self-check to be disabled before offering patch installation.
    /// </summary>
    [Fact]
    public async Task Initialization_WhenIntegrityIsPending_RequiresIntegrityBeforeInstall()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(),
        };
        MainViewModel viewModel = new(core, integrity, new FakeUserInteractionService());

        await viewModel.Initialization;

        Assert.True(viewModel.CanApplyIntegrity);
        Assert.False(viewModel.CanInstall);
        Assert.False(viewModel.ShowStandardInstallAction);
        Assert.True(viewModel.ShowApplyIntegrityAction);
        Assert.Equal("先关闭完整性自检", viewModel.StatusTitle);
        Assert.True(viewModel.IsStatusWarning);
    }

    /// <summary>
    /// Verifies an unfamiliar QQNT.dll layout blocks installation and exposes a recoverable error.
    /// </summary>
    [Fact]
    public async Task Initialization_WhenIntegrityLayoutIsUnsupported_BlocksPatch()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        FakeQqntIntegrityService integrity = new()
        {
            ScanResult = FakeQqntIntegrityService.CreateIntegrityScan(
                QqntIntegrityState.Unsupported,
                canApply: false,
                canRestore: false),
        };
        MainViewModel viewModel = new(core, integrity, new FakeUserInteractionService());

        await viewModel.Initialization;

        Assert.True(viewModel.IsIntegrityBlocked);
        Assert.True(viewModel.IntegrityBlocksPatch);
        Assert.False(viewModel.CanInstall);
        Assert.False(viewModel.CanApplyIntegrity);
        Assert.False(viewModel.ShowStandardInstallAction);
        Assert.True(viewModel.IsIntegrityError);
        Assert.Equal("存在未识别的文件", viewModel.IntegrityStatus);
        Assert.Equal("无法安全验证完整性自检", viewModel.StatusTitle);
        Assert.True(viewModel.IsStatusError);
    }

    /// <summary>
    /// Verifies an installed patch has no competing install or automated close-install action.
    /// </summary>
    [Fact]
    public async Task Initialization_WhenPatchIsInstalled_HidesInstallActions()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(
                canRestore: true,
                state: TargetPatchState.Installed),
        };
        MainViewModel viewModel = new(core, new FakeQqntIntegrityService(), new FakeUserInteractionService());

        await viewModel.Initialization;

        Assert.True(viewModel.IsPatchInstalled);
        Assert.True(viewModel.CanRestore);
        Assert.False(viewModel.CanInstall);
        Assert.False(viewModel.ShowStandardInstallAction);
        Assert.False(viewModel.ShowCloseQqAndInstall);
        Assert.Equal("防撤回已启用", viewModel.StatusTitle);
    }

    /// <summary>
    /// Verifies an integrity scan failure is reported in both sections and blocks the unsafe patch workflow.
    /// </summary>
    [Fact]
    public async Task Initialization_WhenIntegrityScanFails_BlocksPatchUntilRiskIsKnown()
    {
        FakeAntiRecallService core = new()
        {
            DiscoveredPath = @"D:\Tencent\QQNT",
            ScanResult = CreateScan(canInstall: true),
        };
        FakeQqntIntegrityService integrity = new()
        {
            ScanException = new UnauthorizedAccessException("denied"),
        };
        MainViewModel viewModel = new(core, integrity, new FakeUserInteractionService());

        await viewModel.Initialization;

        Assert.Empty(viewModel.IntegrityTargets);
        Assert.True(viewModel.HasNoIntegrityTargets);
        Assert.Equal("扫描失败", viewModel.IntegrityStatus);
        Assert.Contains("denied", viewModel.IntegrityDetail);
        Assert.True(viewModel.IsIntegrityError);
        Assert.False(viewModel.CanApplyIntegrity);
        Assert.False(viewModel.CanRestoreIntegrity);
        Assert.False(viewModel.CanInstall);
        Assert.True(viewModel.IntegrityBlocksPatch);
        Assert.Equal("无法安全验证完整性自检", viewModel.StatusTitle);
        Assert.True(viewModel.IsStatusError);
        Assert.False(viewModel.ShowStandardInstallAction);
        Assert.False(viewModel.ShowCloseQqAndInstall);
    }

    /// <summary>
    /// Creates a deterministic core scan snapshot without accessing real QQ files.
    /// </summary>
    private static AntiRecallScanResult CreateScan(
        bool canInstall = false,
        bool canRestore = false,
        TargetPatchState state = TargetPatchState.ReadyToInstall,
        string installRoot = @"D:\Tencent\QQNT",
        bool isQqRunning = false,
        bool canLaunchQq = false)
    {
        TargetScanResult target = new(
            "9.9.33-51552",
            Path.Combine(installRoot, "versions", "9.9.33-51552", "wrapper.node"),
            state,
            "ABCDEF",
            [new PatchSignatureStatus("普通撤回", 1, 0)],
            "签名验证完成");

        return new AntiRecallScanResult(
            installRoot,
            IsPlatformSupported: true,
            IsQqRunning: isQqRunning,
            [target],
            state is TargetPatchState.Installed or TargetPatchState.LegacyInstalled ? "backup-1" : null,
            canInstall && !isQqRunning,
            canRestore && !isQqRunning,
            state switch
            {
                TargetPatchState.Installed => "所有目标均已安装。",
                TargetPatchState.LegacyInstalled => "检测到可升级的旧版补丁。",
                _ => "目标可以安全安装。",
            },
            canLaunchQq);
    }

    /// <summary>
    /// In-memory core fake used to isolate ViewModel behavior from files and processes.
    /// </summary>
    private sealed class FakeAntiRecallService : IAntiRecallService
    {
        public string BackupDirectoryPath { get; init; } = @"C:\Data\QQAntiRecall\backups";

        public string? DiscoveredPath { get; init; }

        public AntiRecallScanResult ScanResult { get; set; } = new(
            string.Empty,
            IsPlatformSupported: true,
            IsQqRunning: false,
            [],
            LatestBackupId: null,
            CanInstall: false,
            CanRestore: false,
            "未找到目标。");

        public Exception? ScanException { get; init; }

        public Task<AntiRecallScanResult>? PendingScan { get; init; }

        public int ScanCallCount { get; private set; }

        public int InstallCallCount { get; private set; }

        public int RestoreCallCount { get; private set; }

        public int CloseQqAndInstallCallCount { get; private set; }

        public int CloseQqCallCount { get; private set; }

        public int LaunchQqCallCount { get; private set; }

        public int CleanupPreviewCallCount { get; private set; }

        public int CleanupCallCount { get; private set; }

        public BackupCleanupPreview CleanupPreview { get; init; } = new([], 0, 0, 0);

        public BackupCleanupResult CleanupResult { get; init; } = new(
            0,
            0,
            0,
            "没有旧备份。",
            Succeeded: true);

        public IReadOnlyCollection<string> ApprovedBackupIds { get; private set; } = [];

        public bool InstallSucceeded { get; init; } = true;

        public string InstallMessage { get; init; } = "安装成功。";

        public PatchOperationResult? InstallResult { get; init; }

        public PatchOperationResult? CloseQqAndInstallResult { get; init; }

        public QqCloseResult? CloseQqResult { get; init; }

        public QqLaunchResult? LaunchResult { get; init; }

        /// <summary>
        /// Returns the configured discovery result without touching the filesystem.
        /// </summary>
        public string? FindInstallRoot() => DiscoveredPath;

        /// <summary>
        /// Returns, delays, or throws the configured scan behavior.
        /// </summary>
        public async Task<AntiRecallScanResult> ScanAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            ScanCallCount++;
            if (ScanException is not null)
            {
                throw ScanException;
            }

            if (PendingScan is not null)
            {
                return await PendingScan.WaitAsync(cancellationToken);
            }

            return ScanResult;
        }

        /// <summary>
        /// Records installation and returns the configured refreshed scan.
        /// </summary>
        public Task<PatchOperationResult> InstallAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            InstallCallCount++;
            return Task.FromResult(InstallResult
                ?? new PatchOperationResult(ScanResult, InstallMessage, InstallSucceeded));
        }

        /// <summary>
        /// Records the automated close-and-install workflow and returns its configured result.
        /// </summary>
        public Task<PatchOperationResult> CloseQqAndInstallAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            CloseQqAndInstallCallCount++;
            return Task.FromResult(CloseQqAndInstallResult
                ?? new PatchOperationResult(ScanResult, "QQ 已保持关闭。", Succeeded: true));
        }

        /// <summary>
        /// Records the dedicated process-close request.
        /// </summary>
        public Task<QqCloseResult> CloseQqAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            CloseQqCallCount++;
            return Task.FromResult(CloseQqResult
                ?? new QqCloseResult(ScanResult, "QQ 已完全关闭。", Succeeded: true));
        }

        /// <summary>
        /// Records the guarded launch request.
        /// </summary>
        public Task<QqLaunchResult> LaunchQqAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            LaunchQqCallCount++;
            return Task.FromResult(LaunchResult
                ?? new QqLaunchResult("QQ 已启动。", Succeeded: true));
        }

        /// <summary>
        /// Records restore and returns the configured refreshed scan.
        /// </summary>
        public Task<PatchOperationResult> RestoreAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            RestoreCallCount++;
            return Task.FromResult(new PatchOperationResult(ScanResult, "恢复成功。", Succeeded: true));
        }

        /// <summary>
        /// Returns the configured non-destructive cleanup preview and records the request.
        /// </summary>
        public Task<BackupCleanupPreview> PreviewBackupCleanupAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            CleanupPreviewCallCount++;
            return Task.FromResult(CleanupPreview);
        }

        /// <summary>
        /// Captures approved identifiers and returns the configured cleanup result.
        /// </summary>
        public Task<BackupCleanupResult> CleanupObsoleteBackupsAsync(
            string installRoot,
            IReadOnlyCollection<string> approvedBackupIds,
            CancellationToken cancellationToken = default)
        {
            CleanupCallCount++;
            ApprovedBackupIds = approvedBackupIds.ToArray();
            return Task.FromResult(CleanupResult);
        }
    }

    /// <summary>
    /// In-memory UI fake used to drive selection and confirmation outcomes.
    /// </summary>
    private sealed class FakeUserInteractionService : IUserInteractionService
    {
        public string? SelectedPath { get; init; }

        public bool ConfirmInstallResult { get; init; } = true;

        public bool ConfirmRestoreResult { get; init; } = true;

        public bool ConfirmCloseQqAndInstallResult { get; init; } = true;

        public bool ConfirmCloseQqForIntegrityResult { get; init; } = true;

        public bool ConfirmBackupCleanupResult { get; init; } = true;

        public int InstallConfirmationCount { get; private set; }

        public int RestoreConfirmationCount { get; private set; }

        public int CloseQqAndInstallConfirmationCount { get; private set; }

        public int CloseQqForIntegrityConfirmationCount { get; private set; }

        public int BackupCleanupConfirmationCount { get; private set; }

        public int IntegrityApplyConfirmationCount { get; private set; }

        public int IntegrityRestoreConfirmationCount { get; private set; }

        public bool ConfirmIntegrityApplyResult { get; init; } = true;

        public bool ConfirmIntegrityRestoreResult { get; init; } = true;

        public string? OpenedDirectoryPath { get; private set; }

        public int LastBackupCleanupCount { get; private set; }

        public long LastBackupCleanupBytes { get; private set; }

        /// <summary>
        /// Captures the application-owned directory passed to the platform launcher.
        /// </summary>
        public Task OpenDirectoryAsync(
            string directoryPath,
            CancellationToken cancellationToken = default)
        {
            OpenedDirectoryPath = directoryPath;
            return Task.CompletedTask;
        }

        /// <summary>
        /// Returns the configured folder selection.
        /// </summary>
        public Task<string?> PickInstallDirectoryAsync(
            string? currentPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(SelectedPath);

        /// <summary>
        /// Returns the configured install confirmation and records the prompt.
        /// </summary>
        public Task<bool> ConfirmInstallAsync(
            string installPath,
            int targetCount,
            CancellationToken cancellationToken = default)
        {
            InstallConfirmationCount++;
            return Task.FromResult(ConfirmInstallResult);
        }

        /// <summary>
        /// Returns the configured process-close confirmation and records the prompt.
        /// </summary>
        public Task<bool> ConfirmCloseQqAndInstallAsync(
            string installPath,
            int targetCount,
            CancellationToken cancellationToken = default)
        {
            CloseQqAndInstallConfirmationCount++;
            return Task.FromResult(ConfirmCloseQqAndInstallResult);
        }

        /// <summary>
        /// Returns the configured close-for-integrity confirmation and records the prompt.
        /// </summary>
        public Task<bool> ConfirmCloseQqForIntegrityAsync(
            string installPath,
            int targetCount,
            CancellationToken cancellationToken = default)
        {
            CloseQqForIntegrityConfirmationCount++;
            return Task.FromResult(ConfirmCloseQqForIntegrityResult);
        }

        /// <summary>
        /// Returns the configured restore confirmation and records the prompt.
        /// </summary>
        public Task<bool> ConfirmRestoreAsync(
            string installPath,
            CancellationToken cancellationToken = default)
        {
            RestoreConfirmationCount++;
            return Task.FromResult(ConfirmRestoreResult);
        }

        /// <summary>
        /// Returns the configured integrity apply confirmation and records the prompt.
        /// </summary>
        public Task<bool> ConfirmIntegrityApplyAsync(
            string installPath,
            int targetCount,
            CancellationToken cancellationToken = default)
        {
            IntegrityApplyConfirmationCount++;
            return Task.FromResult(ConfirmIntegrityApplyResult);
        }

        /// <summary>
        /// Returns the configured integrity restore confirmation and records the prompt.
        /// </summary>
        public Task<bool> ConfirmIntegrityRestoreAsync(
            string installPath,
            CancellationToken cancellationToken = default)
        {
            IntegrityRestoreConfirmationCount++;
            return Task.FromResult(ConfirmIntegrityRestoreResult);
        }

        /// <summary>
        /// Captures cleanup preview details and returns the configured confirmation result.
        /// </summary>
        public Task<bool> ConfirmBackupCleanupAsync(
            int backupCount,
            long reclaimableBytes,
            CancellationToken cancellationToken = default)
        {
            BackupCleanupConfirmationCount++;
            LastBackupCleanupCount = backupCount;
            LastBackupCleanupBytes = reclaimableBytes;
            return Task.FromResult(ConfirmBackupCleanupResult);
        }
    }

    /// <summary>
    /// In-memory QQNT.dll integrity fake used to isolate ViewModel behavior from real files.
    /// </summary>
    private sealed class FakeQqntIntegrityService : IQqntIntegrityService
    {
        public QqntIntegrityScanResult ScanResult { get; init; } =
            CreateIntegrityScan(QqntIntegrityState.Patched, canApply: false, canRestore: true);

        public Exception? ScanException { get; init; }

        public QqntIntegrityOperationResult? ApplyResult { get; init; }

        public QqntIntegrityOperationResult? RestoreResult { get; init; }

        public int ScanCallCount { get; private set; }

        public int ApplyCallCount { get; private set; }

        public int RestoreCallCount { get; private set; }

        /// <summary>
        /// Returns, or throws, the configured integrity scan behavior.
        /// </summary>
        public Task<QqntIntegrityScanResult> ScanAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            ScanCallCount++;
            if (ScanException is not null)
            {
                throw ScanException;
            }

            return Task.FromResult(ScanResult);
        }

        /// <summary>
        /// Records the apply request and returns its configured refreshed scan.
        /// </summary>
        public Task<QqntIntegrityOperationResult> ApplyAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            ApplyCallCount++;
            return Task.FromResult(ApplyResult
                ?? new QqntIntegrityOperationResult(ScanResult, "已关闭完整性自检。", Succeeded: true));
        }

        /// <summary>
        /// Records the restore request and returns its configured refreshed scan.
        /// </summary>
        public Task<QqntIntegrityOperationResult> RestoreAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            RestoreCallCount++;
            return Task.FromResult(RestoreResult
                ?? new QqntIntegrityOperationResult(ScanResult, "已还原原始文件。", Succeeded: true));
        }

        /// <summary>
        /// Creates a deterministic integrity snapshot that never touches real QQ files.
        /// </summary>
        public static QqntIntegrityScanResult CreateIntegrityScan(
            QqntIntegrityState state = QqntIntegrityState.ReadyToPatch,
            bool canApply = true,
            bool canRestore = false,
            bool isQqRunning = false,
            string installRoot = @"D:\Tencent\QQNT")
        {
            QqntIntegrityTargetResult target = new(
                "9.9.37-54276",
                Path.Combine(installRoot, "versions", "9.9.37-54276", "QQNT.dll"),
                state,
                214607912,
                "ABCDEF0123456789",
                Path.Combine(installRoot, "versions", "9.9.37-54276", "QQNT.dll.qqantirecall-orig.bak"),
                state is QqntIntegrityState.Patched or QqntIntegrityState.SkipPatched,
                "校验点 0x517643。");

            return new QqntIntegrityScanResult(
                installRoot,
                IsPlatformSupported: true,
                isQqRunning,
                [target],
                canApply,
                canRestore,
                "发现未处理的完整性自检。");
        }
    }
}
