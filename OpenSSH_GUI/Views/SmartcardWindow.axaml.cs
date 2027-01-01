using JetBrains.Annotations;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class SmartcardWindow : WindowBase<SmartcardWindowViewModel>
{
    public SmartcardWindow() { InitializeComponent(); }
}
