using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Resources.Controls;

/// <summary>
///     The menu of the Git button of a key. Every time it opens, it creates the entries of the Git hosts above its other
///     items, because the settings and the key of a reused row can change.
/// </summary>
public class GitMenuFlyout : MenuFlyout
{
    private int _hostItems;

    /// <summary>Creates the entry of a <see cref="GitHostKey" />.</summary>
    public IDataTemplate? HostTemplate { get; set; }

    /// <inheritdoc />
    protected override void OnOpening(CancelEventArgs args)
    {
        for (; _hostItems > 0; _hostItems--) Items.RemoveAt(0);
        if (Target is { DataContext: SshKeyFile key } && TopLevel.GetTopLevel(Target) is { DataContext: MainWindowViewModel viewModel })
        {
            foreach (var target in viewModel.GitHosts.Select(host => new GitHostKey(host, key)))
            {
                var item = HostTemplate!.Build(target)!;
                item.DataContext = target;
                Items.Insert(_hostItems++, item);
            }

            if (_hostItems > 0) Items.Insert(_hostItems++, new Separator());
        }

        base.OnOpening(args);
    }
}
