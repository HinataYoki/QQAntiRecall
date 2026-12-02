using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace QQAntiRecall.Core;

/// <summary>
/// Identifies the QQ desktop client layout supported by a patch catalog.
/// </summary>
public enum QqPlatform
{
    Unsupported,
    Windows,
    MacOS,

    /// <summary>Linux desktop QQ, which has no verified patch plan yet.</summary>
    Linux,
}

/// <summary>
/// Isolates platform, process, discovery, and clock inputs used by the patch service.
/// </summary>
internal interface IAntiRecallRuntime
{
    /// <summary>
    /// Identifies the desktop platform whose QQ layout this runtime can discover and modify.
    /// </summary>
    QqPlatform Platform { get; }

    /// <summary>
    /// Identifies the instruction set the QQ native module is built for on this platform.
    /// </summary>
    QqArchitecture Architecture { get; }

    /// <summary>
    /// Indicates whether the current CPU architecture has a verified wrapper.node layout.
    /// </summary>
    bool IsPatchArchitectureSupported { get; }

    /// <summary>
    /// Provides the per-user root beneath which durable backups are stored.
    /// </summary>
    string LocalApplicationDataPath { get; }

    /// <summary>
    /// Supplies UTC timestamps used to order backup manifests.
    /// </summary>
    DateTimeOffset UtcNow { get; }

    /// <summary>
    /// Reports whether QQ currently owns files that must remain untouched.
    /// </summary>
    bool IsQqRunning();

    /// <summary>
    /// Requests a graceful QQ exit, then terminates remaining QQ processes after a bounded wait.
    /// </summary>
    Task<bool> StopQqAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Starts QQ from an installation root already verified by the patch service.
    /// </summary>
    void StartQq(string installRoot, bool useRosetta);

    /// <summary>
    /// Reseals a modified macOS bundle so its patched executable can pass code-signing checks.
    /// </summary>
    void RefreshMacCodeSignature(string wrapperPath);

    /// <summary>
    /// Enumerates likely QQ roots in discovery priority order.
    /// </summary>
    IEnumerable<string> EnumerateInstallCandidates();

    /// <summary>
    /// Enumerates macOS QQ user-data version directories in discovery priority order.
    /// </summary>
    IEnumerable<string> EnumerateMacVersionRoots();
}

/// <summary>
/// Supplies operating-system values for production patch operations.
/// </summary>
internal sealed class SystemAntiRecallRuntime : IAntiRecallRuntime
{
    private static readonly string[] QqProcessNames = ["QQ", "QQNT", "qq"];
    private static readonly Lazy<QqArchitecture> MacHostArchitecture = new(ProbeMacHostArchitecture);

    /// <summary>
    /// Reports the native desktop layout without probing QQ files.
    /// </summary>
    public QqPlatform Platform => OperatingSystem.IsWindows()
        ? QqPlatform.Windows
        : OperatingSystem.IsMacOS()
            ? QqPlatform.MacOS
            : OperatingSystem.IsLinux()
                ? QqPlatform.Linux
                : QqPlatform.Unsupported;

    /// <summary>
    /// Maps the running process architecture onto the instruction set a QQ module must match.
    /// </summary>
    public QqArchitecture Architecture => Platform switch
    {
        // macOS QQ is universal: the slice that runs is chosen by the hardware, not by this process.
        QqPlatform.MacOS => MacHostArchitecture.Value,
        QqPlatform.Windows or QqPlatform.Linux =>
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
            {
                System.Runtime.InteropServices.Architecture.X64 => QqArchitecture.X86_64,
                System.Runtime.InteropServices.Architecture.Arm64 => QqArchitecture.Arm64,
                _ => QqArchitecture.Unknown,
            },
        _ => QqArchitecture.Unknown,
    };

    /// <summary>
    /// Restricts modifications to the instruction sets that have a verified layout.
    /// </summary>
    public bool IsPatchArchitectureSupported => Platform switch
    {
        QqPlatform.Windows => Architecture == QqArchitecture.X86_64,
        QqPlatform.MacOS => Architecture is QqArchitecture.X86_64 or QqArchitecture.Arm64,
        QqPlatform.Linux => Architecture == QqArchitecture.X86_64,
        _ => false,
    };

