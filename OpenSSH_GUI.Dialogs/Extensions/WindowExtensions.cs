using Avalonia.Controls;

namespace OpenSSH_GUI.Dialogs.Extensions;

public static class WindowExtensions
{
    extension(Window window)
    {
        /// <summary>
        ///     The window the user is working in: this one or the last dialog above it. A dialog that belongs to the main window
        ///     would bring the main window in front of the other windows when it closes.
        /// </summary>
        public Window TopWindow
        {
            get
            {
                var top = window;
                while (top.OwnedWindows.LastOrDefault(owned => owned.IsVisible) is { } owned) top = owned;
                return top;
            }
        }
    }
}
