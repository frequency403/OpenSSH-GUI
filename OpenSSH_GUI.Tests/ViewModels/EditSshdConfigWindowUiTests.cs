using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Sshd;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Resources.Controls;
using OpenSSH_GUI.SshConfig.Editing;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Drives the real <see cref="EditSshdConfigWindow" />. The files are read from a temporary directory, saving is replaced.</summary>
[Trait("Category", "UI")]
public sealed class EditSshdConfigWindowUiTests : IDisposable
{
    private const string Main = "Include sshd_config.d/*.conf\n# keep\nPasswordAuthentication yes\nFutureKeyword abc\nMaxAuthTries 4\n";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly FakeService _service;
    private readonly ServiceProvider _services;

    public EditSshdConfigWindowUiTests()
    {
        File.WriteAllText(ConfigPath, Main);
        _directory.CreateSubdirectory("sshd_config.d");
        File.WriteAllText(DropInPath, "PermitRootLogin no\n");
        var connections = new ServerConnectionService(
            NullLogger<ServerConnectionService>.Instance, Substitute.For<IKnownHostKeyStore>(), Substitute.For<IHostKeyTrustPrompt>(), Substitute.For<ISshAgentService>(), Substitute.For<IServerKeyStore>());
        _service = new FakeService(new SshdConfigService(
            NullLogger<SshdConfigService>.Instance, connections, Substitute.For<ISudoPasswordPrompt>(), ConfigPath, ConfigPath));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(connections);
        services.AddSingleton<ISshdConfigService>(_service);
        services.AddSingleton(Substitute.For<IMessageBoxProvider>());
        services.RegisterViewWithViewModel<EditSshdConfigWindow, EditSshdConfigViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string ConfigPath => Path.Combine(_directory.FullName, "sshd_config");
    private string DropInPath => Path.Combine(_directory.FullName, "sshd_config.d", "50.conf");

    public void Dispose()
    {
        _services.Dispose();
        _directory.Delete(true);
    }

    [AvaloniaFact]
    public async Task Form_ChangesOnlyTheLinesOfTheSettings()
    {
        var window = await ShowAsync();
        Field<ComboBox>(window, "PermitRootLogin").SelectedItem.ShouldBe("no");

        Field<ComboBox>(window, "PasswordAuthentication").SelectedItem = "no";
        Field<ComboBox>(window, "PermitRootLogin").SelectedItem = "prohibit-password";
        Type(window, "AllowUsers", "alice deploy");
        var reset = window.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Classes.Contains("reset") && button.DataContext is SshdConfigField { Keyword: "MaxAuthTries" });
        reset.Command!.Execute(reset.CommandParameter);
        await SubmitAsync(window);

        window.IsVisible.ShouldBeFalse();
        _service.Saved!.Select(file => file.Text).ShouldBe(
        [
            "Include sshd_config.d/*.conf\n# keep\nPasswordAuthentication no\nFutureKeyword abc\nAllowUsers alice deploy\n",
            "PermitRootLogin prohibit-password\n"
        ]);
    }

    [AvaloniaFact]
    public async Task Text_AndForm_ShowTheSameFiles()
    {
        var window = await ShowAsync();
        window.FindControl<ToggleButton>("TextButton")!.IsChecked = true;
        window.ViewModel!.IsGraphical.ShouldBeFalse();
        window.FindControl<ComboBox>("FileComboBox")!.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        var editor = window.FindControl<SshConfigEditor>("ConfigEditor")!;
        editor.Text.ShouldBe("PermitRootLogin no\n");

        editor.Text = "PermitRootLogin new-value\n";
        window.FindControl<ToggleButton>("GraphicalButton")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        // A value that the application does not know stays selected.
        Field<ComboBox>(window, "PermitRootLogin").SelectedItem.ShouldBe("new-value");
        await SubmitAsync(window);
        _service.Saved!.Select(file => file.Text).ShouldBe([Main, "PermitRootLogin new-value\n"]);
    }

