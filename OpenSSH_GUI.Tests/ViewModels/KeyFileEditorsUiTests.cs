using System.Security.Cryptography;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using OpenSSH_GUI.Tests.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.SshConfig.Extensions;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Serilog.Core;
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
    private const string KeyBlob = "AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly IMutableConfiguration<ApplicationConfiguration> _configuration = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private ServiceProvider? _services;

    public KeyFileEditorsUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        Directory.CreateDirectory(Path.Combine(_home.FullName, ".ssh"));
        _configuration.Current.Returns(ApplicationConfiguration.Default);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services?.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaTheory]
    [InlineData(true, "# my servers\nb ssh-ed25519 " + KeyBlob + "\n")]
    [InlineData(false, "# my servers\na ssh-ed25519 " + KeyBlob + "\nb ssh-ed25519 " + KeyBlob + "\n")]
    public async Task KnownHosts_RemoveHost_IsOnlySavedWhenConfirmed(bool save, string expected)
    {
        var path = await WriteAsync("known_hosts", $"# my servers\na ssh-ed25519 {KeyBlob}\nb ssh-ed25519 {KeyBlob}\n");
        var window = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        window.ViewModel!.KnownHostsLocal.Single(host => host.Host == "a").KeysDeletionSwitch();
        _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(true);

        await SubmitAsync(window, save);

        window.IsVisible.ShouldBeFalse();
        (await File.ReadAllTextAsync(path, Token)).ShouldBe(expected);
    }

    [AvaloniaFact]
    public async Task KnownHosts_Search_FindsAlsoHashedHostsAndKeepsMarkedOnes()
    {
        var salt = new byte[20];
        var hash = HMACSHA1.HashData(salt, "hidden.example.com"u8);
        var hashed = $"|1|{Convert.ToBase64String(salt)}|{Convert.ToBase64String(hash)}";
        var path = await WriteAsync("known_hosts", $"web.example.com ssh-ed25519 {KeyBlob}\n{hashed} ssh-ed25519 {KeyBlob}\n");
        var window = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        var viewModel = window.ViewModel!;
        var search = window.GetControl<TextBox>("SearchTextBox");
        viewModel.KnownHostsLocal.Single(host => host.Host == "web.example.com").KeysDeletionSwitch();

        search.Text = "WEB";
        viewModel.KnownHostsLocal.ShouldHaveSingleItem().Host.ShouldBe("web.example.com");
        search.Text = "hidden.example.com";
        viewModel.KnownHostsLocal.ShouldHaveSingleItem().Host.ShouldBe(hashed);
        search.Text = "other";
        viewModel.KnownHostsLocal.ShouldBeEmpty();
        await SubmitAsync(window, true);

        (await File.ReadAllTextAsync(path, Token)).ShouldBe($"{hashed} ssh-ed25519 {KeyBlob}\n");
    }

    [AvaloniaFact]
    public async Task WindowSize_ChangedByTheUser_IsUsedForTheNextWindow()
    {
        var settings = new ApplicationConfiguration
        {
            LookupPaths = [], PreferredTheme = ApplicationConfiguration.Default.PreferredTheme, LogLevel = ApplicationConfiguration.Default.LogLevel,
            FontSize = 14, LoggerConfiguration = ApplicationConfiguration.Default.LoggerConfiguration, GitHosts = []
        };
        _configuration.Current.Returns(settings);
        _configuration.ExecuteConfigurationUpdateAsync(Arg.Do<Action<ApplicationConfiguration>>(update => update(settings)), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var window = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        window.Close();
        settings.WindowSizes.ShouldBeEmpty();

        window = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        window.Width = 900;
        window.Height = 500;
        Dispatcher.UIThread.RunJobs();
        window.Close();

        window = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        window.ClientSize.ShouldBe(new Size(900, 500));
        window.Close();
        settings.WindowSizes.ShouldHaveSingleItem().Value.ShouldBe(new WindowSize(900, 500));
    }

    [AvaloniaFact]
    public async Task UnsavedChanges_WindowIsClosed_AreOnlyDiscardedAfterAQuestion()
    {
        await WriteAsync("known_hosts", $"a ssh-ed25519 {KeyBlob}\n");
        await WriteAsync("authorized_keys", $"ssh-ed25519 {KeyBlob}\n");
        await WriteAsync("config", "Host a\n");
        var knownHosts = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        knownHosts.ViewModel!.KnownHostsLocal[0].KeysDeletionSwitch();
        await CheckAsync(knownHosts);
        var authorizedKeys = await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>();
        authorizedKeys.ViewModel!.AuthorizedKeysFileLocal.AuthorizedKeys[0].MarkedForDeletion = true;
        await CheckAsync(authorizedKeys);
        var config = await ShowAsync<EditSshConfigWindow, EditSshConfigViewModel>();
        config.ViewModel!.Document.Text = "Host b\n";
        await CheckAsync(config);
        return;

        async Task CheckAsync(Window window)
        {
            _messageBoxes.ClearReceivedCalls();
            var answer = new TaskCompletionSource<bool>();
            _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(_ => answer.Task);
            window.Close();
            window.Close(); // For example a second click while the question is open.
            window.IsVisible.ShouldBeTrue();
            await _messageBoxes.Received(1).ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>());
            answer.SetResult(false);
            Dispatcher.UIThread.RunJobs();
            window.IsVisible.ShouldBeTrue();

            _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            window.IsVisible.ShouldBeFalse();
        }
    }

    [AvaloniaFact]
    public async Task KnownHosts_ManyHosts_CreatesVisibleHostsOnlyAndKeepsTheirState()
    {
        await WriteAsync("known_hosts", string.Concat(Enumerable.Range(0, 300).Select(i => $"host{i:000} ssh-ed25519 {KeyBlob}\n")));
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
        var path = await WriteAsync("authorized_keys", $"# admins\nssh-ed25519 {KeyBlob}\nno-pty ssh-ed25519 {KeyBlob} other key\n");
        var window = await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>();
        window.ViewModel!.AuthorizedKeysFileLocal.AuthorizedKeys[0].MarkedForDeletion = true;

        await SubmitAsync(window, true);

        window.IsVisible.ShouldBeFalse();
        (await File.ReadAllTextAsync(path, Token)).ShouldBe($"# admins\nno-pty ssh-ed25519 {KeyBlob} other key\n");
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
        await WriteAsync("known_hosts", $"a ssh-ed25519 {KeyBlob}\n");
        var files = Substitute.For<ITextConfigFileService>();
        files.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns($"a ssh-ed25519 {KeyBlob}\n");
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
        await WriteAsync("config", "Host web\n  HostName %h.example.com\n  User deploy\n  Port 2222\nHost nas *.lan\nHost printer\nHost * !printer\n  User all\n");

        var window = await ShowAsync<ConnectToServerWindow, ConnectToServerViewModel>();

        window.ViewModel!.SshHostSettings.Select(host => (host.HostName, host.User, host.Port))
            .ShouldBe([("web.example.com", "deploy", 2222), ("nas", "all", null), ("printer", Environment.UserName, null)]);
    }

    [AvaloniaFact]
    public async Task KeyComboBoxes_WithLockedKeyFirst_ShowTheKey()
    {
        var authorizedKeys = await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>(withLockedKey: true);
        authorizedKeys.ViewModel!.SelectedKey!.NeedsPassword.ShouldBeTrue();
        authorizedKeys.ViewModel.SelectedKey.ToString().ShouldBe("id_locked");
        authorizedKeys.ViewModel.AddButtonEnabled.ShouldBeFalse(); // No server is connected.
        authorizedKeys.Close();

        var connect = await ShowAsync<ConnectToServerWindow, ConnectToServerViewModel>(withLockedKey: true);
        connect.ViewModel!.AuthWithPublicKey = true;
        Dispatcher.UIThread.RunJobs();
        connect.IsVisible.ShouldBeTrue();
        connect.Close();
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_LockedKey_CanBeAddedAfterUnlocking()
    {
        var window = await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>(withLockedKey: true);
        var remote = AuthorizedKeysFile.Parse(string.Empty);
        window.ViewModel!.AuthorizedKeysFileRemote = remote;
        window.ViewModel.AddButtonEnabled.ShouldBeFalse();
        window.Close();

        (await _services!.GetRequiredService<SshKeyManager>().SshKeys.ShouldHaveSingleItem()
            .SetPasswordAsync("secret"u8.ToArray())).ShouldBeTrue();
        window = await _services!.ResolveViewAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>(token: Token);
        window.Show();
        window.ViewModel!.AuthorizedKeysFileRemote = remote;
        window.ViewModel.AddButtonEnabled.ShouldBeTrue();

        window.ViewModel.AddKeyCommand.Execute(window.ViewModel.SelectedKey!).Subscribe();

        var publicKey = (await File.ReadAllTextAsync(Path.Combine(_home.FullName, "id_locked.pub"), Token)).Trim();
        remote.ApplyTo(string.Empty).ShouldBe($"{publicKey}\n");
        window.ViewModel.AddButtonEnabled.ShouldBeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public async Task MainWindow_LockedKey_ShowsFingerprintButExportsNothing()
    {
        var window = await ShowAsync<MainWindow, MainWindowViewModel>(withLockedKey: true);
        var key = window.ViewModel!.SshKeyManager.SshKeys.ShouldHaveSingleItem();
        key.Fingerprint.ShouldNotBeEmpty();
        bool IsEnabled(string name) => window.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == name).IsEffectivelyEnabled;

        window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text)
            .Intersect(["id_locked", key.Fingerprint]).Count().ShouldBe(2);
        IsEnabled(StringsAndTexts.MainWindowPublicKey).ShouldBeFalse();
        IsEnabled(StringsAndTexts.MainWindowDataGridControlsExportPrivateKeyToolTipText).ShouldBeFalse();
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Export_Copy_MarksOnlyThePrivateKeyAsConfidential(bool privateKey)
    {
        var window = await ShowAsync<MainWindow, MainWindowViewModel>(withLockedKey: true);
        var viewModel = window.ViewModel!;
        var key = viewModel.SshKeyManager.SshKeys.ShouldHaveSingleItem();
        (await key.SetPasswordAsync("secret"u8.ToArray())).ShouldBeTrue();
        ExportWindow? export = null;
        _services!.GetRequiredService<IDialogHost>().ShowDialog(Arg.Do<ExportWindow>(dialog => export = dialog)).Returns(Task.CompletedTask);

        ((ICommand)(privateKey ? viewModel.ShowPrivateKeyExportWindowCommand : viewModel.ShowPublicKeyExportWindowCommand)).Execute(key);
        await WaitAsync(() => export is not null);
        export!.Show();
        var clipboard = export.Clipboard!;
        await SubmitAsync(export, true);

        (await clipboard.TryGetTextAsync())!.ShouldStartWith(privateKey ? "-----BEGIN OPENSSH PRIVATE KEY-----" : "ssh-ed25519 ");
        (await clipboard.TryGetValueAsync(ConfidentialClipboardExtensions.ConfidentialFormat) is not null).ShouldBe(privateKey);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Connect_WithoutPassword_StaysOpenAndShowsTheReason_EscapeCloses()
    {
        var window = await ShowAsync<ConnectToServerWindow, ConnectToServerViewModel>();
        window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "HostNameTextBox").Focus();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await WaitAsync(() => window.ViewModel!.ErrorMessage == StringsAndTexts.ConnectToServerValidationError);
        window.IsVisible.ShouldBeTrue();

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await WaitAsync(() => !window.IsVisible);
        window.IsVisible.ShouldBeFalse();
    }

    [AvaloniaTheory]
    [InlineData(Key.Enter, PhysicalKey.Enter)]
    [InlineData(Key.Escape, PhysicalKey.Escape)]
    public async Task Editor_WithUnsavedChange_IgnoresEnterAndEscape(Key key, PhysicalKey physicalKey)
    {
        var content = $"ssh-ed25519 {KeyBlob} admin\n";
        var path = await WriteAsync("authorized_keys", content);
        var window = await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>();
        window.ViewModel!.AuthorizedKeysFileLocal.AuthorizedKeys[0].MarkedForDeletion = true;

        window.KeyPress(key, RawInputModifiers.None, physicalKey, null);
        Dispatcher.UIThread.RunJobs();

        window.IsVisible.ShouldBeTrue();
        (await File.ReadAllTextAsync(path, Token)).ShouldBe(content);
        window.Close();
    }

    [AvaloniaFact]
    public async Task IconButtonsAndFields_HaveANameForScreenReaders()
    {
        await WriteAsync("authorized_keys", $"ssh-ed25519 {KeyBlob} admin\n");

        await WriteAsync("known_hosts", $"a ssh-ed25519 {KeyBlob}\n");
        var knownHosts = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        knownHosts.ViewModel!.KnownHostsLocal[0].IsExpanded = true;
        Dispatcher.UIThread.RunJobs();
        ControlsWithoutName(knownHosts).ShouldBeEmpty();
        ControlsWithoutName(await ShowAsync<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>()).ShouldBeEmpty();
        ControlsWithoutName(await ShowAsync<EditSshConfigWindow, EditSshConfigViewModel>()).ShouldBeEmpty();
        ControlsWithoutName(await ShowAsync<ConnectToServerWindow, ConnectToServerViewModel>()).ShouldBeEmpty();
        ControlsWithoutName(await ShowAsync<MainWindow, MainWindowViewModel>(withLockedKey: true)).ShouldBeEmpty();
        var settings = await ShowAsync<ApplicationSettingsWindow, ApplicationSettingsViewModel>();
        settings.ViewModel!.AddGitHostCommand.Execute().Subscribe();
        Dispatcher.UIThread.RunJobs();
        settings.GetVisualDescendants().OfType<TextBox>().ShouldContain(box => box.Name == "GitHostNameTextBox");
        ControlsWithoutName(settings).ShouldBeEmpty();
    }

    /// <summary>Without a name, a screen reader reads <c>ToString()</c> of the object behind an entry, for example "SshHostSettings { Patterns = ...".</summary>
    [AvaloniaFact]
    public async Task ListEntries_AreReadWithTheirNameByScreenReaders()
    {
        await WriteAsync("config", "Host web\n  HostName web.example.com\n  User deploy\nHost nas\n  User admin\n");
        await WriteAsync("known_hosts", $"web.example.com ssh-ed25519 {KeyBlob}\n");

        var connect = await ShowAsync<ConnectToServerWindow, ConnectToServerViewModel>();
        var hosts = connect.GetControl<ComboBox>("SelectConnectionFromConfig");
        connect.ViewModel!.SelectedHostSettings = connect.ViewModel.SshHostSettings[1];
        ControlAutomationPeer.CreatePeerForElement(hosts).GetProvider<IValueProvider>()!.Value.ShouldBe("admin@nas");
        hosts.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        Enumerable.Range(0, 2).Select(index => ControlAutomationPeer.CreatePeerForElement(hosts.ContainerFromIndex(index)!).GetName())
            .ShouldBe(["deploy@web.example.com", "admin@nas"]);
        connect.Close();

        var knownHosts = await ShowAsync<EditKnownHostsWindow, EditKnownHostsWindowViewModel>();
        knownHosts.GetVisualDescendants().OfType<ToggleButton>().Where(button => button.Name == "ExpanderHeader")
            .Select(button => ControlAutomationPeer.CreatePeerForElement(button).GetName()).ShouldBe(["web.example.com"]);
        knownHosts.Close();
    }

    [AvaloniaFact]
    public async Task MainWindow_OptionsMenu_OpensWithTheKeyboard()
    {
        var window = await ShowAsync<MainWindow, MainWindowViewModel>();
        var options = window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "OptionsButton");
        options.Focus(NavigationMethod.Tab).ShouldBeTrue();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        options.Flyout!.IsOpen.ShouldBeTrue();
        var items = options.Flyout.ShouldBeOfType<MenuFlyout>().Items.OfType<MenuItem>().ToArray();
        var viewModel = window.ViewModel!;
        items.Single(item => item.Name == "CreateBackupMenuItem").Command.ShouldBeSameAs(viewModel.CreateBackupCommand);
        items.Single(item => item.Name == "RestoreBackupMenuItem").Command.ShouldBeSameAs(viewModel.PickBackupToRestoreCommand);
        window.Close();
    }

    /// <summary>Controls that belong to the template of another control are covered by the name of that control.</summary>
    private static string[] ControlsWithoutName(Window window)
    {
        var controls = window.GetVisualDescendants().OfType<Control>()
            .Where(control => control is Button or TextBox or ComboBox or NumericUpDown && control.TemplatedParent is null)
            .Where(control => control is not ContentControl { Content: string or Label })
            .ToArray();
        controls.ShouldNotBeEmpty();
        var unnamed = controls.Where(control => string.IsNullOrEmpty(AutomationProperties.GetName(control)))
            .Select(control => $"{window.GetType().Name}: {control.GetType().Name} {control.Name} {control.Bounds}").ToArray();
        window.Close();
        return unnamed;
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
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(_messageBoxes);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddSshConfig(Path.Combine(_home.FullName, ".ssh", "config"), true, false).Build());
        services.AddSingleton(_configuration);
        services.AddSingleton(new LoggingLevelSwitch());
        services.AddSingleton(Substitute.For<IDialogHost>());
        services.AddSingleton(Substitute.For<IGitConfigService>());
        services.AddSingleton(Substitute.For<ISshdConfigService>());
        services.AddSingleton(Substitute.For<ISmartcardService>());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton(Substitute.For<IKnownHostKeyStore>());
        services.AddSingleton(Substitute.For<IHostKeyTrustPrompt>());
        services.AddSingleton(Substitute.For<IServerKeyStore>());
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton(Substitute.For<ISshAgentService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<SshConfigHosts>();
        services.AddSingleton<SshKeyManager>();
        services.AddSingleton<ISshBackupService, SshBackupService>();
        services.AddTransient<SshKeyFile>();
        if (files is null) services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
        else services.AddSingleton(files);
        services.RegisterViewWithViewModel<TView, TViewModel>();
        services.RegisterViewWithViewModel<ExportWindow, ExportWindowViewModel>();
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
        await WaitAsync(isDone ?? (() => !window.IsVisible));
    }

    private static async Task WaitAsync(Func<bool> isDone)
    {
        for (var i = 0; i < 400 && !isDone(); i++)
        {
            await Task.Delay(25, Token);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
