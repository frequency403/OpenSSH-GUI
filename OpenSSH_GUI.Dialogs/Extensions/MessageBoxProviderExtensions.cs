using Material.Icons;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;

namespace OpenSSH_GUI.Dialogs.Extensions;

public static class MessageBoxProviderExtensions
{
    extension(IMessageBoxProvider messageBoxProvider)
    {
        /// <summary>Asks a question that nothing is lost with. For a removal, use <see cref="IMessageBoxProvider.ConfirmRemovalAsync" />.</summary>
        /// <returns><see langword="true" /> if the user confirmed with "Yes".</returns>
        public async Task<bool> ConfirmAsync(string title, string message, MaterialIconKind icon = MaterialIconKind.QuestionBoxOutline) =>
            await messageBoxProvider.ShowMessageBoxAsync(title, message, MessageBoxButtons.YesNo, icon) is MessageBoxResult.Yes;
    }
}
