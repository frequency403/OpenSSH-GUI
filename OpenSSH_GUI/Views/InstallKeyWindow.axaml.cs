using JetBrains.Annotations;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class InstallKeyWindow : WindowBase<InstallKeyWindowViewModel, SshKeyFile>
{
    public InstallKeyWindow() { InitializeComponent(); }
}
