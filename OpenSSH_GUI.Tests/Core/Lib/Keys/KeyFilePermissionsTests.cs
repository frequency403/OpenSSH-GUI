using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.Keys;

/// <summary>Compares the check with <c>ssh-keygen</c>, which refuses a key with the same code as <c>ssh</c>.</summary>
public sealed class KeyFilePermissionsTests : IDisposable
{
    /// <summary>The program from Windows. The path can contain the one from Git, which does not check permissions.</summary>
    private static readonly string SshKeygen = OperatingSystem.IsWindows()
        ? Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh-keygen.exe")
        : "ssh-keygen";

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly string _path;

    public KeyFilePermissionsTests()
    {
        _path = Path.Combine(_directory.FullName, "id_test");
        SshKey.Generate(_path, FileMode.CreateNew, new SshKeyGenerateInfo(SshKeyType.ED25519));
    }

    public void Dispose() { _directory.Delete(true); }

#pragma warning disable CA1416
    [Theory]
    [InlineData("600", "600")]
    [InlineData("400", "400")]
    [InlineData("700", "700")]
    [InlineData("644", "600")]
    [InlineData("640", "600")]
    [InlineData("604", "600")]
    [InlineData("601", "600")]
    [InlineData("444", "400")]
    [InlineData("777", "700")]
    public void RestrictToOwner_OnUnix_OnlyRemovesTheAccessOfOthers(string mode, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no file modes.");
        File.SetUnixFileMode(_path, ParseMode(mode));
        KeyFilePermissions.IsAccessibleByOthers(_path).ShouldBe(mode != expected);
        IsRefusedBySsh().ShouldBe(mode != expected);

        KeyFilePermissions.RestrictToOwner(_path);

        File.GetUnixFileMode(_path).ShouldBe(ParseMode(expected));
        KeyFilePermissions.IsAccessibleByOthers(_path).ShouldBeFalse();
        IsRefusedBySsh().ShouldBeFalse();
    }

    [Fact]
    public void RestrictToOwner_Link_ChangesTheTarget()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need additional rights on Windows.");
        File.SetUnixFileMode(_path, ParseMode("644"));
        var link = Path.Combine(_directory.FullName, "link");
        File.CreateSymbolicLink(link, _path);

        KeyFilePermissions.RestrictToOwner(link);

        File.GetUnixFileMode(_path).ShouldBe(ParseMode("600"));
        new FileInfo(link).LinkTarget.ShouldBe(_path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestrictToOwner_OnWindows_RemovesOtherAccounts(bool inherited)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these access rules.");
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        if (inherited)
        {
            var security = _directory.GetAccessControl();
            security.AddAccessRule(
                new FileSystemAccessRule(
                    everyone, FileSystemRights.Read, InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            _directory.SetAccessControl(security);
        }
        else
        {
            var security = new FileInfo(_path).GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.Read, AccessControlType.Allow));
            new FileInfo(_path).SetAccessControl(security);
        }

        KeyFilePermissions.IsAccessibleByOthers(_path).ShouldBeTrue();
        IsRefusedBySsh().ShouldBeTrue();

        KeyFilePermissions.RestrictToOwner(_path);

        KeyFilePermissions.IsAccessibleByOthers(_path).ShouldBeFalse();
        IsRefusedBySsh().ShouldBeFalse();
    }

    [Fact]
    public async Task TakeOwnershipAsync_OnWindows_MakesAFileOfTheSystemUsable()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "Would show the prompt for elevated rights.");
        // Administrators have no access here, as with a key that belongs to another account.
        await RunAsync("icacls", _path, "/inheritance:r", "/grant:r", "*S-1-5-18:F", "*S-1-1-0:R");
        await RunAsync("icacls", _path, "/setowner", "*S-1-5-18");
        IsRefusedBySsh().ShouldBeTrue();

        await new FileOwnershipService(NullLogger<FileOwnershipService>.Instance).TakeOwnershipAsync(_path, TestContext.Current.CancellationToken);
        KeyFilePermissions.RestrictToOwner(_path);

        using var identity = WindowsIdentity.GetCurrent();
        new FileInfo(_path).GetAccessControl().GetOwner(typeof(SecurityIdentifier)).ShouldBe(identity.User);
        KeyFilePermissions.IsAccessibleByOthers(_path).ShouldBeFalse();
        IsRefusedBySsh().ShouldBeFalse();
    }
#pragma warning restore CA1416

    private static UnixFileMode ParseMode(string mode) => (UnixFileMode)Convert.ToInt32(mode, 8);

    private static async Task RunAsync(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        process.ExitCode.ShouldBe(0, $"{await output}{error}");
    }

    private bool IsRefusedBySsh()
    {
        using var process = Process.Start(
            new ProcessStartInfo(SshKeygen, ["-y", "-P", "", "-f", _path]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        var refused = error.Contains("UNPROTECTED PRIVATE KEY FILE", StringComparison.Ordinal);
        // Any other error must not count as an accepted key.
        if (!refused) output.GetAwaiter().GetResult().ShouldStartWith("ssh-ed25519 ", customMessage: error);
        return refused;
    }
}
