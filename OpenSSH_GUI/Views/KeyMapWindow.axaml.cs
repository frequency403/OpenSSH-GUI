using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using JetBrains.Annotations;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class KeyMapWindow : WindowBase<KeyMapViewModel>
{
    public KeyMapWindow()
    {
        InitializeComponent();
        foreach (var list in new[] { KeyList, ServerList })
        {
            list.AddHandler(PointerMovedEvent, OnPointerMovedOverCards, RoutingStrategies.Bubble, true);
            list.PointerExited += (_, _) => ViewModel?.HoveredNode = null;
        }
    }

    private void OnPointerMovedOverCards(object? sender, PointerEventArgs args) =>
        ViewModel?.HoveredNode = (args.Source as Control)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext as KeyMapNode;
}
