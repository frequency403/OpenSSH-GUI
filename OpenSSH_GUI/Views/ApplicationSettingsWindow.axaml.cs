using Avalonia.Controls;
using Avalonia.Threading;
using JetBrains.Annotations;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class ApplicationSettingsWindow : WindowBase<ApplicationSettingsViewModel>
{
    public ApplicationSettingsWindow()
    {
        InitializeComponent();
        // The input for a Git host is below the list. It also changes for another host, and an error makes it higher.
        GitHostFormPresenter.PropertyChanged += (_, e) => { if (e.Property == ContentControl.ContentProperty) ShowGitHostForm(); };
        GitHostFormPresenter.SizeChanged += (_, _) => ShowGitHostForm();
    }

    /// <summary>Shows the list of the Git hosts when the window opens.</summary>
    public void ScrollToGitHosts() => Opened += (_, _) => GitHostsSection.BringIntoView();

    /// <summary>The area to scroll is only known after the layout.</summary>
    private void ShowGitHostForm()
    {
        if (ViewModel?.GitHostForm is not null) Dispatcher.UIThread.Post(() => GitHostFormPresenter.BringIntoView(), DispatcherPriority.Loaded);
    }
}