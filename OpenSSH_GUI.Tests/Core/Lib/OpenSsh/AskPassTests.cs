using System.Diagnostics;
using System.Text;
using OpenSSH_GUI.Core.Lib.OpenSsh;
using OpenSSH_GUI.Dialogs.Models;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.OpenSsh;

/// <summary>The installed <c>ssh-keygen</c> asks the built application for the passphrase of a key.</summary>
public sealed class AskPassTests : IDisposable
{
    private const string Passphrase = "pässword \"1\" €";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");

    /// <summary>The executable file of the application is copied next to the tests, because they reference its project.</summary>
    internal static string Application => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "OpenSSH_GUI.exe" : "OpenSSH_GUI");

    public void Dispose() => _directory.Delete(true);

    [Fact]
    public async Task Answer_ReachesOpenSshUnchanged()
    {
        var questions = new List<string>();
        await using var askPass = new AskPass(question =>
        {
            questions.Add(question);
            return Task.FromResult<SecureInputResult?>(new SecureInputResult(Encoding.UTF8.GetBytes(Passphrase)));
        });

        (await PrintPublicKeyAsync(askPass)).ShouldStartWith("ssh-ed25519 ");

        questions.ShouldHaveSingleItem().ShouldStartWith("Enter passphrase");
        askPass.Cancelled.IsCancellationRequested.ShouldBeFalse();
    }

    [Fact]
    public async Task NoAnswer_IsReportedAsCancelled()
    {
        await using var askPass = new AskPass(_ => Task.FromResult<SecureInputResult?>(null));

        (await PrintPublicKeyAsync(askPass)).ShouldBeEmpty();

        askPass.Cancelled.IsCancellationRequested.ShouldBeTrue();
    }

    private async Task<string> PrintPublicKeyAsync(AskPass askPass)
    {
        var path = Path.Combine(_directory.FullName, "id_test");
        _ = SshKey.Generate(path, FileMode.CreateNew, new SshKeyGenerateInfo(SshKeyType.ED25519) { Encryption = new SshKeyEncryptionAes256(Passphrase) });
#pragma warning disable CA1416
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
#pragma warning restore CA1416
        var startInfo = new ProcessStartInfo("ssh-keygen", ["-y", "-f", path]) { RedirectStandardInput = true, RedirectStandardOutput = true };
        foreach (var (name, value) in askPass.GetEnvironment(Application)) startInfo.Environment[name] = value;
        using var process = Process.Start(startInfo)!;
        process.StandardInput.Close();
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return output;
    }
}
