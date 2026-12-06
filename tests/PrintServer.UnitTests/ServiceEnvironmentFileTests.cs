using System.Diagnostics;

namespace PrintServer.UnitTests;

/// <summary>The secrets file of the service (/etc/printserver/printserver.env): the unit loads it and the command line reads it too, so that "sudo printserver notify test" sees the same password as the service.</summary>
public sealed class ServiceEnvironmentFileTests : IDisposable
{
    private const string Secret = "pa$$ w!rd&x;(y)'\"\\";

    private readonly string _directory = Directory.CreateTempSubdirectory("printserver-env").FullName;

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

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative));

    private string FakeBinary()
    {
        var path = Path.Combine(_directory, "PrintServer.Host");
        File.WriteAllText(path, "#!/bin/sh\nprintf '%s|%s|%s|%s\\n' \"${Notifications__Email__Password-unset}\" \"${A_B-unset}\" \"${BAD-unset}\" \"$#\"\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    private async Task<(int Code, string Output, string Error)> RunWrapperAsync(string envFile, params string[] arguments)
    {
        var info = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add(Path.Combine(Root(), "deploy/packaging/deb/printserver"));
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment["PRINTSERVER_BIN"] = FakeBinary();
        info.Environment["PRINTSERVER_SERVICE_USER"] = Environment.UserName;
        info.Environment["PRINTSERVER_ENV_FILE"] = envFile;
        info.Environment.Remove("Notifications__Email__Password");

        using var process = Process.Start(info)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, output.TrimEnd('\n'), error);
    }

    [Fact]
    public async Task TheCommandLineSeesTheSecretsOfTheFileAsTheyAre()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        var file = Path.Combine(_directory, "printserver.env");
        await File.WriteAllLinesAsync(file, ["# a comment", "; another", string.Empty, "Notifications__Email__Password=" + Secret, "A_B=two words", "1BAD=skipped", "BAD NAME=skipped", "no equals sign"]);

        var (code, output, error) = await RunWrapperAsync(file, "notify", "test");

        Assert.True(code == 0, error);
        Assert.Equal($"{Secret}|two words|unset|2", output);
    }

    [Fact]
    public async Task AMissingOrEmptyFileChangesNothing()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/sh"))
        {
            return;
        }

        var empty = Path.Combine(_directory, "empty.env");
        await File.WriteAllTextAsync(empty, string.Empty);

        var (missingCode, missing, _) = await RunWrapperAsync(Path.Combine(_directory, "none.env"), "status");
        var (emptyCode, none, _) = await RunWrapperAsync(empty, "status");

        Assert.Equal(0, missingCode);
        Assert.Equal("unset|unset|unset|1", missing);
        Assert.Equal(0, emptyCode);
        Assert.Equal("unset|unset|unset|1", none);
    }

    [Fact]
    public void TheUnitAndThePackagesUseTheSameFile()
    {
        Assert.Contains("EnvironmentFile=-/etc/printserver/printserver.env", Read("deploy/service/printserver.service"), StringComparison.Ordinal);
        Assert.Contains("install -m 0640 -o root -g printserver /dev/null /etc/printserver/printserver.env", Read("deploy/packaging/deb/postinst"), StringComparison.Ordinal);
        Assert.Contains("install -m 0640 -o root -g printserver /dev/null /etc/printserver/printserver.env", Read("deploy/packaging/rpm/printserver.spec"), StringComparison.Ordinal);
        Assert.Contains("/etc/printserver/printserver.env", Read("deploy/packaging/deb/postrm"), StringComparison.Ordinal);
    }
}
