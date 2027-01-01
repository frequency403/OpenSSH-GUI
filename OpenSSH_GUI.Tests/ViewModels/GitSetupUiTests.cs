using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.SshConfig.Extensions;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Serilog.Core;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Uses the Git menu of a key in the main window with the installed <c>git</c>.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class GitSetupUiTests : IDisposable
{
    private const string GitConfigVariable = "GIT_CONFIG_GLOBAL";
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private static readonly GitHost GitHub = ApplicationConfiguration.Default.GitHosts[0];
    private static readonly GitHost GitLab = ApplicationConfiguration.Default.GitHosts[1];
    private readonly IHost _configuration;
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly List<string> _messages = [];
    private readonly string? _originalGitConfig = Environment.GetEnvironmentVariable(GitConfigVariable);
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ServiceProvider _services;
    private MessageBoxResult _answer;
    private Window? _dialog;

    public GitSetupUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        Environment.SetEnvironmentVariable(GitConfigVariable, GitConfigPath);
        Directory.CreateDirectory(SshPath());
        var messageBoxes = Substitute.For<IMessageBoxProvider>();
        messageBoxes.ShowMessageBoxAsync(Arg.Any<string>(), Arg.Do<string>(_messages.Add), Arg.Any<MessageBoxButtons>(), Arg.Any<MaterialIconKind>())
            .Returns(_ => _answer);
        var dialogHost = Substitute.For<IDialogHost>();
        dialogHost.ShowDialog(Arg.Do<EditSshConfigWindow>(window => _dialog = window)).Returns(Task.CompletedTask);
        dialogHost.ShowDialog(Arg.Do<ApplicationSettingsWindow>(window => _dialog = window)).Returns(Task.CompletedTask);
        ApplicationConfiguration.LoadOrRepair(SettingsPath);
        _configuration = new HostBuilder().AddMutableConfiguration(SettingsPath, SourceGenerationContext.Default.ApplicationConfiguration).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddSshConfig(SshPath("config"), true, false).Build());
        services.AddSingleton(Configuration);
        services.AddSingleton(new LoggingLevelSwitch());
        services.AddSingleton(messageBoxes);
        services.AddSingleton(dialogHost);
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
        services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
        services.AddSingleton<IGitConfigService, GitConfigService>();
        services.AddSingleton(Substitute.For<ISshdConfigService>());
        services.AddSingleton(Substitute.For<ISmartcardService>());
        services.AddSingleton<SshKeyManager>();
        services.AddSingleton<ISshBackupService, SshBackupService>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<MainWindow, MainWindowViewModel>();
        services.RegisterViewWithViewModel<EditSshConfigWindow, EditSshConfigViewModel>();
        services.RegisterViewWithViewModel<ApplicationSettingsWindow, ApplicationSettingsViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private IMutableConfiguration<ApplicationConfiguration> Configuration => _configuration.Services.GetRequiredService<IMutableConfiguration<ApplicationConfiguration>>();
    private string SettingsPath => Path.Combine(_home.FullName, "settings", "settings.json");
    private string GitConfigPath => Path.Combine(_home.FullName, "gitconfig");

    public void Dispose()
    {
        _services.Dispose();
        _configuration.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        Environment.SetEnvironmentVariable(GitConfigVariable, _originalGitConfig);
        // Git writes its objects write-protected, and Windows does not delete such files.
        foreach (var file in _home.EnumerateFiles("*", SearchOption.AllDirectories)) file.IsReadOnly = false;
        _home.Delete(true);
    }

    [AvaloniaFact]
    public async Task AddHost_SeveralAccounts_GetAnAliasEachAndNoDuplicate()
    {
        await File.WriteAllTextAsync(SshPath("config"), "Host *\n  User x\n", Token);
        var home = await CreateKeyAsync("id_home");
        var work = await CreateKeyAsync("id_work");
        var window = await ShowAsync();

        await AddHostAsync(window, home, GitHub);
        await AddHostAsync(window, work, GitHub);
        await AddHostAsync(window, home, GitHub);
        await AddHostAsync(window, home, GitLab);

        (await File.ReadAllTextAsync(SshPath("config"), Token)).ShouldBe(
            """
            Host github.com
                HostName github.com
                User git
                IdentityFile ~/.ssh/id_home
                IdentitiesOnly yes

            Host github.com-id_work
                HostName github.com
                User git
                IdentityFile ~/.ssh/id_work
                IdentitiesOnly yes

            Host gitlab.com
                HostName gitlab.com
                User git
                IdentityFile ~/.ssh/id_home
                IdentitiesOnly yes

            Host *
              User x

            """.ReplaceLineEndings("\n"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task SignCommits_OnlyAfterTheConfirmation_AndGitSigns()
    {
        const string original = "[user]\n\tname = Test\n\temail = test@example.com\n\tsigningkey = OLD1\n\tsigningkey = OLD2\n";
        await File.WriteAllTextAsync(GitConfigPath, original, Token);
        var key = await CreateKeyAsync("id_sign");
        var window = await ShowAsync();

        _answer = MessageBoxResult.No;
        Execute(SignItem(OpenMenu(window, key)));
        await WaitAsync(() => _messages.Count == 1);
        _messages[0].ShouldContain("OLD2");
        _messages[0].ShouldContain("commit.gpgsign = true");
        (await File.ReadAllTextAsync(GitConfigPath, Token)).ShouldBe(original);

        _answer = MessageBoxResult.Yes;
        Execute(SignItem(OpenMenu(window, key)));
        await WaitAsync(() => _messages.Count == 3);
        _messages[2].ShouldBe(string.Format(StringsAndTexts.MainWindowGitSignDone, "id_sign"));

        var repository = _home.CreateSubdirectory("repository").FullName;
        await GitAsync(repository, "init");
        await GitAsync(repository, "commit", "--allow-empty", "-m", "signed");
        (await GitAsync(repository, "cat-file", "commit", "HEAD")).ShouldContain("-----BEGIN SSH SIGNATURE-----");
        var signers = Path.Combine(_home.FullName, "signers");
        await File.WriteAllTextAsync(signers, $"test@example.com {await File.ReadAllTextAsync(SshPath("id_sign.pub"), Token)}", Token);
        await GitAsync(repository, "-c", $"gpg.ssh.allowedSignersFile={signers}", "verify-commit", "HEAD");

        // Everything is set up already, so there is nothing to confirm.
        Execute(SignItem(OpenMenu(window, key)));
        await WaitAsync(() => _messages.Count == 4);
        _messages[3].ShouldBe(_messages[2]);
        window.Close();
    }

    /// <summary>The user of a Flatpak runs the commands in a terminal. The shell must not change the path.</summary>
    [AvaloniaFact]
    public async Task SigningCommands_RunInAShell_SetTheKey()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The commands are for the shell of a Linux system.");
        const string name = "it's my $HOME key";
        var key = await CreateKeyAsync(name);
        var commands = _services.GetRequiredService<IGitConfigService>().GetSigningCommands(key);

        var result = await Process.RunAndCaptureTextAsync(
            new ProcessStartInfo("sh", ["-ec", commands]) { RedirectStandardError = true, RedirectStandardOutput = true }, Token);

        result.ExitStatus.ExitCode.ShouldBe(0, result.StandardError);
        (await _services.GetRequiredService<IGitConfigService>().GetSigningChangesAsync(key, Token)).ShouldBeEmpty();
        (await GitAsync(_home.FullName, "config", "--global", "--get", "user.signingkey")).TrimEnd('\n').ShouldBe(SshPath($"{name}.pub"));
    }

    [AvaloniaFact]
    public async Task Menu_PuttyKey_OffersOnlyWhatWorksWithIt()
    {
        var key = await CreateKeyAsync("id_putty.ppk", SshKeyFormat.PuTTYv3);
        var menu = OpenMenu(await ShowAsync(), key);

        foreach (var (host, name) in new[] { (GitHub, "GitHub"), (GitLab, "GitLab") })
        {
            var items = HostMenu(menu, host).Items.OfType<MenuItem>().ToArray();
            HostMenu(menu, host).Header.ShouldBe(name);
            items.ShouldAllBe(item => new GitHostKey(host, key).Equals(item.CommandParameter));
            items.Select(item => item.IsEffectivelyEnabled).ShouldBe([true, false, true]);
        }

        SignItem(menu).IsEffectivelyEnabled.ShouldBeFalse();
    }

    /// <summary>From the settings to the menu and the SSH config, for a server of a company with an SSH port of its own.</summary>
    [AvaloniaFact]
    public async Task ManageHosts_OwnServer_IsInTheMenuAndKeepsItsPort()
    {
        await File.WriteAllTextAsync(SshPath("config"), string.Empty, Token);
        var key = await CreateKeyAsync("id_work");
        var window = await ShowAsync();
        var settings = await OpenSettingsAsync(window, key);
        var viewModel = settings.ViewModel!;

        viewModel.AddGitHostCommand.Execute().Subscribe();
        var form = viewModel.GitHostForm.ShouldNotBeNull();
        form.Provider = GitProvider.Find("GitLab");
        form.WebAddress = "git.example.com/gitlab";
        form.KeyPage.ShouldBe("https://git.example.com/gitlab/-/user_settings/ssh_keys");
        form.HostName = "ssh.example.com";
        form.Port = 2222;
        form.Name = "github";
        viewModel.SubmitGitHostCommand.Execute(true).Subscribe();
        form.ErrorText.ShouldBe(string.Format(StringsAndTexts.ApplicationSettingsGitHostNameExists, "github"));
        form.Name = "Work";
        form.WebAddress = "https://git.example.com";
        form.HostName.ShouldBe("ssh.example.com");
        viewModel.SubmitGitHostCommand.Execute(true).Subscribe();
        await WaitAsync(() => Configuration.Current.GitHosts.Length == 3);
        viewModel.GitHostForm.ShouldBeNull();

        var host = new GitHost("Work", "ssh.example.com", new Uri("https://git.example.com/-/user_settings/ssh_keys"), "GitLab", Port: 2222);
        Configuration.Current.GitHosts[2].ShouldBe(host);
        await AddHostAsync(window, key, host);
        (await File.ReadAllTextAsync(SshPath("config"), Token)).ReplaceLineEndings("\n").ShouldBe(
            """
            Host ssh.example.com
                HostName ssh.example.com
                User git
                Port 2222
                IdentityFile ~/.ssh/id_work
                IdentitiesOnly yes

            """.ReplaceLineEndings("\n"));

        viewModel.EditGitHostCommand.Execute(host).Subscribe();
        viewModel.GitHostForm!.WebAddress.ShouldBe("https://git.example.com");
        viewModel.GitHostForm.User = "forge";
        viewModel.SubmitGitHostCommand.Execute(true).Subscribe();
        await WaitAsync(() => Configuration.Current.GitHosts[2].User == "forge");
        Configuration.Current.GitHosts[2].ShouldBe(host with { User = "forge" });
        settings.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task ManageHosts_WithoutHosts_TheMenuStillOpensTheSettings()
    {
        var key = await CreateKeyAsync("id_home");
        var window = await ShowAsync();
        var settings = await OpenSettingsAsync(window, key);
        foreach (var host in new[] { GitHub, GitLab }) settings.ViewModel!.RemoveGitHostCommand.Execute(host).Subscribe();
        await WaitAsync(() => Configuration.Current.GitHosts is { Length: 0 });

        ApplicationConfiguration.LoadOrRepair(SettingsPath).GitHosts.ShouldBeEmpty();
        OpenMenu(window, key).Items.OfType<MenuItem>().Select(item => item.Header)
            .ShouldBe([StringsAndTexts.MainWindowGitSignCommits, StringsAndTexts.MainWindowGitManageHosts]);
        settings.Close();
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(14)]
    [InlineData(24)]
    public async Task ManageHosts_SmallWindow_ShowsTheListAndThenTheInput(double fontSize)
    {
        var window = await ShowAsync();
        var settings = await OpenSettingsAsync(window, await CreateKeyAsync("id_home"));
        settings.FontSize = fontSize;
        (settings.Width, settings.Height) = (settings.MinWidth, settings.MinHeight);
        Dispatcher.UIThread.RunJobs();
        IsInView("AddGitHostButton").ShouldBeTrue();

        settings.ViewModel!.AddGitHostCommand.Execute().Subscribe();
        Dispatcher.UIThread.RunJobs();
        IsInView("GitHostSubmitButtons").ShouldBeTrue();
        settings.Close();
        window.Close();

        bool IsInView(string name)
        {
            var control = settings.GetVisualDescendants().OfType<Control>().Single(control => control.Name == name);
            var bounds = new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(settings)!.Value);
            return new Rect(settings.ClientSize).Contains(bounds);
        }
    }

    [AvaloniaFact]
    public async Task Settings_ClickOnATheme_IsAppliedAndSaved()
    {
        var application = Application.Current!;
        var original = application.RequestedThemeVariant;
        var window = await ShowAsync();
        var settings = await OpenSettingsAsync(window, await CreateKeyAsync("id_home"));
        var list = settings.FindControl<ListBox>("ThemeList")!;

        var item = list.ContainerFromItem(ThemeVariant.Light)!;
        var position = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), settings)!.Value;
        settings.MouseMove(position);
        settings.MouseDown(position, MouseButton.Left);
        settings.MouseUp(position, MouseButton.Left);
        await WaitAsync(() => Configuration.Current.PreferredTheme == ThemeVariant.Light);

        application.RequestedThemeVariant.ShouldBe(Avalonia.Styling.ThemeVariant.Light);
        application.RequestedThemeVariant = original;
        settings.Close();
        window.Close();
    }

    private static MenuItem SignItem(MenuFlyout menu) =>
        menu.Items.OfType<MenuItem>().Single(item => StringsAndTexts.MainWindowGitSignCommits.Equals(item.Header));

    private async Task<ApplicationSettingsWindow> OpenSettingsAsync(MainWindow window, SshKeyFile key)
    {
        _dialog = null;
        Execute(OpenMenu(window, key).Items.OfType<MenuItem>().Last());
        await WaitAsync(() => _dialog is not null);
        var settings = _dialog.ShouldBeOfType<ApplicationSettingsWindow>();
        settings.Show();
        Dispatcher.UIThread.RunJobs();
        return settings;
    }

    private string SshPath(params string[] parts) => Path.Combine([_home.FullName, ".ssh", ..parts]);

    private async Task<SshKeyFile> CreateKeyAsync(string name, SshKeyFormat format = SshKeyFormat.OpenSSH)
    {
        var manager = _services.GetRequiredService<SshKeyManager>();
        (await manager.GenerateNewKey(SshPath(name), new SshKeyGenerateInfo(SshKeyType.ED25519) { KeyFormat = format })).ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        return manager.SshKeys.Single(key => key.AbsoluteFilePath == SshPath(name));
    }

    private async Task<MainWindow> ShowAsync()
    {
        var window = await _services.ResolveViewAsync<MainWindow, MainWindowViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static MenuFlyout OpenMenu(MainWindow window, SshKeyFile key)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "GitButton" && ReferenceEquals(button.DataContext, key));
        var menu = button.Flyout.ShouldBeAssignableTo<MenuFlyout>()!;
        menu.Hide();
        Dispatcher.UIThread.RunJobs();
        button.Focus(NavigationMethod.Tab).ShouldBeTrue();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        menu.IsOpen.ShouldBeTrue();
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => item.Items.Count > 0))
        {
            item.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
        }

        return menu;
    }

    private static MenuItem HostMenu(MenuFlyout menu, GitHost host) =>
        menu.Items.OfType<MenuItem>().Single(item => host.Name.Equals(item.Header));

    private static void Execute(MenuItem item)
    {
        item.IsEffectivelyEnabled.ShouldBeTrue();
        item.Command.ShouldNotBeNull().Execute(item.CommandParameter);
    }

    private async Task AddHostAsync(MainWindow window, SshKeyFile key, GitHost host)
    {
        _dialog = null;
        Execute(HostMenu(OpenMenu(window, key), host).Items.OfType<MenuItem>().ElementAt(1));
        await WaitAsync(() => _dialog is not null);
        var editor = _dialog.ShouldBeOfType<EditSshConfigWindow>();
        editor.ViewModel!.ErrorText.ShouldBeEmpty();
        editor.Show();
        editor.ViewModel.BooleanSubmitCommand.Execute(true).Subscribe();
        await WaitAsync(() => !editor.IsVisible);
    }

    private static async Task<string> GitAsync(string directory, params string[] arguments)
    {
        var result = await Process.RunAndCaptureTextAsync(
            new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = directory,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            }, Token);
        result.ExitStatus.ExitCode.ShouldBe(0, result.StandardError);
        return result.StandardOutput;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 1200 && !condition(); i++)
        {
            await Task.Delay(25, Token);
            Dispatcher.UIThread.RunJobs();
        }

        condition().ShouldBeTrue();
    }
}
