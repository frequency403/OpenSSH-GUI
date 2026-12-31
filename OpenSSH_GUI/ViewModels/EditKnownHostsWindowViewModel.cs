using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.KnownHosts;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

[UsedImplicitly]
public partial class EditKnownHostsWindowViewModel(
    ILogger<EditKnownHostsWindowViewModel> logger,
    ITextConfigFileService fileService,
    IMessageBoxProvider messageBoxProvider,
    ServerConnectionService serverConnectionService) : ViewModelBase
{
    private string FilePath { get; } = SshConfigFiles.Known_Hosts.GetPathOfFile();

    private KnownHostsFile _fileLocal = KnownHostsFile.Parse(string.Empty);
    private KnownHostsFile? _fileRemote;
    private bool _isSaved;

    [Reactive] private IReadOnlyList<KnownHost> _knownHostsLocal = [];
    [Reactive] private IReadOnlyList<KnownHost> _knownHostsRemote = [];

    public ServerConnectionService ServerConnectionService => serverConnectionService;

    /// <inheritdoc />
    public override Task<bool> CanCloseAsync() => _isSaved || !(_fileLocal.ChangesMade || _fileRemote is { ChangesMade: true })
        ? Task.FromResult(true)
        : messageBoxProvider.ConfirmRemovalAsync(StringsAndTexts.EditKnownHostsWindowTitle, StringsAndTexts.DiscardChanges);

    protected override async Task BooleanSubmitAsync(bool inputParameter,
        CancellationToken cancellationToken = default)
    {
        CloseOnBooleanSubmit = true;
        if (!inputParameter) return;
        try
        {
            if (_fileLocal.ChangesMade)
            {
                var current = await fileService.ReadAsync(FilePath, cancellationToken);
                await fileService.WriteAsync(FilePath, _fileLocal.ApplyTo(current), current, cancellationToken);
            }

            if (_fileRemote is not null)
                await serverConnectionService.ServerConnection.WriteKnownHostsToServerAsync(_fileRemote, cancellationToken);
            _isSaved = true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error saving known hosts");
            await messageBoxProvider.ShowErrorMessageBoxAsync(e);
            CloseOnBooleanSubmit = false;
        }
    }

    public override async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        _fileLocal = KnownHostsFile.Parse(await fileService.ReadAsync(FilePath, cancellationToken));
        KnownHostsLocal = Sort(_fileLocal);
        if (serverConnectionService.IsConnected)
        {
            _fileRemote = await serverConnectionService.ServerConnection.GetKnownHostsFromServerAsync(cancellationToken);
            KnownHostsRemote = Sort(_fileRemote);
        }

        await base.InitializeAsync(cancellationToken);
    }

    private static IReadOnlyList<KnownHost> Sort(KnownHostsFile file) => [..file.KnownHosts.OrderBy(host => host.Host, StringComparer.OrdinalIgnoreCase)];
}
