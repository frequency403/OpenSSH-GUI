using JetBrains.Annotations;
using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class RestoreBackupWindow : WindowBase<RestoreBackupWindowViewModel, SshBackup>
{
    public RestoreBackupWindow() { InitializeComponent(); }
}
