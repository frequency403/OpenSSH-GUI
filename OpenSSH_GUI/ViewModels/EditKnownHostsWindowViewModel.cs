using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.KnownHosts;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

[UsedImplicitly]
public partial class EditKnownHostsWindowViewModel(
    ILogger<EditKnownHostsWindowViewModel> logger,
    ITextConfigFileService fileService,
    IMessageBoxProvider messageBoxProvider,
    ServerConnectionService serverConnectionService,
    ActivityLog activities) : ViewModelBase
{
    private string FilePath { get; } = SshConfigFiles.Known_Hosts.GetPathOfFile();

    private KnownHostsFile _fileLocal = KnownHostsFile.Parse(string.Empty);
    private KnownHostsFile? _fileRemote;
    private bool _isSaved;

    /// <summary>The server of <see cref="_fileRemote" />. The changes go to the same one.</summary>
    private ServerConnection? _server;
    private IReadOnlyList<KnownHost> _allLocal = [];
    private IReadOnlyList<KnownHost> _allRemote = [];

    /// <summary>The text shown instead of an empty list.</summary>
    [Reactive(SetModifier = AccessModifier.Private)] private string _emptyText = StringsAndTexts.EditKnownHostsWindowEmpty;
    [Reactive] private string? _searchText;

    [Reactive] private IReadOnlyList<KnownHost> _knownHostsLocal = [];
    [Reactive] private IReadOnlyList<KnownHost> _knownHostsRemote = [];

    public ServerConnectionService ServerConnectionService => serverConnectionService;

    /// <inheritdoc />
    public override Task<bool> CanCloseAsync() => _isSaved || !(_fileLocal.ChangesMade || _fileRemote is { ChangesMade: true })
        ? Task.FromResult(true)
        : messageBoxProvider.ConfirmRemovalAsync(StringsAndTexts.EditKnownHostsWindowTitle, StringsAndTexts.DiscardChanges);

    protected override async Task<bool> BooleanSubmitAsync(bool inputParameter,
        CancellationToken cancellationToken = default)
    {
        if (!inputParameter) return true;
        try
        {
            if (_fileLocal.ChangesMade)
            {
                var current = await fileService.ReadAsync(FilePath, cancellationToken);
                await fileService.WriteAsync(FilePath, _fileLocal.ApplyTo(current), current, cancellationToken);
                activities.AddSuccess(string.Format(StringsAndTexts.ActivityFileSaved, FilePath));
            }

            if (_fileRemote is { ChangesMade: true })
            {
                await _server!.WriteKnownHostsToServerAsync(_fileRemote, cancellationToken);
                activities.AddSuccess(string.Format(StringsAndTexts.ActivityFileSavedOnServer, Path.GetFileName(FilePath), _server.ConnectionString));
            }

            return _isSaved = true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error saving known hosts");
            activities.AddFailure(StringsAndTexts.EditKnownHostsWindowTitle, e.Message);
            await messageBoxProvider.ShowErrorMessageBoxAsync(e);
            return false;
        }
    }

    public override async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        _fileLocal = KnownHostsFile.Parse(await fileService.ReadAsync(FilePath, cancellationToken));
        _allLocal = Sort(_fileLocal);
        if (serverConnectionService.IsConnected)
        {
            _server = serverConnectionService.ServerConnection!;
            _fileRemote = await _server.GetKnownHostsFromServerAsync(cancellationToken);
            _allRemote = Sort(_fileRemote);
        }

        this.WhenAnyValue(vm => vm.SearchText).Subscribe(Search).DisposeWith(Disposables);
        await base.InitializeAsync(cancellationToken);
    }

    private void Search(string? searchText)
    {
        var text = searchText?.Trim() ?? string.Empty;
        EmptyText = text.Length == 0 ? StringsAndTexts.EditKnownHostsWindowEmpty : StringsAndTexts.SearchNoMatches;
        KnownHostsLocal = Filter(_allLocal);
        KnownHostsRemote = Filter(_allRemote);

        IReadOnlyList<KnownHost> Filter(IReadOnlyList<KnownHost> hosts) => text.Length == 0 ? hosts : [..hosts.Where(host => host.Matches(text))];
    }

    private static IReadOnlyList<KnownHost> Sort(KnownHostsFile file) => [..file.KnownHosts.OrderBy(host => host.Host, StringComparer.OrdinalIgnoreCase)];
}
