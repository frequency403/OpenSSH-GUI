using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using OpenSSH_GUI.Tests.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Tests.Core;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Security;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Drives the real <see cref="AddKeyWindow" /> through its controls on the headless platform.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class AddKeyWindowUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("openssh-gui-ui-");
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ISecurityKeyService _securityKeys = Substitute.For<ISecurityKeyService>();
    private readonly ServiceProvider _services;

    public AddKeyWindowUiTests()
    {
        // The app resolves ~/.ssh through this variable, so the real directory is never touched.
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        Directory.CreateDirectory(SshDirectory);
        Directory.CreateDirectory(OtherDirectory);

        Application.Current!.Resources["SystemFontSize"] = 14d;
        var monitor = Substitute.For<IOptionsMonitor<ApplicationConfiguration>>();
        monitor.CurrentValue.Returns(CreateConfiguration(SshDirectory, OtherDirectory));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(monitor);
        services.AddSingleton(Substitute.For<IMessageBoxProvider>());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        _securityKeys.IsAvailable.Returns(true);
        services.AddSingleton(_securityKeys);
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<AddKeyWindow, AddKeyWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    private string SshDirectory => Path.Combine(_home.FullName, ".ssh");
    private string OtherDirectory => Path.Combine(_home.FullName, "work-keys");

    public void Dispose()
    {
        _services.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaTheory]
    [InlineData(SshKeyType.RSA)]
    [InlineData(SshKeyType.ECDSA)]
    [InlineData(SshKeyType.ED25519)]
    public async Task Submit_WithDefaultSize_CreatesKeyInSshDirectory(SshKeyType keyType)
    {
        var window = await ShowAsync();
        window.FindControl<ComboBox>("KeyTypesComboBox")!.SelectedItem = keyType;
        Dispatcher.UIThread.RunJobs();
        SetFileName(window, "id_ui_default");

        await SubmitAsync(window);

        File.Exists(Path.Combine(SshDirectory, "id_ui_default")).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task Submit_WithExistingFileName_IsDisabled()
    {
        await File.WriteAllTextAsync(Path.Combine(SshDirectory, "id_taken"), "x", TestContext.Current.CancellationToken);
        var window = await ShowAsync();

        window.ViewModel!.ApplicationConfiguration = CreateConfiguration(SshDirectory);
        Dispatcher.UIThread.RunJobs();
        SetFileName(window, "id_taken");

        SubmitButton(window).IsEffectivelyEnabled.ShouldBeFalse();
    }

    [AvaloniaTheory]
    [InlineData(SshKeyFormat.PuTTYv3, "id_taken", "id_taken.ppk")]
    [InlineData(SshKeyFormat.PuTTYv2, "id_taken", "id_taken.ppk")]
    [InlineData(SshKeyFormat.OpenSSH, "id_taken", "id_taken.pub")]
    [InlineData(SshKeyFormat.OpenSSH, "id_taken.work", "id_taken.work.pub")]
    public async Task Submit_WhenWrittenFileExists_IsDisabledAndKeepsFile(SshKeyFormat format, string keyName, string existingFile)
    {
        var existing = Path.Combine(SshDirectory, existingFile);
        await File.WriteAllTextAsync(existing, "original", TestContext.Current.CancellationToken);
        var window = await ShowAsync();
        SetFileName(window, keyName);

        // Changing the format last ensures that the validation also reacts to the format.
        window.ViewModel!.KeyFormat = format;
        Dispatcher.UIThread.RunJobs();

        SubmitButton(window).IsEffectivelyEnabled.ShouldBeFalse();
        var result = await _services.GetRequiredService<SshKeyManager>()
            .GenerateNewKey(Path.Combine(SshDirectory, keyName), new SshKeyGenerateInfo(SshKeyType.ED25519) { KeyFormat = format });
        result.IsSuccess.ShouldBeFalse();
        (await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken)).ShouldBe("original");
    }

    [AvaloniaFact]
    public async Task Submit_WithoutChangingTheType_CreatesEd25519Key()
    {
        var window = await ShowAsync();
        SetFileName(window, "id_ui_type");

        await SubmitAsync(window);

        using var key = new PrivateKeyFile(Path.Combine(SshDirectory, "id_ui_type"));
        key.Key.ShouldBeOfType<ED25519Key>();
    }

    [AvaloniaTheory]
    [InlineData("correct horse")]
    [InlineData("   ")]
    public async Task Submit_WithRepeatedPassphrase_EncryptsKeyWithIt(string passphrase)
    {
        var window = await ShowAsync();
        SetFileName(window, "id_ui_encrypted");
        SetText(window, "PasswordTextBox", passphrase);
        SetText(window, "RepeatPasswordTextBox", passphrase);

        await SubmitAsync(window);

        var path = Path.Combine(SshDirectory, "id_ui_encrypted");
        Should.Throw<SshPassPhraseNullOrEmptyException>(() => new PrivateKeyFile(path));
        using var key = new PrivateKeyFile(path, passphrase);
        key.Key.ShouldBeOfType<ED25519Key>();
    }

    [AvaloniaTheory]
    [InlineData("secret", "")]
    [InlineData("secret", "secre")]
    [InlineData("", "secret")]
    public async Task Submit_WithDifferentPassphrases_IsDisabled(string passphrase, string repeated)
    {
        var window = await ShowAsync();
        SetFileName(window, "id_ui_mismatch");
        SetText(window, "PasswordTextBox", passphrase);
        SetText(window, "RepeatPasswordTextBox", repeated);

        SubmitButton(window).IsEffectivelyEnabled.ShouldBeFalse();
        window.FindControl<TextBlock>("PasswordValidation")!.Text.ShouldBe(StringsAndTexts.AddKeyWindowPasswordMismatch);
    }

    [AvaloniaTheory]
    [InlineData("PasswordTextBox")]
    [InlineData("RepeatPasswordTextBox")]
    public async Task Passphrase_WhenTyped_IsNotShown(string textBox)
    {
        var window = await ShowAsync();
        SetText(window, textBox, "secret");

        window.FindControl<TextBox>(textBox)!.GetVisualDescendants().OfType<TextPresenter>().Single().TextLayout.TextLines
            .SelectMany(line => line.TextRuns).ShouldAllBe(run => !run.Text.ToString().Contains('s'));
    }

    [AvaloniaFact]
    public async Task SecurityKey_TurnedOn_OffersOnlyWhatDevicesSupport()
    {
        var window = await ShowAsync();
        var types = window.FindControl<ComboBox>("KeyTypesComboBox")!;
        types.SelectedItem = SshKeyType.RSA;
        window.ViewModel!.KeyFormat = SshKeyFormat.PuTTYv3;
        Dispatcher.UIThread.RunJobs();

        Toggle(window, "SecurityKeySwitch");

        types.SelectedItem.ShouldBe(SshKeyType.ED25519);
        types.ItemsSource!.Cast<SshKeyType>().ShouldNotContain(SshKeyType.RSA);
        window.FindControl<ComboBox>("KeySizeComboBox")!.IsEffectivelyEnabled.ShouldBeFalse();
        window.ViewModel!.KeyFormat.ShouldBe(SshKeyFormat.OpenSSH);
        window.FindControl<TextBox>("KeyFileNameTextBox")!.Text.ShouldBe("id_ed25519_sk");

        Toggle(window, "SecurityKeySwitch");

        window.FindControl<TextBox>("KeyFileNameTextBox")!.Text.ShouldBe("id_ed25519");
    }

    [AvaloniaFact]
    public async Task Submit_SecurityKey_WaitsForTheDeviceAndListsTheKey()
    {
        var path = Path.Combine(SshDirectory, SecurityKeyFiles.WithoutPassphrase);
        var touched = new TaskCompletionSource();
        _securityKeys.CreateAsync(path, Arg.Any<SecurityKeyOptions>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await touched.Task;
            await SecurityKeyFiles.CopyAsync(SecurityKeyFiles.WithoutPassphrase, SshDirectory);
        });
        var window = await ShowAsync();
        Toggle(window, "SecurityKeySwitch");
        Toggle(window, "ResidentSwitch");
        SetText(window, "PasswordTextBox", "secret");
        SetText(window, "RepeatPasswordTextBox", "secret");

        PressSubmit(window);

        window.IsVisible.ShouldBeTrue();
        window.FindControl<Border>("TouchRow")!.IsVisible.ShouldBeTrue();
        SubmitButton(window).IsEffectivelyEnabled.ShouldBeFalse();
        await _securityKeys.Received(1).CreateAsync(
            path, Arg.Is<SecurityKeyOptions>(options => options.Type == SshKeyType.ED25519 && options.Passphrase == "secret" && options.IsResident && !options.RequiresPin),
            Arg.Any<CancellationToken>());

        touched.SetResult();
        await WaitUntilClosedAsync(window);

        _services.GetRequiredService<SshKeyManager>().SshKeys.ShouldHaveSingleItem().AbsoluteFilePath.ShouldBe(path);
    }

    [AvaloniaFact]
    public async Task Close_WhileWaitingForTheSecurityKey_CancelsTheCreation()
    {
        CancellationToken creation = default;
        _securityKeys.CreateAsync(Arg.Any<string>(), Arg.Any<SecurityKeyOptions>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            creation = call.Arg<CancellationToken>();
            return Task.Delay(Timeout.Infinite, creation);
        });
        var window = await ShowAsync();
        Toggle(window, "SecurityKeySwitch");
        PressSubmit(window);

        window.Close();
        await WaitUntilClosedAsync(window);

        creation.IsCancellationRequested.ShouldBeTrue();
        _services.GetRequiredService<IMessageBoxProvider>().ReceivedCalls().ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task Submit_WithNonDefaultKeySize_UsesSelectedKeySize()
    {
        var window = await ShowAsync();
        window.FindControl<ComboBox>("KeyTypesComboBox")!.SelectedItem = SshKeyType.ECDSA;
        Dispatcher.UIThread.RunJobs();
        var sizes = window.FindControl<ComboBox>("KeySizeComboBox")!;
        var wanted = sizes.ItemsSource!.Cast<int>().First(size => size != SshKeyGenerateInfo.DefaultEcdsaSshKeyLength);
        sizes.SelectedItem = wanted;
        SetFileName(window, "id_ui_size");

        await SubmitAsync(window);

        using var key = new PrivateKeyFile(Path.Combine(SshDirectory, "id_ui_size"));
        key.Key!.KeyLength.ShouldBe(wanted);
    }

    [AvaloniaFact]
    public async Task Submit_WithOtherLookupPath_CreatesKeyInSelectedDirectory()
    {
        var window = await ShowAsync();
        // Set explicitly, so this test only covers the target directory and not the initial configuration.
        window.ViewModel!.ApplicationConfiguration = CreateConfiguration(SshDirectory, OtherDirectory);
        Dispatcher.UIThread.RunJobs();
        window.FindControl<ComboBox>("LookupPathComboBox")!.SelectedItem = OtherDirectory;
        SetFileName(window, "id_ui_path");

        await SubmitAsync(window);

        File.Exists(Path.Combine(OtherDirectory, "id_ui_path")).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task Submit_WithoutLookupPaths_FallsBackToSshDirectory()
    {
        var window = await ShowAsync();
        window.ViewModel!.ApplicationConfiguration = CreateConfiguration();
        Dispatcher.UIThread.RunJobs();
        SetFileName(window, "id_ui_fallback");

        await SubmitAsync(window);

        File.Exists(Path.Combine(SshDirectory, "id_ui_fallback")).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task Open_WithConfiguredLookupPaths_OffersThemInDropdown()
    {
        var window = await ShowAsync();

        var paths = window.FindControl<ComboBox>("LookupPathComboBox")!.ItemsSource!.Cast<string>();

        paths.ShouldBe([SshDirectory, OtherDirectory]);
    }

    [AvaloniaTheory]
    [InlineData(24)]
    [InlineData(48)]
    public async Task FontSize_Large_EnlargesTheWindowUpToTheScreenAndScrollsTheRest(double fontSize)
    {
        var window = await ShowAsync();
        var before = window.ClientSize;

        window.FontSize = fontSize;
        Dispatcher.UIThread.RunJobs();

        window.ClientSize.Width.ShouldBeGreaterThan(before.Width);
        window.ClientSize.Height.ShouldBeGreaterThan(before.Height);
        window.ClientSize.Height.ShouldBeLessThanOrEqualTo(window.Screens.Primary!.WorkingArea.Height);
        var button = SubmitButton(window);
        button.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var bottom = button.TranslatePoint(new Point(0, button.Bounds.Height), window)!.Value.Y;
        bottom.ShouldBeLessThanOrEqualTo(window.ClientSize.Height);
    }

    [AvaloniaFact]
    public async Task Close_FontSizeFromAStyle_DoesNotThrow()
    {
        var window = await ShowAsync();
        var style = new Style(selector => selector.Is<Window>());
        style.Setters.Add(new Setter(TemplatedControl.FontSizeProperty, 24d));
        window.Styles.Add(style);
        Dispatcher.UIThread.RunJobs();
        window.FontSize.ShouldBe(24);

        window.Close(); // Removes the style, which changes the font size of the closed window.

        window.IsVisible.ShouldBeFalse();
    }

    private static ApplicationConfiguration CreateConfiguration(params string[] lookupPaths)
    {
        var defaults = ApplicationConfiguration.Default;
        return new ApplicationConfiguration
        {
            LookupPaths = lookupPaths,
            PreferredTheme = defaults.PreferredTheme,
            LogLevel = defaults.LogLevel,
            FontSize = defaults.FontSize,
            LoggerConfiguration = defaults.LoggerConfiguration,
            GitHosts = []
        };
    }

    private async Task<AddKeyWindow> ShowAsync()
    {
        var window = await _services.ResolveViewAsync<AddKeyWindow, AddKeyWindowViewModel>(token: TestContext.Current.CancellationToken);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void SetFileName(AddKeyWindow window, string name) => SetText(window, "KeyFileNameTextBox", name);

    private static void SetText(AddKeyWindow window, string textBox, string text)
    {
        var box = window.FindControl<TextBox>(textBox)!;
        box.Focus();
        box.SelectAll();
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Toggle(AddKeyWindow window, string name)
    {
        window.FindControl<ToggleSwitch>(name)!.IsChecked ^= true;
        Dispatcher.UIThread.RunJobs();
    }

    private static Button SubmitButton(AddKeyWindow window) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => button.CommandParameter is true);

    private static async Task SubmitAsync(AddKeyWindow window)
    {
        PressSubmit(window);
        await WaitUntilClosedAsync(window);
    }

    private static void PressSubmit(AddKeyWindow window)
    {
        var button = SubmitButton(window);
        button.IsEffectivelyEnabled.ShouldBeTrue();
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitUntilClosedAsync(AddKeyWindow window)
    {
        for (var i = 0; i < 200 && window.IsVisible; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }

        window.IsVisible.ShouldBeFalse();
    }
}
