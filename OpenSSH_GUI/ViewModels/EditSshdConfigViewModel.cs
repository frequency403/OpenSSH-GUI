using AvaloniaEdit.Document;
using JetBrains.Annotations;
using Material.Icons;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Sshd;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Extensions;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.SshConfig.Editing;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Edits the configuration of <c>sshd</c> on this computer or on the connected server, as a form or as text.</summary>
[UsedImplicitly]
public sealed partial class EditSshdConfigViewModel : ViewModelBase
{
    private const string Yes = "yes";
    private const string No = "no";

    private readonly ActivityLog _activities;
    private readonly ILogger<EditSshdConfigViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
    private readonly ISshdConfigService _service;

    [Reactive] private string _errorText = string.Empty;

    /// <summary>The main file and the files that it includes. Empty if they could not be read.</summary>
    [Reactive] private IReadOnlyList<SshdConfigDocument> _files = [];

    /// <summary>Whether the form is shown instead of the text.</summary>
    [Reactive] private bool _isGraphical = true;

    [Reactive] private bool _isIdle = true;
    private bool _isLoadingFields;
    private bool _isSaved;
    private Location? _loadedLocation;
    [Reactive] private SshdConfigDocument? _selectedFile;
    [Reactive] private Location _selectedLocation;
    private SshdConfigSession? _session;

    public EditSshdConfigViewModel(
        ILogger<EditSshdConfigViewModel> logger, ISshdConfigService service, IMessageBoxProvider messageBoxProvider, ServerConnectionService connections,
        ActivityLog activities)
    {
        _activities = activities;
        _logger = logger;
        _service = service;
        _messageBoxProvider = messageBoxProvider;
        var local = new Location(StringsAndTexts.EditSshdConfigWindowThisComputer, false);
        Locations = connections is not { IsConnected: true, ServerConnection: { } server } ? [local]
            : [new Location(server.ConnectionString, true), ..service.IsLocalAvailable ? (Location[])[local] : []];
        _selectedLocation = Locations[0];

        foreach (var field in Fields)
            field.WhenAnyValue(item => item.Value).Subscribe(value => Change(field, value)).DisposeWith(Disposables);
        this.WhenAnyValue(vm => vm.IsGraphical).Subscribe(_ => LoadFields()).DisposeWith(Disposables);
        Disposables.Add(new ActionDisposable(() => _session?.Dispose()));
    }

    /// <summary>The computers whose configuration can be edited. The connected server is first.</summary>
    public IReadOnlyList<Location> Locations { get; }

    /// <summary>
    ///     The keywords of the form. All others are left to the text, so that the application does not have to follow every version of
    ///     OpenSSH. These exist since version 5 or longer.
    /// </summary>
    public IReadOnlyList<SshdConfigField> Fields { get; } =
    [
        new("Port", StringsAndTexts.SshdConfigPort),
        new("PermitRootLogin", StringsAndTexts.SshdConfigPermitRootLogin, Yes, "prohibit-password", "forced-commands-only", No),
        new("PubkeyAuthentication", StringsAndTexts.SshdConfigPubkeyAuthentication, Yes, No),
        new("PasswordAuthentication", StringsAndTexts.SshdConfigPasswordAuthentication, Yes, No),
        new("KbdInteractiveAuthentication", StringsAndTexts.SshdConfigKbdInteractiveAuthentication, Yes, No),
        new("PermitEmptyPasswords", StringsAndTexts.SshdConfigPermitEmptyPasswords, Yes, No),
        new("AllowUsers", StringsAndTexts.SshdConfigAllowUsers),
        new("AllowGroups", StringsAndTexts.SshdConfigAllowGroups),
        new("MaxAuthTries", StringsAndTexts.SshdConfigMaxAuthTries),
        new("ClientAliveInterval", StringsAndTexts.SshdConfigClientAliveInterval),
        new("AllowTcpForwarding", StringsAndTexts.SshdConfigAllowTcpForwarding, Yes, No, "local", "remote"),
        new("X11Forwarding", StringsAndTexts.SshdConfigX11Forwarding, Yes, No)
    ];

    private SshdConfigFile[] CurrentFiles => [..Files.Select(file => file.ToFile())];

    private bool HasChanges => _session is { } session && !session.Files.SequenceEqual(CurrentFiles);

