using Avalonia.Controls;
using Avalonia.Input;

namespace LockVault.UI.Views;

public partial class VaultNoteView : UserControl
{
    public VaultNoteView() => InitializeComponent();

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is ViewModels.VaultNoteViewModel vm)
        {
            vm.LoadCommand.Execute(null);
        }
    }
}
