using System.Buffers.Binary;

namespace QQAntiRecall.Core.Tests;

/// <summary>
/// Verifies the headless probe can classify any platform's native module on any host.
/// </summary>
public sealed class PatchProbeTests
{
    /// <summary>
    /// Verifies a complete Windows original is recognized as installable.
    /// </summary>
    [Fact]
    public async Task WindowsOriginal_IsReportedAsReadyToInstall()
    {
        var path = CreateTemporaryFile(TestBinary.CreateOriginal());
        try
        {
            var probe = await PatchProbe.ProbeAsync(path, QqPlatform.Windows, QqArchitecture.X86_64, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(probe.PlanAvailable);
            Assert.Equal(TargetPatchState.ReadyToInstall, probe.State);
            Assert.Equal("windows/x86_64", probe.ReferenceCatalog);
            Assert.Equal(
                PatchCatalog.DefaultProfile.ExpectedMatchCounts,
                probe.Signatures.Select(signature => signature.OriginalMatches).ToArray());
            Assert.All(probe.Signatures, signature => Assert.Equal(0, signature.PatchedMatches));
            Assert.Contains(probe.Profiles, profile => profile.Deviations.Count == 0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Verifies a complete macOS original is recognized through the macOS catalog.
    /// </summary>
    [Fact]
    public async Task MacOriginal_IsReportedAgainstTheMacCatalog()
    {
        var path = CreateTemporaryFile(TestBinary.CreateMacOriginal());
        try
        {
            var probe = await PatchProbe.ProbeAsync(path, QqPlatform.MacOS, QqArchitecture.X86_64, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(probe.PlanAvailable);
            Assert.Equal(TargetPatchState.ReadyToInstall, probe.State);
            Assert.Equal(
                PatchCatalog.MacProfiles[^1].ExpectedMatchCounts,
                probe.Signatures.Select(signature => signature.OriginalMatches).ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Verifies an unspecified platform is inferred from the file header.
    /// </summary>
    [Fact]
    public async Task UnspecifiedPlatform_IsInferredFromTheHeader()
    {
        var path = CreateTemporaryFile(BuildMachOHeader(cpuType: 0x01000007));
        try
        {
            var probe = await PatchProbe.ProbeAsync(path, QqPlatform.Unsupported, QqArchitecture.X86_64, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(QqPlatform.MacOS, probe.Platform);
            Assert.Equal("macos/x86_64", probe.ReferenceCatalog);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Verifies a complete Linux original is recognized through the Linux catalog.
    /// </summary>
    [Fact]
    public async Task LinuxOriginal_IsReportedAsReadyToInstall()
    {
        var path = CreateTemporaryFile(TestBinary.CreateLinuxOriginal());
        try
        {
            var probe = await PatchProbe.ProbeAsync(path, QqPlatform.Linux, QqArchitecture.X86_64, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(probe.PlanAvailable);
            Assert.Equal(TargetPatchState.ReadyToInstall, probe.State);
            Assert.Equal("linux/x86_64", probe.ReferenceCatalog);
            Assert.Equal(
                PatchCatalog.LinuxProfiles[^1].ExpectedMatchCounts,
                probe.Signatures.Select(signature => signature.OriginalMatches).ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Verifies a target without a plan still reports counts from the closest reference catalog.
    /// </summary>
    [Fact]
    public async Task Arm64TargetWithoutMatchingBytes_IsReportedAsUnsupported()
    {
        var path = CreateTemporaryFile(BuildMachOHeader(cpuType: 0x0100000C));
        try
        {
            var probe = await PatchProbe.ProbeAsync(path, QqPlatform.MacOS, QqArchitecture.Arm64, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(probe.PlanAvailable);
            Assert.Equal("macos/arm64", probe.ReferenceCatalog);
            Assert.Equal("arm64", probe.Image.Architecture);
            Assert.Equal(TargetPatchState.Unsupported, probe.State);
            Assert.All(probe.Signatures, signature => Assert.Equal(0, signature.OriginalMatches));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Verifies a missing file is refused instead of classified.
    /// </summary>
    [Fact]
    public async Task MissingFile_IsRejected()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => PatchProbe.ProbeAsync(
            Path.Combine(Path.GetTempPath(), "qqar-missing-" + Guid.NewGuid().ToString("N")),
            QqPlatform.Windows,
            QqArchitecture.X86_64,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Verifies every supported container is identified from its header alone.
    /// </summary>
    [Theory]
    [InlineData("pe", "PE", "x86_64")]
    [InlineData("elf", "ELF", "x86_64")]
    [InlineData("macho", "Mach-O", "arm64")]
    [InlineData("fat", "Mach-O", "通用二进制（x86_64 + arm64）")]
    public void ImageHeaders_AreIdentified(string kind, string format, string architecture)
    {
        var header = kind switch
        {
            "pe" => BuildPeHeader(0x8664),
            "elf" => BuildElfHeader(62),
            "macho" => BuildMachOHeader(0x0100000C),
            _ => BuildFatHeader(0x01000007, 0x0100000C),
        };

        var image = ExecutableImageProbe.Read(header);

        Assert.Equal(format, image.Format);
        Assert.Equal(architecture, image.Architecture);
    }

    /// <summary>
    /// Writes bytes to a unique temporary file.
    /// </summary>
    private static string CreateTemporaryFile(byte[] content)
    {
        var path = Path.Combine(Path.GetTempPath(), "qqar-probe-" + Guid.NewGuid().ToString("N") + ".node");
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>
    /// Builds a minimal Windows PE header with one COFF machine type.
    /// </summary>
    private static byte[] BuildPeHeader(ushort machine)
    {
        var header = new byte[0x100];
        header[0] = (byte)'M';
        header[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0x3C), 0x80);
        header[0x80] = (byte)'P';
        header[0x81] = (byte)'E';
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0x84), machine);
        return header;
    }

    /// <summary>
    /// Builds a minimal 64-bit little-endian ELF header.
    /// </summary>
    private static byte[] BuildElfHeader(ushort machine)
    {
        var header = new byte[0x40];
        header[0] = 0x7F;
        header[1] = (byte)'E';
        header[2] = (byte)'L';
        header[3] = (byte)'F';
        header[4] = 2;
        header[5] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0x12), machine);
        return header;
    }

    /// <summary>
    /// Builds a minimal thin 64-bit Mach-O header.
    /// </summary>
    private static byte[] BuildMachOHeader(uint cpuType)
    {
        var header = new byte[0x40];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0xFEEDFACF);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), cpuType);
        return header;
    }

    /// <summary>
    /// Builds a minimal universal Mach-O header with two slices.
    /// </summary>
    private static byte[] BuildFatHeader(uint firstCpuType, uint secondCpuType)
    {
        var header = new byte[0x80];
        BinaryPrimitives.WriteUInt32BigEndian(header, 0xCAFEBABE);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), firstCpuType);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(28), secondCpuType);
        return header;
    }
}
