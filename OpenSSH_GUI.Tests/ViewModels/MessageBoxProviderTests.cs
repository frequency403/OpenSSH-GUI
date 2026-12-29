using Avalonia.Controls;
using OpenSSH_GUI.Tests.Headless;
using Avalonia.Threading;
using OpenSSH_GUI.Dialogs.Services;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

[Trait("Category", "UI")]
public sealed class MessageBoxProviderTests
{
    [AvaloniaFact]
    public async Task ShowMessageBox_FromAnOpenWindow_BelongsToThatWindow()
    {
        var main = new Window();
        main.Show();
        var details = new Window();
        var detailsClosed = details.ShowDialog(main);

        var result = new MessageBoxProvider(main).ShowMessageBoxAsync("Title", "Message");
        Dispatcher.UIThread.RunJobs();

        var dialog = details.OwnedWindows.ShouldHaveSingleItem();
        main.OwnedWindows.ShouldBe([details]);
        dialog.Close();
        details.Close();
        await result;
        await detailsClosed;
    }
}
