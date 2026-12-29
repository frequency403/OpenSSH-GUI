using JetBrains.Annotations;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.ViewModels;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Validation.Extensions;

namespace OpenSSH_GUI.Views;

[UsedImplicitly, ExcludeFromViewRegistration]
public partial class AddKeyWindow : WindowBase<AddKeyWindowViewModel>
{
    public AddKeyWindow()
    {
        InitializeComponent();
        this.WhenActivated((MultipleDisposable disposables) =>
        {
            this.BindValidation<AddKeyWindow, AddKeyWindowViewModel, string, string>(
                ViewModel, model => model.KeyName,
                window => window.KeyFileNameValidation.Text!).DisposeWith(disposables);
            this.BindValidation<AddKeyWindow, AddKeyWindowViewModel, string, string>(
                ViewModel, model => model.RepeatedPassword,
                window => window.PasswordValidation.Text!).DisposeWith(disposables);
        });
    }
}