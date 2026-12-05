using System.Diagnostics;

namespace PrintServer.UnitTests;

/// <summary>Checks https-setup.ps1 as far as it can be checked without Windows: it parses, validates its input and writes the nginx configuration (needs pwsh, which the GitHub runners have).</summary>
public sealed class WindowsHttpsSetupTests
{
    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PrintServer.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static string? Pwsh()
    {
        var extension = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder, "pwsh" + extension);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static async Task<(int Code, string Output)> RunAsync(string pwsh, string commands)
    {
        var start = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(commands);
        start.Environment["PRINTSERVER_DATA"] = Path.Combine(Path.GetTempPath(), "printserver-https-ps");
        start.Environment["ProgramData"] = Path.GetTempPath();

        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        output += await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, output);
    }

    private static string Script() => Path.Combine(Root(), "deploy/service/https-setup.ps1");

    [Fact]
    public async Task TheScriptParses()
    {
        var pwsh = Pwsh();
        if (pwsh is null)
        {
            return;
        }

        var (code, output) = await RunAsync(pwsh, $"$e = $null; $t = $null; [void][System.Management.Automation.Language.Parser]::ParseFile('{Script()}', [ref]$t, [ref]$e); if ($e.Count -gt 0) {{ $e | ForEach-Object Message; exit 1 }}");

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, output.Trim());
    }

    [Fact]
    public async Task GoodInputPassesAndEveryBadValueIsReported()
    {
        var pwsh = Pwsh();
        if (pwsh is null)
        {
            return;
        }

        var good = new string('a', 64);
        var (code, output) = await RunAsync(pwsh, $". '{Script()}'; " +
            $"(Test-Parameters -Hostname 'printserver.lan' -CaUrl 'https://ca.lan:9000' -Fingerprint '{good}' -Provisioner 'acme' -Upstream 'http://127.0.0.1:5000').Count; " +
            "(Test-Parameters -Hostname 'bad host' -CaUrl 'http://x' -Fingerprint 'zz' -Provisioner 'a b' -Upstream 'http://10.0.0.1:5').Count");

        Assert.Equal(0, code);
        Assert.Equal(["0", "5"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task TheDurationIsCheckedAndTheProvisionerMayBeEmpty()
    {
        var pwsh = Pwsh();
        if (pwsh is null)
        {
            return;
        }

        var good = new string('a', 64);
        var (code, output) = await RunAsync(pwsh, $". '{Script()}'; " +
            $"(Test-Parameters -Hostname 'printserver.lan' -CaUrl 'https://ca.lan:9000' -Fingerprint '{good}' -Provisioner '' -Upstream 'http://127.0.0.1:5000' -Duration '2160h').Count; " +
            $"(Test-Parameters -Hostname 'printserver.lan' -CaUrl 'https://ca.lan:9000' -Fingerprint '{good}' -Provisioner '' -Upstream 'http://127.0.0.1:5000' -Duration '90d').Count");

        Assert.Equal(0, code);
        Assert.Equal(["0", "1"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task TheAcmeProvisionersAreReadFromTheCa()
    {
        var pwsh = Pwsh();
        if (pwsh is null || OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = Directory.CreateTempSubdirectory("step-stub");
        try
        {
            var stub = Path.Combine(directory.FullName, "step");
            await File.WriteAllTextAsync(stub, "#!/bin/sh\nprintf '%s' '[{\"type\":\"JWK\",\"name\":\"manual\"},{\"type\":\"ACME\",\"name\":\"myacme\"}]'\n");
            File.SetUnixFileMode(stub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var (code, output) = await RunAsync(pwsh, $". '{Script()}'; (Select-Provisioner '{stub}')");

            Assert.Equal(0, code);
            Assert.Contains("myacme", output, StringComparison.Ordinal);
            Assert.DoesNotContain("manual", output, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TheNginxConfigurationForwardsTheCallerAndUsesForwardSlashes()
    {
        var pwsh = Pwsh();
        if (pwsh is null)
        {
            return;
        }

        var (code, output) = await RunAsync(pwsh, $". '{Script()}'; " +
            "New-NginxConfiguration -Phase full -Hostname printserver.lan -Upstream http://127.0.0.1:5000 -WebrootPath 'C:\\ProgramData\\PrintServer\\nginx\\acme' -CertificatePath 'C:\\ProgramData\\PrintServer\\tls\\printserver.crt' -KeyPath 'C:\\ProgramData\\PrintServer\\tls\\printserver.key'");

        Assert.Equal(0, code);
        Assert.Contains("server_name printserver.lan;", output, StringComparison.Ordinal);
        Assert.Contains("proxy_set_header X-Forwarded-For $remote_addr;", output, StringComparison.Ordinal);
        Assert.Contains("proxy_pass http://127.0.0.1:5000;", output, StringComparison.Ordinal);
        Assert.Contains("ssl_certificate     \"C:/ProgramData/PrintServer/tls/printserver.crt\";", output, StringComparison.Ordinal);
        Assert.Contains("root \"C:/ProgramData/PrintServer/nginx/acme\";", output, StringComparison.Ordinal);
        Assert.Contains("return 301 https://printserver.lan$request_uri;", output, StringComparison.Ordinal);
        Assert.DoesNotContain("@", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFirstPhaseOnlyListensOnPort80()
    {
        var pwsh = Pwsh();
        if (pwsh is null)
        {
            return;
        }

        var (code, output) = await RunAsync(pwsh, $". '{Script()}'; " +
            "New-NginxConfiguration -Phase http -Hostname printserver.lan -Upstream http://127.0.0.1:5000 -WebrootPath 'C:\\w' -CertificatePath 'C:\\c.crt' -KeyPath 'C:\\c.key'");

        Assert.Equal(0, code);
        Assert.Contains("listen 80;", output, StringComparison.Ordinal);
        Assert.DoesNotContain("listen 443", output, StringComparison.Ordinal);
        Assert.DoesNotContain("ssl_certificate", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheMsiAndTheZipShipTheScriptAndTheUninstallRemovesWhatItSetUp()
    {
        var wxs = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/windows/PrintServer.wxs"));
        var workflow = await File.ReadAllTextAsync(Path.Combine(Root(), ".github/workflows/_build-binaries.yml"));

        Assert.Contains("https-setup.ps1", wxs, StringComparison.Ordinal);
        Assert.Contains("RemoveHttps", wxs, StringComparison.Ordinal);
        Assert.DoesNotContain("Exclude Files=\"$(SourceDir)\\https-setup.ps1\"", wxs, StringComparison.Ordinal);
        Assert.Contains("deploy/service/https-setup.ps1", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheMsiWizardEndsWithABoxThatOpensTheQuestionsAndTheLicenseIsThere()
    {
        var wxs = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/windows/PrintServer.wxs"));
        var workflow = await File.ReadAllTextAsync(Path.Combine(Root(), ".github/workflows/_build-binaries.yml"));
        var license = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/windows/License.rtf"));

        Assert.Contains("WixUI_InstallDir", wxs, StringComparison.Ordinal);
        Assert.Contains("WIXUI_EXITDIALOGOPTIONALCHECKBOX = 1 AND NOT Installed", wxs, StringComparison.Ordinal);
        Assert.Contains("https-setup.ps1&quot; ask", wxs, StringComparison.Ordinal);
        Assert.Contains("WixUILicenseRtf", wxs, StringComparison.Ordinal);
        Assert.StartsWith("{\\rtf1", license, StringComparison.Ordinal);
        Assert.Contains("-ext WixToolset.UI.wixext", workflow, StringComparison.Ordinal);
        Assert.Contains("wix extension add -g WixToolset.UI.wixext", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheScriptAsksForAdministratorRightsInsteadOfRefusingOnAConsole()
    {
        var script = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/service/https-setup.ps1"));

        Assert.Contains("Start-Process -FilePath 'powershell.exe' -ArgumentList $arguments -Verb RunAs", script, StringComparison.Ordinal);
        Assert.Contains("[switch]$Elevated", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheMsiPutsTheCommandLineInThePathAndTheZipCarriesIt()
    {
        var wxs = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/packaging/windows/PrintServer.wxs"));
        var workflow = await File.ReadAllTextAsync(Path.Combine(Root(), ".github/workflows/_build-binaries.yml"));
        var cmd = await File.ReadAllTextAsync(Path.Combine(Root(), "deploy/service/printserver.cmd"));

        Assert.Contains("Name=\"PATH\" Value=\"[INSTALLFOLDER]\" Action=\"set\" Part=\"last\" System=\"yes\"", wxs, StringComparison.Ordinal);
        Assert.DoesNotContain("Exclude Files=\"$(SourceDir)\\printserver.cmd\"", wxs, StringComparison.Ordinal);
        Assert.Contains("deploy/service/printserver.cmd", workflow, StringComparison.Ordinal);
        Assert.Contains("\"%~dp0PrintServer.Host.exe\" %*", cmd, StringComparison.Ordinal);
        Assert.Contains("https-setup.ps1", cmd, StringComparison.Ordinal);
        Assert.Contains("/i \"%~1\"==\"https\"", cmd, StringComparison.Ordinal);
    }
}
