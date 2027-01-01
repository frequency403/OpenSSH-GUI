using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class EditSshConfigWindow : WindowBase<EditSshConfigViewModel>
{
    public EditSshConfigWindow() { InitializeComponent(); }

    /// <summary>Selects a line when the window opens.</summary>
    /// <param name="line">The line, starting at 1.</param>
    public void SelectLine(int line) => Opened += (_, _) =>
    {
        if (ConfigEditor.Document is not { } document || line > document.LineCount) return;
        var (offset, length) = (document.GetLineByNumber(line).Offset, document.GetLineByNumber(line).Length);
        ConfigEditor.Select(offset, length);
        ConfigEditor.ScrollToLine(line);
        ConfigEditor.TextArea.Focus();
    };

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
