using Microsoft.Extensions.Logging.Abstractions;
using OpenSSH_GUI.Core.Services;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

public sealed class TextConfigFileServiceTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("openssh-gui-config-");
    private readonly TextConfigFileService _service = new(NullLogger<TextConfigFileService>.Instance);

    private string ConfigPath => Path.Combine(_directory.FullName, "config");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Delete(true);

    [Fact]
    public async Task WriteAsync_WithExistingFile_ReplacesItAndKeepsBackup()
    {
        await File.WriteAllTextAsync(ConfigPath, "old", Token);

        await _service.WriteAsync(ConfigPath, "new", "old", Token);
        await _service.WriteAsync(ConfigPath, "newer", "new", Token);

        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe("newer");
        (await File.ReadAllTextAsync($"{ConfigPath}.bak", Token)).ShouldBe("new");
        _directory.GetFiles().Length.ShouldBe(2);
    }

    [Fact]
    public async Task WriteAsync_FileIsNotUtf8_KeepsTheOtherBytes()
    {
        await File.WriteAllBytesAsync(ConfigPath, [.. "# M"u8, 0xFC, .. "ller\nold\n"u8], Token);
        var content = await _service.ReadAsync(ConfigPath, Token);

        await _service.WriteAsync(ConfigPath, content.Replace("old", "new"), content, Token);

        (await File.ReadAllBytesAsync(ConfigPath, Token)).ShouldBe([.. "# M"u8, 0xFC, .. "ller\nnew\n"u8]);
    }

    [Fact]
    public async Task WriteAsync_WhenFileChangedMeanwhile_ThrowsAndKeepsFile()
    {
        await File.WriteAllTextAsync(ConfigPath, "changed", Token);

        await Should.ThrowAsync<IOException>(() => _service.WriteAsync(ConfigPath, "new", "old", Token));

        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe("changed");
        _directory.GetFiles().Length.ShouldBe(1);
    }

    [Fact]
    public async Task WriteAsync_OnUnix_KeepsModeAndCreatesNewFilesPrivate()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes are not available on Windows.");
#pragma warning disable CA1416
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        await _service.WriteAsync(ConfigPath, "first", string.Empty, Token);
        File.GetUnixFileMode(ConfigPath).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.SetUnixFileMode(ConfigPath, mode);

        await _service.WriteAsync(ConfigPath, "second", "first", Token);

        File.GetUnixFileMode(ConfigPath).ShouldBe(mode);
#pragma warning restore CA1416
    }

    [Fact]
    public async Task WriteAsync_WithSymbolicLink_KeepsLinkAndUpdatesTarget()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires a privilege on Windows.");
        var target = Path.Combine(_directory.FullName, "dotfiles-config");
        await File.WriteAllTextAsync(target, "old", Token);
        File.CreateSymbolicLink(ConfigPath, target);

        await _service.WriteAsync(ConfigPath, "new", "old", Token);

        new FileInfo(ConfigPath).LinkTarget.ShouldBe(target);
        (await File.ReadAllTextAsync(target, Token)).ShouldBe("new");
    }
}