    [AvaloniaFact]
    public async Task Save_IsRejected_ShowsTheMessageAndKeepsTheChange()
    {
        _service.Error = new SshdConfigException(SshdConfigError.Rejected, "line 3: unsupported option");
        var window = await ShowAsync();
        Field<ComboBox>(window, "PasswordAuthentication").SelectedItem = "no";

        await SubmitAsync(window);

        window.IsVisible.ShouldBeTrue();
        window.FindControl<TextBlock>("ErrorTextBlock")!.Text.ShouldBe($"{StringsAndTexts.EditSshdConfigWindowRejected}\nline 3: unsupported option");
        Field<ComboBox>(window, "PasswordAuthentication").SelectedItem.ShouldBe("no");
        window.Close();
    }

    [AvaloniaFact]
    public async Task WithoutChanges_NothingIsSaved()
    {
        await SubmitAsync(await ShowAsync());

        _service.Saved.ShouldBeNull();
    }

    /// <summary>Alt+F4 and the title bar close the window while the field still has the focus.</summary>
    [AvaloniaFact]
    public async Task Close_WhileTyping_AsksBeforeTheValueIsLost()
    {
        var window = await ShowAsync();
        var field = Field<TextBox>(window, "MaxAuthTries");
        field.Focus();
        field.SelectAll();
        window.KeyTextInput("5");

        window.Close();
        Dispatcher.UIThread.RunJobs();

        window.IsVisible.ShouldBeTrue();
        field.Text.ShouldBe("5");
        field.IsFocused.ShouldBeTrue();
        await SubmitAsync(window);
        _service.Saved!.Select(file => file.Text).ShouldBe([Main.Replace("MaxAuthTries 4", "MaxAuthTries 5"), "PermitRootLogin no\n"]);
    }

    [AvaloniaFact]
    public async Task WithoutFile_ShowsTheReason()
    {
        File.Delete(ConfigPath);

        var window = await ShowAsync();

        window.ViewModel!.ErrorText.ShouldNotBeEmpty();
        window.FindControl<ItemsControl>("FieldList")!.IsEffectivelyEnabled.ShouldBeFalse();
        await SubmitAsync(window);
        window.IsVisible.ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task Controls_HaveANameForScreenReaders()
    {
        var window = await ShowAsync();
        window.GetVisualDescendants().OfType<Control>()
            .Where(control => control is Button or TextBox or ComboBox && control.TemplatedParent is null && string.IsNullOrEmpty(AutomationProperties.GetName(control)))
            .ShouldBeEmpty();
        window.Close();
    }

    private static T Field<T>(EditSshdConfigWindow window, string keyword) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == keyword);

    private static void Type(EditSshdConfigWindow window, string keyword, string text)
    {
        Field<TextBox>(window, keyword).Focus();
        window.KeyTextInput(text);
        // The value is taken over when the field loses the focus.
        Field<ComboBox>(window, "PermitRootLogin").Focus();
        Dispatcher.UIThread.RunJobs();
    }

    private async Task<EditSshdConfigWindow> ShowAsync()
    {
        // sshd is part of Windows and macOS, but not of every Linux.
        Assert.SkipWhen(OperatingSystem.IsLinux() && !File.Exists("/usr/sbin/sshd"), "Needs sshd.");
        var window = await _services.ResolveViewAsync<EditSshdConfigWindow, EditSshdConfigViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static async Task SubmitAsync(EditSshdConfigWindow window)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Single(button => button.CommandParameter is true);
        button.Command!.Execute(true);
        for (var i = 0; i < 400 && window.IsVisible && (window.ViewModel!.ErrorText.Length == 0 || !window.ViewModel.IsIdle); i++)
        {
            await Task.Delay(25, Token);
            Dispatcher.UIThread.RunJobs();
        }

        Dispatcher.UIThread.RunJobs();
    }

    private sealed class FakeService(ISshdConfigService service) : ISshdConfigService
    {
        public Exception? Error { get; set; }
        public bool IsLocalAvailable => service.IsLocalAvailable;
        public IReadOnlyList<SshdConfigFile>? Saved { get; private set; }

        public Task<SshdConfigSession> OpenAsync(bool onServer, CancellationToken cancellationToken = default) => service.OpenAsync(onServer, cancellationToken);

        public Task<SshdSettings> SaveAsync(SshdConfigSession session, IReadOnlyList<SshdConfigFile> files, CancellationToken cancellationToken = default)
        {
            Saved = files;
            return Error is null ? Task.FromResult(SshdSettings.Empty) : Task.FromException<SshdSettings>(Error);
        }
    }
}
