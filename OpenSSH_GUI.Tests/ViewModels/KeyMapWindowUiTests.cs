using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Drives the real <see cref="KeyMapWindow" /> and the details of a key on the headless platform.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class KeyMapWindowUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("openssh-gui-ui-");
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly List<ServerKeyRecord> _records = [];
    private readonly ServiceProvider _services;
    private readonly IServerKeyStore _store = Substitute.For<IServerKeyStore>();

    public KeyMapWindowUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => ValueTask.FromResult<IReadOnlyList<ServerKeyRecord>>([.._records]));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<SshConfigHosts>();
        services.AddSingleton<ActivityLog>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SshConfig:Hosts:0:Patterns:0"] = "nas",
            ["SshConfig:Hosts:0:HostName"] = "192.168.1.20",
            ["SshConfig:Hosts:0:User"] = "admin"
        }).Build());
        services.AddSingleton(_store);
        var settings = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
        settings.Current.Returns(ApplicationConfiguration.Default);
        services.AddSingleton(settings);
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<KeyActions>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<KeyMapWindow, KeyMapViewModel>();
        services.RegisterViewWithViewModel<FileInfoWindow, FileInfoWindowViewModel>();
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
    public async Task Map_ConnectsKeysWithTheirServers()
    {
        var work = await CreateKeyAsync("a_work");
        var unseen = await CreateKeyAsync("b_unseen");
        var home = await CreateKeyAsync("c_home");
        AddServer("192.168.1.20", "admin", 40, home.Fingerprint, "unknown");
        AddServer("web", "root", 1, work.Fingerprint, home.Fingerprint);

        var viewModel = (await ShowAsync()).ViewModel!;

        viewModel.Servers.Select(server => server.Title).ShouldBe(["nas", "web"]);
        viewModel.Servers.Select(server => server.IsOutdated).ShouldBe([true, false]);
        viewModel.Servers.Select(server => server.OtherKeysCount).ShouldBe(["+1", null]);
        viewModel.Keys.Select(key => key.Name).ShouldBe([home.FileName!, work.FileName!, unseen.FileName!]);
        viewModel.Keys.Select(key => key.Servers.Count).ShouldBe([2, 1, 0]);
    }

    [AvaloniaFact]
    public async Task Map_ShowsTheAgeOfEachKeyAtAGitHost()
    {
        var work = await CreateKeyAsync("a_work");
        var home = await CreateKeyAsync("b_home");
        var now = DateTimeOffset.Now;
        _records.Add(new ServerKeyRecord(
            "github.com", 22, "git", now,
            [new ServerKey(work.Fingerprint, "ED25519", "test", now), new ServerKey(home.Fingerprint, "ED25519", "test", now.AddDays(-40))], true));

        var viewModel = (await ShowAsync()).ViewModel!;

        var server = viewModel.Servers.ShouldHaveSingleItem();
        server.Title.ShouldBe("GitHub");
        server.IsOutdated.ShouldBeFalse();
        viewModel.Keys.Select(key => key.IsOutdatedOn(server)).ShouldBe([false, true]);
    }

    [AvaloniaFact]
    public async Task Highlight_FollowsThePointerAndThenTheSelection()
    {
        var work = await CreateKeyAsync("a_work");
        var home = await CreateKeyAsync("b_home");
        AddServer("mail", "root", 1, work.Fingerprint);
        AddServer("web", "root", 1, home.Fingerprint);
        var window = await ShowAsync();
        var viewModel = window.ViewModel!;

        window.MouseMove(CenterOf(window, "KeyList", 0));
        Dispatcher.UIThread.RunJobs();
        viewModel.Keys.Select(key => key.IsDimmed).ShouldBe([false, true]);
        viewModel.Servers.Select(server => server.IsDimmed).ShouldBe([false, true]);

        viewModel.SelectedKey = viewModel.Keys[0];
        Click(window, CenterOf(window, "ServerList", 1));
        window.MouseMove(new Point(1, 1));
        Dispatcher.UIThread.RunJobs();

        viewModel.SelectedKey.ShouldBeNull();
        viewModel.HighlightedNode.ShouldBe(viewModel.Servers[1]);
        viewModel.Keys.Select(key => key.IsDimmed).ShouldBe([true, false]);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForgetServer_AsksFirst(bool answer)
    {
        AddServer("web", "root", 1, "unknown");
        _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(answer);
        _store.RemoveAsync(Arg.Any<ServerKeyRecord>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _records.Remove(call.Arg<ServerKeyRecord>()!);
            return ValueTask.CompletedTask;
        });
        var window = await ShowAsync();

        window.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("forget")).Focus().ShouldBeTrue();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        _records.Count.ShouldBe(answer ? 0 : 1);
        window.FindControl<TextBlock>("EmptyTextBlock")!.IsVisible.ShouldBe(answer);
    }

    [AvaloniaFact]
    public async Task KeyDetails_ListTheServersOfTheKey()
    {
        var key = await CreateKeyAsync("id_work");
        AddServer("mail", "root", 1, "unknown");
        AddServer("old", "root", 90, key.Fingerprint);
        AddServer("web", "deploy", 0, key.Fingerprint);

        var window = await _services.ResolveViewAsync<FileInfoWindow, FileInfoWindowViewModel, SshKeyFileSource>(key.KeyFileInfo!.KeyFileSource, token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var lines = window.FindControl<TextBlock>("SeenOnTextBlock")!.Text!.Split(Environment.NewLine);
        lines.Length.ShouldBe(2);
        lines[0].ShouldStartWith("deploy@web");
        lines[1].ShouldStartWith("root@old");
        lines[1].ShouldContain("90");
    }

    private void AddServer(string host, string user, int days, params IEnumerable<string> fingerprints) => _records.Add(
        new ServerKeyRecord(host, 22, user, DateTimeOffset.Now.AddDays(-days), [..fingerprints.Select(fingerprint => new ServerKey(fingerprint, "ED25519", "test"))]));

    private async Task<SshKeyFile> CreateKeyAsync(string name)
    {
        var manager = _services.GetRequiredService<SshKeyManager>();
        var path = Path.Combine(_home.FullName, name);
        (await manager.GenerateNewKey(path, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        return manager.SshKeys.Single(key => key.AbsoluteFilePath == path);
    }

    private async Task<KeyMapWindow> ShowAsync()
    {
        var window = await _services.ResolveViewAsync<KeyMapWindow, KeyMapViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Point CenterOf(KeyMapWindow window, string list, int index)
    {
        var card = window.FindControl<ListBox>(list)!.ContainerFromIndex(index)!;
        return card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), window)!.Value;
    }

    private static void Click(KeyMapWindow window, Point position)
    {
        window.MouseDown(position, MouseButton.Left);
        window.MouseUp(position, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
