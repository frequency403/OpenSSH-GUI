using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.MVVM;
using ReactiveUI.Avalonia;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;

namespace OpenSSH_GUI.Core.Resources.Wrapper;

public abstract class WindowBase<TViewModel, TViewModelInitializer> : WindowBase<TViewModel>
    where TViewModel : ViewModelBase<TViewModelInitializer>
{
    public async ValueTask InitializeAsync(TViewModelInitializer initializer,
        WindowStartupLocation startupLocation = WindowStartupLocation.CenterScreen,
        CancellationToken cancellationToken = default)
    {
        WindowInitialize(startupLocation);
        ArgumentNullException.ThrowIfNull(ViewModel);
        await ViewModel.InitializeAsync(initializer, cancellationToken);
    }
}

public abstract class WindowBase<TViewModel> : ReactiveWindow<TViewModel>, IDisposable
    where TViewModel : ViewModelBase
{
    private MultipleDisposable Disposables { get; } = new();
    public required ILogger<WindowBase<TViewModel>> Logger { get; set; }
    public required IServiceProvider Services { get; set; }
    public required AppIconStore AppIconStore { get; set; }
    
    public void Dispose() { Disposables.Dispose(); }

    protected void WindowInitialize(WindowStartupLocation startupLocation = WindowStartupLocation.CenterScreen)
    {
        EnsureInitialized();
        Signal.FromEventPattern(
                h => ActualThemeVariantChanged += h,
                h => ActualThemeVariantChanged -= h)
            .ObserveOnUiThread()
            .Subscribe(_ => SetIcon())
            .DisposeWith(Disposables);
        try
        {
            ViewModel = Services.GetRequiredKeyedService<TViewModel>(typeof(TViewModel).Name);
            ViewModel.GetTopLevel = () => GetTopLevel(this);
        }
        catch (Exception e)
        {
            Logger.LogError(e, "Failed to resolve {className}", nameof(TViewModel));
            throw;
        }

        SetIcon();
        WindowStartupLocation = startupLocation;
        ViewModel.Close += RequestClose;
    }

    private void SetIcon()
    {
        try
        {
            if (Enum.TryParse<ThemeVariant>(ActualThemeVariant.Key.ToString(), true, out var themeVariant))
                Icon = AppIconStore.GetWindowIcon(string.Join("_", nameof(WindowIcon), 32, themeVariant).ToLower());
            else
                Logger.LogWarning("Could not resolve theme variant {themeVariant}", ActualThemeVariant);
        }
        catch (Exception e)
        {
            Logger.LogError(e, "Failed to resolve AppIcon");
            throw;
        }
    }

    public async ValueTask InitializeAsync(WindowStartupLocation startupLocation = WindowStartupLocation.CenterScreen,
        CancellationToken cancellationToken = default)
    {
        WindowInitialize(startupLocation);
        ArgumentNullException.ThrowIfNull(ViewModel);
        await ViewModel!.InitializeAsync(cancellationToken);
    }

    private void RequestClose(object? sender, EventArgs e)
    {
        Logger.LogDebug("RequestClose from {sender}", sender);
        Close();
    }
}