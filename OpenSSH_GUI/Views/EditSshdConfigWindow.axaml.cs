using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class EditSshdConfigWindow : WindowBase<EditSshdConfigViewModel>
{
    public EditSshdConfigWindow() { InitializeComponent(); }

    /// <inheritdoc />
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        ConfigEditor.EnableHighlighting(exception => Logger.LogWarning(exception, "Syntax colors are not available"));
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        ConfigEditor.DisableHighlighting();
        base.OnClosed(e);
    }
}
