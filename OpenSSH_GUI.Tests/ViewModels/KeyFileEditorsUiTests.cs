using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using OpenSSH_GUI.Tests.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.SshConfig.Extensions;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Opens the windows that edit files in <c>~/.ssh</c>, changes something and checks the file.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class KeyFileEditorsUiTests : IDisposable
{
    private const string Key = "AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private ServiceProvider? _services;

    public KeyFileEditorsUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        Directory.CreateDirectory(Path.Combine(_home.FullName, ".ssh"));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services?.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaTheory]
    [InlineData(true, "# my servers\nb ssh-ed25519 " + Key + "\n")]
    [InlineData(false, "# my servers\na ssh-ed25519 " + Key + "\nb ssh-ed25519 " + Key + "\n")]
    public async Task KnownHosts_RemoveHost_IsOnlySavedWhenConfirmed(bool save, string expected)
    {
        var path = await WriteAsync("known_hosts", $"# my servers\na ssh-ed25519 {Key}\nb ssh-ed25519 {Key}\n");
        var window = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        window.ViewModel!.KnownHostsLocal.Single(host => host.Host == "a").KeysDeletionSwitch();

        await SubmitAsync(window, save);

        window.IsVisible.ShouldBeFalse();
        (await File.ReadAllTextAsync(path, Token)).ShouldBe(expected);
    }

    [AvaloniaFact]
    public async Task KnownHosts_ManyHosts_CreatesVisibleHostsOnlyAndKeepsTheirState()
    {
        await WriteAsync("known_hosts", string.Concat(Enumerable.Range(0, 300).Select(i => $"host{i:000} ssh-ed25519 {Key}\n")));
        var window = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        var list = window.FindControl<ItemsControl>("KnownHostsLocalControl")!;
        Expander[] Shown() => [..list.GetVisualDescendants().OfType<Expander>().Where(expander => expander.IsEffectivelyVisible)];
        Shown().Length.ShouldBeInRange(1, 60);

        var first = Shown().Single(expander => ReferenceEquals(expander.DataContext, window.ViewModel!.KnownHostsLocal[0]));
        first.IsExpanded = true;
        window.ViewModel!.KnownHostsLocal[1].KeysDeletionSwitch();

        list.ScrollIntoView(299);
        Dispatcher.UIThread.RunJobs();
        Shown().Select(expander => expander.DataContext).ShouldContain(window.ViewModel.KnownHostsLocal[299]);
        Shown().ShouldAllBe(expander => !expander.IsExpanded);
        window.GetVisualDescendants().OfType<ToggleButton>().Where(button => button.Classes.Contains("whole-host"))
            .ShouldAllBe(button => button.IsChecked == false || !button.IsEffectivelyVisible);

        list.ScrollIntoView(0);
        Dispatcher.UIThread.RunJobs();
        Shown().Where(expander => expander.IsExpanded).Select(expander => expander.DataContext)
            .ShouldBe([window.ViewModel.KnownHostsLocal[0]]);
        Shown().Single(expander => ReferenceEquals(expander.DataContext, window.ViewModel.KnownHostsLocal[1]))
            .GetVisualDescendants().OfType<ToggleButton>().Single(button => button.Classes.Contains("whole-host")).IsChecked.ShouldBe(true);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_RemoveKey_IsSaved()
    {
        var path = await WriteAsync("authorized_keys", $"# admins\nssh-ed25519 {Key}\nno-pty ssh-ed25519 {Key} other key\n");
        var window = await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>();
        window.ViewModel!.AuthorizedKeysFileLocal.AuthorizedKeys[0].MarkedForDeletion = true;

        await SubmitAsync(window, true);

        window.IsVisible.ShouldBeFalse();
        (await File.ReadAllTextAsync(path, Token)).ShouldBe($"# admins\nno-pty ssh-ed25519 {Key} other key\n");
    }

    [AvaloniaFact]
    public async Task AnyEditor_WithoutFile_OpensAndCreatesNothing()
    {
        await SubmitAsync(await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>(), true);
        await SubmitAsync(await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>(), true);

        _home.GetDirectories(".ssh").Single().GetFiles().ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task Save_WhenFileCannotBeWritten_ShowsErrorAndKeepsWindow()
    {
        await WriteAsync("known_hosts", $"a ssh-ed25519 {Key}\n");
        var files = Substitute.For<ITextConfigFileService>();
        files.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns($"a ssh-ed25519 {Key}\n");
        files.WriteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("disk full")));
        var window = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>(files);
        window.ViewModel!.KnownHostsLocal[0].KeysDeletionSwitch();

        await SubmitAsync(window, true, () => _messageBoxes.ReceivedCalls().Any());

        window.IsVisible.ShouldBeTrue();
        await _messageBoxes.Received(1).ShowErrorMessageBoxAsync(Arg.Is<Exception>(e => e!.Message == "disk full"));
    }

    [AvaloniaFact]
    public async Task Connect_ListsHostsOfTheSshConfigWithTheValuesOfSsh()
    {
        await WriteAsync("config", "Host *\n  User all\nHost web\n  HostName %h.example.com\n  User deploy\n  Port 2222\nHost nas *.lan\n");

        var window = await ShowAsync<ConnectToServerWindow, ConnectToServerViewModel>();

        window.ViewModel!.SshHostSettings.Select(host => (host.HostName, host.User, host.Port))
            .ShouldBe([("web.example.com", "deploy", 2222), ("nas", Environment.UserName, null)]);
    }

    [AvaloniaFact]
    public async Task KeyComboBoxes_WithLockedKeyFirst_ShowTheKey()
    {
        var authorizedKeys = await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>(withLockedKey: true);
        authorizedKeys.ViewModel!.SelectedKey!.NeedsPassword.ShouldBeTrue();
        authorizedKeys.ViewModel.SelectedKey.ToString().ShouldBe("id_locked");
        authorizedKeys.ViewModel.AddButtonEnabled.ShouldBeFalse();
        authorizedKeys.Close();

        var connect = await ShowAsync<ConnectToServerWindow, ConnectToServerViewModel>(withLockedKey: true);
        connect.ViewModel!.AuthWithPublicKey = true;
        Dispatcher.UIThread.RunJobs();
        connect.IsVisible.ShouldBeTrue();
        connect.Close();
    }

    private async Task<string> WriteAsync(string name, string content)
    {
        var path = Path.Combine(_home.FullName, ".ssh", name);
        await File.WriteAllTextAsync(path, content, Token);
        return path;
    }

    private async Task<TView> ShowAsync<TView, TViewModel>(ITextConfigFileService? files = null, bool withLockedKey = false)
        where TView : WindowBase<TViewModel>
        where TViewModel : ViewModelBase
    {
        if (_services is not null) await _services.DisposeAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(_messageBoxes);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddSshConfig(Path.Combine(_home.FullName, ".ssh", "config"), true, false).Build());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IKnownHostKeyStore>());
        services.AddSingleton(Substitute.For<IHostKeyTrustPrompt>());
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<SshKeyFile>();
        if (files is null) services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
        else services.AddSingleton(files);
        services.RegisterViewWithViewModel<TView, TViewModel>();
        _services = services.BuildServiceProvider();
        if (withLockedKey) await AddLockedKeyAsync(_services.GetRequiredService<SshKeyManager>());
        var window = await _services.ResolveViewAsync<TView, TViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private async Task AddLockedKeyAsync(SshKeyManager manager)
    {
        var path = Path.Combine(_home.FullName, "id_locked");
        File.Delete(path);
        File.Delete(path + ".pub");
        var info = new SshKeyGenerateInfo(SshKeyType.ED25519) { Encryption = new SshKeyEncryptionAes256("secret") };
        (await manager.GenerateNewKey(path, info)).ThrowIfFailure();
        manager.SshKeys.ShouldHaveSingleItem().Reset();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task SubmitAsync(Window window, bool save, Func<bool>? isDone = null)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Single(button => button.CommandParameter is bool value && value == save);
        button.Command!.Execute(save);
        isDone ??= () => !window.IsVisible;
        for (var i = 0; i < 400 && !isDone(); i++)
        {
            await Task.Delay(25, Token);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
