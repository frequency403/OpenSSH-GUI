using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.MVVM;
using ReactiveUI.Avalonia;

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

public abstract class WindowBase<TViewModel> : ReactiveWindow<TViewModel>
    where TViewModel : ViewModelBase
{
    /// <summary>The font size that the sizes in the XAML files are made for.</summary>
    private const double BaseFontSize = 14;

    /// <summary>Space for the title bar, which is not part of the height of a window.</summary>
    private const double TitleBarHeight = 40;

    private Size? _designSize;
    private bool _canClose;
    private bool _isAsking;

    public required ILogger<WindowBase<TViewModel>> Logger { get; set; }
    public required IServiceProvider Services { get; set; }

    protected void WindowInitialize(WindowStartupLocation startupLocation = WindowStartupLocation.CenterScreen)
    {
        EnsureInitialized();
        try
        {
            ViewModel = Services.GetRequiredKeyedService<TViewModel>(typeof(TViewModel).Name);
            ViewModel.GetTopLevel = () => GetTopLevel(this);
        }
        catch (Exception e)
        {
            Logger.LogError(e, "Failed to resolve {className}", typeof(TViewModel).Name);
            throw;
        }

        ApplyStyling(); // From Avalonia. Without it, the font size of the settings is only known once the window is shown.
        _designSize = new Size(Width, Height);
        FitSize();
        WindowStartupLocation = startupLocation;
        ViewModel.Close += RequestClose;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // The user cannot enlarge these windows. The size of all others belongs to the user once they are open.
        if (change.Property == FontSizeProperty && !CanResize) FitSize();
    }

    /// <summary>
    ///     Asks before changes are lost, no matter how the window is closed. The end of the session of the operating system is
    ///     not delayed.
    /// </summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _canClose || ViewModel is null || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
        if (_isAsking)
        {
            e.Cancel = true;
            return;
        }

        var answer = ViewModel.CanCloseAsync();
        if (answer is { IsCompletedSuccessfully: true, Result: true }) return;
        e.Cancel = true;
        CloseAfter(answer);
    }

    private async void CloseAfter(Task<bool> answer)
    {
        _isAsking = true;
        try
        {
            _canClose = await answer;
        }
        catch (Exception e)
        {
            Logger.LogError(e, "Error asking about unsaved changes");
        }

        _isAsking = false;
        if (_canClose) Close();
    }

    /// <summary>Enlarges the window with the font, up to the size of the screen. Sizes set by the content stay unset.</summary>
    private void FitSize()
    {
        // A closed window has no screen, but its font size still changes when its styles are removed.
        if (_designSize is not { } size || PlatformImpl is null) return;
        var scale = Math.Max(1, FontSize / BaseFontSize);
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var available = screen?.WorkingArea.Size.ToSize(screen.Scaling) ?? Size.Infinity;
        if (!double.IsNaN(size.Width)) Width = Math.Min(size.Width * scale, available.Width);
        if (!double.IsNaN(size.Height)) Height = Math.Min(size.Height * scale, available.Height - TitleBarHeight);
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