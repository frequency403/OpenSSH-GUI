using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Interfaces;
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

    private IMutableConfiguration<ApplicationConfiguration>? _configuration;
    private Size? _designSize;
    private Size _openedSize;
    private WindowState _openedState;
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
        if (CanResize) RestoreSize();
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

        CommitFocusedField();
        var answer = ViewModel.CanCloseAsync();
        if (answer is { IsCompletedSuccessfully: true, Result: true }) return;
        e.Cancel = true;
        CloseAfter(answer);
    }

    /// <summary>
    ///     Some fields only pass on their text when they lose the focus. Alt+F4 and the title bar do not take it from them, so the
    ///     ViewModel would not know about the change.
    /// </summary>
    private void CommitFocusedField()
    {
        if (FocusManager?.GetFocusedElement() is not TextBox field) return;
        FocusManager.Focus(null);
        field.Focus();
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

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _openedSize = ClientSize;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (CanResize) SaveSize();
    }

    private void RestoreSize()
    {
        _configuration = Services.GetService<IMutableConfiguration<ApplicationConfiguration>>();
        if (_configuration?.Current?.WindowSizes?.GetValueOrDefault(GetType().Name) is not { Width: > 0, Height: > 0 } size) return;
        _designSize = new Size(Math.Max(size.Width, MinWidth), Math.Max(size.Height, MinHeight));
        if (size.IsMaximized) WindowState = WindowState.Maximized;
        _openedState = WindowState;
    }

    /// <summary>Saves the size if the user changed it. The application can end after this, so it waits for the file.</summary>
    private void SaveSize()
    {
        if (_configuration is null || _designSize is not { } size || _openedSize == default) return;
        var isMaximized = WindowState is WindowState.Maximized;
        var isResized = WindowState is WindowState.Normal && (Math.Abs(ClientSize.Width - _openedSize.Width) >= 1 || Math.Abs(ClientSize.Height - _openedSize.Height) >= 1);
        if (!isResized && (WindowState == _openedState || WindowState is not (WindowState.Normal or WindowState.Maximized))) return;
        // The size before the window was maximized stays the one for the next start.
        if (isResized) size = ClientSize / Math.Max(1, FontSize / BaseFontSize);
        var name = GetType().Name;
        var saved = new WindowSize(Math.Round(size.Width), Math.Round(size.Height), isMaximized);
        try
        {
            Task.Run(() => _configuration.ExecuteConfigurationUpdateAsync(settings => settings.WindowSizes[name] = saved)).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Logger.LogWarning(e, "The size of {window} could not be saved", name);
        }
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