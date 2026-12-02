using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using QQAntiRecall.Core;

namespace QQAntiRecall.App;

/// <summary>
/// Runs the headless signature probe so any platform's native module can be classified on any host.
/// </summary>
internal static class ProbeCommand
{
    private const string CommandSwitch = "--probe";
    private const string PlatformSwitch = "--platform";
    private const string ArchitectureSwitch = "--arch";
    private const string VersionSwitch = "--version";
    private const string JsonSwitch = "--json";
    private const string SearchSwitch = "--search";
    private const string ContextSwitch = "--context";
    private const string XrefsSwitch = "--xrefs";
    private const string ArmXrefsSwitch = "--xrefs-arm";
    private const string SlicesSwitch = "--slices";
    private const string MachOInfoSwitch = "--macho-info";
    private const string VerifySignatureSwitch = "--verify-signature";
    private const string BlGroupsSwitch = "--blgroups";
    private const string FlagCallsSwitch = "--flagcalls";
    private const string DumpSwitch = "--dump";
    private const string LengthSwitch = "--len";
    private const string LimitSwitch = "--limit";
    private const string HelpSwitch = "--help";

    /// <summary>
    /// Runs the probe when the command line asks for it.
    /// </summary>
    /// <param name="args">The raw process arguments.</param>
    /// <param name="exitCode">The process exit code the probe produced.</param>
    /// <returns><see langword="true"/> when the probe handled the process.</returns>
    internal static bool TryRun(string[] args, out int exitCode)
    {
        var commandIndex = Array.FindIndex(
            args,
            argument => string.Equals(argument, CommandSwitch, StringComparison.OrdinalIgnoreCase));
        if (commandIndex < 0)
        {
            exitCode = 0;
            return false;
        }

        if (args.Any(argument => string.Equals(argument, HelpSwitch, StringComparison.OrdinalIgnoreCase))
            || commandIndex + 1 >= args.Length)
        {
            Console.WriteLine(Usage);
            exitCode = commandIndex + 1 >= args.Length ? 2 : 0;
            return true;
        }

        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
            // A redirected stream keeps whatever encoding the parent process chose.
        }

        var filePath = args[commandIndex + 1];
        if (args.Any(argument => string.Equals(argument, FlagCallsSwitch, StringComparison.OrdinalIgnoreCase)))
        {
            var content = File.ReadAllBytes(filePath);
            var groups = NativePatternScanner.GroupFlaggedCalls(content);
            Console.WriteLine(groups.Count == 0
                ? "没有找到先置标志再调用的站点。"
                : string.Join(
                    Environment.NewLine,
                    groups.Select(group =>
                        $"0x{group.Target:X8}  x{group.Count,-2}  {group.Prologue}  sites: {group.Sites}")));
            exitCode = 0;
            return true;
        }

        if (args.Any(argument => string.Equals(argument, BlGroupsSwitch, StringComparison.OrdinalIgnoreCase)))
        {
            var content = File.ReadAllBytes(filePath);
            var groups = NativePatternScanner.GroupArm64Calls(content);
            Console.WriteLine(groups.Count == 0
                ? "没有找到聚合调用点。"
                : string.Join(
                    Environment.NewLine,
                    groups.Select(group =>
                        $"0x{group.Target:X8}  x{group.Count,-3}  {group.Prologue}")));
            exitCode = 0;
            return true;
        }

        if (args.Any(argument => string.Equals(argument, VerifySignatureSwitch, StringComparison.OrdinalIgnoreCase)))
        {
            var report = MachOCodeSignature.Verify(filePath);
            Console.WriteLine($"hasSignature={report.HasSignature} pages={report.PageCount} "
                + $"codeLimit={report.CodeLimit} mismatched={report.MismatchedPages}");
            Console.WriteLine(report.Detail);
            exitCode = report.HasSignature && report.MismatchedPages == 0 ? 0 : 1;
            return true;
        }

