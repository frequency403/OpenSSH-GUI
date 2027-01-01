using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using OpenSSH_GUI.Tests.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Tests.Core;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Renci.SshNet;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Drives the real <see cref="SshAgentWindow" /> through its controls on the headless platform.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class SshAgentWindowUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly ISshAgentService _agent = Substitute.For<ISshAgentService>();
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("openssh-gui-ui-");
    private readonly List<SshAgentIdentity> _identities = [];
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ISecurityKeyService _securityKeys = Substitute.For<ISecurityKeyService>();
    private readonly ServiceProvider _services;

    public SshAgentWindowUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).Returns(_ => [.._identities]);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(_agent);
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton(_securityKeys);
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<SshAgentWindow, SshAgentWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaFact]
    public async Task AddKey_HandsSelectedKeyToAgentAndMovesItToTheList()
    {
        var key = await CreateKeyAsync("id_work");
        _agent.AddAsync(Arg.Any<PrivateKeyFile>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _identities.Add(Identity(key.Fingerprint));
            return Task.CompletedTask;
        });
        var window = await ShowAsync();
        window.FindControl<TextBlock>("EmptyTextBlock")!.IsVisible.ShouldBeTrue();
        window.FindControl<Button>("RemoveAllButton")!.IsEffectivelyEnabled.ShouldBeFalse();

        Click(window, window.FindControl<Button>("AddKeyButton")!);

        await _agent.Received(1).AddAsync(key.PrivateKeyFile!, Arg.Any<CancellationToken>());
        window.FindControl<TextBlock>("EmptyTextBlock")!.IsVisible.ShouldBeFalse();
        RemoveButtons(window).Count().ShouldBe(1);
        window.FindControl<Button>("RemoveAllButton")!.IsEffectivelyEnabled.ShouldBeTrue();
        window.FindControl<Button>("AddKeyButton")!.IsEffectivelyEnabled.ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task AddKey_SecurityKey_GoesThroughOpenSsh()
    {
        _securityKeys.IsAvailable.Returns(true);
        var path = Path.Combine(_home.FullName, SecurityKeyFiles.WithPassphrase);
        (await _services.GetRequiredService<SshKeyManager>().AddSecurityKeyAsync(path, () => SecurityKeyFiles.CopyAsync(SecurityKeyFiles.WithPassphrase, _home.FullName)))
            .ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        var window = await ShowAsync();

        Click(window, window.FindControl<Button>("AddKeyButton")!);

        await _securityKeys.Received(1).AddToAgentAsync(Arg.Is<SshKeyFile>(key => key.AbsoluteFilePath == path), Arg.Any<CancellationToken>());
        await _agent.DidNotReceiveWithAnyArgs().AddAsync(null!, default);
    }

    [AvaloniaFact]
    public async Task RemoveKey_RemovesTheKeyOfThatRow()
    {
        _identities.AddRange([Identity("first"), Identity("second")]);
        _agent.RemoveAsync(Arg.Any<SshAgentIdentity>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _identities.Remove(call.Arg<SshAgentIdentity>()!);
            return Task.CompletedTask;
        });
        var window = await ShowAsync();

        // Without the styles of the application the button is too small for a click.
        RemoveButtons(window).Last().Focus().ShouldBeTrue();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        window.ViewModel!.Identities.ShouldHaveSingleItem().Fingerprint.ShouldBe("first");
    }

    [AvaloniaTheory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task RemoveAll_AsksFirst(bool answer, int expectedCalls)
    {
        _identities.Add(Identity("first"));
        _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(answer);
        var window = await ShowAsync();

        Click(window, window.FindControl<Button>("RemoveAllButton")!);

        await _agent.Received(expectedCalls).RemoveAllAsync(Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task WithoutAgent_ShowsHint_ThenRefreshShowsKeys()
    {
        _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new SshAgentUnavailableException("no agent"));
        var window = await ShowAsync();
        window.FindControl<StackPanel>("UnavailablePanel")!.IsVisible.ShouldBeTrue();
        window.FindControl<Button>("AddKeyButton")!.IsEffectivelyVisible.ShouldBeFalse();
        window.FindControl<TextBlock>("EmptyTextBlock")!.IsVisible.ShouldBeFalse();

        _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).Returns([Identity("first")]);
        Click(window, window.FindControl<Button>("RefreshButton")!);

        window.FindControl<StackPanel>("UnavailablePanel")!.IsVisible.ShouldBeFalse();
        RemoveButtons(window).Count().ShouldBe(1);
    }

    private async Task<SshKeyFile> CreateKeyAsync(string name)
    {
        var manager = _services.GetRequiredService<SshKeyManager>();
        var path = Path.Combine(_home.FullName, name);
        (await manager.GenerateNewKey(path, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        return manager.SshKeys.Single(key => key.AbsoluteFilePath == path);
    }

    private static SshAgentIdentity Identity(string fingerprint)
    {
        return new SshAgentIdentity { Algorithm = "ssh-ed25519", Comment = "test", Fingerprint = fingerprint };
    }

    private async Task<SshAgentWindow> ShowAsync()
    {
        var window = await _services.ResolveViewAsync<SshAgentWindow, SshAgentWindowViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static IEnumerable<Button> RemoveButtons(SshAgentWindow window)
    {
        return window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("remove-identity"));
    }

    private static void Click(SshAgentWindow window, Button button)
    {
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
