using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class MainWindow : WindowBase<MainWindowViewModel>, IDialogHost
{
    private readonly ILogger<MainWindow> _logger;

    public MainWindow(ILogger<MainWindow> logger)
    {
        _logger = logger;
        InitializeComponent();
        KeyList.SelectionChanged += (_, _) => KeyList.ScrollIntoView(KeyList.SelectedItem, null);
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragEnterHandler(this, OnDrag);
        DragDrop.AddDragOverHandler(this, OnDrag);
        DragDrop.AddDragLeaveHandler(this, (_, _) => DropHint.IsVisible = false);
        DragDrop.AddDropHandler(this, OnDrop);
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
        if (ViewModel?.ImportKeysCommand is ICommand command && command.CanExecute(files)) command.Execute(files);
    }

    public Task ShowDialog<TWindow>(TWindow dialogWindow) where TWindow : Window
    {
        _logger.LogDebug("Showing dialog {nameOfWindow}", typeof(TWindow).Name);
        return dialogWindow.ShowDialog(this);
    }
}