    /// <inheritdoc />
    public override async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        await LoadAsync(cancellationToken);
        this.WhenAnyValue(vm => vm.SelectedLocation)
            .Subscribe(location =>
            {
                if (location != _loadedLocation) ChangeLocationCommand.Execute().Subscribe().DisposeWith(Disposables);
            }).DisposeWith(Disposables);
        await base.InitializeAsync(cancellationToken);
    }

    /// <inheritdoc />
    public override Task<bool> CanCloseAsync() => _isSaved || !HasChanges
        ? Task.FromResult(true)
        : _messageBoxProvider.ConfirmRemovalAsync(StringsAndTexts.EditSshdConfigWindowTitle, StringsAndTexts.DiscardChanges);

    /// <summary>Reads the files of the selected computer. Changes are only discarded after a question.</summary>
    [ReactiveCommand]
    private async Task ChangeLocationAsync(CancellationToken cancellationToken = default)
    {
        if (!await CanCloseAsync())
        {
            SelectedLocation = _loadedLocation!;
            return;
        }

        await LoadAsync(cancellationToken);
    }

    /// <summary>Removes the keyword from the files, so that <c>sshd</c> uses its default.</summary>
    [ReactiveCommand]
    private void Reset(SshdConfigField field) => field.Value = null;

    /// <inheritdoc />
    protected override async Task<bool> BooleanSubmitAsync(bool inputParameter, CancellationToken cancellationToken = default)
    {
        if (!inputParameter || !HasChanges) return true;
        ErrorText = string.Empty;
        if (_loadedLocation is { OnServer: true } location && !await _messageBoxProvider.ConfirmAsync(
                StringsAndTexts.EditSshdConfigWindowTitle, string.Format(StringsAndTexts.EditSshdConfigWindowConfirmServer, location.Name), MaterialIconKind.ServerSecurity))
            return false;

        IsIdle = false;
        using var activity = _activities.Start(string.Format(StringsAndTexts.ActivitySavingSshdConfig, _loadedLocation?.Name));
        try
        {
            var files = CurrentFiles;
            var effective = await _service.SaveAsync(_session!, files, cancellationToken);
            activity.Succeed(string.Format(StringsAndTexts.ActivitySshdConfigSaved, _loadedLocation?.Name));
            var ineffective = Fields.Where(field => field.HasChoices && SshdConfigTextEditor.Find(files, field.Keyword) is { } wanted &&
                                                    effective[field.Keyword] is { } used && !used.Equals(wanted.Text, StringComparison.OrdinalIgnoreCase))
                .Select(field => $"{field.Keyword} {effective[field.Keyword]}").ToArray();
            if (ineffective.Length > 0)
                await _messageBoxProvider.ShowMessageBoxAsync(
                    StringsAndTexts.EditSshdConfigWindowTitle,
                    string.Format(StringsAndTexts.EditSshdConfigWindowIneffective, string.Join('\n', ineffective)), icon: MaterialIconKind.AlertOutline);
            return _isSaved = true;
        }
        catch (OperationCanceledException)
        {
            // The user dismissed the prompt for elevated rights and stays in the window.
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error saving the sshd configuration");
            ErrorText = GetText(e);
            activity.Fail(ErrorText);
        }
        finally
        {
            IsIdle = true;
        }

        return false;
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var location = SelectedLocation;
        _loadedLocation = location;
        _session?.Dispose();
        _session = null;
        ErrorText = string.Empty;
        IsIdle = false;
        try
        {
            _session = await _service.OpenAsync(location.OnServer, cancellationToken);
            Files = [.._session.Files.Select(file => new SshdConfigDocument(file.Path, new TextDocument(file.Text), file.Text))];
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error reading the sshd configuration");
            Files = [];
            ErrorText = e is OperationCanceledException ? StringsAndTexts.EditSshdConfigWindowNotPermitted : GetText(e);
        }
        finally
        {
            IsIdle = true;
        }

        SelectedFile = Files.FirstOrDefault();
        foreach (var field in Fields) field.Effective = _session?.Effective[field.Keyword] ?? string.Empty;
        LoadFields();
    }

    private void LoadFields()
    {
        var files = CurrentFiles;
        _isLoadingFields = true;
        foreach (var field in Fields)
        {
            var setting = SshdConfigTextEditor.Find(files, field.Keyword);
            field.Load(setting?.Text, setting?.Path);
        }

        _isLoadingFields = false;
    }

    private void Change(SshdConfigField field, string? value)
    {
        if (_isLoadingFields || Files.Count == 0) return;
        ErrorText = string.Empty;
        try
        {
            var changed = SshdConfigTextEditor.Set(CurrentFiles, field.Keyword, value ?? string.Empty);
            foreach (var (file, document) in changed.Zip(Files))
                if (document.Document.Text != file.Text)
                    document.Document.Text = file.Text;
        }
        catch (ArgumentException e)
        {
            _logger.LogWarning(e, "Invalid value");
            ErrorText = string.Format(StringsAndTexts.EditSshdConfigWindowInvalidValue, field.Keyword);
        }

        LoadFields();
    }

    private static string GetText(Exception exception) => exception is SshdConfigException e
        ? (e.Error switch
        {
            SshdConfigError.NoServer => StringsAndTexts.EditSshdConfigWindowNoServer,
            SshdConfigError.NoFile => StringsAndTexts.EditSshdConfigWindowNoFile,
            SshdConfigError.NotSupported => StringsAndTexts.EditSshdConfigWindowNotSupported,
            SshdConfigError.NotPermitted => StringsAndTexts.EditSshdConfigWindowNotPermitted,
            SshdConfigError.Conflict => StringsAndTexts.EditSshdConfigWindowConflict,
            SshdConfigError.Rejected => StringsAndTexts.EditSshdConfigWindowRejected,
            SshdConfigError.NotReloaded => StringsAndTexts.EditSshdConfigWindowNotReloaded,
            SshdConfigError.LockedOut => StringsAndTexts.EditSshdConfigWindowLockedOut,
            SshdConfigError.NotRestored => StringsAndTexts.EditSshdConfigWindowNotRestored,
            _ => StringsAndTexts.EditSshdConfigWindowFailed
        } + $"\n{e.Details}").Trim()
        : exception.Message;

    /// <summary>A computer whose configuration can be edited.</summary>
    public sealed record Location(string Name, bool OnServer);

    /// <summary>A file in the text editor, with its undo history.</summary>
    /// <param name="Path">The path on the computer that the file belongs to.</param>
    /// <param name="Document">The current text.</param>
    /// <param name="Original">The text as it was read.</param>
    public sealed record SshdConfigDocument(string Path, TextDocument Document, string Original)
    {
        /// <summary>Returns the text with the line endings of the original file, because the editor adds the ones of this computer.</summary>
        public SshdConfigFile ToFile()
        {
            var newLine = Original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var text = Document.Text.ReplaceLineEndings(newLine);
            return new SshdConfigFile(Path, text == Original.ReplaceLineEndings(newLine) ? Original : text);
        }
    }
}
