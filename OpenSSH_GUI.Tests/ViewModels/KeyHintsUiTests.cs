using System.Diagnostics;
using System.Security.Authentication;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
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
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Dialogs.Views;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Checks the hints in the key list of the main window, the correction of the file permissions and the lock.</summary>
[Trait("Category", "UI")]
public sealed class KeyHintsUiTests : IDisposable
{
    private readonly IMutableConfiguration<ApplicationConfiguration> _configuration = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly IDirectoryCrawler _crawler = Substitute.For<IDirectoryCrawler>();
    private readonly IFileOwnershipService _ownership = Substitute.For<IFileOwnershipService>();
    private readonly IGitConfigService _git = Substitute.For<IGitConfigService>();
    private readonly ISshdConfigService _sshdConfig = Substitute.For<ISshdConfigService>();
    private readonly ISmartcardService _smartcards = Substitute.For<ISmartcardService>();
    private readonly List<string> _messages = [];
    private readonly ServiceProvider _services;
    private MessageBoxResult _answer = MessageBoxResult.Yes;

    public KeyHintsUiTests()
    {
        var messageBoxes = Substitute.For<IMessageBoxProvider>();
        messageBoxes.ShowMessageBoxAsync(Arg.Any<string>(), Arg.Do<string>(_messages.Add), Arg.Any<MessageBoxButtons>(), Arg.Any<MaterialIconKind>())
            .Returns(_ => _answer);
        messageBoxes.ShowRetryMessageBoxAsync(null!, null!, null!).ReturnsForAnyArgs(call => call.Arg<Func<Task<RetryResult>>>()());
        messageBoxes.ShowSecureInputAsync(Arg.Any<SecureInputParams>()).Returns(call => EnterPasswordAsync(call.Arg<SecureInputParams>()));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(messageBoxes);
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(Substitute.For<IHostKeyTrustPrompt>());
        services.AddSingleton(Substitute.For<IKnownHostKeyStore>());
        services.AddSingleton(Substitute.For<IDialogHost>());
        _configuration.Current.Returns(ApplicationConfiguration.Default);
        services.AddSingleton(_configuration);
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(_git);
        services.AddSingleton(_sshdConfig);
        services.AddSingleton(_smartcards);
        services.AddSingleton(_crawler);
        services.AddSingleton(_ownership);
        services.AddSingleton(Substitute.For<IServerKeyStore>());
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton(Substitute.For<ISshAgentService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<SshKeyManager>();
        services.AddSingleton<ISshBackupService, SshBackupService>();
        services.RegisterViewWithViewModel<MainWindow, MainWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    private string KeyPath => Path.Combine(_directory.FullName, "id_test");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services.Dispose();
        _directory.Delete(true);
    }

    [AvaloniaFact]
    public async Task RestrictPermissionsButton_LockedKeyFromTheSshConfig_ChangesTheFileAfterTheConfirmation()
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519) { Encryption = new SshKeyEncryptionAes256("secret") });
        AllowOthersToRead();
        var window = await ShowWindowAsync(SshKeyFileSource.FromConfig(KeyPath));
        var button = Find<Button>(window, "RestrictPermissionsButton");
        button.IsEffectivelyVisible.ShouldBeTrue();
        var row = button.FindAncestorOfType<DataGridRow>().ShouldNotBeNull();
        var highlight = new SolidColorBrush(Colors.Orange);
        window.Resources["WarningBackgroundBrush"] = highlight; // The application of the tests has no colors.
        row.Background.ShouldBe(highlight);

        _answer = MessageBoxResult.No;
        await PressAsync(window, button);
        _messages.ShouldBe([string.Format(StringsAndTexts.MainWindowRestrictPermissionsQuestion, "id_test")]);
        KeyFilePermissions.IsAccessibleByOthers(KeyPath).ShouldBeTrue();

        _answer = MessageBoxResult.Yes;
        await PressAsync(window, button);
        await WaitAsync(() => !button.IsEffectivelyVisible);
        KeyFilePermissions.IsAccessibleByOthers(KeyPath).ShouldBeFalse();
        row.Background.ShouldNotBe(highlight);
        _messages.Count.ShouldBe(2);
        await _ownership.DidNotReceiveWithAnyArgs().TakeOwnershipAsync(null!, Token);
        window.Close();
    }

    [AvaloniaFact]
    public async Task RestrictPermissionsButton_FileOfAnotherAccount_AsksBeforeTheElevation()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess, "Needs a normal account on Unix.");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("CI") is not null || Sudo("true") is 0, "Needs sudo without a password.");
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        AllowOthersToRead();
        Sudo("chown", "root", KeyPath).ShouldBe(0);
        _ownership.IsAvailable.Returns(true);
        _ownership.TakeOwnershipAsync(KeyPath, Arg.Any<CancellationToken>()).Returns(_ => Task.FromException(new AuthenticationException()), _ =>
        {
            Sudo("chown", Environment.UserName, KeyPath).ShouldBe(0);
            return Task.CompletedTask;
        });
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var button = Find<Button>(window, "RestrictPermissionsButton");

        await PressAsync(window, button);
        await WaitAsync(() => _messages.Count is 3);
        KeyFilePermissions.IsAccessibleByOthers(KeyPath).ShouldBeTrue();
        await PressAsync(window, button);
        await WaitAsync(() => !button.IsEffectivelyVisible);

        _messages.ShouldBe(
        [
            string.Format(StringsAndTexts.MainWindowRestrictPermissionsQuestion, "id_test"),
            string.Format(StringsAndTexts.MainWindowRestrictPermissionsElevationQuestion, "id_test"),
            StringsAndTexts.MainWindowRestrictPermissionsNotGranted,
            string.Format(StringsAndTexts.MainWindowRestrictPermissionsQuestion, "id_test"),
            string.Format(StringsAndTexts.MainWindowRestrictPermissionsElevationQuestion, "id_test")
        ]);
        KeyFilePermissions.IsAccessibleByOthers(KeyPath).ShouldBeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public async Task RestrictPermissionsButton_FileOfAnotherAccountInTheSandbox_DoesNotOfferTheElevation()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess, "Needs a normal account on Unix.");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("CI") is not null || Sudo("true") is 0, "Needs sudo without a password.");
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        AllowOthersToRead();
        Sudo("chown", "root", KeyPath).ShouldBe(0);
        _ownership.IsAvailable.Returns(false);
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));

        await PressAsync(window, Find<Button>(window, "RestrictPermissionsButton"));
        await WaitAsync(() => _messages.Count is 2);

        _messages[1].ShouldBe(string.Format(StringsAndTexts.MainWindowRestrictPermissionsFlatpak, "id_test"));
        await _ownership.DidNotReceiveWithAnyArgs().TakeOwnershipAsync(null!, Token);
        window.Close();
    }

    /// <summary>The settings can contain no Git host. Lines only separate visible entries.</summary>
    [AvaloniaTheory]
    [InlineData(true, "GitHub|GitLab|-|Sign|-|Manage")]
    [InlineData(false, "Sign|-|Manage")]
    public async Task GitMenu_SeparatesTheHostsFromTheOtherEntries(bool hasHosts, string expected)
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        if (!hasHosts) _configuration.Current.Returns(CreateConfigurationWithoutGitHosts());
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var button = Find<Button>(window, "GitButton");
        await WaitAsync(() => button.IsEffectivelyEnabled);

        Press(window, button);
        Dispatcher.UIThread.RunJobs();

        var visible = button.Flyout.ShouldBeAssignableTo<MenuFlyout>()!.Items.OfType<Control>().Where(item => item.IsVisible)
            .Select(item => item is MenuItem { Header: string header } ? header : "-");
        string.Join('|', visible).ShouldBe(
            expected.Replace("Sign", StringsAndTexts.MainWindowGitSignCommits).Replace("Manage", StringsAndTexts.MainWindowGitManageHosts));
        window.Close();
    }

    /// <summary>A Flatpak cannot start Git.</summary>
    [AvaloniaFact]
    public async Task SignCommits_GitCannotBeStarted_CopiesTheCommandsAndShowsThem()
    {
        const string commands = "git config --global gpg.format ssh";
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        _git.IsAvailable.Returns(false);
        _git.GetSigningCommands(Arg.Any<SshKeyFile>()).Returns(commands);
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var button = Find<Button>(window, "GitButton");
        await WaitAsync(() => button.IsEffectivelyEnabled);
        Press(window, button);
        Dispatcher.UIThread.RunJobs();

        var item = button.Flyout.ShouldBeAssignableTo<MenuFlyout>()!.Items.OfType<MenuItem>()
            .Single(item => StringsAndTexts.MainWindowGitSignCommits.Equals(item.Header));
        item.IsEffectivelyEnabled.ShouldBeTrue();
        item.Command.ShouldNotBeNull().Execute(item.CommandParameter);
        await WaitAsync(() => _messages.Count == 1);

        _messages[0].ShouldContain(commands);
        (await window.Clipboard!.TryGetTextAsync()).ShouldBe(commands);
        await _git.DidNotReceiveWithAnyArgs().GetSigningChangesAsync(null!, Token);
        await _git.DidNotReceiveWithAnyArgs().ApplyAsync(null!, Token);
        window.Close();
    }

    private static ApplicationConfiguration CreateConfigurationWithoutGitHosts()
    {
        var defaults = ApplicationConfiguration.Default;
        return new ApplicationConfiguration
        {
            LookupPaths = defaults.LookupPaths,
            PreferredTheme = defaults.PreferredTheme,
            LogLevel = defaults.LogLevel,
            FontSize = defaults.FontSize,
            LoggerConfiguration = defaults.LoggerConfiguration,
            GitHosts = []
        };
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SshdConfigEntry_NeedsAServerIfThisComputerIsNotAvailable(bool available)
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        _sshdConfig.IsLocalAvailable.Returns(available);
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var button = Find<Button>(window, "OptionsButton");

        Press(window, button);
        Dispatcher.UIThread.RunJobs();

        ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>().Single(entry => entry.Name == "SshdConfigMenuItem").IsEnabled.ShouldBe(available);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KeyCount_NamesKeysThatTheSandboxHides(bool hidden)
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        _crawler.UnreachableKeyFiles.Returns(hidden ? ["/keys/id_work"] : []);
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));

        Find<Control>(window, "UnreachableKeyFilesIcon").IsEffectivelyVisible.ShouldBe(hidden);
        var count = Find<Border>(window, "KeyCount");
        ToolTip.SetIsOpen(count, true); // Without the colors, the border does not react to the pointer in the tests.
        Dispatcher.UIThread.RunJobs();
        ToolTip.GetTip(count).ShouldBeOfType<Panel>().GetVisualDescendants().OfType<TextBlock>()
            .Any(text => text.IsEffectivelyVisible && text.Text == "/keys/id_work").ShouldBe(hidden);
        window.Close();
    }

    [AvaloniaFact]
    public async Task LockButtons_UnlockTheKeyAndLockItAgain()
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519) { Encryption = new SshKeyEncryptionAes256("secret") });
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var unlock = Find<Button>(window, "ProvidePasswordButton");
        var forget = Find<Button>(window, "ForgetPasswordButton");
        var git = Find<Button>(window, "GitButton");
        forget.IsEffectivelyVisible.ShouldBeFalse();
        git.IsEffectivelyEnabled.ShouldBeFalse();

        Press(window, unlock);
        await WaitAsync(() => forget.IsEffectivelyVisible && forget.IsEffectivelyEnabled && git.IsEffectivelyEnabled);
        unlock.IsEffectivelyVisible.ShouldBeFalse();

        Press(window, forget);
        await WaitAsync(() => unlock.IsEffectivelyVisible && !git.IsEffectivelyEnabled);
        forget.IsEffectivelyVisible.ShouldBeFalse();
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(2048, true)]
    [InlineData(3072, false)]
    public async Task ShortRsaKeyIcon_IsShownBelowTheDefaultLengthOfSshKeygen(int length, bool expected)
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.RSA) { KeyLength = length });

        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));

        Find<Control>(window, "ShortRsaKeyIcon").IsEffectivelyVisible.ShouldBe(expected);
        Find<Button>(window, "RestrictPermissionsButton").IsEffectivelyVisible.ShouldBeFalse();
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("NoPassphraseHint")]
    [InlineData("ShortRsaKeyHint")]
    [InlineData("FileNameCell")]
    public async Task KeyList_PointerAnywhereOnTheArea_ShowsOnlyTheTooltipOfTheArea(string name)
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.RSA) { KeyLength = 2048 });
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var hint = Find<Border>(window, name);
        hint.IsEffectivelyVisible.ShouldBeTrue();

        foreach (var position in (Point[])[new Point(2, 2), new Rect(hint.Bounds.Size).Center])
        {
            window.MouseMove(new Point(1, window.Height - 1));
            await WaitAsync(() => !ToolTip.GetIsOpen(hint));
            window.MouseMove(hint.TranslatePoint(position, window)!.Value);
            await WaitAsync(() => ToolTip.GetIsOpen(hint));
        }

        hint.GetVisualAncestors().OfType<Control>().ShouldAllBe(control => ToolTip.GetTip(control) == null);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ActionButtons_LockedKey_ExplainWhyTheyAreDisabled()
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519) { Encryption = new SshKeyEncryptionAes256("secret") });
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var button = Find<Button>(window, "GitButton");
        button.IsEffectivelyEnabled.ShouldBeFalse();

        window.MouseMove(button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value);
        await WaitAsync(() => ToolTip.GetIsOpen(button));

        ToolTip.GetTip(button).ShouldBeOfType<StackPanel>().Children.OfType<Label>().Where(label => label.IsVisible).Select(label => label.Content)
            .ShouldBe([StringsAndTexts.MainWindowGit, StringsAndTexts.MainWindowKeyPasswordProtectedLocked]);
        window.Close();
    }

    private void CreateKey(SshKeyGenerateInfo info) => CreateKey(Path.GetFileName(KeyPath), info);

    private SshKeyFileSource CreateKey(string name, SshKeyGenerateInfo info)
    {
        var path = Path.Combine(_directory.FullName, name);
        SshKey.Generate(path, FileMode.CreateNew, info);
        KeyFilePermissions.RestrictToOwner(path);
        return SshKeyFileSource.FromDisk(path);
    }

    private void AllowOthersToRead()
    {
        if (OperatingSystem.IsWindows())
            Run("icacls", KeyPath, "/grant", "*S-1-1-0:R").ShouldBe(0);
        else
            File.SetUnixFileMode(KeyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
    }

    private static int Sudo(params string[] arguments) => Run("sudo", ["-n", ..arguments]);

    private static int Run(string program, params string[] arguments)
    {
        try
        {
            using var process = Process.Start(program, arguments);
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return -1; // The program does not exist.
        }
    }

    [AvaloniaTheory]
    [InlineData(1250, 14)]
    [InlineData(1097, 14)] // Full HD at 175 %
    [InlineData(720, 14)]
    [InlineData(1250, 24)]
    public async Task KeyList_AnyWidthAndFontSize_ShowsCommentAndFingerprintOnce(double width, double fontSize)
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519) { Comment = "me@home" });
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        window.FontSize = fontSize;
        window.Width = width;
        Dispatcher.UIThread.RunJobs();

        var key = _services.GetRequiredService<SshKeyManager>().SshKeys.Single();
        var list = Find<DataGrid>(window, "KeyList");
        var texts = list.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).ToList();
        texts.Count(text => text.Text == "me@home").ShouldBe(1);
        texts.Count(text => text.Text == key.Fingerprint).ShouldBe(1);
        list.Columns.Where(column => column.IsVisible).Sum(column => column.ActualWidth).ShouldBeLessThanOrEqualTo(list.Bounds.Width);
        window.Close();
    }

    [AvaloniaFact]
    public async Task KeyList_MinimumWidth_ShowsAllStatusIconsAndActions()
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.RSA) { KeyLength = 2048 });
        AllowOthersToRead();
        var other = Path.Combine(_directory.FullName, "id_other");
        SshKey.Generate(other, FileMode.CreateNew, new SshKeyGenerateInfo(SshKeyType.ED25519));
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath), SshKeyFileSource.FromDisk(other));
        var list = Find<DataGrid>(window, "KeyList");
        list.Columns[0].Header = null; // The font of the headless platform is much wider than a real one.
        window.Width = window.MinWidth;
        Dispatcher.UIThread.RunJobs();

        list.Columns.Where(column => column.IsVisible).Sum(column => column.ActualWidth).ShouldBeLessThanOrEqualTo(list.Bounds.Width);
        window.Close();
    }

    [AvaloniaFact]
    public async Task KeyList_Search_ShowsOnlyMatchingKeysUntilEscape()
    {
        var window = await ShowWindowAsync(
            CreateKey("id_home", new SshKeyGenerateInfo(SshKeyType.ED25519) { Comment = "me@home" }),
            CreateKey("id_work", new SshKeyGenerateInfo(SshKeyType.ED25519) { Comment = "me@office" }));
        window.GetControl<TextBox>("SearchTextBox").Focus();
        window.KeyTextInput("OFFICE");
        Dispatcher.UIThread.RunJobs();
        window.ViewModel!.Keys.Cast<SshKeyFile>().ShouldHaveSingleItem().FileName.ShouldBe("id_work");

        window.KeyTextInput("x");
        Dispatcher.UIThread.RunJobs();
        window.GetControl<TextBlock>("NoMatchesText").IsEffectivelyVisible.ShouldBeTrue();

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.ViewModel.Keys.Count.ShouldBe(2);
        window.GetControl<TextBlock>("NoMatchesText").IsEffectivelyVisible.ShouldBeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public async Task KeyList_DeleteKey_AsksWithTheNameAndIsIgnoredInTheSearchField()
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var messageBoxes = _services.GetRequiredService<IMessageBoxProvider>();
        window.ViewModel!.SelectedKey = window.ViewModel.SshKeyManager.SshKeys.Single();

        window.GetControl<TextBox>("SearchTextBox").Focus();
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await messageBoxes.DidNotReceiveWithAnyArgs().ConfirmRemovalAsync(null!, null!);

        window.GetControl<DataGrid>("KeyList").Focus();
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await messageBoxes.Received(1).ConfirmRemovalAsync(Arg.Any<string>(), Arg.Is<string>(question => question.Contains("id_test")));
        File.Exists(KeyPath).ShouldBeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public async Task PublicKeyMenu_Copy_CopiesThePublicKeyAndNamesItInTheHistory()
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519) { Comment = "me@home" });
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        var key = window.ViewModel!.SshKeyManager.SshKeys.Single();

        ExecuteInPublicKeyMenu(window, "CopyPublicKeyItem");

        await WaitAsync(() => window.ViewModel.CopiedKey == key);
        (await window.Clipboard!.TryGetTextAsync()).ShouldNotBeNull().Trim().ShouldBe(key.PublicKey.Trim());
        var expected = string.Format(StringsAndTexts.ActivityPublicKeyCopied, "id_test");
        Find<TextBlock>(window, "StatusText").Text.ShouldBe(expected);
        var statusBar = Find<Button>(window, "StatusBar");
        Press(window, statusBar);
        Dispatcher.UIThread.RunJobs();
        ((Control)statusBar.Flyout.ShouldBeOfType<Flyout>().Content!).GetVisualDescendants().OfType<SelectableTextBlock>()
            .Where(text => text.IsEffectivelyVisible).Select(text => text.Text).ShouldBe([expected]);
        window.Close();
    }

    private static void ExecuteInPublicKeyMenu(MainWindow window, string name)
    {
        var button = Find<Button>(window, "PublicKeyButton");
        Press(window, button);
        Dispatcher.UIThread.RunJobs();
        var item = button.Flyout.ShouldBeOfType<MenuFlyout>().Items.OfType<MenuItem>().Single(item => item.Name == name);
        item.IsEffectivelyEnabled.ShouldBeTrue();
        item.Command.ShouldNotBeNull().Execute(item.CommandParameter);
    }

    [AvaloniaFact]
    public async Task KeyList_WiderAgain_GivesTheFingerprintItsSpaceBack()
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        double[] Widths() => [..Find<DataGrid>(window, "KeyList").Columns.Select(column => Math.Round(column.ActualWidth))];
        var expected = Widths();
        var width = window.Width;

        foreach (var next in (double[])[window.MinWidth, width])
        {
            window.Width = next;
            Dispatcher.UIThread.RunJobs();
        }

        Widths().ShouldBe(expected);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1250)]
    [InlineData(720)]
    public async Task KeyList_ReloadAfterKeysWereDeleted_LooksLikeANewWindow(double width)
    {
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        AllowOthersToRead();
        var sources = new List<SshKeyFileSource>
        {
            CreateKey("id_ecdsa", new SshKeyGenerateInfo(SshKeyType.ECDSA)),
            CreateKey("id_ed25519", new SshKeyGenerateInfo(SshKeyType.ED25519)),
            CreateKey("id_locked", new SshKeyGenerateInfo(SshKeyType.ED25519) { Encryption = new SshKeyEncryptionAes256("secret") }),
            SshKeyFileSource.FromDisk(KeyPath),
            CreateKey("id_short", new SshKeyGenerateInfo(SshKeyType.RSA) { KeyLength = 2048 }),
            CreateKey("id_other", new SshKeyGenerateInfo(SshKeyType.ECDSA))
        };
        var window = await ShowWindowAsync([..sources]);
        window.Width = width;
        Dispatcher.UIThread.RunJobs();

        while (sources.Count > 1)
        {
            sources.RemoveAt(0);
            // Loads the keys again, which the list of the first window shows in its existing rows.
            var newWindow = await ShowWindowAsync([..sources]);
            newWindow.Width = width;
            Dispatcher.UIThread.RunJobs();

            GetTexts(window).ShouldBe(GetTexts(newWindow));
            newWindow.Close();
        }

        window.Close();
    }

    /// <summary>The visible texts of the key list with their area.</summary>
    private static string[] GetTexts(MainWindow window)
    {
        var list = Find<DataGrid>(window, "KeyList");
        return
        [
            ..list.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsEffectivelyVisible && !string.IsNullOrEmpty(text.Text))
                .Select(text => (text.Text, Area: new Rect(text.Bounds.Size).TransformToAABB(text.TransformToVisual(list)!.Value)))
                .OrderBy(text => text.Area.Y).ThenBy(text => text.Area.X)
                .Select(text => $"{text.Text}: {text.Area}")
        ];
    }

    [AvaloniaTheory]
    [InlineData(14)]
    [InlineData(24)]
    public async Task Toolbar_MinimumWidth_AreCompletelyVisible(double fontSize)
    {
        _smartcards.IsAvailable.Returns(true);
        CreateKey(new SshKeyGenerateInfo(SshKeyType.ED25519));
        var window = await ShowWindowAsync(SshKeyFileSource.FromDisk(KeyPath));
        window.FontSize = fontSize;
        window.Width = window.MinWidth;
        Dispatcher.UIThread.RunJobs();

        var list = Find<DataGrid>(window, "KeyList");
        var buttons = window.GetVisualDescendants().OfType<Button>()
            .Where(button => button.IsEffectivelyVisible && !list.IsVisualAncestorOf(button) && button.Name != "StatusBar")
            .Select(button => (button.Name, Area: new Rect(button.Bounds.Size).TransformToAABB(button.TransformToVisual(window)!.Value), button.DesiredSize, button.Margin))
            .OrderBy(button => button.Area.X)
            .ToList();
        buttons[^1].Name.ShouldBe("StarButton");
        buttons.ShouldAllBe(button => button.Area.Width + 0.5 >= button.DesiredSize.Deflate(button.Margin).Width);
        buttons[0].Area.X.ShouldBeGreaterThanOrEqualTo(0);
        buttons[^1].Area.Right.ShouldBeLessThanOrEqualTo(window.ClientSize.Width);
        foreach (var (left, right) in buttons.Zip(buttons.Skip(1))) left.Area.Right.ShouldBeLessThanOrEqualTo(right.Area.X);
        window.Close();
    }

    private async Task<MainWindow> ShowWindowAsync(params SshKeyFileSource[] sources)
    {
        _crawler.GetPossibleKeyFilesOnDiskAsyncEnumerable(Arg.Any<CancellationToken>()).Returns(sources.ToAsyncEnumerable());
        (await _services.GetRequiredService<SshKeyManager>().RerunSearchAsync(Token)).ThrowIfFailure();
        var window = await _services.ResolveViewAsync<MainWindow, MainWindowViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Find<T>(MainWindow window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private async Task PressAsync(MainWindow window, Button button)
    {
        var expected = _messages.Count + 1;
        await WaitAsync(() => button.IsEffectivelyEnabled);
        Press(window, button);
        await WaitAsync(() => _messages.Count >= expected);
    }

    /// <summary>Uses the real dialog, because only it creates a result.</summary>
    private static Task<SecureInputResult?> EnterPasswordAsync(SecureInputParams parameters)
    {
        var owner = new Window();
        owner.Show();
        var dialog = new SecureInputDialog(parameters);
        var result = dialog.ShowDialog<SecureInputResult?>(owner);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput("secret");
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        return result;
    }

    private static void Press(MainWindow window, Button button)
    {
        button.Focus(NavigationMethod.Tab).ShouldBeTrue();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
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
