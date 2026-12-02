using System.Diagnostics;

namespace PrintServer.UnitTests;

/// <summary>Checks what can be checked without macOS: the scripts parse, refuse bad input, and the formula script rewrites the formula.</summary>
public sealed class MacPackageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"printserver-mac-{Guid.NewGuid():N}");

    public MacPackageTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PrintServer.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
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

    [Theory]
    [InlineData("deploy/packaging/macos/preinstall")]
    [InlineData("deploy/packaging/macos/postinstall")]
    [InlineData("deploy/packaging/macos/uninstall.sh")]
    [InlineData("deploy/packaging/macos/printserver")]
    public async Task TheInstallScriptsAreValidShell(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var (code, output) = await RunAsync("sh", "-n", Path.Combine(Root(), script));

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, output);
    }

    [Theory]
    [InlineData("deploy/packaging/macos/preinstall")]
    [InlineData("deploy/packaging/macos/postinstall")]
    public async Task TheInstallScriptsDoNothingWhenTheTargetIsNotTheRunningSystem(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // The installer passes the package, its path, the target volume and the installer type: a target other than "/" is an image.
        var (code, output) = await RunAsync("sh", Path.Combine(Root(), script), "package", "path", "/Volumes/Image", "type");

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, output);
    }

    [Theory]
    [InlineData("1.8", "osx-arm64", "invalid version")]
    [InlineData("1.8.0-rc1", "osx-arm64", "invalid version")]
    [InlineData("1.8.0", "linux-x64", "unsupported runtime identifier")]
    public async Task ThePackageScriptRefusesBadInputBeforeNeedingMacOs(string version, string rid, string expected)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(rid);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var (code, output) = await RunAsync("bash", Path.Combine(Root(), "deploy/packaging/macos/build-pkg.sh"), _directory, version, rid, Path.Combine(_directory, "out"));

        Assert.Equal(2, code);
        Assert.Contains(expected, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLaunchdPlistAndThePostinstallAgreeOnTheService()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var plist = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/service/com.printserver.plist"));
        var postinstall = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/macos/postinstall"));
        var uninstall = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/macos/uninstall.sh"));

        Assert.Contains("<string>com.printserver</string>", plist, StringComparison.Ordinal);
        Assert.Contains("/opt/printserver/current/PrintServer.Host", plist, StringComparison.Ordinal);
        Assert.Contains("system/com.printserver", postinstall, StringComparison.Ordinal);
        Assert.Contains("/Library/LaunchDaemons/com.printserver.plist", postinstall, StringComparison.Ordinal);
        Assert.Contains("system/com.printserver", uninstall, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePackageShipsTheHttpsScriptAndTheUninstallRemovesItsRenewal()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var build = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/macos/build-pkg.sh"));
        var uninstall = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/macos/uninstall.sh"));
        var https = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/service/https-setup"));
        var install = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/service/install-service.sh"));

        Assert.Contains("/opt/printserver/https-setup", build, StringComparison.Ordinal);
        Assert.Contains("com.printserver.https-renew", https, StringComparison.Ordinal);
        Assert.Contains("com.printserver.https-renew", uninstall, StringComparison.Ordinal);
        Assert.Contains("com.printserver.plist", https, StringComparison.Ordinal);
        Assert.Contains("/usr/lib/printserver/https-setup", install, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePackageShipsTheCommandLineAndTheUninstallRemovesIt()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var build = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/macos/build-pkg.sh"));
        var uninstall = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/macos/uninstall.sh"));
        var script = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/macos/printserver"));

        Assert.Contains("/usr/local/bin/printserver", build, StringComparison.Ordinal);
        Assert.Contains("rm -f /usr/local/bin/printserver", uninstall, StringComparison.Ordinal);
        Assert.Contains("/opt/printserver/current/PrintServer.Host", script, StringComparison.Ordinal);
        Assert.Contains("/opt/printserver/https-setup", script, StringComparison.Ordinal);
        Assert.Contains("exec sudo", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFormulaScriptWritesTheVersionAndTheRightChecksumInEachBlock()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var formula = Path.Combine(_directory, "formula.rb");
        File.Copy(Path.Combine(Root(), "deploy/homebrew/dgdev-printserver.rb"), formula);
        var arm = new string('a', 64);
        var intel = new string('b', 64);
        var sums = Path.Combine(_directory, "SHA256SUMS");
        await File.WriteAllTextAsync(sums, $"{arm}  printserver-osx-arm64.tar.gz\n{intel}  printserver-osx-x64.tar.gz\n{new string('c', 64)}  printserver-linux-x64.tar.gz\n");

        var (code, _) = await RunAsync("bash", Path.Combine(Root(), "deploy/homebrew/update-formula.sh"), "1.8.0", sums, formula);

        Assert.Equal(0, code);
        var text = await File.ReadAllTextAsync(formula);
        Assert.Contains("  version \"1.8.0\"", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf(arm, StringComparison.Ordinal) < text.IndexOf("on_intel", StringComparison.Ordinal));
        Assert.True(text.IndexOf(intel, StringComparison.Ordinal) > text.IndexOf("on_intel", StringComparison.Ordinal));
        Assert.DoesNotContain(new string('0', 64), text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.8", "ok")]
    [InlineData("1.8.0", "missing")]
    public async Task TheFormulaScriptRefusesABadVersionOrMissingChecksums(string version, string sumsState)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var formula = Path.Combine(_directory, "formula.rb");
        File.Copy(Path.Combine(Root(), "deploy/homebrew/dgdev-printserver.rb"), formula);
        var sums = Path.Combine(_directory, "SHA256SUMS");
        await File.WriteAllTextAsync(sums, sumsState == "ok" ? $"{new string('a', 64)}  printserver-osx-arm64.tar.gz\n" : $"{new string('a', 64)}  printserver-linux-x64.tar.gz\n");
        var before = await File.ReadAllTextAsync(formula);

        var (code, _) = await RunAsync("bash", Path.Combine(Root(), "deploy/homebrew/update-formula.sh"), version, sums, formula);

        Assert.NotEqual(0, code);
        Assert.Equal(before, await File.ReadAllTextAsync(formula));
    }
}