    /// <summary>
    /// Returns the current user's local application data directory for private backups.
    /// </summary>
    public string LocalApplicationDataPath => OperatingSystem.IsMacOS()
        ? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library",
            "Application Support")
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>
    /// Returns the current UTC time for backup identity and ordering.
    /// </summary>
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    /// <summary>
    /// Detects both current and legacy QQ process names without retaining process handles.
    /// </summary>
    public bool IsQqRunning()
    {
        if (Platform == QqPlatform.Unsupported)
        {
            return false;
        }

        List<Process> processes;
        try
        {
            processes = GetQqProcesses();
        }
        catch
        {
            // A failed process query is treated as running so file writes remain fail-closed.
            return true;
        }

        try
        {
            return processes.Count > 0;
        }
        finally
        {
            DisposeProcesses(processes);
        }
    }

    /// <summary>
    /// Gives QQ a short graceful-exit window before terminating any remaining process tree.
    /// </summary>
    public async Task<bool> StopQqAsync(CancellationToken cancellationToken)
    {
        if (Platform == QqPlatform.Unsupported)
        {
            return false;
        }

        List<Process> processes;
        try
        {
            processes = GetQqProcesses();
        }
        catch
        {
            // The caller must not continue with installation when processes cannot be enumerated.
            return false;
        }

        try
        {
            if (processes.Count == 0)
            {
                return true;
            }

            foreach (Process process in processes)
            {
                TryRequestGracefulExit(process);
            }

            if (await WaitForExitAsync(processes, TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false))
            {
                return !IsQqRunning();
            }

            foreach (Process process in processes.Where(process => !HasExited(process)))
            {
                TryTerminateProcessTree(process);
            }

            bool allExited = await WaitForExitAsync(
                processes,
                TimeSpan.FromSeconds(5),
                cancellationToken).ConfigureAwait(false);
            return allExited && !IsQqRunning();
        }
        finally
        {
            DisposeProcesses(processes);
        }
    }

    /// <summary>
    /// Launches QQ from its verified installation root.
    /// </summary>
    public void StartQq(string installRoot, bool useRosetta)
    {
        var normalizedRoot = Path.GetFullPath(installRoot);
        if (Platform == QqPlatform.MacOS)
        {
            if (!Directory.Exists(normalizedRoot))
            {
                throw new DirectoryNotFoundException("未找到用于启动的 QQ.app。");
            }

            if (useRosetta)
            {
                using Process? rosettaProcess = Process.Start(new ProcessStartInfo
                {
                    FileName = "/usr/bin/arch",
                    ArgumentList = { "-x86_64", Path.Combine(normalizedRoot, "Contents", "MacOS", "QQ") },
                    UseShellExecute = false,
                });
                if (rosettaProcess is null)
                {
                    throw new InvalidOperationException("系统未能以 Rosetta 启动 QQ。");
                }

                return;
            }

            using Process? macProcess = Process.Start(new ProcessStartInfo
            {
                FileName = "/usr/bin/open",
                ArgumentList = { "-n", normalizedRoot },
                UseShellExecute = false,
            });
            if (macProcess is null)
            {
                throw new InvalidOperationException("系统未能启动 QQ.app。");
            }

            return;
        }

        if (Platform == QqPlatform.Linux)
        {
            var linuxPath = Path.Combine(normalizedRoot, "qq");
            if (!File.Exists(linuxPath))
            {
                throw new FileNotFoundException("未找到用于启动的 QQ 可执行文件。", linuxPath);
            }

            using Process? linuxProcess = Process.Start(new ProcessStartInfo
            {
                FileName = linuxPath,
                WorkingDirectory = normalizedRoot,
                UseShellExecute = false,
            });
            if (linuxProcess is null)
            {
                throw new InvalidOperationException("系统未能启动 QQ。");
            }

            return;
        }

        if (Platform != QqPlatform.Windows)
        {
            throw new PlatformNotSupportedException("QQ launch is not supported on this platform.");
        }

        var normalizedPath = Path.Combine(normalizedRoot, "QQ.exe");
        if (!File.Exists(normalizedPath))
        {
            throw new FileNotFoundException("未找到用于启动的 QQ.exe。", normalizedPath);
        }

        using Process? process = Process.Start(new ProcessStartInfo
        {
            FileName = normalizedPath,
            WorkingDirectory = Path.GetDirectoryName(normalizedPath)!,
            UseShellExecute = true,
        });
        if (process is null)
        {
            throw new InvalidOperationException("系统未能启动 QQ.exe。");
        }
    }

    /// <summary>
    /// Signs a patched macOS executable when needed and reseals its containing application bundle.
    /// </summary>
    public void RefreshMacCodeSignature(string wrapperPath)
    {
        if (Platform != QqPlatform.MacOS)
        {
            return;
        }

        var normalizedWrapperPath = Path.GetFullPath(wrapperPath);
        if (!File.Exists(normalizedWrapperPath))
        {
            throw new FileNotFoundException("未找到需要签名的 QQ 程序文件。", normalizedWrapperPath);
        }

        var bundleRoot = FindContainingMacBundle(normalizedWrapperPath);
        using var verification = StartMacCodesign(["--verify", "--strict", normalizedWrapperPath]);
        verification.WaitForExit();
        if (verification.ExitCode != 0)
        {
            using var signWrapper = StartMacCodesign(["--force", "--sign", "-", normalizedWrapperPath]);
            signWrapper.WaitForExit();
            if (signWrapper.ExitCode != 0)
            {
                throw new IOException($"无法为补丁后的 QQ 程序重新签名：{ReadProcessError(signWrapper)}");
            }
        }

        using var signBundle = StartMacCodesign(["--force", "--sign", "-", bundleRoot]);
        signBundle.WaitForExit();
        if (signBundle.ExitCode != 0)
        {
            throw new IOException($"无法为 QQ 应用包重新签名：{ReadProcessError(signBundle)}");
        }

        using var bundleVerification = StartMacCodesign(["--verify", "--strict", bundleRoot]);
        bundleVerification.WaitForExit();
        if (bundleVerification.ExitCode != 0)
        {
            throw new IOException($"QQ 应用包签名校验失败：{ReadProcessError(bundleVerification)}");
        }
    }

    /// <summary>
    /// Yields registry install locations before conventional fixed-drive locations.
    /// </summary>
    public IEnumerable<string> EnumerateInstallCandidates()
    {
        if (Platform == QqPlatform.MacOS)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return "/Applications/QQ.app";
            yield return Path.Combine(home, "Applications", "QQ.app");
            yield return Path.Combine(home, "Desktop", "QQ.app");
            yield return Path.Combine(home, "Downloads", "QQ.app");
            yield break;
        }

        if (Platform == QqPlatform.Linux)
        {
            yield return "/opt/QQ";
            yield return "/usr/lib/QQ";
            yield break;
        }

        if (Platform != QqPlatform.Windows)
        {
            yield break;
        }

        if (!OperatingSystem.IsWindows())
        {
            yield break;
        }

        foreach (var candidate in EnumerateRegistryInstallLocations())
        {
            yield return candidate;
        }

        foreach (var candidate in EnumerateFixedDriveLocations())
        {
            yield return candidate;
        }
    }

    /// <summary>
    /// Yields sandboxed and conventional macOS QQ version directories.
    /// </summary>
    public IEnumerable<string> EnumerateMacVersionRoots()
    {
        if (Platform != QqPlatform.MacOS)
        {
            yield break;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(
            home,
            "Library",
            "Containers",
            "com.tencent.qq",
            "Data",
            "Library",
            "Application Support",
            "QQ",
            "versions");
        yield return Path.Combine(home, "Library", "Application Support", "QQ", "versions");
    }

    /// <summary>
    /// Reads uninstall entries whose display name identifies QQ and which provide an install location.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static IEnumerable<string> EnumerateRegistryInstallLocations()
    {
        var results = new List<string>();
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (uninstall is null)
                    {
                        continue;
                    }

                    foreach (var subKeyName in uninstall.GetSubKeyNames())
                    {
                        using var subKey = uninstall.OpenSubKey(subKeyName);
                        var displayName = subKey?.GetValue("DisplayName") as string;
                        var installLocation = subKey?.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(displayName)
                            && displayName.Contains("QQ", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(installLocation))
                        {
                            results.Add(installLocation);
                        }
                    }
                }
                catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    // A protected registry view should not prevent fixed-drive discovery.
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Builds conventional QQNT paths for every ready fixed drive.
    /// </summary>
    private static IEnumerable<string> EnumerateFixedDriveLocations()
    {
        var results = new List<string>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                {
                    continue;
                }

                results.Add(Path.Combine(drive.RootDirectory.FullName, "Tencent", "QQNT"));
                results.Add(Path.Combine(drive.RootDirectory.FullName, "Program Files", "Tencent", "QQNT"));
                results.Add(Path.Combine(drive.RootDirectory.FullName, "Program Files (x86)", "Tencent", "QQNT"));
            }
        }
        catch (IOException)
        {
            // Discovery remains best-effort when a drive disappears during enumeration.
        }

        return results;
    }

    /// <summary>
    /// Enumerates current and legacy QQ process names and removes duplicate process identifiers.
    /// </summary>
    private static List<Process> GetQqProcesses()
    {
        var processes = new List<Process>();
        var processIds = new HashSet<int>();
        try
        {
            foreach (string processName in QqProcessNames)
            {
                foreach (Process process in Process.GetProcessesByName(processName))
                {
                    if (processIds.Add(process.Id))
                    {
                        processes.Add(process);
                    }
                    else
                    {
                        process.Dispose();
                    }
                }
            }

            return processes;
        }
        catch
        {
            DisposeProcesses(processes);
            throw;
        }
    }

    /// <summary>
    /// Requests a normal window close when the process still exposes a main window.
    /// </summary>
    private static bool TryRequestGracefulExit(Process process)
    {
        try
        {
            if (process.HasExited)
            {
                return false;
            }

            if (OperatingSystem.IsMacOS())
            {
                using Process? signal = Process.Start(new ProcessStartInfo
                {
                    FileName = "/bin/kill",
                    ArgumentList = { "-TERM", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                return signal is not null;
            }

            return process.CloseMainWindow();
        }
        catch (Exception exception) when (exception is
            InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Terminates the complete QQ process tree when graceful exit did not complete in time.
    /// </summary>
    private static bool TryTerminateProcessTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Polls process handles until every process exits or the bounded timeout elapses.
    /// </summary>
    private static async Task<bool> WaitForExitAsync(
        IReadOnlyList<Process> processes,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (processes.All(HasExited))
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
        }

        return processes.All(HasExited);
    }

    /// <summary>
    /// Reports process exit without allowing a stale or inaccessible handle to escape the shutdown workflow.
    /// </summary>
    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Releases every process handle acquired during one detection or shutdown attempt.
    /// </summary>
    private static void DisposeProcesses(IEnumerable<Process> processes)
    {
        foreach (Process process in processes)
        {
            process.Dispose();
        }
    }

    /// <summary>
    /// Locates the outermost application bundle that owns a macOS executable resource.
    /// </summary>
    private static string FindContainingMacBundle(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        while (!string.IsNullOrEmpty(directory))
        {
            if (string.Equals(Path.GetExtension(directory), ".app", StringComparison.OrdinalIgnoreCase))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new InvalidOperationException("QQ 程序文件不在可验证的 macOS 应用包内。");
    }

    /// <summary>
    /// Starts the system code-signing utility with fully separated arguments.
    /// </summary>
    private static Process StartMacCodesign(IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "/usr/bin/codesign",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("系统未提供用于校验 QQ 签名的 codesign 工具。");
    }

    /// <summary>
    /// Reads bounded codesign diagnostics after its process has exited.
    /// </summary>
    private static string ReadProcessError(Process process)
    {
        var standardOutput = process.StandardOutput.ReadToEnd();
        var standardError = process.StandardError.ReadToEnd();
        var message = string.IsNullOrWhiteSpace(standardError) ? standardOutput : standardError;
        return string.IsNullOrWhiteSpace(message) ? "codesign 返回非零状态。" : message.Trim();
    }

    /// <summary>
    /// Reports the instruction set macOS QQ actually runs on this host, including under Rosetta.
    /// </summary>
    private static QqArchitecture ProbeMacHostArchitecture()
    {
        if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64)
        {
            return QqArchitecture.Arm64;
        }

        try
        {
            using Process process = Process.Start(new ProcessStartInfo
            {
                FileName = "/usr/sbin/sysctl",
                ArgumentList = { "-n", "hw.optional.arm64" },
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new InvalidOperationException();
            string output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(2000);

            // hw.optional.arm64 stays 1 while this x64 process runs under Rosetta on Apple Silicon.
            return string.Equals(output, "1", StringComparison.Ordinal)
                ? QqArchitecture.Arm64
                : QqArchitecture.X86_64;
        }
        catch (Exception exception) when (exception is
            InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return QqArchitecture.X86_64;
        }
    }
}

/// <summary>
/// Replaces a destination atomically while preserving its previous bytes at a rollback path.
/// </summary>
internal interface IAtomicFileReplacer
{
    /// <summary>
    /// Atomically promotes source to destination and writes the old destination to rollbackPath.
    /// </summary>
    void Replace(string source, string destination, string rollbackPath);
}

/// <summary>
/// Uses the platform file-replacement primitive for transactional patch commits.
/// </summary>
internal sealed class SystemAtomicFileReplacer : IAtomicFileReplacer
{
    /// <summary>
    /// Atomically replaces a file on its existing volume and retains the displaced file.
    /// </summary>
    public void Replace(string source, string destination, string rollbackPath)
    {
        File.Replace(source, destination, rollbackPath, ignoreMetadataErrors: false);
    }
}