        if (args.Any(argument => string.Equals(argument, MachOInfoSwitch, StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var note in NativePatternScanner.DescribeMachOAsync(filePath).GetAwaiter().GetResult())
            {
                Console.WriteLine(note);
            }

            exitCode = 0;
            return true;
        }

        if (args.Any(argument => string.Equals(argument, SlicesSwitch, StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var slice in NativePatternScanner.ListSlicesAsync(filePath).GetAwaiter().GetResult())
            {
                Console.WriteLine(slice);
            }

            exitCode = 0;
            return true;
        }

        var armXrefsOption = ReadOption(args, ArmXrefsSwitch);
        if (!string.IsNullOrWhiteSpace(armXrefsOption))
        {
            var content = File.ReadAllBytes(filePath);
            var callers = NativePatternScanner.FindArm64Callers(content, ParseOffset(armXrefsOption));
            Console.WriteLine(callers.Count == 0
                ? "没有找到调用点。"
                : string.Join(Environment.NewLine, callers.Select(offset => $"caller 0x{offset:X8}")));
            exitCode = 0;
            return true;
        }

        var xrefsOption = ReadOption(args, XrefsSwitch);
        if (!string.IsNullOrWhiteSpace(xrefsOption))
        {
            try
            {
                var content = File.ReadAllBytes(filePath);
                var callers = NativePatternScanner.FindCallers(content, ParseOffset(xrefsOption));
                Console.WriteLine(callers.Count == 0
                    ? "没有找到调用点。"
                    : string.Join(Environment.NewLine, callers.Select(offset => $"caller 0x{offset:X8}")));
                exitCode = 0;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
            {
                Console.Error.WriteLine($"反查失败：{exception.Message}");
                exitCode = 1;
            }

            return true;
        }

        var dumpOption = ReadOption(args, DumpSwitch);
        if (!string.IsNullOrWhiteSpace(dumpOption))
        {
            try
            {
                var lengthOption = ReadOption(args, LengthSwitch);
                Console.WriteLine(NativePatternScanner.DumpAsync(
                        filePath,
                        ParseOffset(dumpOption),
                        int.TryParse(lengthOption, out var length) ? length : 64)
                    .GetAwaiter()
                    .GetResult());
                exitCode = 0;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine($"读取失败：{exception.Message}");
                exitCode = 1;
            }

            return true;
        }

        var searchOption = ReadOption(args, SearchSwitch);
        if (!string.IsNullOrWhiteSpace(searchOption))
        {
            try
            {
                var contextOption = ReadOption(args, ContextSwitch);
                var limitOption = ReadOption(args, LimitSwitch);
                var hits = NativePatternScanner.ScanFileAsync(
                        filePath,
                        searchOption,
                        int.TryParse(contextOption, out var width) ? width : 16,
                        int.TryParse(limitOption, out var maxHits) ? maxHits : 200)
                    .GetAwaiter()
                    .GetResult();
                Console.WriteLine(hits.Count == 0
                    ? "没有命中。"
                    : string.Join(
                        Environment.NewLine,
                        hits.Select(hit =>
                            $"0x{hit.Offset:X8}  {hit.Bytes}{Environment.NewLine}          {hit.Text}"
                            + (hit.CallTarget is { } target ? $"   -> 0x{target:X8}" : string.Empty))));
                exitCode = 0;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine($"扫描失败：{exception.Message}");
                exitCode = 1;
            }

            return true;
        }

        var platformOption = ReadOption(args, PlatformSwitch);
        var architectureOption = ReadOption(args, ArchitectureSwitch);
        var versionOption = ReadOption(args, VersionSwitch);
        var asJson = args.Any(argument => string.Equals(argument, JsonSwitch, StringComparison.OrdinalIgnoreCase));

        try
        {
            var probe = PatchProbe.ProbeAsync(
                    filePath,
                    platformOption is null ? QqPlatform.Unsupported : ParsePlatform(platformOption),
                    ParseArchitecture(architectureOption),
                    versionOption)
                .GetAwaiter()
                .GetResult();

            Console.WriteLine(asJson ? RenderJson(probe) : RenderText(probe));
            exitCode = 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"分析失败：{exception.Message}");
            exitCode = 1;
        }

        return true;
    }

    /// <summary>
    /// Renders the probe as a readable report.
    /// </summary>
    private static string RenderText(PatchProbeResult probe)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"文件        : {probe.FilePath}");
        builder.AppendLine($"大小        : {probe.Length.ToString("N0", CultureInfo.InvariantCulture)} 字节");
        builder.AppendLine($"SHA256      : {probe.Sha256}");
        builder.AppendLine($"映像        : {probe.Image.Format} / {probe.Image.Architecture}（{probe.Image.Detail}）");
        builder.AppendLine(
            $"解读目录    : {probe.ReferenceCatalog}（{(probe.PlanAvailable ? "已验证计划" : "参考目录，不可安装")}）");
        builder.AppendLine($"判定        : {probe.State} —— {probe.Detail}");
        builder.AppendLine();
        builder.AppendLine("签名计数（原版 / 补丁）:");

        var width = probe.Signatures.Count == 0 ? 0 : probe.Signatures.Max(signature => signature.Name.Length);
        foreach (var signature in probe.Signatures)
        {
            builder.AppendLine(
                $"  {signature.Name.PadRight(width)}   {signature.OriginalMatches} / {signature.PatchedMatches}");
        }

        if (probe.Profiles.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("配置匹配:");
            foreach (var profile in probe.Profiles)
            {
                var verdict = profile.Deviations.Count == 0 ? "完整匹配" : string.Join("；", profile.Deviations);
                builder.AppendLine(
                    $"  {profile.ProfileName,-16} {profile.SatisfiedSignatures}/{profile.RequiredSignatures}   {verdict}");
            }
        }

        if (probe.Notes.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("提示:");
            foreach (var note in probe.Notes)
            {
                builder.AppendLine($"  - {note}");
            }
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// Renders the probe as machine-readable JSON.
    /// </summary>
    private static string RenderJson(PatchProbeResult probe) =>
        JsonSerializer.Serialize(probe, ProbeJsonContext.Default.PatchProbeResult);

    /// <summary>
    /// Reads the value that follows one option.
    /// </summary>
    private static string? ReadOption(string[] args, string name)
    {
        var index = Array.FindIndex(
            args,
            argument => string.Equals(argument, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>
    /// Parses a hexadecimal file offset written as 0x1234 or 1234.
    /// </summary>
    private static long ParseOffset(string value)
    {
        var text = value.Trim();
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.Parse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : long.Parse(text, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Resolves the platform whose signatures should interpret the file.
    /// </summary>
    private static QqPlatform ParsePlatform(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "windows" or "win" => QqPlatform.Windows,
        "macos" or "mac" or "osx" or "darwin" => QqPlatform.MacOS,
        "linux" => QqPlatform.Linux,
        "auto" => QqPlatform.Unsupported,
        _ => QqPlatform.Windows,
    };

    /// <summary>
    /// Resolves the instruction set the file is expected to use.
    /// </summary>
    private static QqArchitecture ParseArchitecture(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "arm64" or "aarch64" => QqArchitecture.Arm64,
        _ => QqArchitecture.X86_64,
    };

    private const string Usage = """
        用法: QQAntiRecall --probe <wrapper.node> [选项]

          --platform <windows|macos|linux>  用哪个平台的签名目录解读（默认读取文件头推断）
          --arch <x86_64|arm64>             期望的指令集（默认 x86_64）
          --version <构建号>                可选的版本提示，例如 9.9.38-55173
          --json                            输出 JSON
        """;
}
