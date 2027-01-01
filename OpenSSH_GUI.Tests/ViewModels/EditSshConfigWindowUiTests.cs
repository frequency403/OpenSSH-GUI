using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using OpenSSH_GUI.Tests.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Resources.Controls;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Drives the real <see cref="EditSshConfigWindow" /> through its controls on the headless platform.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class EditSshConfigWindowUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("openssh-gui-ui-");
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ServiceProvider _services;

    public EditSshConfigWindowUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(Application.Current!);
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<SshKeyManager>();
        services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<EditSshConfigWindow, EditSshConfigViewModel>();
        _services = services.BuildServiceProvider();
    }

    private string ConfigPath => Path.Combine(_home.FullName, ".ssh", "config");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaFact]
    public async Task AddHostAndSave_WritesBlockAndKeepsInclude()
    {
        await File.WriteAllTextAsync(ConfigPath, "Include conf.d/*\n\nHost *\n  User x\n", Token);
        var keyPath = Path.Combine(_home.FullName, ".ssh", "id_work");
        (await _services.GetRequiredService<SshKeyManager>().GenerateNewKey(keyPath, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        var window = await ShowAsync();
        window.FindControl<ToggleButton>("NewHostToggle")!.IsChecked = true;
        Type(window, "NewHostAliasTextBox", "work");
        Type(window, "NewHostNameTextBox", "work.example.com");
        Type(window, "NewHostUserTextBox", "oliver");
        window.FindControl<NumericUpDown>("NewHostPortUpDown")!.Value = 2222;
        window.FindControl<ComboBox>("NewHostIdentityFileComboBox")!.SelectedItem = "~/.ssh/id_work";
        Click(window, window.FindControl<Button>("AddHostButton")!);

        await SubmitAsync(window);

        window.IsVisible.ShouldBeFalse();
        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe(
            "Include conf.d/*\n\nHost work\n    HostName work.example.com\n    User oliver\n    Port 2222\n"
            + "    IdentityFile ~/.ssh/id_work\n\nHost *\n  User x\n");
    }

    [AvaloniaFact]
    public async Task Save_WithSyntaxError_ShowsErrorAndKeepsFile_ThenDismissCloses()
    {
        const string original = "Host a\n  User x\n";
        await File.WriteAllTextAsync(ConfigPath, original, Token);
        var window = await ShowAsync();
        TypeInEditor(window, "Host a\n  User \"x");

        await SubmitAsync(window);

        window.IsVisible.ShouldBeTrue();
        window.FindControl<TextBlock>("ErrorTextBlock")!.IsVisible.ShouldBeTrue();
        window.ViewModel!.ErrorText.ShouldContain("(2,");
        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe(original);

        _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        await SubmitAsync(window, false);
        window.IsVisible.ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task Save_WithoutChange_DoesNotTouchFile()
    {
        await File.WriteAllTextAsync(ConfigPath, "Host a\r\n  User x\n", Token);
        var window = await ShowAsync();

        await SubmitAsync(window);

        window.IsVisible.ShouldBeFalse();
        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe("Host a\r\n  User x\n");
        File.Exists($"{ConfigPath}.bak").ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task AddHost_WithExistingAlias_ShowsErrorAndKeepsText()
    {
        await File.WriteAllTextAsync(ConfigPath, "Host a\n", Token);
        var window = await ShowAsync();
        window.FindControl<ToggleButton>("NewHostToggle")!.IsChecked = true;
        Type(window, "NewHostAliasTextBox", "a");

        Click(window, window.FindControl<Button>("AddHostButton")!);

        window.ViewModel!.ErrorText.ShouldNotBeEmpty();
        window.ViewModel!.Document.Text.ShouldBe("Host a\n");
    }

    [AvaloniaFact]
    public async Task Search_FindsTextInTheEditor_AndEnterDoesNotAddAHost()
    {
        const string original = "Host a\n  User x\nHost b\n  User y\n";
        await File.WriteAllTextAsync(ConfigPath, original, Token);
        var window = await ShowAsync();
        var editor = window.FindControl<SshConfigEditor>("ConfigEditor")!;

        Click(window, window.FindControl<Button>("SearchButton")!);
        window.KeyTextInput("User");
        PressEnter(window);
        editor.SelectionStart.ShouldBe(original.LastIndexOf("User", StringComparison.Ordinal));
        PressEnter(window);

        editor.SelectionStart.ShouldBe(original.IndexOf("User", StringComparison.Ordinal));
        editor.SelectedText.ShouldBe("User");
        window.ViewModel!.ErrorText.ShouldBeEmpty();
        editor.Text.ShouldBe(original);
        window.Close();
    }

    [AvaloniaFact]
    public async Task NewHostFields_EnterAddsTheHost_ButNotFromTheEditor()
    {
        await File.WriteAllTextAsync(ConfigPath, "Host a\n", Token);
        var window = await ShowAsync();
        window.FindControl<ToggleButton>("NewHostToggle")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Type(window, "NewHostAliasTextBox", "work");
        window.FindControl<TextBox>("NewHostAliasTextBox")!.Focus();

        PressEnter(window);
        var added = window.ViewModel!.Document.Text;
        added.ShouldContain("Host work");

        Type(window, "NewHostAliasTextBox", "other");
        window.FindControl<SshConfigEditor>("ConfigEditor")!.TextArea.Focus();
        PressEnter(window);
        window.ViewModel!.Document.Text.ShouldNotContain("Host other");
        window.ViewModel!.Document.Text.Length.ShouldBeGreaterThan(added.Length);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Editor_EnterAddsALine_AndUndoStopsAtTheLoadedText()
    {
        await File.WriteAllTextAsync(ConfigPath, "Host a\n", Token);
        var window = await ShowAsync();
        var editor = window.FindControl<SshConfigEditor>("ConfigEditor")!;
        editor.TextArea.Focus();

        PressEnter(window);
        editor.Text.ShouldBe("\nHost a\n");
        window.ViewModel!.ErrorText.ShouldBeEmpty();
        while (editor.CanUndo) editor.Undo();

        editor.Text.ShouldBe("Host a\n");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Editor_ColorsCommentsKeywordsAndValuesDifferently()
    {
        await File.WriteAllTextAsync(ConfigPath, "# comment\nHost web\n  Port 22\n", Token);
        var window = await ShowAsync();
        var view = window.FindControl<SshConfigEditor>("ConfigEditor")!.TextArea.TextView;

        for (var i = 0; i < 400 && Colors().Length < 3; i++)
        {
            await Task.Delay(25, Token);
            Dispatcher.UIThread.RunJobs();
        }

        Colors().Length.ShouldBeGreaterThanOrEqualTo(3);
        window.Close();
        return;

        string[] Colors()
        {
            view.EnsureVisualLines();
            return view.VisualLines.SelectMany(line => line.Elements)
                .Select(element => element.TextRunProperties.ForegroundBrush?.ToString() ?? string.Empty).Distinct().ToArray();
        }
    }

    [AvaloniaFact]
    public async Task Editor_TellsScreenReadersItsNameAndText()
    {
        await File.WriteAllTextAsync(ConfigPath, "Host a\n", Token);
        var window = await ShowAsync();

        var peer = ControlAutomationPeer.CreatePeerForElement(window.FindControl<SshConfigEditor>("ConfigEditor")!.TextArea);

        peer.GetName().ShouldBe(StringsAndTexts.EditSshConfigWindowTitle);
        peer.GetProvider<IValueProvider>()!.Value.ShouldBe("Host a\n");
        window.Close();
    }

    private async Task<EditSshConfigWindow> ShowAsync()
    {
        var window = await _services.ResolveViewAsync<EditSshConfigWindow, EditSshConfigViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Type(EditSshConfigWindow window, string name, string text)
    {
        var box = window.FindControl<TextBox>(name)!;
        box.Focus();
        box.SelectAll();
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    private static void TypeInEditor(EditSshConfigWindow window, string text)
    {
        var editor = window.FindControl<SshConfigEditor>("ConfigEditor")!;
        editor.TextArea.Focus();
        editor.SelectAll();
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    private static void PressEnter(EditSshConfigWindow window)
    {
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(EditSshConfigWindow window, Button button)
    {
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task SubmitAsync(EditSshConfigWindow window, bool save = true)
    {
        Click(window, window.GetVisualDescendants().OfType<Button>().Single(button => button.CommandParameter is bool value && value == save));
        for (var i = 0; i < 400 && window.IsVisible && window.ViewModel!.ErrorText.Length == 0; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25, Token);
        }

        Dispatcher.UIThread.RunJobs();
    }
}
