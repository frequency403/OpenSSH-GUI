using JetBrains.Annotations;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class EditSshConfigWindow : WindowBase<EditSshConfigViewModel>
{
    public EditSshConfigWindow() { InitializeComponent(); }
}
