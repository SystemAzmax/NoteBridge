using System.Windows.Input;

namespace NoteBridge.App;

/// <summary>トレイのメニューの項目から呼ぶ処理</summary>
internal sealed class RelayCommand(Action execute) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => execute();
}
