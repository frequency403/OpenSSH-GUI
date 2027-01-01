using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Drives the real <see cref="SmartcardWindow" /> with a simulated card.</summary>
[Trait("Category", "UI")]
public sealed class SmartcardWindowUiTests : IDisposable
{
    private const string Driver = "/usr/lib/opensc-pkcs11.so";
    private const string PublicKey = "ecdsa-sha2-nistp256 AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBA== PIV AUTH key";

    private readonly ISshAgentService _agent = Substitute.For<ISshAgentService>();
    private readonly ISmartcardService _cards = Substitute.For<ISmartcardService>();
    private readonly IMutableConfiguration<ApplicationConfiguration> _configuration = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
    private readonly AuthorizedKey _key = AuthorizedKey.TryParse(PublicKey)!;
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly ServiceProvider _services;

    public SmartcardWindowUiTests()
    {
        var defaults = ApplicationConfiguration.Default;
        var settings = new ApplicationConfiguration
        {
            LookupPaths = [], PreferredTheme = defaults.PreferredTheme, LogLevel = defaults.LogLevel, FontSize = defaults.FontSize,
            LoggerConfiguration = defaults.LoggerConfiguration, GitHosts = []
        };
        _configuration.Current.Returns(settings);
        _configuration.ExecuteConfigurationUpdateAsync(Arg.Do<Action<ApplicationConfiguration>>(update => update(settings)), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _cards.FindDrivers().Returns([Driver]);
        _cards.GetKeysAsync(Driver, Arg.Any<CancellationToken>()).Returns([_key]);
        _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).Returns([]);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(_agent);
        services.AddSingleton(_cards);
        services.AddSingleton(_configuration);
        services.AddSingleton(_messageBoxes);
        services.RegisterViewWithViewModel<SmartcardWindow, SmartcardWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    [AvaloniaFact]
    public async Task AddToAgent_UsesThePinAndShowsTheKeyAsLoaded()
    {
        byte[] pin = [];
        _messageBoxes.ShowSecureInputAsync(Arg.Any<SecureInputParams>()).Returns(new SecureInputResult("1234"u8.ToArray()));
        // The memory of the PIN is cleared afterwards, so it is read during the call.
        _cards.AddToAgentAsync(Driver, Arg.Do<ReadOnlyMemory<byte>>(value => pin = value.ToArray()), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>())
                .Returns([new SshAgentIdentity { Algorithm = _key.Algorithm, Comment = _key.Comment, Fingerprint = _key.Fingerprint }]);
            return Task.CompletedTask;
        });
        var window = await ShowAsync();
        window.GetControl<Button>("RemoveButton").IsEffectivelyEnabled.ShouldBeFalse();

        Click(window, window.GetControl<Button>("AddButton"));

        Encoding.UTF8.GetString(pin).ShouldBe("1234");
        window.ViewModel!.Keys.ShouldHaveSingleItem().IsInAgent.ShouldBeTrue();
        window.GetControl<Button>("RemoveButton").IsEffectivelyEnabled.ShouldBeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public async Task AddToAgent_Refused_TellsItWithoutAskingAgain()
    {
        _messageBoxes.ShowSecureInputAsync(Arg.Any<SecureInputParams>()).Returns(_ => new SecureInputResult("1234"u8.ToArray()));
        _cards.AddToAgentAsync(Driver, Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new KeyOperationException(KeyOperationError.SmartcardRefused, Driver));
        var window = await ShowAsync();

        Click(window, window.GetControl<Button>("AddButton"));

        await _messageBoxes.Received(1).ShowSecureInputAsync(Arg.Any<SecureInputParams>());
        _services.GetRequiredService<ActivityLog>().Entries.ShouldHaveSingleItem();
        window.ViewModel!.Keys.ShouldHaveSingleItem().IsInAgent.ShouldBeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public async Task CopyPublicKey_CopiesTheLineForTheServer()
    {
        var window = await ShowAsync();

        Click(window, window.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("copy-key")));

        (await window.Clipboard!.TryGetTextAsync()).ShouldBe(PublicKey);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ChosenDriver_IsReadAndRemembered()
    {
        // A chosen driver only comes back if its file still exists.
        var chosen = typeof(SmartcardWindowUiTests).Assembly.Location;
        _cards.GetKeysAsync(chosen, Arg.Any<CancellationToken>()).Returns([]);
        var window = await ShowAsync();

        window.ViewModel!.UseDriver(chosen);
        Dispatcher.UIThread.RunJobs();

        window.GetControl<TextBlock>("EmptyTextBlock").IsVisible.ShouldBeTrue();
        window.Close();

        window = await ShowAsync();
        window.GetControl<ComboBox>("DriverComboBox").SelectedItem.ShouldBe(chosen);
        window.Close();
    }

    private async Task<SmartcardWindow> ShowAsync()
    {
        var window = await _services.ResolveViewAsync<SmartcardWindow, SmartcardWindowViewModel>(token: TestContext.Current.CancellationToken);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Click(SmartcardWindow window, Button button)
    {
        button.IsEffectivelyEnabled.ShouldBeTrue();
        // Without the styles of the application the button is too small for a click.
        button.Focus().ShouldBeTrue();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
