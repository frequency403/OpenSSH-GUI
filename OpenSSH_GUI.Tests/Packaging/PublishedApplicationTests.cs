using System.Diagnostics;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Packaging;

/// <summary>
///     Starts a published executable. The path comes from the environment variable <c>OPENSSH_GUI_BINARY</c>; without
///     it the test is skipped, because a normal build does not produce the published file.
/// </summary>
[Trait("Category", "Package")]
public sealed class PublishedApplicationTests : IDisposable
{
    private static readonly TimeSpan ObservationTime = TimeSpan.FromSeconds(20);
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("openssh-gui-start-");

    public void Dispose()
    {
        try
        {
            _home.Delete(true);
        }
        catch (IOException)
        {
            // Windows can keep extracted libraries locked for a moment after the process ended.
        }
        catch (UnauthorizedAccessException)
        {
            // See above.
        }
    }

    [Fact]
    public async Task Start_WithEmptyHomeDirectory_KeepsRunning()
    {
        var binary = Environment.GetEnvironmentVariable("OPENSSH_GUI_BINARY");
        Assert.SkipWhen(string.IsNullOrEmpty(binary), "OPENSSH_GUI_BINARY is not set.");
        binary = Path.GetFullPath(binary!);
        File.Exists(binary).ShouldBeTrue($"{binary} does not exist.");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(binary, File.GetUnixFileMode(binary) | UnixFileMode.UserExecute);

        using var process = Process.Start(CreateStartInfo(binary))!;
        try
        {
            // Read both streams, so a full pipe cannot block the application.
            var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);

            var exited = process.WaitForExit(ObservationTime);

            if (exited) Assert.Fail($"The application exited with code {process.ExitCode}.\n{await output}\n{await error}");
            if (!OperatingSystem.IsWindows()) return;
            process.Refresh();
            process.MainWindowTitle.ShouldStartWith("OpenSSH GUI");
        }
        finally
        {
            process.Kill(true);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        }
    }

    private ProcessStartInfo CreateStartInfo(string binary)
    {
        var startInfo = new ProcessStartInfo(binary)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            WorkingDirectory = _home.FullName
        };
        if (OperatingSystem.IsWindows()) return startInfo;

        // An empty home directory without ~/.config reproduces the first start of a new user.
        startInfo.Environment["HOME"] = _home.FullName;
        startInfo.Environment.Remove("XDG_CONFIG_HOME");
        return startInfo;
    }
}
