using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QQAntiRecall.App.Services;
using QQAntiRecall.Core;
using TKCode.Arc;

namespace QQAntiRecall.App.ViewModels;

/// <summary>
/// Coordinates QQ discovery, scanning, patch operations, and managed backup UI state.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly IAntiRecallService? _antiRecallService;
    private readonly IQqntIntegrityService? _qqntIntegrityService;
    private readonly IUserInteractionService? _userInteractionService;
    private bool _scanAllowsInstall;
    private bool _scanAllowsRestore;
    private bool _scanAllowsCloseQqAndInstall;
    private bool _scanAllowsCloseQqForIntegrity;
    private bool _scanAllowsLaunchQq;
    private bool _scanAllowsIntegrityApply;
    private bool _scanAllowsIntegrityRestore;
    private string? _lastScannedPath;
    private IntegritySafety _integritySafety;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(CleanupBackupsCommand))]
    private string _installPath = string.Empty;

    [ObservableProperty]
    private string _platformLabel = GetPlatformLabel();

    [ObservableProperty]
    private string _platformDetail = GetPlatformDetail();

    [ObservableProperty]
    private bool _isPlatformSupported =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    [ObservableProperty]
    private string _statusTitle = "等待扫描";

    [ObservableProperty]
    private string _statusDetail = "正在准备 QQ 防撤回工具。";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    [NotifyPropertyChangedFor(nameof(CanRestore))]
    [NotifyPropertyChangedFor(nameof(CanCloseQqAndInstall))]
    [NotifyPropertyChangedFor(nameof(CanCloseQqApplyIntegrity))]
    [NotifyPropertyChangedFor(nameof(CanLaunchQqAction))]
    [NotifyPropertyChangedFor(nameof(CanApplyIntegrity))]
    [NotifyPropertyChangedFor(nameof(CanRestoreIntegrity))]
    [NotifyPropertyChangedFor(nameof(PrimaryActionHint))]
    [NotifyPropertyChangedFor(nameof(ShowIdleFooter))]
    [NotifyCanExecuteChangedFor(nameof(BrowseCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseQqAndInstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseQqApplyIntegrityCommand))]
    [NotifyCanExecuteChangedFor(nameof(LaunchQqCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIntegrityCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreIntegrityCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenBackupDirectoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(CleanupBackupsCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyText = string.Empty;

    [ObservableProperty]
    private bool _isStatusSuccess;

    [ObservableProperty]
    private bool _isStatusWarning;

    [ObservableProperty]
    private bool _isStatusError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCloseQqAndInstall))]
    [NotifyPropertyChangedFor(nameof(ShowCloseQqApplyIntegrityAction))]
    [NotifyPropertyChangedFor(nameof(ShowApplyIntegrityAction))]
    [NotifyPropertyChangedFor(nameof(ShowLaunchQqAction))]
    [NotifyPropertyChangedFor(nameof(ShowStandardInstallAction))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    [NotifyPropertyChangedFor(nameof(CanCloseQqAndInstall))]
    [NotifyPropertyChangedFor(nameof(CanCloseQqApplyIntegrity))]
    [NotifyPropertyChangedFor(nameof(CanLaunchQqAction))]
    [NotifyPropertyChangedFor(nameof(ProcessBadgeTone))]
    [NotifyPropertyChangedFor(nameof(EnvironmentStageStatus))]
    [NotifyPropertyChangedFor(nameof(LaunchStageStatus))]
    [NotifyPropertyChangedFor(nameof(HasLaunchableQqOrRunning))]
    [NotifyPropertyChangedFor(nameof(ShowRestoreAction))]
    [NotifyPropertyChangedFor(nameof(ShowRestoreIntegrityAction))]
    [NotifyPropertyChangedFor(nameof(ShowIdleFooter))]
    [NotifyPropertyChangedFor(nameof(PrimaryActionHint))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseQqAndInstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseQqApplyIntegrityCommand))]
    [NotifyCanExecuteChangedFor(nameof(LaunchQqCommand))]
    private bool _isQqRunning;

    [ObservableProperty]
    private string _qqProcessStatus = "等待检测";

    [ObservableProperty]
    private string _versionStatus = "尚未扫描";

    [ObservableProperty]
    private string _backupStatus = "尚未检查";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IntegrityStageStatus))]
    [NotifyPropertyChangedFor(nameof(PrimaryActionHint))]
    private string _integrityStatus = "尚未检查";

    [ObservableProperty]
    private string _integrityDetail = "扫描后显示 QQNT.dll 完整性自检状态。";

    [ObservableProperty]
    private string _integrityTargetStatus = "尚未扫描";

    [ObservableProperty]
    private bool _isIntegritySuccess;

    [ObservableProperty]
    private bool _isIntegrityWarning;

    [ObservableProperty]
    private bool _isIntegrityError;

    /// <summary>
    /// Creates design-time state without discovering or reading a QQ installation.
    /// </summary>
    public MainViewModel()
    {
        StatusTitle = "QQ 防撤回";
        StatusDetail = IsPlatformSupported
            ? "选择 QQ 安装目录后即可检查状态。"
            : "当前平台可以运行界面，但暂不支持修改 QQ。";
        IsStatusWarning = !IsPlatformSupported;
        Initialization = Task.CompletedTask;
    }

    /// <summary>
    /// Creates the production workflow and immediately starts safe discovery and scanning.
    /// </summary>
    /// <param name="antiRecallService">Core service that owns all QQ file operations.</param>
    /// <param name="qqntIntegrityService">Core service that owns QQNT.dll integrity self-check operations.</param>
    /// <param name="userInteractionService">UI service for directory picking and confirmations.</param>
    public MainViewModel(
        IAntiRecallService antiRecallService,
        IQqntIntegrityService qqntIntegrityService,
        IUserInteractionService userInteractionService)
    {
        _antiRecallService = antiRecallService ?? throw new ArgumentNullException(nameof(antiRecallService));
        _qqntIntegrityService = qqntIntegrityService ?? throw new ArgumentNullException(nameof(qqntIntegrityService));
        _userInteractionService = userInteractionService ?? throw new ArgumentNullException(nameof(userInteractionService));
        Initialization = InitializeAsync();
    }

    /// <summary>
    /// Gets the initial discovery and scan task so hosts and tests can await startup deterministically.
    /// </summary>
    public Task Initialization { get; }

    /// <summary>
    /// Gets the version targets from the most recent successful scan.
    /// </summary>
    public ObservableCollection<TargetItemViewModel> Targets { get; } = [];

    /// <summary>
    /// Gets the QQNT.dll integrity self-check targets from the most recent scan.
    /// </summary>
    public ObservableCollection<QqntIntegrityTargetItemViewModel> IntegrityTargets { get; } = [];

    /// <summary>
    /// Gets whether at least one integrity target is available for display.
    /// </summary>
    public bool HasIntegrityTargets => IntegrityTargets.Count > 0;

    /// <summary>
    /// Gets whether the current scan has no integrity targets.
    /// </summary>
    public bool HasNoIntegrityTargets => !HasIntegrityTargets;

    /// <summary>
    /// Gets whether at least one version target is available for display.
    /// </summary>
    public bool HasTargets => Targets.Count > 0;

    /// <summary>
    /// Gets whether the current scan has no version targets.
    /// </summary>
    public bool HasNoTargets => !HasTargets;

    /// <summary>
    /// Gets whether every discovered QQ target already has the complete anti-recall patch.
    /// </summary>
    public bool IsPatchInstalled => HasTargets && Targets.All(target => target.IsInstalled);

    /// <summary>
    /// Gets whether a recognized integrity check still needs its failure branch disabled.
    /// </summary>
    public bool IsIntegrityPending => IntegrityTargets.Any(target => target.IsReady);

    /// <summary>
    /// Gets whether the integrity scan found a layout that cannot be changed safely.
    /// </summary>
    public bool IsIntegrityBlocked => _integritySafety == IntegritySafety.Blocked;

    /// <summary>
    /// Gets whether installing the anti-recall patch before resolving integrity is unsafe or misleading.
    /// </summary>
    public bool IntegrityBlocksPatch =>
        _integritySafety is not (IntegritySafety.Ready or IntegritySafety.NotApplicable);

    /// <summary>
    /// Gets whether the complete patch set can be installed now.
    /// </summary>
    public bool CanInstall => _scanAllowsInstall && !IsBusy && !IsQqRunning && !IntegrityBlocksPatch;

    /// <summary>
    /// Gets whether the latest compatible backup can be restored now.
    /// </summary>
    public bool CanRestore => _scanAllowsRestore && !IsBusy;

    /// <summary>
    /// Gets whether the patch restore action is relevant in the current process state.
    /// </summary>
    public bool ShowRestoreAction => _scanAllowsRestore && !IsQqRunning;

    /// <summary>
    /// Gets whether the running-QQ install action should replace the standard install action.
    /// </summary>
    public bool ShowCloseQqAndInstall =>
        _scanAllowsCloseQqAndInstall &&
        IsQqRunning &&
        !IsPatchInstalled &&
        !IntegrityBlocksPatch;

    /// <summary>
    /// Gets whether the standard install action should be shown while QQ is not running.
    /// </summary>
    public bool ShowStandardInstallAction =>
        _scanAllowsInstall &&
        HasTargets &&
        !IsQqRunning &&
        !IsPatchInstalled &&
        !IntegrityBlocksPatch;

    /// <summary>
    /// Gets whether the latest scan permits closing QQ and installing the patch.
    /// </summary>
    public bool CanCloseQqAndInstall =>
        _scanAllowsCloseQqAndInstall &&
        !IsBusy &&
        !IsPatchInstalled &&
        !IntegrityBlocksPatch;

    /// <summary>
    /// Gets whether the interface should offer to launch the installed QQ client.
    /// </summary>
    public bool ShowLaunchQqAction =>
        _scanAllowsLaunchQq &&
        IsPatchInstalled &&
        !IsQqRunning &&
        !IntegrityBlocksPatch;

    /// <summary>
    /// Gets whether the guarded launch action is currently enabled.
    /// </summary>
    public bool CanLaunchQqAction =>
        _scanAllowsLaunchQq &&
        IsPatchInstalled &&
        !IsQqRunning &&
        !IsBusy &&
        !IntegrityBlocksPatch;

    /// <summary>
    /// Gets whether the final repair stage is already running or ready for the manual launch action.
    /// </summary>
    public bool HasLaunchableQqOrRunning => IsQqRunning || ShowLaunchQqAction;

    /// <summary>
    /// Gets whether the QQNT.dll integrity self-check can be disabled now.
    /// </summary>
    public bool CanApplyIntegrity => IsIntegrityPending && _scanAllowsIntegrityApply && !IsBusy;

    /// <summary>
    /// Gets whether the QQNT.dll integrity self-check can be restored from its original backup now.
    /// </summary>
    public bool CanRestoreIntegrity => _scanAllowsIntegrityRestore && !IsBusy;

    /// <summary>
    /// Gets whether QQNT.dll integrity self-check handling applies to the current QQ client.
    /// </summary>
    public bool IsIntegrityApplicable => OperatingSystem.IsWindows();

    /// <summary>
    /// Gets the platform-specific folder hint shown in the installation path field.
    /// </summary>
    public string InstallPathPlaceholder => OperatingSystem.IsMacOS()
        ? "选择 QQ.app（通常位于“应用程序”目录）"
        : OperatingSystem.IsLinux()
            ? "选择 QQ 安装目录（通常为 /opt/QQ）"
            : "选择包含 QQ.exe 与 versions 的目录";

    /// <summary>
    /// Gets whether the integrity section should offer its non-process-closing action.
    /// </summary>
    public bool ShowApplyIntegrityAction => IsIntegrityPending && !IsQqRunning;

    /// <summary>
    /// Gets whether a running QQ should be closed before the integrity self-check is disabled.
    /// </summary>
    public bool ShowCloseQqApplyIntegrityAction =>
        IsIntegrityPending &&
        IsQqRunning &&
        _scanAllowsCloseQqForIntegrity;

    /// <summary>
    /// Gets whether the close-QQ integrity action is currently enabled.
    /// </summary>
    public bool CanCloseQqApplyIntegrity =>
        IsIntegrityPending &&
        IsQqRunning &&
        _scanAllowsCloseQqForIntegrity &&
        !IsBusy;

    /// <summary>
    /// Gets a compact, action-oriented line for the persistent control deck.
    /// </summary>
    public string PrimaryActionHint
    {
        get
        {
            if (IsBusy)
            {
                return BusyText;
            }

            if (ShowLaunchQqAction)
            {
                return "补丁已就绪，QQ 保持关闭。";
            }

            if (ShowCloseQqApplyIntegrityAction)
            {
                return "将关闭 QQ 并处理自检，完成后保持关闭。";
            }

            if (ShowCloseQqAndInstall)
            {
                return "将关闭 QQ 并安装，完成后保持关闭。";
            }

            if (ShowStandardInstallAction)
            {
                return "QQ 已关闭，安装后显示启动按钮。";
            }

            if (ShowApplyIntegrityAction)
            {
                return "先处理自检，再安装防撤回。";
            }

            if (IsPatchInstalled && IsQqRunning)
            {
                return "补丁正在运行，无需操作。";
            }

            return IsStatusError
                ? "请先处理上方提示。"
                : IsStatusWarning
                    ? "请重新扫描或选择安装目录。"
                    : "当前没有待执行操作。";
        }
    }

    /// <summary>
    /// Gets the combined environment line shown in the repair trail.
    /// </summary>
    public string EnvironmentStageStatus => HasTargets
        ? $"{VersionStatus} · QQ {QqProcessStatus}"
        : $"QQ {QqProcessStatus} · 等待目录";

    /// <summary>
    /// Gets the integrity line shown in the repair trail.
    /// </summary>
    public string IntegrityStageStatus => IntegrityStatus;

    /// <summary>
    /// Gets the patch line shown in the repair trail.
    /// </summary>
    public string PatchStageStatus => IsPatchInstalled
        ? "补丁已写入，恢复入口可用"
        : HasTargets
            ? "等待写入防撤回补丁"
            : "等待版本核验";

    /// <summary>
    /// Gets the launch line shown in the repair trail.
    /// </summary>
    public string LaunchStageStatus => IsQqRunning
        ? "QQ 正在运行"
        : IsPatchInstalled
            ? "补丁完成，可手动启动 QQ"
            : "安装完成后开放";

    /// <summary>
    /// Gets whether the verified QQNT.dll restore action is relevant in the current process state.
    /// </summary>
    public bool ShowRestoreIntegrityAction =>
        _scanAllowsIntegrityRestore && !IsQqRunning;

    /// <summary>
    /// Gets whether the command deck should show its quiet, no-action state.
    /// </summary>
    public bool ShowIdleFooter =>
        !IsBusy &&
        IsPatchInstalled &&
        IsQqRunning &&
        !IsIntegrityPending &&
        !IsIntegrityBlocked &&
        !ShowLaunchQqAction &&
        !ShowCloseQqAndInstall &&
        !ShowCloseQqApplyIntegrityAction &&
        !ShowApplyIntegrityAction &&
        !ShowStandardInstallAction;

    /// <summary>
    /// Gets the Arc alert tone matching the patch workflow severity.
    /// </summary>
    public AlertTone StatusTone => IsStatusError
        ? AlertTone.Danger
        : IsStatusWarning
            ? AlertTone.Warning
            : IsStatusSuccess
                ? AlertTone.Success
                : AlertTone.Info;

    /// <summary>
    /// Gets the Arc alert tone matching the integrity workflow severity.
    /// </summary>
    public AlertTone IntegrityTone => IsIntegrityError
        ? AlertTone.Danger
        : IsIntegrityWarning
            ? AlertTone.Warning
            : IsIntegritySuccess
                ? AlertTone.Success
                : AlertTone.Info;

    /// <summary>
    /// Gets the Arc badge tone matching the integrity workflow severity.
    /// </summary>
    public BadgeTone IntegrityBadgeTone => IsIntegrityError
        ? TKCode.Arc.BadgeTone.Danger
        : IsIntegrityWarning
            ? TKCode.Arc.BadgeTone.Warning
            : IsIntegritySuccess
                ? TKCode.Arc.BadgeTone.Success
                : TKCode.Arc.BadgeTone.Neutral;

    /// <summary>
    /// Gets the Arc badge tone for the current QQ process state.
    /// </summary>
    public BadgeTone ProcessBadgeTone => IsQqRunning
        ? TKCode.Arc.BadgeTone.Warning
        : TKCode.Arc.BadgeTone.Neutral;

    /// <summary>
    /// Clears stale scan results when the user changes the installation path.
    /// </summary>
    /// <param name="value">New path entered or selected by the user.</param>
    partial void OnInstallPathChanged(string value)
    {
        if (_lastScannedPath is null || PathsEqual(_lastScannedPath, value))
        {
            return;
        }

        _lastScannedPath = null;
        ReplaceTargets([]);
        ReplaceIntegrityTargets([]);
        IsQqRunning = false;
        QqProcessStatus = "等待检测";
        VersionStatus = "尚未扫描";
        BackupStatus = "尚未检查";
        IntegrityStatus = "尚未检查";
        IntegrityDetail = "扫描后显示 QQNT.dll 完整性自检状态。";
        IntegrityTargetStatus = "尚未扫描";
        IsIntegritySuccess = false;
        IsIntegrityWarning = false;
        IsIntegrityError = false;
        SetIntegritySafety(IntegritySafety.Unknown);
        SetActionAvailability(
            canInstall: false,
            canRestore: false,
            canCloseQqAndInstall: false,
            canApplyIntegrity: false,
            canRestoreIntegrity: false,
            canCloseQqForIntegrity: false,
            canLaunchQq: false);
        SetStatus(
            "目录已更改",
            "请重新扫描所选 QQ 安装目录。",
            StatusSeverity.Warning);
    }

    /// <summary>
    /// Opens the native folder picker and scans a newly selected directory.
    /// </summary>
    /// <returns>A task that completes after selection is dismissed or the selected path is scanned.</returns>
    [RelayCommand(CanExecute = nameof(CanBrowseCommand))]
    private async Task BrowseAsync()
    {
        try
        {
            if (_userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            string? selectedPath = await _userInteractionService.PickInstallDirectoryAsync(InstallPath);
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                return;
            }

            InstallPath = selectedPath;
            await ScanCoreAsync("正在扫描所选 QQ 目录...");
        }
        catch (Exception exception)
        {
            HandleCommandException("选择目录失败", exception);
        }
    }

    /// <summary>
    /// Determines whether directory selection is currently available.
    /// </summary>
    /// <returns><see langword="true"/> when runtime interaction services are ready and no operation is active.</returns>
    private bool CanBrowseCommand() => _userInteractionService is not null && !IsBusy;

    /// <summary>
    /// Opens the application-owned backup directory without changing patch or scan state.
    /// </summary>
    /// <returns>A task that completes after the platform file manager accepts the directory.</returns>
    [RelayCommand(CanExecute = nameof(CanOpenBackupDirectoryCommand))]
    private async Task OpenBackupDirectoryAsync()
    {
        try
        {
            if (_antiRecallService is null || _userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            await _userInteractionService.OpenDirectoryAsync(_antiRecallService.BackupDirectoryPath);
        }
        catch (Exception exception)
        {
            HandleCommandException("打开备份目录失败", exception);
        }
    }

    /// <summary>
    /// Determines whether the platform directory launcher is ready and no workflow is active.
    /// </summary>
    /// <returns><see langword="true"/> when the backup directory can be opened.</returns>
    private bool CanOpenBackupDirectoryCommand() =>
        _antiRecallService is not null &&
        _userInteractionService is not null &&
        !IsBusy;

    /// <summary>
    /// Previews obsolete backups, requests exact confirmation, and deletes only the approved identifiers.
    /// </summary>
    /// <returns>A task that completes after preview, optional confirmation, and cleanup reporting.</returns>
    [RelayCommand(CanExecute = nameof(CanCleanupBackupsCommand))]
    private async Task CleanupBackupsAsync()
    {
        try
        {
            if (_antiRecallService is null || _userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            SetBusy(true, "正在检查本地备份...");
            BackupCleanupPreview preview = await _antiRecallService.PreviewBackupCleanupAsync(InstallPath);
            if (preview.BackupCount == 0)
            {
                SetStatus(
                    "无需清理备份",
                    "没有发现旧版本或完全重复的备份。当前版本及其他安装目录的备份均已保留。",
                    StatusSeverity.Success);
                return;
            }

            bool confirmed = await _userInteractionService.ConfirmBackupCleanupAsync(
                preview.BackupCount,
                preview.ReclaimableBytes);
            if (!confirmed)
            {
                return;
            }

            SetBusy(true, "正在重新验证并清理旧备份...");
            BackupCleanupResult result = await _antiRecallService.CleanupObsoleteBackupsAsync(
                InstallPath,
                preview.BackupIds);
            SetStatus(
                result.Succeeded ? "备份清理完成" : "部分备份未清理",
                result.Message,
                result.Succeeded ? StatusSeverity.Success : StatusSeverity.Warning);
        }
        catch (Exception exception)
        {
            HandleCommandException("清理备份失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Determines whether a selected QQ directory can be used to classify obsolete backups.
    /// </summary>
    /// <returns><see langword="true"/> when runtime services, an install path, and an idle workflow are available.</returns>
    private bool CanCleanupBackupsCommand() =>
        _antiRecallService is not null &&
        _userInteractionService is not null &&
        !IsBusy &&
        !string.IsNullOrWhiteSpace(InstallPath);

    /// <summary>
    /// Scans the current path and presents a complete, actionable status.
    /// </summary>
    /// <returns>A task that completes after scan state or an actionable error is presented.</returns>
    [RelayCommand(CanExecute = nameof(CanScanCommand))]
    private async Task ScanAsync()
    {
        try
        {
            await ScanCoreAsync("正在检查 QQ 版本和补丁状态...");
        }
        catch (Exception exception)
        {
            HandleCommandException("扫描失败", exception);
        }
    }

    /// <summary>
    /// Refreshes the active installation when the host window regains focus after QQ was started or closed elsewhere.
    /// </summary>
    /// <returns>A task that completes after the safe scan finishes or is skipped while another operation is active.</returns>
    public async Task RefreshFromHostAsync()
    {
        if (IsBusy ||
            _antiRecallService is null ||
            string.IsNullOrWhiteSpace(InstallPath) ||
            string.IsNullOrWhiteSpace(_lastScannedPath))
        {
            return;
        }

        try
        {
            await ScanCoreAsync("正在刷新 QQ 进程和补丁状态...");
        }
        catch (Exception exception)
        {
            HandleCommandException("刷新 QQ 状态失败", exception);
        }
    }

    /// <summary>
    /// Determines whether the current path can be scanned.
    /// </summary>
    /// <returns><see langword="true"/> when a core service, non-empty path, and idle workflow are available.</returns>
    private bool CanScanCommand() =>
        _antiRecallService is not null &&
        !IsBusy &&
        !string.IsNullOrWhiteSpace(InstallPath);

    /// <summary>
    /// Confirms and installs the complete patch set through the transactional core service.
    /// </summary>
    /// <returns>A task that completes after confirmation and the optional install operation.</returns>
    [RelayCommand(CanExecute = nameof(CanInstallCommand))]
    private async Task InstallAsync()
    {
        try
        {
            if (_antiRecallService is null || _userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            bool confirmed = await _userInteractionService.ConfirmInstallAsync(InstallPath, Targets.Count);
            if (!confirmed)
            {
                return;
            }

            SetBusy(true, "正在备份并安装防撤回补丁...");
            PatchOperationResult result = await _antiRecallService.InstallAsync(InstallPath);
            ApplyScanResult(result.Scan);
            if (result.Succeeded)
            {
                SetStatus("安装完成", result.Message, StatusSeverity.Success);
            }
            else
            {
                SetStatus("安装未完成", result.Message, StatusSeverity.Warning);
            }
        }
        catch (Exception exception)
        {
            HandleCommandException("安装失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Determines whether installation is allowed by the latest scan and current activity state.
    /// </summary>
    /// <returns>The current bindable installation availability.</returns>
    private bool CanInstallCommand() => CanInstall;

    /// <summary>
    /// Confirms process termination, then closes QQ and installs the patch without relaunching it.
    /// </summary>
    /// <returns>A task that completes after confirmation and the automated close-and-install workflow.</returns>
    [RelayCommand(CanExecute = nameof(CanCloseQqAndInstallCommand))]
    private async Task CloseQqAndInstallAsync()
    {
        try
        {
            if (_antiRecallService is null || _userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            bool confirmed = await _userInteractionService.ConfirmCloseQqAndInstallAsync(
                InstallPath,
                Targets.Count);
            if (!confirmed)
            {
                return;
            }

            SetBusy(true, "正在关闭 QQ 并安装防撤回补丁...");
            PatchOperationResult result = await _antiRecallService.CloseQqAndInstallAsync(InstallPath);
            ApplyScanResult(result.Scan);
            SetStatus(
                result.Succeeded ? "安装完成，QQ 已关闭" : "自动安装未完成",
                result.Message,
                result.Succeeded ? StatusSeverity.Success : StatusSeverity.Warning);
        }
        catch (Exception exception)
        {
            HandleCommandException("自动安装失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Determines whether the latest verified scan permits the automated close-and-install workflow.
    /// </summary>
    /// <returns>The current bindable process-close installation availability.</returns>
    private bool CanCloseQqAndInstallCommand() => CanCloseQqAndInstall;

    /// <summary>
    /// Launches QQ after the verified patch installation has completed and QQ remains closed.
    /// </summary>
    /// <returns>A task that completes after the guarded launch result has been presented.</returns>
    [RelayCommand(CanExecute = nameof(CanLaunchQqCommand))]
    private async Task LaunchQqAsync()
    {
        try
        {
            if (_antiRecallService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            SetBusy(true, "正在启动 QQ...");
            QqLaunchResult result = await _antiRecallService.LaunchQqAsync(InstallPath);
            if (result.Succeeded)
            {
                IsQqRunning = true;
                QqProcessStatus = "正在运行";
                SetStatus("QQ 已启动", result.Message, StatusSeverity.Success);
            }
            else
            {
                SetStatus("QQ 未能启动", result.Message, StatusSeverity.Error);
            }
        }
        catch (Exception exception)
        {
            HandleCommandException("启动 QQ 失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Determines whether the launch button can start the verified QQ installation.
    /// </summary>
    /// <returns>The current bindable launch availability.</returns>
    private bool CanLaunchQqCommand() => CanLaunchQqAction;

    /// <summary>
    /// Confirms process termination, closes QQ, and disables its QQNT.dll integrity self-check.
    /// </summary>
    /// <returns>A task that completes after confirmation, process closure, and the optional integrity operation.</returns>
    [RelayCommand(CanExecute = nameof(CanCloseQqApplyIntegrityCommand))]
    private async Task CloseQqApplyIntegrityAsync()
    {
        try
        {
            if (_antiRecallService is null ||
                _qqntIntegrityService is null ||
                _userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            bool confirmed = await _userInteractionService.ConfirmCloseQqForIntegrityAsync(
                InstallPath,
                IntegrityTargets.Count(target => target.IsReady));
            if (!confirmed)
            {
                return;
            }

            SetBusy(true, "正在关闭 QQ...");
            QqCloseResult closeResult = await _antiRecallService.CloseQqAsync(InstallPath);
            ApplyScanResult(closeResult.Scan);
            if (!closeResult.Succeeded)
            {
                SetStatus("QQ 未能关闭", closeResult.Message, StatusSeverity.Error);
                return;
            }

            SetBusy(true, "正在关闭 QQNT.dll 完整性自检...");
            QqntIntegrityOperationResult result = await _qqntIntegrityService.ApplyAsync(InstallPath);
            ApplyIntegrityScanResult(result.Scan);
            IntegrityDetail = result.Message;
            SetStatus(
                result.Succeeded ? "自检已关闭，QQ 保持关闭" : "关闭自检未完成",
                result.Succeeded
                    ? result.Message
                    : $"{closeResult.Message} {result.Message}",
                result.Succeeded ? StatusSeverity.Success : StatusSeverity.Warning);
        }
        catch (Exception exception)
        {
            HandleIntegrityException("关闭 QQ 并处理自检失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Determines whether QQ can be closed for the pending integrity operation.
    /// </summary>
    /// <returns>The current bindable close-for-integrity availability.</returns>
    private bool CanCloseQqApplyIntegrityCommand() => CanCloseQqApplyIntegrity;

    /// <summary>
    /// Confirms and restores the newest compatible verified backup.
    /// </summary>
    /// <returns>A task that completes after confirmation and the optional restore operation.</returns>
    [RelayCommand(CanExecute = nameof(CanRestoreCommand))]
    private async Task RestoreAsync()
    {
        try
        {
            if (_antiRecallService is null || _userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            bool confirmed = await _userInteractionService.ConfirmRestoreAsync(InstallPath);
            if (!confirmed)
            {
                return;
            }

            SetBusy(true, "正在验证备份并恢复 QQ 文件...");
            PatchOperationResult result = await _antiRecallService.RestoreAsync(InstallPath);
            ApplyScanResult(result.Scan);
            if (result.Succeeded)
            {
                SetStatus("恢复完成", result.Message, StatusSeverity.Success);
            }
            else
            {
                StatusDetail = result.Message;
            }
        }
        catch (Exception exception)
        {
            HandleCommandException("恢复失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Determines whether restore is allowed by the latest scan and current activity state.
    /// </summary>
    /// <returns>The current bindable restore availability.</returns>
    private bool CanRestoreCommand() => CanRestore;

    /// <summary>
    /// Confirms and disables the QQNT.dll integrity self-check that terminates patched QQ clients.
    /// </summary>
    /// <returns>A task that completes after confirmation and the optional apply operation.</returns>
    [RelayCommand(CanExecute = nameof(CanApplyIntegrityCommand))]
    private async Task ApplyIntegrityAsync()
    {
        try
        {
            if (_qqntIntegrityService is null || _userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            bool confirmed = await _userInteractionService.ConfirmIntegrityApplyAsync(
                InstallPath,
                IntegrityTargets.Count(t => t.IsReady));
            if (!confirmed)
            {
                return;
            }

            SetBusy(true, "正在关闭 QQNT.dll 完整性自检...");
            QqntIntegrityOperationResult result = await _qqntIntegrityService.ApplyAsync(InstallPath);
            ApplyIntegrityScanResult(result.Scan);
            IntegrityDetail = result.Message;
            if (result.Succeeded && !IsPatchInstalled && _scanAllowsInstall)
            {
                SetStatus(
                    "自检已关闭，可以安装防撤回",
                    result.Message,
                    StatusSeverity.Success);
            }
            else
            {
                SetStatus(
                    result.Succeeded ? "完整性自检已关闭" : "关闭自检未完成",
                    result.Message,
                    result.Succeeded ? StatusSeverity.Success : StatusSeverity.Warning);
            }
        }
        catch (Exception exception)
        {
            HandleIntegrityException("关闭完整性自检失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Determines whether the integrity self-check can be disabled by the latest scan and activity state.
    /// </summary>
    /// <returns>The current bindable integrity apply availability.</returns>
    private bool CanApplyIntegrityCommand() => CanApplyIntegrity;

    /// <summary>
    /// Confirms and restores every patched QQNT.dll from its original-byte backup.
    /// </summary>
    /// <returns>A task that completes after confirmation and the optional restore operation.</returns>
    [RelayCommand(CanExecute = nameof(CanRestoreIntegrityCommand))]
    private async Task RestoreIntegrityAsync()
    {
        try
        {
            if (_qqntIntegrityService is null || _userInteractionService is null)
            {
                SetMissingRuntimeServicesStatus();
                return;
            }

            bool confirmed = await _userInteractionService.ConfirmIntegrityRestoreAsync(InstallPath);
            if (!confirmed)
            {
                return;
            }

            SetBusy(true, "正在还原 QQNT.dll 原始文件...");
            QqntIntegrityOperationResult result = await _qqntIntegrityService.RestoreAsync(InstallPath);
            ApplyIntegrityScanResult(result.Scan);
            IntegrityDetail = result.Message;
            SetStatus(
                result.Succeeded ? "QQNT.dll 已还原" : "还原未完成",
                result.Succeeded && IsPatchInstalled
                    ? "完整性自检已恢复。当前 QQ 仍安装着防撤回补丁，启动后可能因自检而退出。"
                    : result.Message,
                result.Succeeded && !IsPatchInstalled
                    ? StatusSeverity.Success
                    : StatusSeverity.Warning);
        }
        catch (Exception exception)
        {
            HandleIntegrityException("还原 QQNT.dll 失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Determines whether the integrity restore is allowed by the latest scan and activity state.
    /// </summary>
    /// <returns>The current bindable integrity restore availability.</returns>
    private bool CanRestoreIntegrityCommand() => CanRestoreIntegrity;

    /// <summary>
    /// Discovers the QQ root and performs the first scan without allowing exceptions to escape startup.
    /// </summary>
    /// <returns>A task exposed through <see cref="Initialization"/> for deterministic host and test startup.</returns>
    private async Task InitializeAsync()
    {
        try
        {
            SetBusy(true, "正在查找 QQ 安装目录...");
            string? discoveredPath = _antiRecallService!.FindInstallRoot();
            if (string.IsNullOrWhiteSpace(discoveredPath))
            {
                if (OperatingSystem.IsWindows())
                {
                    SetStatus(
                        "未找到 QQ 安装目录",
                        "请点击浏览，选择包含 versions 目录的 QQ 安装目录。",
                        StatusSeverity.Warning);
                }
                else
                {
                    SetStatus(
                        "当前平台暂不支持修改",
                        "应用可在此平台运行，但当前补丁签名仅验证了 Windows QQ NT。",
                        StatusSeverity.Warning);
                }

                return;
            }

            InstallPath = discoveredPath;
            await ScanCoreAsync("正在检查 QQ 版本和补丁状态...");
        }
        catch (Exception exception)
        {
            HandleCommandException("自动检测失败", exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Runs one scan and applies its state; callers are responsible for exception presentation.
    /// </summary>
    /// <param name="busyText">Progress text displayed while the scan is active.</param>
    /// <returns>A task that completes after the core scan result is mapped to bindable state.</returns>
    private async Task ScanCoreAsync(string busyText)
    {
        if (_antiRecallService is null)
        {
            SetMissingRuntimeServicesStatus();
            return;
        }

        if (string.IsNullOrWhiteSpace(InstallPath))
        {
            SetStatus(
                "请选择 QQ 安装目录",
                "目标目录应包含 QQ 的 versions 目录。",
                StatusSeverity.Warning);
            return;
        }

        SetBusy(true, busyText);
        try
        {
            AntiRecallScanResult result = await _antiRecallService.ScanAsync(InstallPath);
            ApplyScanResult(result);
            await ScanIntegrityAsync(InstallPath);
            ApplyIntegrityReadinessStatus();
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Maps a core scan result into bindable target, action, platform, and aggregate status state.
    /// </summary>
    /// <param name="result">Verified snapshot returned by the core service.</param>
    private void ApplyScanResult(AntiRecallScanResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (!string.IsNullOrWhiteSpace(result.InstallRoot))
        {
            InstallPath = result.InstallRoot;
        }

        _lastScannedPath = InstallPath;
        IsPlatformSupported = result.IsPlatformSupported;
        PlatformDetail = result.IsPlatformSupported
            ? OperatingSystem.IsMacOS()
                ? "支持 macOS Intel 版 QQ NT；Apple Silicon 原生版暂未验证。"
                : "支持 Windows x64 QQ NT，群聊和私聊撤回使用同一组完整补丁。"
            : "当前架构或平台尚未验证，程序不会修改 QQ 文件。";

        ReplaceTargets(result.Targets.Select(target => new TargetItemViewModel(target)));
        IsQqRunning = result.IsQqRunning;
        QqProcessStatus = result.IsQqRunning ? "正在运行" : "未运行";
        VersionStatus = result.Targets.Count switch
        {
            0 => "未发现版本",
            1 => "1 个版本",
            _ => $"{result.Targets.Count} 个版本",
        };
        BackupStatus = string.IsNullOrWhiteSpace(result.LatestBackupId)
            ? "无历史备份 · 安装时创建"
            : "历史备份可用";
        bool canCloseQqAndInstall = result.IsPlatformSupported
            && result.IsQqRunning
            && result.Targets.Count > 0
            && (result.Targets.All(target => target.State == TargetPatchState.ReadyToInstall)
                || (result.Targets.All(target => target.State == TargetPatchState.LegacyInstalled)
                    && result.LatestBackupId is not null));
        SetActionAvailability(
            result.CanInstall,
            result.CanRestore,
            canCloseQqAndInstall,
            _scanAllowsIntegrityApply,
            _scanAllowsIntegrityRestore,
            _scanAllowsCloseQqForIntegrity,
            result.CanLaunchQq);

        if (!result.IsPlatformSupported)
        {
            SetStatus("当前平台暂不支持修改", result.Summary, StatusSeverity.Warning);
            return;
        }

        if (result.IsQqRunning)
        {
            SetStatus(
                canCloseQqAndInstall ? "QQ 正在运行" : "请先完全退出 QQ",
                canCloseQqAndInstall
                    ? "主操作会关闭 QQ 并安装，完成后保持关闭。"
                    : string.IsNullOrWhiteSpace(result.Summary)
                        ? "退出托盘中的 QQ 后重新扫描。"
                        : result.Summary,
                StatusSeverity.Warning);
            return;
        }

        if (result.Targets.Count == 0)
        {
            SetStatus("未找到可处理的 QQ 版本", "请检查安装目录后重新扫描。", StatusSeverity.Warning);
            return;
        }

        if (result.Targets.Any(target => target.State is TargetPatchState.Inconsistent or TargetPatchState.Missing))
        {
            SetStatus("检测到无法安全处理的版本", result.Summary, StatusSeverity.Error);
            return;
        }

        if (result.Targets.Any(target => target.State == TargetPatchState.Unsupported))
        {
            SetStatus("当前 QQ 版本暂不支持", result.Summary, StatusSeverity.Warning);
            return;
        }

        bool allInstalled = result.Targets.All(target => target.State == TargetPatchState.Installed);
        if (allInstalled)
        {
            SetStatus(
                "防撤回已启用",
                IsIntegrityApplicable
                    ? "补丁与完整性自检状态正常，可随时启动 QQ。"
                    : "补丁校验正常，可随时启动 QQ。",
                StatusSeverity.Success);
            return;
        }

        bool allLegacy = result.Targets.All(target => target.State == TargetPatchState.LegacyInstalled);
        if (allLegacy)
        {
            SetStatus(
                result.LatestBackupId is null ? "旧版补丁缺少可用备份" : "检测到可升级的旧版补丁",
                result.LatestBackupId is null
                    ? "缺少可校验的原始备份，无法安全升级。"
                    : "已验证旧版备份，可从底栏完成升级。",
                StatusSeverity.Warning);
            return;
        }

        bool anyInstalled = result.Targets.Any(target =>
            target.State is TargetPatchState.Installed or TargetPatchState.LegacyInstalled);
        SetStatus(
            anyInstalled ? "部分 QQ 版本尚未安装" : "已找到可安装版本",
            anyInstalled
                ? "完成其余版本后即可启动 QQ。"
                : "版本已核验，安装前会自动备份。",
            anyInstalled ? StatusSeverity.Warning : StatusSeverity.Success);
    }

    /// <summary>
    /// Scans QQNT.dll integrity state without letting a failure break the anti-recall workflow.
    /// </summary>
    /// <param name="installRoot">QQ installation root that contains QQ.exe and versions.</param>
    /// <returns>A task that completes after the integrity state is mapped to bindable state.</returns>
    private async Task ScanIntegrityAsync(string installRoot)
    {
        if (!IsIntegrityApplicable)
        {
            ReplaceIntegrityTargets([]);
            IntegrityStatus = "无需处理";
            IntegrityDetail = "macOS 版 QQ 没有这项 QQNT.dll 完整性自检，防撤回补丁可直接安装。";
            IntegrityTargetStatus = "不适用";
            SetIntegritySeverity(IntegrityStatusKind.Success);
            SetIntegritySafety(IntegritySafety.NotApplicable);
            SetActionAvailability(
                _scanAllowsInstall,
                _scanAllowsRestore,
                _scanAllowsCloseQqAndInstall,
                canApplyIntegrity: false,
                canRestoreIntegrity: false,
                canCloseQqForIntegrity: false,
                canLaunchQq: _scanAllowsLaunchQq);
            return;
        }

        if (_qqntIntegrityService is null)
        {
            ReplaceIntegrityTargets([]);
            IntegrityStatus = "不可用";
            IntegrityDetail = "缺少完整性自检服务，请重新启动应用。";
            IntegrityTargetStatus = "不可用";
            SetIntegritySeverity(IntegrityStatusKind.Error);
            SetIntegritySafety(IntegritySafety.Blocked);
            SetActionAvailability(
                _scanAllowsInstall,
                _scanAllowsRestore,
                _scanAllowsCloseQqAndInstall,
                canApplyIntegrity: false,
                canRestoreIntegrity: false,
                canCloseQqForIntegrity: false,
                canLaunchQq: _scanAllowsLaunchQq);
            return;
        }

        try
        {
            QqntIntegrityScanResult result = await _qqntIntegrityService.ScanAsync(installRoot);
            ApplyIntegrityScanResult(result);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ReplaceIntegrityTargets([]);
            IntegrityStatus = "扫描失败";
            IntegrityDetail = exception.Message;
            IntegrityTargetStatus = "扫描失败";
            SetIntegritySeverity(IntegrityStatusKind.Error);
            SetIntegritySafety(IntegritySafety.Blocked);
            SetActionAvailability(
                _scanAllowsInstall,
                _scanAllowsRestore,
                _scanAllowsCloseQqAndInstall,
                canApplyIntegrity: false,
                canRestoreIntegrity: false,
                canCloseQqForIntegrity: false,
                canLaunchQq: _scanAllowsLaunchQq);
        }
    }

    /// <summary>
    /// Maps a QQNT.dll integrity scan into bindable rows and independent status state.
    /// </summary>
    /// <param name="result">Verified integrity snapshot returned by the core service.</param>
    private void ApplyIntegrityScanResult(QqntIntegrityScanResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        ReplaceIntegrityTargets(result.Targets.Select(target => new QqntIntegrityTargetItemViewModel(target)));
        IntegrityTargetStatus = result.Targets.Count switch
        {
            0 => "未发现文件",
            1 => "1 个文件",
            _ => $"{result.Targets.Count} 个文件",
        };
        IntegrityStatus = DetermineIntegrityStatus(result);
        IntegrityDetail = result.Summary;
        SetIntegritySafety(DetermineIntegritySafety(result));
        SetIntegritySeverity(
            !result.IsPlatformSupported || result.IsQqRunning
                ? IntegrityStatusKind.Warning
                : DetermineIntegritySeverity(result));
        SetActionAvailability(
            _scanAllowsInstall,
            _scanAllowsRestore,
            _scanAllowsCloseQqAndInstall,
            result.CanApply,
            result.CanRestore,
            result.IsPlatformSupported &&
                result.Targets.Any(target => target.State == QqntIntegrityState.ReadyToPatch),
            _scanAllowsLaunchQq);
    }

    /// <summary>
    /// Derives the concise integrity heading from the verified snapshot.
    /// </summary>
    /// <param name="result">Verified integrity snapshot returned by the core service.</param>
    /// <returns>A short Chinese heading for the integrity section.</returns>
    private static string DetermineIntegrityStatus(QqntIntegrityScanResult result)
    {
        if (!result.IsPlatformSupported)
        {
            return "当前平台暂不支持";
        }

        if (result.Targets.Count == 0)
        {
            return "未发现 QQNT.dll";
        }

        if (result.Targets.Any(target => target.State is QqntIntegrityState.Unreadable))
        {
            return "文件读取失败";
        }

        if (result.Targets.Any(target => target.State == QqntIntegrityState.Unsupported))
        {
            return "存在未识别的文件";
        }

        if (result.Targets.All(target =>
                target.State is QqntIntegrityState.Patched or QqntIntegrityState.SkipPatched))
        {
            return "完整性自检已关闭";
        }

        if (result.Targets.Any(target => target.State is QqntIntegrityState.Patched or QqntIntegrityState.SkipPatched))
        {
            return "部分版本尚未处理";
        }

        return result.IsQqRunning ? "待关闭（QQ 正在运行）" : "检测有效，等待处理";
    }

    /// <summary>
    /// Derives the integrity section severity from the verified snapshot.
    /// </summary>
    /// <param name="result">Verified integrity snapshot returned by the core service.</param>
    /// <returns>The matching severity for the integrity section.</returns>
    private static IntegrityStatusKind DetermineIntegritySeverity(QqntIntegrityScanResult result)
    {
        if (result.Targets.Count == 0)
        {
            return IntegrityStatusKind.Warning;
        }

        if (result.Targets.Any(target =>
                target.State is QqntIntegrityState.Unreadable or QqntIntegrityState.Unsupported))
        {
            return IntegrityStatusKind.Error;
        }

        return result.Targets.All(target =>
            target.State is QqntIntegrityState.Patched or QqntIntegrityState.SkipPatched)
            ? IntegrityStatusKind.Success
            : IntegrityStatusKind.Warning;
    }

    /// <summary>
    /// Determines whether integrity can be ignored, must be patched first, or cannot be handled safely.
    /// </summary>
    /// <param name="result">Verified integrity snapshot returned by the core service.</param>
    /// <returns>The workflow gate used to keep patch actions in a safe order.</returns>
    private static IntegritySafety DetermineIntegritySafety(QqntIntegrityScanResult result)
    {
        if (!result.IsPlatformSupported ||
            result.Targets.Any(target =>
                target.State is QqntIntegrityState.Unsupported or QqntIntegrityState.Unreadable))
        {
            return IntegritySafety.Blocked;
        }

        if (result.Targets.Any(target => target.State == QqntIntegrityState.ReadyToPatch))
        {
            return IntegritySafety.Pending;
        }

        if (result.Targets.All(target =>
                target.State is QqntIntegrityState.Patched or QqntIntegrityState.SkipPatched))
        {
            return IntegritySafety.Ready;
        }

        return result.Targets.Count == 0
            ? IntegritySafety.NotApplicable
            : IntegritySafety.Unknown;
    }

    /// <summary>
    /// Replaces integrity rows and raises the two complementary collection-state properties once.
    /// </summary>
    /// <param name="targets">New integrity rows in display order.</param>
    private void ReplaceIntegrityTargets(IEnumerable<QqntIntegrityTargetItemViewModel> targets)
    {
        IntegrityTargets.Clear();
        foreach (QqntIntegrityTargetItemViewModel target in targets)
        {
            IntegrityTargets.Add(target);
        }

        OnPropertyChanged(nameof(HasIntegrityTargets));
        OnPropertyChanged(nameof(HasNoIntegrityTargets));
        OnPropertyChanged(nameof(IsIntegrityPending));
        OnPropertyChanged(nameof(ShowApplyIntegrityAction));
        OnPropertyChanged(nameof(ShowCloseQqApplyIntegrityAction));
        OnPropertyChanged(nameof(IntegrityBlocksPatch));
        OnPropertyChanged(nameof(ShowRestoreIntegrityAction));
        OnPropertyChanged(nameof(ShowIdleFooter));
        OnPropertyChanged(nameof(PrimaryActionHint));
        RefreshPatchCommandAvailability();
    }

    /// <summary>
    /// Applies mutually exclusive integrity section visual flags.
    /// </summary>
    /// <param name="kind">Severity used to select exactly one integrity class.</param>
    private void SetIntegritySeverity(IntegrityStatusKind kind)
    {
        IsIntegritySuccess = kind == IntegrityStatusKind.Success;
        IsIntegrityWarning = kind == IntegrityStatusKind.Warning;
        IsIntegrityError = kind == IntegrityStatusKind.Error;
        OnPropertyChanged(nameof(IntegrityTone));
        OnPropertyChanged(nameof(IntegrityBadgeTone));
        OnPropertyChanged(nameof(ShowIdleFooter));
    }

    /// <summary>
    /// Replaces target rows and raises the two complementary collection-state properties once.
    /// </summary>
    /// <param name="targets">New target rows in display order.</param>
    private void ReplaceTargets(IEnumerable<TargetItemViewModel> targets)
    {
        Targets.Clear();
        foreach (TargetItemViewModel target in targets)
        {
            Targets.Add(target);
        }

        OnPropertyChanged(nameof(HasTargets));
        OnPropertyChanged(nameof(HasNoTargets));
        OnPropertyChanged(nameof(IsPatchInstalled));
        OnPropertyChanged(nameof(ShowStandardInstallAction));
        OnPropertyChanged(nameof(ShowCloseQqAndInstall));
        OnPropertyChanged(nameof(ShowLaunchQqAction));
        OnPropertyChanged(nameof(ShowRestoreAction));
        OnPropertyChanged(nameof(ShowIdleFooter));
        OnPropertyChanged(nameof(HasLaunchableQqOrRunning));
        OnPropertyChanged(nameof(EnvironmentStageStatus));
        OnPropertyChanged(nameof(PatchStageStatus));
        OnPropertyChanged(nameof(LaunchStageStatus));
        OnPropertyChanged(nameof(PrimaryActionHint));
        RefreshPatchCommandAvailability();
    }

    /// <summary>
    /// Updates scan-derived action flags and all corresponding command states.
    /// </summary>
    /// <param name="canInstall">Whether the latest scan permits a complete installation.</param>
    /// <param name="canRestore">Whether the latest scan found a compatible backup to restore.</param>
    /// <param name="canCloseQqAndInstall">Whether closing QQ for installation is allowed.</param>
    /// <param name="canApplyIntegrity">Whether the QQNT.dll integrity self-check can be disabled.</param>
    /// <param name="canRestoreIntegrity">Whether patched QQNT.dll files can be restored.</param>
    /// <param name="canCloseQqForIntegrity">Whether closing QQ for the integrity workflow is allowed.</param>
    /// <param name="canLaunchQq">Whether the installed QQ executable is available for a guarded launch.</param>
    private void SetActionAvailability(
        bool canInstall,
        bool canRestore,
        bool canCloseQqAndInstall,
        bool canApplyIntegrity,
        bool canRestoreIntegrity,
        bool canCloseQqForIntegrity,
        bool canLaunchQq)
    {
        _scanAllowsInstall = canInstall;
        _scanAllowsRestore = canRestore;
        _scanAllowsCloseQqAndInstall = canCloseQqAndInstall;
        _scanAllowsIntegrityApply = canApplyIntegrity;
        _scanAllowsIntegrityRestore = canRestoreIntegrity;
        _scanAllowsCloseQqForIntegrity = canCloseQqForIntegrity;
        _scanAllowsLaunchQq = canLaunchQq;
        OnPropertyChanged(nameof(ShowRestoreIntegrityAction));
        OnPropertyChanged(nameof(ShowCloseQqApplyIntegrityAction));
        RefreshPatchCommandAvailability();
    }

    /// <summary>
    /// Raises patch action and command state after either scan determines a workflow gate.
    /// </summary>
    private void RefreshPatchCommandAvailability()
    {
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanRestore));
        OnPropertyChanged(nameof(CanCloseQqAndInstall));
        OnPropertyChanged(nameof(CanCloseQqApplyIntegrity));
        OnPropertyChanged(nameof(CanLaunchQqAction));
        OnPropertyChanged(nameof(CanApplyIntegrity));
        OnPropertyChanged(nameof(CanRestoreIntegrity));
        OnPropertyChanged(nameof(ShowStandardInstallAction));
        OnPropertyChanged(nameof(ShowCloseQqAndInstall));
        OnPropertyChanged(nameof(ShowCloseQqApplyIntegrityAction));
        OnPropertyChanged(nameof(ShowApplyIntegrityAction));
        OnPropertyChanged(nameof(ShowLaunchQqAction));
        OnPropertyChanged(nameof(ShowRestoreAction));
        OnPropertyChanged(nameof(ShowIdleFooter));
        OnPropertyChanged(nameof(HasLaunchableQqOrRunning));
        OnPropertyChanged(nameof(EnvironmentStageStatus));
        OnPropertyChanged(nameof(IntegrityStageStatus));
        OnPropertyChanged(nameof(PatchStageStatus));
        OnPropertyChanged(nameof(LaunchStageStatus));
        OnPropertyChanged(nameof(PrimaryActionHint));
        InstallCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
        CloseQqAndInstallCommand.NotifyCanExecuteChanged();
        CloseQqApplyIntegrityCommand.NotifyCanExecuteChanged();
        LaunchQqCommand.NotifyCanExecuteChanged();
        ApplyIntegrityCommand.NotifyCanExecuteChanged();
        RestoreIntegrityCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Applies the integrity workflow gate and raises the properties that depend on it.
    /// </summary>
    /// <param name="safety">New integrity safety state.</param>
    private void SetIntegritySafety(IntegritySafety safety)
    {
        if (_integritySafety == safety)
        {
            return;
        }

        _integritySafety = safety;
        OnPropertyChanged(nameof(IsIntegrityBlocked));
        OnPropertyChanged(nameof(IntegrityBlocksPatch));
        OnPropertyChanged(nameof(ShowApplyIntegrityAction));
        OnPropertyChanged(nameof(ShowCloseQqApplyIntegrityAction));
        OnPropertyChanged(nameof(ShowLaunchQqAction));
        OnPropertyChanged(nameof(CanLaunchQqAction));
        OnPropertyChanged(nameof(ShowIdleFooter));
        OnPropertyChanged(nameof(HasLaunchableQqOrRunning));
        OnPropertyChanged(nameof(PrimaryActionHint));
        RefreshPatchCommandAvailability();
    }

    /// <summary>
    /// Replaces a generic scan summary with the next safe action when integrity gates installation.
    /// </summary>
    private void ApplyIntegrityReadinessStatus()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (IsIntegrityPending &&
            (_scanAllowsInstall || _scanAllowsCloseQqAndInstall || IsPatchInstalled))
        {
            SetStatus(
                IsQqRunning ? "QQ 正在运行 · 先处理自检" : "先关闭完整性自检",
                IsQqRunning
                    ? "主操作会关闭 QQ 并处理自检，完成后保持关闭。"
                    : "补丁版 QQ 启动约 15 分钟后会退出；先关闭自检。",
                StatusSeverity.Warning);
            return;
        }

        if (IsIntegrityBlocked &&
            (_scanAllowsInstall || _scanAllowsCloseQqAndInstall || IsPatchInstalled))
        {
            SetStatus(
                "无法安全验证完整性自检",
                "QQNT.dll 布局无法安全识别，请恢复原始文件或等待适配。",
                StatusSeverity.Error);
        }
    }

    /// <summary>
    /// Updates activity state while preserving the latest completed operation text.
    /// </summary>
    /// <param name="isBusy">Whether a workflow operation is active.</param>
    /// <param name="busyText">Optional progress text for an active operation.</param>
    private void SetBusy(bool isBusy, string? busyText = null)
    {
        IsBusy = isBusy;
        BusyText = isBusy ? busyText ?? "正在处理..." : string.Empty;
        OnPropertyChanged(nameof(PrimaryActionHint));
    }

    /// <summary>
    /// Applies mutually exclusive visual status flags and user-facing text.
    /// </summary>
    /// <param name="title">Concise workflow result displayed as the status heading.</param>
    /// <param name="detail">Actionable explanation displayed below the heading.</param>
    /// <param name="severity">Visual severity used to select exactly one status class.</param>
    private void SetStatus(string title, string detail, StatusSeverity severity)
    {
        StatusTitle = title;
        StatusDetail = string.IsNullOrWhiteSpace(detail) ? "没有更多详细信息。" : detail;
        IsStatusSuccess = severity == StatusSeverity.Success;
        IsStatusWarning = severity == StatusSeverity.Warning;
        IsStatusError = severity == StatusSeverity.Error;
        OnPropertyChanged(nameof(StatusTone));
        OnPropertyChanged(nameof(PrimaryActionHint));
    }

    /// <summary>
    /// Converts a command exception into a Chinese status with a concrete recovery action.
    /// </summary>
    /// <param name="operationTitle">Operation-specific failure heading.</param>
    /// <param name="exception">Failure mapped to a safe user-facing recovery message.</param>
    private void HandleCommandException(string operationTitle, Exception exception)
    {
        SetActionAvailability(
            canInstall: false,
            canRestore: false,
            canCloseQqAndInstall: false,
            canApplyIntegrity: _scanAllowsIntegrityApply,
            canRestoreIntegrity: _scanAllowsIntegrityRestore,
            canCloseQqForIntegrity: false,
            canLaunchQq: false);

        string detail = exception switch
        {
            UnauthorizedAccessException => "没有权限修改 QQ 文件。请以管理员身份运行后重试。",
            DirectoryNotFoundException => "QQ 安装目录不存在或已被移动，请重新选择目录。",
            FileNotFoundException => "未找到 QQ 的关键文件，可能刚完成更新。请重新扫描或选择正确目录。",
            OperationCanceledException => "操作已取消，未修改 QQ 文件。",
            _ => $"{exception.Message}\n请确认 QQ 已完全退出、目录正确，然后重试。",
        };

        SetStatus(operationTitle, detail, StatusSeverity.Error);
        SetBusy(false);
    }

    /// <summary>
    /// Converts an integrity command exception into its own section status without touching the patch status.
    /// </summary>
    /// <param name="operationTitle">Integrity-specific failure heading.</param>
    /// <param name="exception">Failure mapped to a safe user-facing recovery message.</param>
    private void HandleIntegrityException(string operationTitle, Exception exception)
    {
        SetActionAvailability(
            _scanAllowsInstall,
            _scanAllowsRestore,
            _scanAllowsCloseQqAndInstall,
            canApplyIntegrity: false,
            canRestoreIntegrity: false,
            canCloseQqForIntegrity: false,
            canLaunchQq: _scanAllowsLaunchQq);

        IntegrityStatus = operationTitle;
        IntegrityDetail = exception switch
        {
            UnauthorizedAccessException => "没有权限修改 QQ 文件。请以管理员身份运行后重试。",
            DirectoryNotFoundException => "QQ 安装目录不存在或已被移动，请重新选择目录。",
            FileNotFoundException => "未找到 QQNT.dll，可能刚完成更新。请重新扫描。",
            OperationCanceledException => "操作已取消，未修改 QQ 文件。",
            _ => $"{exception.Message}\n请确认 QQ 已完全退出、目录正确，然后重试。",
        };
        SetIntegritySeverity(IntegrityStatusKind.Error);
        SetBusy(false);
    }

    /// <summary>
    /// Presents a deterministic error when a design-time instance is accidentally used at runtime.
    /// </summary>
    private void SetMissingRuntimeServicesStatus()
    {
        SetStatus(
            "应用尚未完成初始化",
            "缺少运行所需的服务，请重新启动应用。",
            StatusSeverity.Error);
    }

    /// <summary>
    /// Compares user-entered paths using the current platform's path case rules.
    /// </summary>
    /// <param name="left">Previously scanned path.</param>
    /// <param name="right">Current user-entered or selected path.</param>
    /// <returns><see langword="true"/> when both normalized paths identify the same platform path.</returns>
    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// Returns a concise display name for the current desktop platform.
    /// </summary>
    /// <returns>The Windows, macOS, Linux, or fallback platform label.</returns>
    private static string GetPlatformLabel()
    {
        if (OperatingSystem.IsWindows())
        {
            return "Windows";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "macOS";
        }

        if (OperatingSystem.IsLinux())
        {
            return "Linux";
        }

        return "未知平台";
    }

    /// <summary>
    /// Returns the initial support explanation for the current desktop platform.
    /// </summary>
    /// <returns>A platform-specific explanation shown before the first scan completes.</returns>
    private static string GetPlatformDetail() => OperatingSystem.IsWindows()
        ? "支持 Windows x64 QQ NT，扫描过程不会修改文件。"
        : OperatingSystem.IsMacOS()
            ? "支持 macOS Intel 版 QQ NT；扫描过程不会修改文件。"
            : "界面可在当前平台运行，但 QQ 文件修改功能暂未开放。";

    private enum StatusSeverity
    {
        Success,
        Warning,
        Error,
    }

    private enum IntegrityStatusKind
    {
        Success,
        Warning,
        Error,
    }

    private enum IntegritySafety
    {
        Unknown,
        NotApplicable,
        Pending,
        Ready,
        Blocked,
    }
}
