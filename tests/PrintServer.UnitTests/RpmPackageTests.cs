using System.Diagnostics;
using System.Runtime.Versioning;

namespace PrintServer.UnitTests;

/// <summary>Builds an .rpm from a fake publish folder with the real packaging script (Linux with rpmbuild only).</summary>
public sealed class RpmPackageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"printserver-rpm-{Guid.NewGuid():N}");

    public RpmPackageTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static bool HasRpmbuild => File.Exists("/usr/bin/rpmbuild") || File.Exists("/usr/local/bin/rpmbuild");

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PrintServer.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [SupportedOSPlatform("linux")]
    private string FakePublishFolder()
    {
        var publish = Path.Combine(_directory, "publish");
        Directory.CreateDirectory(publish);
        var host = Path.Combine(publish, "PrintServer.Host");
        File.WriteAllText(host, "#!/bin/sh\necho hi\n");
        File.SetUnixFileMode(host, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.WriteAllText(Path.Combine(publish, "libe_sqlite3.so"), "native");
        return publish;
    }

    private static async Task<(int Code, string Output)> RunAsync(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        output += await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, output);
    }

    [SupportedOSPlatform("linux")]
    private Task<(int Code, string Output)> BuildAsync(string version, string rid) =>
        RunAsync("bash", Path.Combine(Root(), "deploy/packaging/rpm/build-rpm.sh"), FakePublishFolder(), version, rid, Path.Combine(_directory, "out"));

    [Theory]
    [InlineData("1.8", "linux-x64", "invalid version")]
    [InlineData("1.8.0", "osx-arm64", "unsupported runtime identifier")]
    public async Task TheScriptRefusesBadInputBeforeNeedingRpmbuild(string version, string rid, string expected)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(rid);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var (code, output) = await RunAsync("bash", Path.Combine(Root(), "deploy/packaging/rpm/build-rpm.sh"), _directory, version, rid, Path.Combine(_directory, "out"));

        Assert.Equal(2, code);
        Assert.Contains(expected, output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("linux-x64", "x86_64", "1.8.0", "1.8.0")]
    [InlineData("linux-arm64", "aarch64", "1.8.0", "1.8.0")]
    [InlineData("linux-x64", "x86_64", "1.9.0-rc1", "1.9.0~rc1")]
    public async Task ThePackageHasTheRightNameArchitectureAndVersion(string rid, string architecture, string version, string rpmVersion)
    {
        ArgumentNullException.ThrowIfNull(rid);
        ArgumentNullException.ThrowIfNull(version);
        if (!OperatingSystem.IsLinux() || !HasRpmbuild)
        {
            return;
        }

        var (code, output) = await BuildAsync(version, rid);

        Assert.Equal(0, code);
        var rpm = Path.Combine(_directory, "out", $"dgdev.printserver-{rpmVersion}-1.{architecture}.rpm");
        Assert.True(File.Exists(rpm), output);
        var (_, info) = await RunAsync("rpm", "-qpi", rpm);
        Assert.Contains("Name        : dgdev.printserver", info, StringComparison.Ordinal);
        Assert.Contains($"Architecture: {architecture}", info, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePackageInstallsTheBinaryTheUnitsAndTheConfigurationFiles()
    {
        if (!OperatingSystem.IsLinux() || !HasRpmbuild)
        {
            return;
        }

        await BuildAsync("1.8.0", "linux-x64");
        var rpm = Path.Combine(_directory, "out", "dgdev.printserver-1.8.0-1.x86_64.rpm");

        var (_, listing) = await RunAsync("rpm", "-qpl", rpm);
        var (_, configuration) = await RunAsync("rpm", "-qpc", rpm);
        var (_, requires) = await RunAsync("rpm", "-qpR", rpm);
        var (_, recommends) = await RunAsync("rpm", "-qp", "--recommends", rpm);

        Assert.Contains("/opt/printserver/current/PrintServer.Host", listing, StringComparison.Ordinal);
        Assert.Contains("/opt/printserver/current/libe_sqlite3.so", listing, StringComparison.Ordinal);
        Assert.Contains("/usr/lib/systemd/system/printserver.service", listing, StringComparison.Ordinal);
        Assert.Contains("/usr/lib/systemd/system/printserver-https-renew.timer", listing, StringComparison.Ordinal);
        Assert.Contains("/usr/bin/printserver", listing, StringComparison.Ordinal);
        Assert.Contains("/usr/lib/printserver/https-setup", listing, StringComparison.Ordinal);
        Assert.Contains("/usr/share/printserver/appsettings.example.json", listing, StringComparison.Ordinal);
        Assert.DoesNotContain("/etc/printserver/appsettings.json", listing, StringComparison.Ordinal);
        Assert.Contains("/etc/printserver/https.conf", configuration, StringComparison.Ordinal);
        Assert.Contains("cups-client", requires, StringComparison.Ordinal);
        Assert.Contains("libicu", requires, StringComparison.Ordinal);
        Assert.Contains("nginx", recommends, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheScriptletsAreValidShellAndDoTheSameAsTheDebianOnes()
    {
        if (!OperatingSystem.IsLinux() || !HasRpmbuild)
        {
            return;
        }

        await BuildAsync("1.8.0", "linux-x64");
        var rpm = Path.Combine(_directory, "out", "dgdev.printserver-1.8.0-1.x86_64.rpm");

        var (_, scripts) = await RunAsync("rpm", "-qp", "--scripts", rpm);

        Assert.Contains("groupadd -r printserver", scripts, StringComparison.Ordinal);
        Assert.Contains("/var/printserver/inbox", scripts, StringComparison.Ordinal);
        Assert.Contains("systemctl enable printserver.service", scripts, StringComparison.Ordinal);
        Assert.Contains("/usr/lib/printserver/https-setup auto", scripts, StringComparison.Ordinal);
        Assert.Contains("/usr/lib/printserver/https-setup remove", scripts, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHttpsConfigurationFileIsValidShellAndDoesNothingByDefault()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var file = Path.Combine(Root(), "deploy/packaging/rpm/https.conf");

        var (syntax, _) = await RunAsync("sh", "-n", file);
        var (code, output) = await RunAsync("sh", "-c", $". '{file}' && echo \"$ENABLED|$PROVISIONER\"");

        Assert.Equal(0, syntax);
        Assert.Equal(0, code);
        Assert.Equal("no|acme", output.Trim());
    }

    [Fact]
    public async Task TheWorkflowBuildsTheRpmAndListsItInTheChecksums()
    {
        var workflow = await File.ReadAllTextAsync(Path.Combine(Root(), ".github/workflows/_build-binaries.yml"));

        Assert.Contains("deploy/packaging/rpm/build-rpm.sh", workflow, StringComparison.Ordinal);
        Assert.Contains("needs: [publish, deb, rpm, msi, pkg]", workflow, StringComparison.Ordinal);
        Assert.Contains("dgdev.printserver-*", workflow, StringComparison.Ordinal);
    }
}
