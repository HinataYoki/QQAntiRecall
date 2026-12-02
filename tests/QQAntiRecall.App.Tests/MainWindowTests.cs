using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using QQAntiRecall.App.Services;
using QQAntiRecall.App.ViewModels;
using QQAntiRecall.App.Views;
using QQAntiRecall.Core;
using TKCode.Arc;
using TKCode.Arc.Icons.Lucide;
using TKCode.Arc.Motion;
using Button = Avalonia.Controls.Button;

namespace QQAntiRecall.App.Tests;

public sealed class MainWindowTests
{
    /// <summary>
    /// Verifies the full production XAML renders and exposes the primary workflow controls.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_RendersPrimaryWorkflow()
    {
        ApplyAppearance(ArcAppearance.Light);
        MainViewModel viewModel = await CreatePendingIntegrityViewModelAsync();
        var window = CreateWindow(960, 720, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("QQ 防撤回", window.Title);
            Assert.NotNull(window.FindControl<ScrollViewer>("WorkbenchScroll"));
            Assert.NotNull(window.FindControl<Grid>("WorkspaceGrid"));
            Assert.NotNull(window.FindControl<Border>("CommandDeck"));
            Assert.NotNull(window.FindControl<TextBox>("InstallPathBox"));
            Assert.NotNull(window.FindControl<Button>("BrowseButton"));
            Assert.NotNull(window.FindControl<Button>("ScanButton"));
            Assert.NotNull(window.FindControl<Button>("InstallButton"));
            Assert.NotNull(window.FindControl<Button>("RestoreButton"));
            Assert.NotNull(window.FindControl<Button>("CloseQqAndInstallButton"));
            Assert.NotNull(window.FindControl<Button>("CloseQqApplyIntegrityButton"));
            Assert.NotNull(window.FindControl<Button>("LaunchQqButton"));
            Assert.NotNull(window.FindControl<Button>("OpenBackupDirectoryButton"));
            Assert.NotNull(window.FindControl<Button>("CleanupBackupsButton"));
            Assert.NotNull(window.FindControl<Border>("AppHeader"));
            Assert.NotNull(window.FindControl<TextBlock>("IntegrityTargetSummary"));
            Assert.NotNull(window.FindControl<ItemsControl>("IntegrityTargetList"));
            Assert.NotNull(window.FindControl<Button>("ApplyIntegrityButton"));
            Assert.NotNull(window.FindControl<Button>("RestoreIntegrityButton"));
            Assert.Equal(-1, window.FindControl<Accordion>("PatchDetailsAccordion")!.ExpandedIndex);
            Assert.Equal(-1, window.FindControl<Accordion>("IntegrityDetailsAccordion")!.ExpandedIndex);
            Assert.Equal(
                "1 个文件",
                window.FindControl<TextBlock>("IntegrityTargetSummary")!.Text);
            Assert.True(LucideIconData.IsRegistered(LucideIconKind.ShieldCheck));
            Assert.True(LucideIconData.IsRegistered(LucideIconKind.FolderOpen));
            Assert.True(LucideIconData.IsRegistered(LucideIconKind.Play));
            Assert.True(LucideIconData.IsRegistered(LucideIconKind.Power));
            Button restoreButton = window.FindControl<Button>("RestoreButton")!;
            Assert.Equal(HorizontalAlignment.Center, restoreButton.HorizontalContentAlignment);
            Assert.Equal(VerticalAlignment.Center, restoreButton.VerticalContentAlignment);

            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            using var png = new MemoryStream();
            frame.Save(png, PngBitmapEncoderOptions.Default);
            Assert.True(png.Length > 1_000, "Rendered frame should contain non-empty UI pixels.");

            var screenshotPath = Environment.GetEnvironmentVariable("QQAR_SCREENSHOT_PATH");
            if (!string.IsNullOrWhiteSpace(screenshotPath))
            {
                var directory = Path.GetDirectoryName(screenshotPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                frame.Save(screenshotPath, PngBitmapEncoderOptions.Default);
            }
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies compact spacing activates at the supported minimum width without hiding commands.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_AtCompactWidth_KeepsActionsVisible()
    {
        ApplyAppearance(ArcAppearance.Dark);
        MainViewModel viewModel = await CreateReadyViewModelAsync(isQqRunning: false);
        var window = CreateWindow(760, 620, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Contains("compact", window.Classes);
            Assert.True(window.FindControl<Button>("InstallButton")!.IsVisible);
            Assert.True(window.FindControl<Button>("OpenBackupDirectoryButton")!.IsVisible);
            Assert.True(window.FindControl<Button>("CleanupBackupsButton")!.IsVisible);
            Assert.NotNull(window.FindControl<Button>("ApplyIntegrityButton"));
            Assert.NotNull(window.FindControl<Button>("RestoreIntegrityButton"));
            Assert.True(window.FindControl<TextBox>("InstallPathBox")!.Bounds.Width > 0);
            ScrollViewer scrollViewer = window.FindControl<ScrollViewer>("WorkbenchScroll")!;
            Assert.True(scrollViewer.Bounds.Width > 0);
            Assert.True(window.FindControl<Grid>("WorkspaceGrid")!.Bounds.Width <= scrollViewer.Bounds.Width);
            Assert.True(window.FindControl<Border>("PatchCard")!.Bounds.Width > 0);
            Assert.True(window.FindControl<Border>("IntegrityCard")!.Bounds.Width > 0);
            Border commandDeck = window.FindControl<Border>("CommandDeck")!;
            Assert.True(commandDeck.Bounds.Height > 0);
            scrollViewer.Offset = new Vector(0, scrollViewer.Extent.Height);
            Dispatcher.UIThread.RunJobs();
            AssertAboveCommandDeck(window, commandDeck, window.FindControl<Button>("OpenBackupDirectoryButton")!);
            AssertAboveCommandDeck(window, commandDeck, window.FindControl<Button>("CleanupBackupsButton")!);
            scrollViewer.Offset = default;
            Dispatcher.UIThread.RunJobs();

            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var screenshotPath = Environment.GetEnvironmentVariable("QQAR_COMPACT_SCREENSHOT_PATH");
            if (!string.IsNullOrWhiteSpace(screenshotPath))
            {
                var directory = Path.GetDirectoryName(screenshotPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                frame.Save(screenshotPath, PngBitmapEncoderOptions.Default);
            }
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies the compact light theme keeps the install action in the persistent command area.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_AtCompactWidth_LightThemeRenders()
    {
        ApplyAppearance(ArcAppearance.Light);
        MainViewModel viewModel = await CreateReadyViewModelAsync(isQqRunning: false);
        var window = CreateWindow(760, 620, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.True(window.FindControl<Button>("InstallButton")!.IsVisible);
            Assert.True(window.FindControl<Button>("InstallButton")!.IsEnabled);
            Assert.True(window.FindControl<ScrollViewer>("WorkbenchScroll")!.Bounds.Width > 0);
            SaveScreenshot(window, "QQAR_COMPACT_LIGHT_SCREENSHOT_PATH");
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies the full-size dark theme renders the same hierarchy and active primary action.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_AtDefaultWidth_DarkThemeRenders()
    {
        ApplyAppearance(ArcAppearance.Dark);
        MainViewModel viewModel = await CreatePendingIntegrityViewModelAsync();
        var window = CreateWindow(960, 720, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
            Assert.True(window.FindControl<Button>("ApplyIntegrityButton")!.IsVisible);
            Assert.True(window.FindControl<Button>("ApplyIntegrityButton")!.IsEnabled);
            SaveScreenshot(window, "QQAR_DARK_SCREENSHOT_PATH");
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies the persistent command deck follows the same surface color as the page header.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_CommandDeck_FollowsHeaderSurfaceInBothThemes()
    {
        foreach (ArcAppearance appearance in new[] { ArcAppearance.Light, ArcAppearance.Dark })
        {
            ApplyAppearance(appearance);
            MainViewModel viewModel = await CreatePendingIntegrityViewModelAsync();
            var window = CreateWindow(960, 720, viewModel);
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();

                Border header = window.FindControl<Border>("AppHeader")!;
                Border commandDeck = window.FindControl<Border>("CommandDeck")!;
                Assert.Equal(GetSolidColor(header.Background), GetSolidColor(commandDeck.Background));
            }
            finally
            {
                window.Close();
                ApplyAppearance(ArcAppearance.Light);
            }
        }
    }

    /// <summary>
    /// Verifies the ready-to-install state uses the single primary install action and full workbench hierarchy.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_WhenReadyToInstall_RendersSinglePrimaryAction()
    {
        ApplyAppearance(ArcAppearance.Light);
        MainViewModel viewModel = await CreateReadyViewModelAsync(isQqRunning: false);
        var window = CreateWindow(960, 720, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.True(window.FindControl<Button>("InstallButton")!.IsVisible);
            Assert.True(window.FindControl<Button>("InstallButton")!.IsEnabled);
            Assert.False(window.FindControl<Button>("CloseQqAndInstallButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("LaunchQqButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("ApplyIntegrityButton")!.IsVisible);
            SaveScreenshot(window, "QQAR_READY_SCREENSHOT_PATH");
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies a detected QQ process swaps the standard install action for the close-and-install action.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_WhenQqIsRunning_ShowsCloseAndInstallAction()
    {
        ApplyAppearance(ArcAppearance.Light);
        MainViewModel viewModel = await CreateReadyViewModelAsync(isQqRunning: true);
        var window = CreateWindow(960, 720, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.False(window.FindControl<Button>("InstallButton")!.IsVisible);
            Button closeAndInstall = window.FindControl<Button>("CloseQqAndInstallButton")!;
            Assert.True(closeAndInstall.IsVisible);
            Assert.True(closeAndInstall.IsEnabled);
            Assert.Contains(
                closeAndInstall.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "关闭 QQ 并安装");
            Assert.False(window.FindControl<Button>("RestoreButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("RestoreIntegrityButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("LaunchQqButton")!.IsVisible);

            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var screenshotPath = Environment.GetEnvironmentVariable("QQAR_RUNNING_SCREENSHOT_PATH");
            if (!string.IsNullOrWhiteSpace(screenshotPath))
            {
                var directory = Path.GetDirectoryName(screenshotPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                frame.Save(screenshotPath, PngBitmapEncoderOptions.Default);
            }
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies the automated close-and-install action remains inside the viewport at the minimum supported width.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_AtMinimumWidth_KeepsRunningActionInViewport()
    {
        ApplyAppearance(ArcAppearance.Light);
        MainViewModel viewModel = await CreateReadyViewModelAsync(isQqRunning: true);
        var window = CreateWindow(760, 620, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Button closeAndInstall = window.FindControl<Button>("CloseQqAndInstallButton")!;
            Assert.True(closeAndInstall.IsVisible);
            Assert.True(closeAndInstall.IsEnabled);
            Point origin = closeAndInstall.TranslatePoint(default, window) ?? default;
            Assert.True(origin.X >= 0);
            Assert.True(origin.Y >= 0);
            Assert.True(origin.X + closeAndInstall.Bounds.Width <= window.Bounds.Width);
            Assert.True(origin.Y + closeAndInstall.Bounds.Height <= window.Bounds.Height);
            SaveScreenshot(window, "QQAR_RUNNING_COMPACT_SCREENSHOT_PATH");
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies a completed installation replaces the command deck with one prominent launch action.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_WhenInstallationIsComplete_ShowsLaunchQqAction()
    {
        ApplyAppearance(ArcAppearance.Light);
        MainViewModel viewModel = new(
            new ScenarioAntiRecallService(
                isQqRunning: false,
                patchState: TargetPatchState.Installed),
            new ScenarioIntegrityService(),
            new NoOpInteractionService());
        await viewModel.Initialization;
        var window = CreateWindow(960, 720, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.True(viewModel.ShowLaunchQqAction);
            Button launchButton = window.FindControl<Button>("LaunchQqButton")!;
            Assert.True(launchButton.IsVisible);
            Assert.True(launchButton.IsEnabled);
            Assert.Contains(
                launchButton.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "启动 QQ");
            Assert.False(window.FindControl<Button>("InstallButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("CloseQqAndInstallButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("ApplyIntegrityButton")!.IsVisible);

            SaveScreenshot(window, "QQAR_LAUNCH_SCREENSHOT_PATH");
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies a running QQ plus a pending integrity check offers the safe close-and-repair action.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_WhenRunningAndIntegrityIsPending_OffersCloseAndRepair()
    {
        ApplyAppearance(ArcAppearance.Light);
        MainViewModel viewModel = new(
            new ScenarioAntiRecallService(isQqRunning: true),
            new ScenarioIntegrityService(QqntIntegrityState.ReadyToPatch, isQqRunning: true),
            new NoOpInteractionService());
        await viewModel.Initialization;
        var window = CreateWindow(760, 620, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.False(window.FindControl<Button>("InstallButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("CloseQqAndInstallButton")!.IsVisible);
            Button applyButton = window.FindControl<Button>("ApplyIntegrityButton")!;
            Assert.False(applyButton.IsVisible);
            Button closeAndRepair = window.FindControl<Button>("CloseQqApplyIntegrityButton")!;
            Assert.True(closeAndRepair.IsVisible);
            Assert.True(closeAndRepair.IsEnabled);
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies an empty scan never offers an install action and shows both actionable empty states.
    /// </summary>
    [AvaloniaFact]
    public void MainWindow_WithNoQqTargets_HidesInstallActions()
    {
        ApplyAppearance(ArcAppearance.Light);
        var window = CreateWindow(960, 720);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.False(window.FindControl<Button>("InstallButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("CloseQqAndInstallButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("LaunchQqButton")!.IsVisible);
            Assert.True(window.FindControl<TKCode.Arc.EmptyState>("PatchEmptyState")!.IsVisible);
            Assert.True(window.FindControl<TKCode.Arc.EmptyState>("IntegrityEmptyState")!.IsVisible);
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Verifies the integrity section renders its rows and actions when scrolled into view.
    /// </summary>
    [AvaloniaFact]
    public async Task MainWindow_IntegritySection_ShowsPatchActions()
    {
        ApplyAppearance(ArcAppearance.Light);
        MainViewModel viewModel = await CreatePendingIntegrityViewModelAsync();
        var window = CreateWindow(960, 720, viewModel);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            ScrollViewer scrollViewer = window.GetVisualDescendants().OfType<ScrollViewer>().First();
            scrollViewer.Offset = new Vector(0, scrollViewer.Extent.Height);
            Dispatcher.UIThread.RunJobs();

            Button applyButton = window.FindControl<Button>("ApplyIntegrityButton")!;
            Button restoreIntegrityButton = window.FindControl<Button>("RestoreIntegrityButton")!;
            Assert.True(applyButton.IsVisible);
            Assert.True(applyButton.IsEnabled);
            Assert.False(restoreIntegrityButton.IsVisible);
            Assert.True(window.FindControl<TextBlock>("IntegrityTargetSummary")!.IsVisible);
            Assert.Equal(
                "1 个文件",
                window.FindControl<TextBlock>("IntegrityTargetSummary")!.Text);
            Assert.Contains(
                window.FindControl<ItemsControl>("IntegrityTargetList")!.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "检测有效");

            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var screenshotPath = Environment.GetEnvironmentVariable("QQAR_INTEGRITY_SCREENSHOT_PATH");
            if (!string.IsNullOrWhiteSpace(screenshotPath))
            {
                var directory = Path.GetDirectoryName(screenshotPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                frame.Save(screenshotPath, PngBitmapEncoderOptions.Default);
            }
        }
        finally
        {
            window.Close();
            ApplyAppearance(ArcAppearance.Light);
        }
    }

    /// <summary>
    /// Creates a design-state window at a deterministic client size without touching QQ files.
    /// </summary>
    /// <param name="width">Requested client width in device-independent pixels.</param>
    /// <param name="height">Requested client height in device-independent pixels.</param>
    /// <param name="viewModel">Optional preconfigured design state.</param>
    /// <returns>A main window ready for headless rendering.</returns>
    private static MainWindow CreateWindow(
        double width,
        double height,
        MainViewModel? viewModel = null)
    {
        var window = new MainWindow
        {
            Width = width,
            Height = height,
            DataContext = viewModel ?? new MainViewModel(),
        };
        ArcMotion.SetLevel(window, ArcMotionLevel.Off);
        return window;
    }

    /// <summary>
    /// Verifies a compact-layout control is fully visible above the persistent command deck.
    /// </summary>
    private static void AssertAboveCommandDeck(MainWindow window, Border commandDeck, Button button)
    {
        Point buttonOrigin = button.TranslatePoint(default, window) ?? default;
        Point deckOrigin = commandDeck.TranslatePoint(default, window) ?? default;
        Assert.True(
            buttonOrigin.Y + button.Bounds.Height <= deckOrigin.Y,
            $"{button.Name} should be fully visible above the command deck.");
    }

    /// <summary>
    /// Builds a real initialized ViewModel through in-memory services for interactive UI tests.
    /// </summary>
    private static async Task<MainViewModel> CreateReadyViewModelAsync(bool isQqRunning)
    {
        MainViewModel viewModel = new(
            new ScenarioAntiRecallService(isQqRunning),
            new ScenarioIntegrityService(),
            new NoOpInteractionService());
        await viewModel.Initialization;
        return viewModel;
    }

    /// <summary>
    /// Builds an installed-patch state with the integrity check still active.
    /// </summary>
    private static async Task<MainViewModel> CreatePendingIntegrityViewModelAsync()
    {
        MainViewModel viewModel = new(
            new ScenarioAntiRecallService(
                isQqRunning: false,
                patchState: TargetPatchState.Installed),
            new ScenarioIntegrityService(QqntIntegrityState.ReadyToPatch),
            new NoOpInteractionService());
        await viewModel.Initialization;
        return viewModel;
    }

    /// <summary>
    /// Applies an explicit Arc appearance so screenshots and assertions are deterministic.
    /// </summary>
    private static void ApplyAppearance(ArcAppearance appearance) =>
        ArcTheme.Apply(theme => theme.Appearance(appearance));

    /// <summary>
    /// Saves a screenshot when the caller supplied a destination through the environment.
    /// </summary>
    private static void SaveScreenshot(MainWindow window, string environmentVariable)
    {
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        string? screenshotPath = Environment.GetEnvironmentVariable(environmentVariable);
        if (string.IsNullOrWhiteSpace(screenshotPath))
        {
            return;
        }

        string? directory = Path.GetDirectoryName(screenshotPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        frame.Save(screenshotPath, PngBitmapEncoderOptions.Default);
    }

    /// <summary>
    /// Reads a fully resolved solid background color from a rendered control.
    /// </summary>
    private static Color GetSolidColor(IBrush? brush) =>
        Assert.IsType<SolidColorBrush>(brush).Color;

    private sealed class ScenarioAntiRecallService(
        bool isQqRunning = false,
        TargetPatchState patchState = TargetPatchState.ReadyToInstall) : IAntiRecallService
    {
        private const string InstallRoot = @"D:\Tencent\QQNT";

        public string BackupDirectoryPath => @"C:\Data\QQAntiRecall\backups";

        public string? FindInstallRoot() => InstallRoot;

        public Task<AntiRecallScanResult> ScanAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            bool isInstalled = patchState == TargetPatchState.Installed;
            TargetScanResult target = new(
                "9.9.38-55123",
                Path.Combine(InstallRoot, "versions", "9.9.38-55123", "resources", "app", "wrapper.node"),
                patchState,
                "41B4298F80A0874B9B1A63F05F59B7DBB1E6F1B127C77C30436F5B42EACD0D1A",
                [
                    new PatchSignatureStatus("私聊撤回", isInstalled ? 0 : 1, isInstalled ? 1 : 0),
                    new PatchSignatureStatus("群聊撤回", isInstalled ? 0 : 1, isInstalled ? 1 : 0),
                    new PatchSignatureStatus("撤回提示", isInstalled ? 0 : 1, isInstalled ? 1 : 0),
                ],
                isInstalled ? "五组补丁签名完整匹配。" : "五组原始签名完整匹配。");

            return Task.FromResult(new AntiRecallScanResult(
                InstallRoot,
                IsPlatformSupported: true,
                IsQqRunning: isQqRunning,
                [target],
                LatestBackupId: isInstalled ? "20260726T051500Z" : null,
                CanInstall: patchState == TargetPatchState.ReadyToInstall && !isQqRunning,
                CanRestore: isInstalled,
                isQqRunning
                    ? "检测到 QQ 正在运行，可关闭 QQ 后安装补丁并保持关闭。"
                    : isInstalled
                        ? "防撤回已安装，备份编号：20260726T051500Z。"
                        : "目标版本已验证，可以安全安装。",
                CanLaunchQq: isInstalled && !isQqRunning));
        }

        public Task<PatchOperationResult> InstallAsync(
            string installRoot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PatchOperationResult> CloseQqAndInstallAsync(
            string installRoot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<QqCloseResult> CloseQqAsync(
            string installRoot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<QqLaunchResult> LaunchQqAsync(
            string installRoot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PatchOperationResult> RestoreAsync(
            string installRoot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<BackupCleanupPreview> PreviewBackupCleanupAsync(
            string installRoot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new BackupCleanupPreview([], 0, 0, 0));

        public Task<BackupCleanupResult> CleanupObsoleteBackupsAsync(
            string installRoot,
            IReadOnlyCollection<string> approvedBackupIds,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class ScenarioIntegrityService(
        QqntIntegrityState state = QqntIntegrityState.Patched,
        bool isQqRunning = false) : IQqntIntegrityService
    {
        public Task<QqntIntegrityScanResult> ScanAsync(
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            bool isPatched = state is QqntIntegrityState.Patched or QqntIntegrityState.SkipPatched;
            QqntIntegrityTargetResult target = new(
                "9.9.38-55123",
                Path.Combine(installRoot, "versions", "9.9.38-55123", "QQNT.dll"),
                state,
                214607408,
                "8D082EEBCAE5744062F111C29A6BA1B9EF039F66CC6257A0AE405DFEDBAEC456",
                Path.Combine(
                    installRoot,
                    "versions",
                    "9.9.38-55123",
                    "QQNT.dll.qqantirecall-orig.bak"),
                HasBackup: isPatched,
                isPatched
                    ? "完整性自检失败分支已关闭，原始字节备份可用。"
                    : "校验点 0x515EBB 可安全关闭。");

            return Task.FromResult(new QqntIntegrityScanResult(
                installRoot,
                IsPlatformSupported: true,
                IsQqRunning: isQqRunning,
                [target],
                CanApply: state == QqntIntegrityState.ReadyToPatch && !isQqRunning,
                CanRestore: isPatched && !isQqRunning,
                isPatched
                    ? "完整性自检已关闭，原始字节备份可用。"
                    : "完整性自检会退出 QQ，请先关闭后再安装补丁。"));
        }

        public Task<QqntIntegrityOperationResult> ApplyAsync(
            string installRoot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<QqntIntegrityOperationResult> RestoreAsync(
            string installRoot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class NoOpInteractionService : IUserInteractionService
    {
        public Task OpenDirectoryAsync(
            string directoryPath,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<string?> PickInstallDirectoryAsync(
            string? currentPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<bool> ConfirmInstallAsync(
            string installPath,
            int targetCount,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> ConfirmCloseQqAndInstallAsync(
            string installPath,
            int targetCount,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> ConfirmCloseQqForIntegrityAsync(
            string installPath,
            int targetCount,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> ConfirmRestoreAsync(
            string installPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> ConfirmIntegrityApplyAsync(
            string installPath,
            int targetCount,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> ConfirmIntegrityRestoreAsync(
            string installPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> ConfirmBackupCleanupAsync(
            int backupCount,
            long reclaimableBytes,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }
}
