using System.Diagnostics;
using System.Runtime.Versioning;

namespace PrintServer.UnitTests;

/// <summary>Runs deploy/service/https-setup with stand-ins for step, nginx and systemctl (Linux only).</summary>
public sealed class HttpsSetupTests : IDisposable
{
    private const string Fingerprint = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"printserver-https-{Guid.NewGuid():N}");

    public HttpsSetupTests()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Path.Combine(Root, "etc", "nginx", "sites-available"));
        Directory.CreateDirectory(Path.Combine(Root, "etc", "nginx", "sites-enabled"));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Root => Path.Combine(_directory, "root");

    private string Log => Path.Combine(_directory, "calls.log");

    private string Site => Path.Combine(Root, "etc", "nginx", "sites-available", "printserver");

    private string Link => Path.Combine(Root, "etc", "nginx", "sites-enabled", "printserver");

    private string Settings => Path.Combine(Root, "etc", "printserver", "https.env");

    private string Crt => Path.Combine(Root, "etc", "printserver", "tls", "printserver.crt");

    private string Key => Path.Combine(Root, "etc", "printserver", "tls", "printserver.key");

    private string DropIn => Path.Combine(Root, "etc", "systemd", "system", "printserver.service.d", "https.conf");

    private static string ScriptPath
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "deploy", "service", "https-setup")))
            {
                directory = directory.Parent;
            }

            return Path.Combine(directory!.FullName, "deploy", "service", "https-setup");
        }
    }

    [SupportedOSPlatform("linux")]
    private void Stub(string name, string body)
    {
        var bin = Path.Combine(_directory, "bin");
        Directory.CreateDirectory(bin);
        var path = Path.Combine(bin, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    [SupportedOSPlatform("linux")]
    private void Stubs(bool step = true, bool nginx = true)
    {
        if (step)
        {
            Stub("step", """
                echo "step $*" >> "$STUB_LOG"
                case "$1 $2" in
                  "ca bootstrap") exit 0 ;;
                  "ca provisioners") printf '%s\n' "${STUB_PROVISIONERS:-[]}"; exit 0 ;;
                  "ca certificate")
                    [ "${STUB_STEP_FAIL:-0}" = 1 ] && exit 1
                    case "$*" in *--not-after*) [ "${STUB_NOT_AFTER_FAIL:-0}" = 1 ] && exit 1 ;; esac
                    echo CERT > "$4"; echo KEY > "$5"; exit 0 ;;
                  "certificate needs-renewal") exit "${STUB_NEEDS:-0}" ;;
                  "certificate inspect") echo "stub certificate"; exit 0 ;;
                esac
                exit 0
                """);
        }

        if (nginx)
        {
            Stub("nginx", """
                echo "nginx $*" >> "$STUB_LOG"
                if [ "$1" = "-t" ]; then
                  n=$(cat "$STUB_COUNTER" 2>/dev/null || echo 0); n=$((n+1)); echo $n > "$STUB_COUNTER"
                  [ "$n" = "${STUB_NGINX_FAIL_ON_CALL:-0}" ] && exit 1
                fi
                exit 0
                """);
        }

        Stub("systemctl", "echo \"systemctl $*\" >> \"$STUB_LOG\"\nexit 0\n");
    }

    private async Task<(int Code, string Out, string Error)> RunAsync(string[] arguments, params (string Key, string Value)[] environment)
    {
        var info = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add(ScriptPath);
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment["PATH"] = Path.Combine(_directory, "bin") + ":/usr/bin:/bin";
        info.Environment["PRINTSERVER_HTTPS_ROOT"] = Root;
        info.Environment["PRINTSERVER_HTTPS_TTY"] = Path.Combine(_directory, "no-terminal");
        info.Environment["STUB_LOG"] = Log;
        info.Environment["STUB_COUNTER"] = Path.Combine(_directory, "counter");
        foreach (var (key, value) in environment)
        {
            info.Environment[key] = value;
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output, await error);
    }

    private static string[] Setup(params string[] extra) =>
        ["setup", "--hostname", "printserver.lan", "--ca-url", "https://ca.lan:9000", "--fingerprint", Fingerprint, .. extra];

    private string Calls => File.Exists(Log) ? File.ReadAllText(Log) : string.Empty;

    private string Answers(string text)
    {
        var path = Path.Combine(_directory, "answers");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task AskPutsTheQuestionsToTheTerminalAndSetsUpWithTheAnswers()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, output, error) = await RunAsync(["ask"], ("PRINTSERVER_HTTPS_TTY", Answers($"y\nprintserver.lan\nhttps://ca.lan:9000\n{Fingerprint}\n\n")));

        Assert.True(code == 0, error);
        Assert.Contains("Set up HTTPS for the PrintServer page now", error, StringComparison.Ordinal);
        Assert.Contains("HTTPS is ready: https://printserver.lan/", output, StringComparison.Ordinal);
        Assert.Contains("--provisioner acme", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AskDoesNothingWhenTheAnswerIsNo()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, output, _) = await RunAsync(["ask"], ("PRINTSERVER_HTTPS_TTY", Answers("n\n")));

        Assert.Equal(0, code);
        Assert.Contains("HTTPS skipped", output, StringComparison.Ordinal);
        Assert.Equal(string.Empty, Calls);
        Assert.False(File.Exists(Site));
    }

    [Fact]
    public async Task AskWithoutATerminalSaysSo()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        var (code, _, error) = await RunAsync(["ask"]);

        Assert.Equal(2, code);
        Assert.Contains("no terminal", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetupWithoutOptionsOnATerminalAsksTheQuestions()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        var (code, output, _) = await RunAsync(["setup"], ("PRINTSERVER_HTTPS_TTY", Answers("n\n")));

        Assert.Equal(0, code);
        Assert.Contains("HTTPS skipped", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AutoUsesTheAnswersFileWhenItSaysEnabled()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(Settings)!, "https.conf"), $"ENABLED=yes\nHOSTNAME=printserver.lan\nCA_URL=https://ca.lan:9000\nFINGERPRINT={Fingerprint}\nPROVISIONER=acme\n");

        var (code, output, error) = await RunAsync(["auto"]);

        Assert.True(code == 0, error);
        Assert.Contains("HTTPS is ready: https://printserver.lan/", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AutoAsksOnATerminalWhenTheAnswersFileDoesNotSayEnabled()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(Settings)!, "https.conf"), "ENABLED=no\n");

        var (code, output, _) = await RunAsync(["auto"], ("PRINTSERVER_HTTPS_TTY", Answers("n\n")));

        Assert.Equal(0, code);
        Assert.Contains("HTTPS skipped", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AutoLeavesAnExistingSetupAlone()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
        await File.WriteAllTextAsync(Settings, "HOSTNAME_VALUE='printserver.lan'\n");

        var (code, output, _) = await RunAsync(["auto"], ("PRINTSERVER_HTTPS_TTY", Answers("y\n")));

        Assert.Equal(0, code);
        Assert.Contains("already set up", output, StringComparison.Ordinal);
        Assert.Equal(string.Empty, Calls);
    }

    [Fact]
    public async Task AutoOnlyGivesAHintWithoutATerminalOrWhenItIsTurnedOff()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        var (withoutTerminal, output, _) = await RunAsync(["auto"]);
        var (turnedOff, hint, _) = await RunAsync(["auto"], ("PRINTSERVER_HTTPS_TTY", Answers("y\n")), ("PRINTSERVER_NONINTERACTIVE", "1"));

        Assert.Equal(0, withoutTerminal);
        Assert.Contains("HTTPS is not set up", output, StringComparison.Ordinal);
        Assert.Equal(0, turnedOff);
        Assert.Contains("HTTPS is not set up", hint, StringComparison.Ordinal);
    }

    private const string OneAcme = "[{\"type\":\"JWK\",\"name\":\"manual\",\"key\":{\"use\":\"sig\"}},{\"type\":\"ACME\",\"name\":\"myacme\",\"claims\":{\"x\":1}}]";

    [Fact]
    public async Task TheCertificateIsAskedForNinetyDaysByDefault()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, _, error) = await RunAsync(Setup());

        Assert.True(code == 0, error);
        Assert.Contains("--not-after 2160h", Calls, StringComparison.Ordinal);
        Assert.Contains("DURATION='2160h'", await File.ReadAllTextAsync(Settings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACaThatRefusesTheDurationIsAskedAgainWithoutItAndTheWayToAllowItIsSaid()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, output, error) = await RunAsync(Setup(), ("STUB_NOT_AFTER_FAIL", "1"));

        Assert.True(code == 0, error);
        Assert.Contains("maxTLSCertDuration", output, StringComparison.Ordinal);
        Assert.Equal(2, Calls.Split('\n').Count(line => line.StartsWith("step ca certificate", StringComparison.Ordinal)));
        Assert.True(File.Exists(Crt));
    }

    [Fact]
    public async Task TheDurationCanBeChosenOrLeftToTheCa()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, _, error) = await RunAsync(Setup("--duration", "720h"));
        var (badCode, _, badError) = await RunAsync(Setup("--duration", "90d"));

        Assert.True(code == 0, error);
        Assert.Contains("--not-after 720h", Calls, StringComparison.Ordinal);
        Assert.Equal(2, badCode);
        Assert.Contains("number of hours", badError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetupAsksTheCaForTheNameOfItsOnlyAcmeProvisioner()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, output, error) = await RunAsync(Setup(), ("STUB_PROVISIONERS", OneAcme));

        Assert.True(code == 0, error);
        Assert.Contains("ACME provisioner of the CA: myacme", output, StringComparison.Ordinal);
        Assert.Contains("--provisioner myacme --webroot", Calls, StringComparison.Ordinal);
        Assert.Contains("PROVISIONER='myacme'", await File.ReadAllTextAsync(Settings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetupDoesNotGuessWhenTheCaHasSeveralAcmeProvisioners()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        var two = "[{\"type\":\"ACME\",\"name\":\"first\"},{\"type\":\"ACME\",\"name\":\"second\"}]";

        var (code, _, error) = await RunAsync(Setup(), ("STUB_PROVISIONERS", two));

        Assert.Equal(2, code);
        Assert.Contains("more than one ACME provisioner (first second", error, StringComparison.Ordinal);
        Assert.DoesNotContain("step ca certificate", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetupKeepsTheProvisionerGivenOnTheCommandLine()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, _, error) = await RunAsync(Setup("--provisioner", "mine"), ("STUB_PROVISIONERS", OneAcme));

        Assert.True(code == 0, error);
        Assert.Contains("--provisioner mine --webroot", Calls, StringComparison.Ordinal);
        Assert.DoesNotContain("step ca provisioners", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetupTrustsTheCaGetsTheCertificateAndWritesTheNginxSite()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, output, error) = await RunAsync(Setup());

        Assert.True(code == 0, error);
        Assert.Contains("HTTPS is ready: https://printserver.lan/", output, StringComparison.Ordinal);
        Assert.Contains($"step ca bootstrap --ca-url https://ca.lan:9000 --fingerprint {Fingerprint} --force", Calls, StringComparison.Ordinal);
        Assert.Contains("step ca certificate printserver.lan", Calls, StringComparison.Ordinal);
        Assert.Contains("--provisioner acme --webroot", Calls, StringComparison.Ordinal);
        Assert.True(File.Exists(Crt));
        Assert.True(File.Exists(Key));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Key));
        var site = await File.ReadAllTextAsync(Site);
        Assert.Contains("server_name printserver.lan;", site, StringComparison.Ordinal);
        Assert.Contains("location /.well-known/acme-challenge/", site, StringComparison.Ordinal);
        Assert.Contains("return 301 https://printserver.lan$request_uri;", site, StringComparison.Ordinal);
        Assert.Contains($"ssl_certificate     \"{Crt}\";", site, StringComparison.Ordinal);
        Assert.Contains($"ssl_certificate_key \"{Key}\";", site, StringComparison.Ordinal);
        Assert.Contains("proxy_pass http://127.0.0.1:5000;", site, StringComparison.Ordinal);
        Assert.Contains("proxy_set_header X-Forwarded-For $remote_addr;", site, StringComparison.Ordinal);
        Assert.Contains("proxy_set_header X-Forwarded-Proto $scheme;", site, StringComparison.Ordinal);
        Assert.Contains("proxy_set_header Connection $printserver_connection_upgrade;", site, StringComparison.Ordinal);
        Assert.DoesNotContain("@", site, StringComparison.Ordinal);
        Assert.Equal(Site, new FileInfo(Link).LinkTarget);
        var dropIn = await File.ReadAllTextAsync(DropIn);
        Assert.Contains("Environment=ASPNETCORE_FORWARDEDHEADERS_ENABLED=true", dropIn, StringComparison.Ordinal);
        Assert.Contains("Environment=WebUi__LocalLogin=true", dropIn, StringComparison.Ordinal);
        Assert.Contains("systemctl restart printserver.service", Calls, StringComparison.Ordinal);
        Assert.Contains("systemctl enable --now printserver-https-renew.timer", Calls, StringComparison.Ordinal);
        Assert.Contains("systemctl reload-or-restart nginx", Calls, StringComparison.Ordinal);
        Assert.Contains("HOSTNAME_VALUE='printserver.lan'", await File.ReadAllTextAsync(Settings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFirstConfigurationOnlyServesPort80ForTheChallenge()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        Stub("nginx", """
            echo "nginx $*" >> "$STUB_LOG"
            if [ "$1" = "-t" ]; then cp "$SITE_PATH" "$SITE_PATH.seen.$(date +%s%N)"; fi
            exit 0
            """);

        await RunAsync(Setup(), ("SITE_PATH", Site));

        var first = Directory.GetFiles(Path.GetDirectoryName(Site)!, "printserver.seen.*").Order(StringComparer.Ordinal).First();
        var text = await File.ReadAllTextAsync(first);
        Assert.Contains("listen 80;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("listen 443", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFingerprintCanHaveColonsAndCapitals()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        var spelled = string.Join(':', Enumerable.Range(0, 32).Select(index => Fingerprint.Substring(index * 2, 2))).ToUpperInvariant();

        var (code, _, error) = await RunAsync(["setup", "--hostname", "printserver.lan", "--ca-url", "https://ca.lan:9000", "--fingerprint", spelled]);

        Assert.True(code == 0, error);
        Assert.Contains($"--fingerprint {Fingerprint} --force", Calls, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--hostname", "bad host!")]
    [InlineData("--hostname", "-bad")]
    [InlineData("--ca-url", "http://ca.lan:9000")]
    [InlineData("--ca-url", "https://ca.lan:9000; rm -rf /")]
    [InlineData("--fingerprint", "abc123")]
    [InlineData("--provisioner", "a b")]
    [InlineData("--upstream", "http://10.0.0.5:5000")]
    [InlineData("--upstream", "http://127.0.0.1:5000/x")]
    public async Task SetupRefusesAValueItCannotUse(string option, string value)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        var arguments = Setup().ToList();
        var index = arguments.IndexOf(option);
        if (index >= 0)
        {
            arguments[index + 1] = value;
        }
        else
        {
            arguments.AddRange([option, value]);
        }

        var (code, _, error) = await RunAsync([.. arguments]);

        Assert.Equal(2, code);
        Assert.NotEmpty(error);
        Assert.False(File.Exists(Site));
        Assert.False(File.Exists(Settings));
        Assert.Equal(string.Empty, Calls);
    }

    [Theory]
    [InlineData("setup", "--hostname")]
    [InlineData("fly")]
    [InlineData("setup", "--unknown", "x")]
    public async Task AWrongCommandShowsTheUsage(params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, _, error) = await RunAsync(arguments);

        Assert.Equal(2, code);
        Assert.Contains("Usage:", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetupSaysWhatToInstallWhenStepOrNginxIsMissing()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs(step: false);
        var (noStep, _, noStepError) = await RunAsync(Setup());
        Stubs(step: true, nginx: false);
        File.Delete(Path.Combine(_directory, "bin", "nginx"));
        var (noNginx, _, noNginxError) = await RunAsync(Setup());

        Assert.Equal(3, noStep);
        Assert.Contains("step-cli", noStepError, StringComparison.Ordinal);
        Assert.Equal(3, noNginx);
        Assert.Contains("apt install nginx", noNginxError, StringComparison.Ordinal);
        Assert.False(File.Exists(Site));
    }

    [Fact]
    public async Task APreviousConfigurationIsPutBackWhenNginxRefusesTheNewOne()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        await File.WriteAllTextAsync(Site, "OLD CONFIGURATION");

        var (code, _, error) = await RunAsync(Setup(), ("STUB_NGINX_FAIL_ON_CALL", "2"));

        Assert.Equal(1, code);
        Assert.Contains("previous one was put back", error, StringComparison.Ordinal);
        Assert.Equal("OLD CONFIGURATION", await File.ReadAllTextAsync(Site));
    }

    [Fact]
    public async Task ACaThatDoesNotIssueTheCertificateStopsTheSetup()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, _, error) = await RunAsync(Setup(), ("STUB_STEP_FAIL", "1"));

        Assert.Equal(1, code);
        Assert.Contains("port 80", error, StringComparison.Ordinal);
        Assert.False(File.Exists(DropIn));
        Assert.False(File.Exists(Crt));
    }

    [Fact]
    public async Task ARepeatedSetupKeepsAGoodCertificate()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        Directory.CreateDirectory(Path.GetDirectoryName(Crt)!);
        await File.WriteAllTextAsync(Crt, "EXISTING");
        await File.WriteAllTextAsync(Key, "EXISTING");

        var (code, output, error) = await RunAsync(Setup(), ("STUB_NEEDS", "1"));

        Assert.True(code == 0, error);
        Assert.Contains("still good", output, StringComparison.Ordinal);
        Assert.DoesNotContain("step ca certificate", Calls, StringComparison.Ordinal);
        Assert.Equal("EXISTING", (await File.ReadAllTextAsync(Crt)).Trim());
        Assert.Contains("ssl_certificate", await File.ReadAllTextAsync(Site), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutTheSitesFoldersTheConfigurationGoesInConfD()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        Directory.Delete(Path.Combine(Root, "etc", "nginx", "sites-available"));
        Directory.Delete(Path.Combine(Root, "etc", "nginx", "sites-enabled"));

        var (code, _, error) = await RunAsync(Setup());

        Assert.True(code == 0, error);
        Assert.True(File.Exists(Path.Combine(Root, "etc", "nginx", "conf.d", "printserver.conf")));
    }

    [Fact]
    public async Task RenewAsksForANewCertificateOnlyWhenItIsCloseToItsEnd()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        await RunAsync(Setup());
        File.Delete(Log);

        var (notYet, output, _) = await RunAsync(["renew"], ("STUB_NEEDS", "1"));
        Assert.Equal(0, notYet);
        Assert.Contains("does not need to be renewed", output, StringComparison.Ordinal);
        Assert.DoesNotContain("step ca certificate", Calls, StringComparison.Ordinal);

        var (renewed, renewedOutput, error) = await RunAsync(["renew"], ("STUB_NEEDS", "0"));
        Assert.True(renewed == 0, error);
        Assert.Contains("Renewed.", renewedOutput, StringComparison.Ordinal);
        Assert.Contains("step ca certificate printserver.lan", Calls, StringComparison.Ordinal);
        Assert.Contains("systemctl reload-or-restart nginx", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenewAndStatusNeedAHttpsSetup()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        Assert.Equal(1, (await RunAsync(["renew"])).Code);
        Assert.Equal(1, (await RunAsync(["status"])).Code);
    }

    [Fact]
    public async Task StatusShowsTheSettingsAndTheCertificate()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        await RunAsync(Setup());

        var (code, output, _) = await RunAsync(["status"]);

        Assert.Equal(0, code);
        Assert.Contains("printserver.lan", output, StringComparison.Ordinal);
        Assert.Contains("https://ca.lan:9000", output, StringComparison.Ordinal);
        Assert.Contains("stub certificate", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RemoveTakesAwayTheSiteAndKeepsTheCertificateUnlessPurged()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        await RunAsync(Setup());

        var (code, _, error) = await RunAsync(["remove"]);

        Assert.True(code == 0, error);
        Assert.False(File.Exists(Site));
        Assert.False(File.Exists(DropIn));
        Assert.False(Directory.Exists(Path.GetDirectoryName(DropIn)!));
        Assert.Null(new FileInfo(Link).LinkTarget);
        Assert.True(File.Exists(Crt));
        Assert.Contains("systemctl disable --now printserver-https-renew.timer", Calls, StringComparison.Ordinal);

        var (purged, _, _) = await RunAsync(["remove", "--purge"]);
        Assert.Equal(0, purged);
        Assert.False(File.Exists(Crt));
        Assert.False(File.Exists(Settings));
    }

    private string MacConfigDirectory => Path.Combine(Root, "Library", "Application Support", "PrintServer");

    private string RenewPlist => Path.Combine(Root, "Library", "LaunchDaemons", "com.printserver.https-renew.plist");

    private (string Key, string Value)[] MacEnvironment() =>
    [
        ("PRINTSERVER_HTTPS_OS", "Darwin"),
        ("PRINTSERVER_PLISTBUDDY", Path.Combine(_directory, "bin", "PlistBuddy")),
    ];

    [SupportedOSPlatform("linux")]
    private void MacStubs(bool appleSilicon)
    {
        Stubs();
        Stub("launchctl", "echo \"launchctl $*\" >> \"$STUB_LOG\"\nexit 0\n");
        Stub("PlistBuddy", "echo \"plistbuddy $*\" >> \"$STUB_LOG\"\nexit 0\n");
        Directory.CreateDirectory(Path.Combine(Root, "Library", "LaunchDaemons"));
        File.WriteAllText(Path.Combine(Root, "Library", "LaunchDaemons", "com.printserver.plist"), "<plist/>");
        Directory.CreateDirectory(Path.Combine(Root, appleSilicon ? "opt/homebrew/etc/nginx" : "usr/local/etc/nginx"));
    }

    [Theory]
    [InlineData(true, "opt/homebrew/etc/nginx/servers/printserver.conf")]
    [InlineData(false, "usr/local/etc/nginx/servers/printserver.conf")]
    public async Task OnMacosTheSiteGoesInTheServersFolderOfHomebrewNginx(bool appleSilicon, string expected)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        MacStubs(appleSilicon);

        var (code, output, error) = await RunAsync(Setup(), MacEnvironment());

        Assert.True(code == 0, error);
        Assert.True(File.Exists(Path.Combine(Root, expected)));
        Assert.False(File.Exists(Link));
        Assert.Contains("sudo brew services start nginx", output, StringComparison.Ordinal);
        Assert.Contains("PrintServer.Host user create", output, StringComparison.Ordinal);
        Assert.Contains("HOSTNAME_VALUE='printserver.lan'", await File.ReadAllTextAsync(Path.Combine(MacConfigDirectory, "https.env")), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(MacConfigDirectory, "tls", "printserver.crt")));
        Assert.DoesNotContain("systemctl", Calls, StringComparison.Ordinal);
        Assert.Contains("nginx -s reload", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnMacosTheServiceGetsItsSettingsFromLaunchdAndTheCertificateIsRenewedDaily()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        MacStubs(appleSilicon: true);

        var (code, _, error) = await RunAsync(Setup(), MacEnvironment());

        Assert.True(code == 0, error);
        Assert.Contains("plistbuddy -c Add :EnvironmentVariables:ASPNETCORE_FORWARDEDHEADERS_ENABLED string true", Calls, StringComparison.Ordinal);
        Assert.Contains("plistbuddy -c Add :EnvironmentVariables:WebUi__LocalLogin string true", Calls, StringComparison.Ordinal);
        Assert.Contains("launchctl bootstrap system", Calls, StringComparison.Ordinal);
        var renew = await File.ReadAllTextAsync(RenewPlist);
        Assert.Contains("<string>com.printserver.https-renew</string>", renew, StringComparison.Ordinal);
        Assert.Contains("<string>renew</string>", renew, StringComparison.Ordinal);
        Assert.Contains("<key>StartInterval</key>", renew, StringComparison.Ordinal);
        Assert.Contains(ScriptPath, renew, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnMacosRemoveTakesAwayTheRenewalTheSettingsAndTheSite()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        MacStubs(appleSilicon: true);
        await RunAsync(Setup(), MacEnvironment());

        var (code, _, error) = await RunAsync(["remove", "--purge"], MacEnvironment());

        Assert.True(code == 0, error);
        Assert.False(File.Exists(RenewPlist));
        Assert.False(File.Exists(Path.Combine(Root, "opt", "homebrew", "etc", "nginx", "servers", "printserver.conf")));
        Assert.False(Directory.Exists(Path.Combine(MacConfigDirectory, "tls")));
        Assert.Contains("plistbuddy -c Delete :EnvironmentVariables:WebUi__LocalLogin", Calls, StringComparison.Ordinal);
        Assert.Contains("launchctl bootout system/com.printserver.https-renew", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnMacosTheCertificateIsRenewedWithTheSameSettings()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        MacStubs(appleSilicon: true);
        await RunAsync(Setup(), MacEnvironment());
        File.Delete(Log);

        var (code, output, _) = await RunAsync(["renew"], [.. MacEnvironment(), ("STUB_NEEDS", "0")]);

        Assert.Equal(0, code);
        Assert.Contains("Renewed.", output, StringComparison.Ordinal);
        Assert.Contains("step ca certificate printserver.lan", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithSelinuxEnforcingNginxIsAllowedToReachTheServiceAndReadTheChallenge()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        Stub("getenforce", "echo Enforcing\n");
        Stub("setsebool", "echo \"setsebool $*\" >> \"$STUB_LOG\"\nexit 0\n");
        Stub("chcon", "echo \"chcon $*\" >> \"$STUB_LOG\"\nexit 0\n");

        var (code, _, error) = await RunAsync(Setup());

        Assert.True(code == 0, error);
        Assert.Contains("setsebool -P httpd_can_network_connect 1", Calls, StringComparison.Ordinal);
        Assert.Contains("chcon -R -t httpd_sys_content_t", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithSelinuxPermissiveOrAbsentNothingIsChanged()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();
        Stub("getenforce", "echo Permissive\n");
        Stub("setsebool", "echo \"setsebool $*\" >> \"$STUB_LOG\"\nexit 0\n");

        var (code, _, _) = await RunAsync(Setup());

        Assert.Equal(0, code);
        Assert.DoesNotContain("setsebool", Calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnsupportedSystemIsRefusedWithAClearMessage()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        Stubs();

        var (code, _, error) = await RunAsync(Setup(), ("PRINTSERVER_HTTPS_OS", "FreeBSD"));

        Assert.Equal(2, code);
        Assert.Contains("FreeBSD is not supported", error, StringComparison.Ordinal);
    }
}
