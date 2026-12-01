using System.Diagnostics;
using System.Runtime.Versioning;

namespace PrintServer.UnitTests;

/// <summary>Builds a .deb from a fake publish folder with the real packaging script (Linux with dpkg-deb only).</summary>
public sealed class DebPackageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"printserver-deb-{Guid.NewGuid():N}");

    public DebPackageTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private const string DpkgDeb = "/usr/bin/dpkg-deb";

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
    private Task<(int Code, string Output)> BuildAsync(string version, string rid, string? publish = null) =>
        RunAsync("bash", Path.Combine(Root(), "deploy/packaging/deb/build-deb.sh"), publish ?? FakePublishFolder(), version, rid, Path.Combine(_directory, "out"));

    [Theory]
    [InlineData("linux-x64", "amd64")]
    [InlineData("linux-arm64", "arm64")]
    public async Task ThePackageHasTheRightNameArchitectureAndMetadata(string rid, string architecture)
    {
        ArgumentNullException.ThrowIfNull(rid);
        if (!OperatingSystem.IsLinux() || !File.Exists(DpkgDeb))
        {
            return;
        }

        var (code, output) = await BuildAsync("1.8.0", rid);

        Assert.Equal(0, code);
        var deb = Path.Combine(_directory, "out", $"dgdev.printserver_1.8.0_{architecture}.deb");
        Assert.True(File.Exists(deb), output);
        var (_, control) = await RunAsync("dpkg-deb", "-f", deb);
        Assert.Contains("Package: dgdev.printserver", control, StringComparison.Ordinal);
        Assert.Contains("Version: 1.8.0", control, StringComparison.Ordinal);
        Assert.Contains($"Architecture: {architecture}", control, StringComparison.Ordinal);
        Assert.Contains("cups-client", control, StringComparison.Ordinal);
        Assert.Contains("cups-client", control, StringComparison.Ordinal);
        Assert.Matches(@"libicu99 \| libicu98 \|", control);
        Assert.Matches(@"Depends:.*debconf \(>= 0\.5\) \| debconf-2\.0", control);
        Assert.Matches(@"Recommends: libreoffice-core, nginx, step-cli", control);
        foreach (var version in new[] { 78, 76, 74, 72, 70, 67, 60 })
        {
            Assert.Contains($"libicu{version}", control, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ThePackageInstallsTheBinaryTheServiceAndAConfigurationFile()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(DpkgDeb))
        {
            return;
        }

        await BuildAsync("1.8.0", "linux-x64");
        var deb = Path.Combine(_directory, "out", "dgdev.printserver_1.8.0_amd64.deb");

        var (_, listing) = await RunAsync("dpkg-deb", "-c", deb);
        var (_, conffiles) = await RunAsync("dpkg-deb", "-I", deb, "conffiles");

        Assert.Matches(@"-rwxr-xr-x root/root\s+\d+ \S+ \S+ \./opt/printserver/current/PrintServer\.Host", listing);
        Assert.Contains("./opt/printserver/current/libe_sqlite3.so", listing, StringComparison.Ordinal);
        Assert.Contains("./lib/systemd/system/printserver.service", listing, StringComparison.Ordinal);
        Assert.Contains("./etc/printserver/appsettings.json", listing, StringComparison.Ordinal);
        Assert.Matches(@"-rwxr-xr-x root/root\s+\d+ \S+ \S+ \./usr/bin/printserver", listing);
        Assert.Matches(@"-rwxr-xr-x root/root\s+\d+ \S+ \S+ \./usr/lib/printserver/https-setup", listing);
        Assert.Contains("./lib/systemd/system/printserver-https-renew.service", listing, StringComparison.Ordinal);
        Assert.Contains("./lib/systemd/system/printserver-https-renew.timer", listing, StringComparison.Ordinal);
        Assert.Contains("/etc/printserver/appsettings.json", conffiles, StringComparison.Ordinal);
        Assert.StartsWith("drwxr-xr-x root/root", listing, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheMaintainerScriptsAreExecutableAndSkipTheRealSystemUnderDpkgRoot()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(DpkgDeb))
        {
            return;
        }

        await BuildAsync("1.8.0", "linux-x64");
        var deb = Path.Combine(_directory, "out", "dgdev.printserver_1.8.0_amd64.deb");
        var extracted = Path.Combine(_directory, "control");

        await RunAsync("dpkg-deb", "-e", deb, extracted);

        foreach (var script in new[] { "postinst", "prerm", "postrm" })
        {
            var path = Path.Combine(extracted, script);
            Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute), script);
            var (code, _) = await RunAsync("sh", "-n", path);
            Assert.Equal(0, code);
            Assert.Contains("DPKG_ROOT", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheHttpsQuestionsAndTheScriptsAreInThePackage()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(DpkgDeb))
        {
            return;
        }

        await BuildAsync("1.8.0", "linux-x64");
        var deb = Path.Combine(_directory, "out", "dgdev.printserver_1.8.0_amd64.deb");
        var control = Path.Combine(_directory, "control-https");
        var files = Path.Combine(_directory, "files-https");

        await RunAsync("dpkg-deb", "-e", deb, control);
        await RunAsync("dpkg-deb", "-x", deb, files);

        var templates = await File.ReadAllTextAsync(Path.Combine(control, "templates"));
        foreach (var question in new[] { "printserver/https", "printserver/hostname", "printserver/ca_url", "printserver/ca_fingerprint", "printserver/provisioner" })
        {
            Assert.Contains($"Template: {question}", templates, StringComparison.Ordinal);
        }

        Assert.True(File.GetUnixFileMode(Path.Combine(control, "config")).HasFlag(UnixFileMode.UserExecute));
        foreach (var script in new[] { Path.Combine(control, "config"), Path.Combine(control, "postinst"), Path.Combine(control, "postrm"), Path.Combine(files, "usr", "lib", "printserver", "https-setup") })
        {
            Assert.Equal(0, (await RunAsync("sh", "-n", script)).Item1);
        }

        var postinst = await File.ReadAllTextAsync(Path.Combine(control, "postinst"));
        Assert.True(postinst.IndexOf("confmodule", StringComparison.Ordinal) < postinst.IndexOf("adduser", StringComparison.Ordinal), "debconf must be loaded before anything is done");
        Assert.Contains("https-setup setup", postinst, StringComparison.Ordinal);
        var wrapper = await File.ReadAllTextAsync(Path.Combine(files, "usr", "bin", "printserver"));
        Assert.Contains("/usr/lib/printserver/https-setup", wrapper, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCommandLineRunsTheBinaryAsTheServiceUser()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(DpkgDeb))
        {
            return;
        }

        await BuildAsync("1.8.0", "linux-x64");
        var deb = Path.Combine(_directory, "out", "dgdev.printserver_1.8.0_amd64.deb");
        var extracted = Path.Combine(_directory, "files");

        await RunAsync("dpkg-deb", "-x", deb, extracted);

        var path = Path.Combine(extracted, "usr", "bin", "printserver");
        Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute));
        var (code, _) = await RunAsync("sh", "-n", path);
        Assert.Equal(0, code);
        var script = await File.ReadAllTextAsync(path);
        Assert.Contains("/opt/printserver/current/PrintServer.Host", script, StringComparison.Ordinal);
        Assert.Contains("runuser -u \"$SERVICE_USER\"", script, StringComparison.Ordinal);
        Assert.Contains("sudo -u \"$SERVICE_USER\"", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.8", "linux-x64")]
    [InlineData("not-a-version", "linux-x64")]
    [InlineData("1.8.0", "win-x64")]
    public async Task InvalidVersionsAndRuntimesAreRefused(string version, string rid)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(rid);
        if (!OperatingSystem.IsLinux() || !File.Exists(DpkgDeb))
        {
            return;
        }

        var (code, _) = await BuildAsync(version, rid);

        Assert.Equal(2, code);
        Assert.False(Directory.Exists(Path.Combine(_directory, "out")));
    }

    [Fact]
    public async Task APublishFolderWithoutTheBinaryIsRefused()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(DpkgDeb))
        {
            return;
        }

        var empty = Path.Combine(_directory, "empty");
        Directory.CreateDirectory(empty);

        var (code, output) = await BuildAsync("1.8.0", "linux-x64", empty);

        Assert.Equal(1, code);
        Assert.Contains("PrintServer.Host not found", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHttpsQuestionsAreAskedAtHighPriorityBecauseUbuntuSkipsTheLowerOnes()
    {
        var config = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/deb/config"));

        Assert.Contains("db_input high printserver/https", config, StringComparison.Ordinal);
        Assert.DoesNotContain("db_input medium", config, StringComparison.Ordinal);
        Assert.DoesNotContain("db_input low", config, StringComparison.Ordinal);
    }
}
