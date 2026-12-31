using Avalonia.Controls;
using JetBrains.Annotations;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class ApplicationSettingsWindow : WindowBase<ApplicationSettingsViewModel>
{
    public ApplicationSettingsWindow() { InitializeComponent(); }

    /// <summary>Shows the list of the Git hosts when the window opens, also on a screen that is too small for all settings.</summary>
    public void ScrollToGitHosts() => Opened += (_, _) => GitHosts.BringIntoView();

    /// <summary>The input for a Git host makes the window higher. It must not grow beyond the bottom of the screen.</summary>
    protected override void OnResized(WindowResizedEventArgs e)
    {
        base.OnResized(e);
        if (!IsVisible || Screens.ScreenFromWindow(this) is not { WorkingArea: var area }) return;
        var height = (int)Math.Ceiling((FrameSize ?? ClientSize).Height * DesktopScaling);
        if (Position.Y + height > area.Bottom) Position = Position.WithY(Math.Max(area.Y, area.Bottom - height));
        if (ViewModel?.GitHostForm is not null) GitHostFormPresenter.BringIntoView();
    }
}