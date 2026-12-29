using JetBrains.Annotations;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class ExportWindow : WindowBase<ExportWindowViewModel, (string WindowTitle, string Export)>
{
    public ExportWindow() { InitializeComponent(); }
}