using Avalonia;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using ReactiveUI.Primitives;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

[Collection(HomeDirectoryCollection.Name)]
public sealed class FileInfoWindowViewModelTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ServiceProvider _services;

    public FileInfoWindowViewModelTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<IKeyFileBackupService, KeyFileBackupService>();
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton(Substitute.For<IServerKeyStore>());
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<SshKeyFile>();
        services.AddTransient<FileInfoWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaFact]
    public async Task ChangeFileName_OverwriteDeclined_KeepsBothFilesAndShowsNoError()
    {
        var path = Path.Combine(_home.FullName, "id_test");
        var otherPath = Path.Combine(_home.FullName, "id_other");
        var manager = _services.GetRequiredService<SshKeyManager>();
        (await manager.GenerateNewKey(path, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        await File.WriteAllTextAsync(otherPath, "other", TestContext.Current.CancellationToken);
        _messageBoxes.ShowValidatedInputAsync(Arg.Any<ValidatedInputParams>()).Returns(new ValidatedInputResult("id_other"));
        _messageBoxes.ShowMessageBoxAsync(Arg.Any<string>(), Arg.Any<string>(), MessageBoxButtons.YesNo, Arg.Any<MaterialIconKind>()).Returns(MessageBoxResult.No);
        var viewModel = _services.GetRequiredService<FileInfoWindowViewModel>();

        await viewModel.ChangeFileNameCommand.Execute(manager.SshKeys.ShouldHaveSingleItem()).FirstAsync();

        await _messageBoxes.Received(1).ShowMessageBoxAsync(Arg.Any<string>(), Arg.Any<string>(), MessageBoxButtons.YesNo, Arg.Any<MaterialIconKind>());
        await _messageBoxes.DidNotReceive().ShowMessageBoxAsync(Arg.Any<string>(), Arg.Any<string>(), MessageBoxButtons.Ok, Arg.Any<MaterialIconKind>());
        File.Exists(path).ShouldBeTrue();
        (await File.ReadAllTextAsync(otherPath, TestContext.Current.CancellationToken)).ShouldBe("other");
    }
}
