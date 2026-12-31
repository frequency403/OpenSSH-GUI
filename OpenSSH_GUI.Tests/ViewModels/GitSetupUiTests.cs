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
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.SshConfig.Extensions;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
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
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddSshConfig(SshPath("config"), true, false).Build());
        services.AddSingleton(Substitute.For<IMutableConfiguration<ApplicationConfiguration>>());
        services.AddSingleton(messageBoxes);
        services.AddSingleton(dialogHost);
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton(Substitute.For<IKnownHostKeyStore>());
        services.AddSingleton(Substitute.For<IHostKeyTrustPrompt>());
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
        services.AddSingleton<IGitConfigService, GitConfigService>();
        services.AddSingleton(Substitute.For<ISshdConfigService>());
        services.AddSingleton<SshKeyManager>();
        services.AddSingleton<ISshBackupService, SshBackupService>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<MainWindow, MainWindowViewModel>();
        services.RegisterViewWithViewModel<EditSshConfigWindow, EditSshConfigViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string GitConfigPath => Path.Combine(_home.FullName, "gitconfig");

    public void Dispose()
    {
        _services.Dispose();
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

        await AddHostAsync(window, home, GitHost.GitHub);
        await AddHostAsync(window, work, GitHost.GitHub);
        await AddHostAsync(window, home, GitHost.GitHub);
        await AddHostAsync(window, home, GitHost.GitLab);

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
        Execute(OpenMenu(window, key).Items.OfType<MenuItem>().Last());
        await WaitAsync(() => _messages.Count == 1);
        _messages[0].ShouldContain("OLD2");
        _messages[0].ShouldContain("commit.gpgsign = true");
        (await File.ReadAllTextAsync(GitConfigPath, Token)).ShouldBe(original);

        _answer = MessageBoxResult.Yes;
        Execute(OpenMenu(window, key).Items.OfType<MenuItem>().Last());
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
        Execute(OpenMenu(window, key).Items.OfType<MenuItem>().Last());
        await WaitAsync(() => _messages.Count == 4);
        _messages[3].ShouldBe(_messages[2]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Menu_PuttyKey_OffersOnlyWhatWorksWithIt()
    {
        var key = await CreateKeyAsync("id_putty.ppk", SshKeyFormat.PuTTYv3);
        var menu = OpenMenu(await ShowAsync(), key);

        foreach (var (host, name) in new[] { (GitHost.GitHub, "GitHub"), (GitHost.GitLab, "GitLab") })
        {
            var items = HostMenu(menu, host).Items.OfType<MenuItem>().ToArray();
            HostMenu(menu, host).Header.ShouldBe(name);
            items.ShouldAllBe(item => new GitHostKey(host, key).Equals(item.CommandParameter));
            items.Select(item => item.IsEffectivelyEnabled).ShouldBe([true, false, true]);
        }

        menu.Items.OfType<MenuItem>().Last().IsEffectivelyEnabled.ShouldBeFalse();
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
        var menu = button.Flyout.ShouldBeOfType<MenuFlyout>();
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
