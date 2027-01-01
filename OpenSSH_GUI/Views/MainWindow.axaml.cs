using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.Dialogs.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class MainWindow : WindowBase<MainWindowViewModel>, IDialogHost
{
    /// <summary>Widths of the key list, as a multiple of the font size.</summary>
    private const double WidthForAllColumns = 80;
    private const double WidthForFingerprintColumn = 67;

    private readonly DataGridLength[] _columnWidths;
    private readonly ILogger<MainWindow> _logger;
    private bool _dialogTookFocus;

    public MainWindow(ILogger<MainWindow> logger)
    {
        _logger = logger;
        InitializeComponent();
        _columnWidths = [..KeyList.Columns.Select(column => column.Width)];
        KeyList.SelectionChanged += (_, _) => KeyList.ScrollIntoView(KeyList.SelectedItem, null);
        KeyList.DoubleTapped += OnKeyDoubleTapped;
        KeyList.SizeChanged += (_, _) => FoldColumns();
        // The focus also comes back when a dialog is closed. Then the user did not leave the application.
        Deactivated += (_, _) => _dialogTookFocus = OwnedWindows.Count > 0;
        Activated += OnActivated;
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragEnterHandler(this, OnDrag);
        DragDrop.AddDragOverHandler(this, OnDrag);
        DragDrop.AddDragLeaveHandler(this, (_, _) => DropHint.IsVisible = false);
        DragDrop.AddDropHandler(this, OnDrop);
    }

    /// <summary>Someone can have changed the keys of the server while the user worked with another application.</summary>
    private async void OnActivated(object? sender, EventArgs e)
    {
        if (!_dialogTookFocus && ViewModel is { } viewModel) await viewModel.ServerConnectionService.RefreshAuthorizedKeysAsync();
    }

    private void OnKeyDoubleTapped(object? sender, TappedEventArgs e)
    {
        // The second click on a button of the row belongs to the button.
        if (e.Source is not Visual source || source.FindAncestorOfType<Button>(true) is not null) return;
        if (source.FindAncestorOfType<DataGridRow>(true)?.DataContext is SshKeyFile { KeyFileInfo.KeyFileSource: { } file }) Execute(ViewModel?.OpenFileInfoWindowCommand, file);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || ViewModel is not { } viewModel) return;
        e.Handled = true;
        if (Shortcuts.NewKey.Matches(e)) Execute(viewModel.OpenCreateKeyWindowCommand, null);
        else if (Shortcuts.Reload.Matches(e)) Execute(viewModel.ReloadKeysCommand, null);
        else if (Shortcuts.Search.Matches(e)) SearchTextBox.Focus(NavigationMethod.Tab);
        else if (e.Key is Key.Escape && SearchTextBox.IsKeyboardFocusWithin) SearchTextBox.Clear();
        else if (KeyList.IsKeyboardFocusWithin && viewModel.SelectedKey is { } key)
        {
            if (Shortcuts.Delete.Matches(e)) Execute(viewModel.DeleteKeyCommand, key);
            else if (Shortcuts.CopyPublicKey.Matches(e) && !key.NeedsPassword) Execute(viewModel.CopyPublicKeyCommand, key);
            else e.Handled = false;
        }
        else e.Handled = false;
    }

    private static void Execute(ICommand? command, object? parameter)
    {
        if (command?.CanExecute(parameter) is true) command.Execute(parameter);
    }

    /// <summary>
    ///     Shows the comment and then also the fingerprint below the file name when there is not enough space for their
    ///     columns. The space they need depends on the font size.
    /// </summary>
    private void FoldColumns()
    {
        var width = KeyList.Bounds.Width / FontSize;
        Fold(nameof(SshKeyFile.Comment), "fold-comment", width < WidthForAllColumns);
        Fold(nameof(SshKeyFile.Fingerprint), "fold-fingerprint", width < WidthForFingerprintColumn);
    }

    private void Fold(string column, string styleClass, bool fold)
    {
        if (KeyList.Classes.Contains(styleClass) == fold) return;
        KeyList.Columns.Single(c => c.SortMemberPath == column).IsVisible = !fold;
        KeyList.Classes.Set(styleClass, fold);
        // The visible columns took over the space of the hidden ones and would keep it.
        foreach (var (c, width) in KeyList.Columns.Zip(_columnWidths)) c.Width = width;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FontSizeProperty && KeyList is { IsLoaded: true }) FoldColumns();
    }

    /// <summary>
    ///     Accepts files to copy them. Any other effect must be rejected: after a move, the file manager deletes the
    ///     original keys. Because of that, <c>FilesDropBehavior</c> cannot be used here, it accepts every effect.
    /// </summary>
    private void OnDrag(object? sender, DragEventArgs e)
    {
        // An open dialog blocks the buttons of this window, but not files that are dropped on it.
        var accepted = OwnedWindows.Count == 0 && e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects &= accepted ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        DropHint.IsVisible = e.DragEffects is DragDropEffects.Copy;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        OnDrag(sender, e);
        DropHint.IsVisible = false;
        if (e.DragEffects is not DragDropEffects.Copy || e.DataTransfer.TryGetFiles() is not { Length: > 0 } files) return;
        Execute(ViewModel?.ImportKeysCommand, files);
    }

    public Task ShowDialog<TWindow>(TWindow dialogWindow) where TWindow : Window
    {
        _logger.LogDebug("Showing dialog {nameOfWindow}", typeof(TWindow).Name);
        return dialogWindow.ShowDialog(this.TopWindow);
    }
}