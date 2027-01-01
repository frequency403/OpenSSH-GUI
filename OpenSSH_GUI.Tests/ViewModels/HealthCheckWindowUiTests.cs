using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Dialogs.Views;
using OpenSSH_GUI.Resources.Controls;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.Tests.Core;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Creates keys and SSH files with problems, and corrects them through the buttons of the real window.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class HealthCheckWindowUiTests : IDisposable
{
    private const string PublicKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
    private const string DsaKey = "ssh-dss AAAAB3NzaC1kc3MAAAAA";
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly ISshAgentService _agent = Substitute.For<ISshAgentService>();
    private readonly IDirectoryCrawler _crawler = Substitute.For<IDirectoryCrawler>();
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly IDialogHost _dialogHost = Substitute.For<IDialogHost>();
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly IServerKeyStore _serverKeys = Substitute.For<IServerKeyStore>();
    private readonly ServiceProvider _services;
    private readonly ApplicationConfiguration _settings;

    public HealthCheckWindowUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        Directory.CreateDirectory(SshDirectory);
        _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new SshAgentUnavailableException("No agent"));
        _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        _messageBoxes.ShowMessageBoxAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<MessageBoxButtons>(), Arg.Any<MaterialIconKind>()).Returns(MessageBoxResult.Yes);
        _messageBoxes.ShowSecureInputAsync(Arg.Any<SecureInputParams>()).Returns(call => EnterPassphraseAsync(call.Arg<SecureInputParams>()));
        var defaults = ApplicationConfiguration.Default;
        var configuration = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
        _settings = new ApplicationConfiguration
        {
            LookupPaths = [SshDirectory], PreferredTheme = defaults.PreferredTheme, LogLevel = defaults.LogLevel, FontSize = defaults.FontSize,
            LoggerConfiguration = defaults.LoggerConfiguration, GitHosts = []
        };
        configuration.Current.Returns(_settings);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(_agent);
        services.AddSingleton(_crawler);
        services.AddSingleton(_dialogHost);
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(configuration);
        services.AddSingleton(_serverKeys);
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
        services.AddSingleton<SshKeyManager>();
        services.AddSingleton<IHealthCheckService, HealthCheckService>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<HealthCheckWindow, HealthCheckWindowViewModel>();
        services.RegisterViewWithViewModel<EditSshConfigWindow, EditSshConfigViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    /// <summary>The tests write this path instead of <c>~</c>, because on Windows <c>~</c> does not follow the environment variable.</summary>
    private string SshDirectory => Path.Combine(_home.FullName, ".ssh");

    public void Dispose()
    {
        _services.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaFact]
    public async Task Keys_EachProblemIsListedOnceAndHealthyKeysAreLeftOut()
    {
        var healthy = CreateKey("id_healthy", SshKeyType.ED25519, 256, "secret");
        var bare = CreateKey("id_bare", SshKeyType.ED25519, 256);
        var small = CreateKey("id_small", SshKeyType.RSA, 2048, "secret");
        var damaged = SshKeyFileSource.FromDisk(Write("id_damaged", "-----BEGIN OPENSSH PRIVATE KEY-----\nAAAA\n-----END OPENSSH PRIVATE KEY-----\n"));
        var dsa = SshKeyFileSource.FromDisk(Write("id_dsa", "-----BEGIN DSA PRIVATE KEY-----\nAAAA\n-----END DSA PRIVATE KEY-----\n"));

        // Its file needs no passphrase, because the private key is on the device.
        var securityKey = SshKeyFileSource.FromDisk(await SecurityKeyFiles.CopyAsync(SecurityKeyFiles.WithoutPassphrase, SshDirectory));

        var window = await ShowAsync(healthy, bare, small, damaged, dsa, securityKey);

        GetFindings(window, true).ShouldBe(["id_damaged UnreadableKey", "id_dsa OutdatedKey"], true);
        GetFindings(window, false).ShouldBe(["id_bare WithoutPassphrase", "id_small ShortRsaKey"], true);
        window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.TemplatedParent is null && string.IsNullOrEmpty(AutomationProperties.GetName(button))).ShouldBeEmpty();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Passphrase_IsSetInTheWindowExceptForKeysOfTheSshConfig()
    {
        var bare = CreateKey("id_bare", SshKeyType.ED25519, 256);
        var configured = CreateKey("id_configured", SshKeyType.ED25519, 256);
        var window = await ShowAsync(bare, SshKeyFileSource.FromConfig(configured.AbsolutePath));
        FindFixButton(window, "id_configured").IsEffectivelyEnabled.ShouldBeFalse();

        Press(window, FindFixButton(window, "id_bare"));

        await WaitAsync(() => GetFindings(window, false).SequenceEqual(["id_configured WithoutPassphrase"]));
        var key = new SshKeyFile(Microsoft.Extensions.Logging.Abstractions.NullLogger<SshKeyFile>.Instance);
        await key.LoadAsync(bare);
        key.NeedsPassword.ShouldBeTrue();
        (await key.SetPasswordAsync("secret"u8.ToArray())).ShouldBeTrue();
        key.Dispose();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Permissions_ChangedWhileTheApplicationRuns_AreFoundAndRestricted()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses the file mode of Unix.");
#pragma warning disable CA1416
        var key = CreateKey("id_open", SshKeyType.ED25519, 256, "secret");
        var window = await ShowAsync(key);
        window.GetControl<Control>("HealthyPanel").IsEffectivelyVisible.ShouldBeTrue();

        File.SetUnixFileMode(key.AbsolutePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
        Press(window, window.GetControl<Button>("RefreshButton"));
        await WaitAsync(() => GetFindings(window, true).SequenceEqual(["id_open AccessibleByOthers"]));
        Press(window, FindFixButton(window, "id_open"));

        await WaitAsync(() => window.GetControl<Control>("HealthyPanel").IsEffectivelyVisible);
        File.GetUnixFileMode(key.AbsolutePath).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
#pragma warning restore CA1416
        window.Close();
    }

    [AvaloniaFact]
    public async Task UnfinishedReplacement_IsReportedUntilNoKnownServerHasTheOldKey()
    {
        var source = CreateKey("id_old", SshKeyType.ED25519, 256, "secret");
        var window = await ShowAsync(source);
        var fingerprint = _services.GetRequiredService<SshKeyManager>().SshKeys.ShouldHaveSingleItem().Fingerprint;
        _settings.KeyReplacements[fingerprint] = "new";
        _serverKeys.GetAllAsync(Arg.Any<CancellationToken>()).Returns([new ServerKeyRecord("web", 22, "me", DateTimeOffset.Now, [new ServerKey(fingerprint, "ED25519", "test")])]);
        Press(window, window.GetControl<Button>("RefreshButton"));
        await WaitAsync(() => GetFindings(window, false).SequenceEqual(["id_old UnfinishedReplacement"]));
        // The application logs in with the old key, and this one is locked.
        FindFixButton(window, "id_old").IsEffectivelyEnabled.ShouldBeFalse();

        _serverKeys.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        Press(window, window.GetControl<Button>("RefreshButton"));
        await WaitAsync(() => window.GetControl<Control>("HealthyPanel").IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>Only paths that certainly do not exist are reported: no tokens, no <c>none</c>, and no public key whose private key is in the agent.</summary>
    [AvaloniaFact]
    public async Task MissingIdentityFile_IsReportedWithItsFileAndOpensTheEditorAtTheLine()
    {
        Write("id_agent.pub", PublicKey);
        Write("included", $"IdentityFile {SshDirectory}/id_other\n");
        Write("config", $"""
                        Include included
                        Host a
                          IdentityFile {SshDirectory}/id_agent
                          IdentityFile {SshDirectory}/%h
                          IdentityFile none
                          identityfile = "{SshDirectory}/id gone"
                        """);
        var window = await ShowAsync();
        GetFindings(window, true).ShouldBe(["config MissingIdentityFile", "included MissingIdentityFile"]);
        GetFindings(window, false).ShouldBeEmpty();
        FindFixButton(window, "included").IsEffectivelyEnabled.ShouldBeFalse();
        string? selected = null;
        _dialogHost.ShowDialog(Arg.Any<EditSshConfigWindow>()).Returns(call =>
        {
            var editor = call.Arg<EditSshConfigWindow>();
            editor.Show();
            Dispatcher.UIThread.RunJobs();
            selected = editor.GetControl<SshConfigEditor>("ConfigEditor").SelectedText;
            editor.Close();
            return Task.CompletedTask;
        });

        Press(window, FindFixButton(window, "config"));

        await WaitAsync(() => selected is not null);
        selected.ShouldBe($"  identityfile = \"{SshDirectory}/id gone\"");
        window.Close();
    }

    [AvaloniaFact]
    public async Task OrphanedPublicKey_IsDeletedAfterTheQuestionButUsedOnesAreNotReported()
    {
        var path = Write("id_orphan.pub", PublicKey + " me@home\n");
        Write("id_config.pub", PublicKey);
        Write("config", $"IdentityFile {SshDirectory}/id_config.pub\n");
        Write("id_putty.pub", PublicKey);
        Write("id_putty.ppk", string.Empty);
        Write("id_orphan-cert.pub", "ssh-ed25519-cert-v01@openssh.com AAAA");
        Write("notes.pub", "no key");
        var window = await ShowAsync();
        GetFindings(window, false).ShouldBe(["id_orphan.pub OrphanedPublicKey"]);

        _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        Press(window, FindFixButton(window, "id_orphan.pub"));
        Dispatcher.UIThread.RunJobs();
        File.Exists(path).ShouldBeTrue();
        _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        await WaitAsync(() => FindFixButton(window, "id_orphan.pub").IsEffectivelyEnabled);
        Press(window, FindFixButton(window, "id_orphan.pub"));

        await WaitAsync(() => window.GetControl<Control>("HealthyPanel").IsEffectivelyVisible);
        File.Exists(path).ShouldBeFalse();
        File.Exists(Path.Combine(SshDirectory, "id_config.pub")).ShouldBeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public async Task OrphanedPublicKey_PrivateKeyInTheAgent_IsNotReported()
    {
        Write("id_agent.pub", PublicKey);
        _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new SshAgentIdentity { Algorithm = "ssh-ed25519", Comment = string.Empty, Fingerprint = PublicKeyText.GetFingerprint(PublicKey.Split(' ')[1]) }
        ]);

        var window = await ShowAsync();

        window.GetControl<Control>("HealthyPanel").IsEffectivelyVisible.ShouldBeTrue();
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("authorized_keys", "# mine\n" + DsaKey + " old\n" + PublicKey + " new\n", "# mine\n" + PublicKey + " new\n")]
    [InlineData("known_hosts", "# mine\na,b " + DsaKey + "\na " + PublicKey + "\n", "# mine\na " + PublicKey + "\n")]
    public async Task OutdatedEntries_AreRemovedAndOtherLinesAreKept(string name, string content, string expected)
    {
        var path = Write(name, content);
        var window = await ShowAsync();
        GetFindings(window, false).ShouldBe([$"{name} OutdatedEntries"]);

        Press(window, FindFixButton(window, name));

        await WaitAsync(() => window.GetControl<Control>("HealthyPanel").IsEffectivelyVisible);
        (await File.ReadAllTextAsync(path, Token)).ShouldBe(expected);
        window.Close();
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(SshDirectory, name);
        File.WriteAllText(path, content);
        return path;
    }

    private SshKeyFileSource CreateKey(string name, SshKeyType type, int length, string? passphrase = null)
    {
        var path = Path.Combine(SshDirectory, name);
        var info = new SshKeyGenerateInfo(type) { KeyLength = length };
        if (passphrase is not null) info.Encryption = new SshKeyEncryptionAes256(passphrase);
        SshKey.Generate(path, FileMode.CreateNew, info);
        KeyFilePermissions.RestrictToOwner(path);
        return SshKeyFileSource.FromDisk(path);
    }

    private async Task<HealthCheckWindow> ShowAsync(params SshKeyFileSource[] keys)
    {
        _crawler.GetPossibleKeyFilesOnDiskAsyncEnumerable(Arg.Any<CancellationToken>()).Returns(keys.ToAsyncEnumerable());
        (await _services.GetRequiredService<SshKeyManager>().RerunSearchAsync(Token)).ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        var window = await _services.ResolveViewAsync<HealthCheckWindow, HealthCheckWindowViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static string[] GetFindings(HealthCheckWindow window, bool problems) =>
    [
        ..window.ViewModel!.Sections.SelectMany(section => section.Items).Where(item => item.Finding.IsProblem == problems)
            .Select(item => $"{item.FileName} {item.Finding.GetType().Name}")
    ];

    private static Button FindFixButton(HealthCheckWindow window, string fileName) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => button is { Name: "FixButton", DataContext: HealthCheckItem item } && item.FileName == fileName);

    private static void Press(Window window, Button button)
    {
        button.Focus(NavigationMethod.Tab).ShouldBeTrue();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
    }

    /// <summary>Uses the real dialog, because only it creates a result.</summary>
    private static Task<SecureInputResult?> EnterPassphraseAsync(SecureInputParams parameters)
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
