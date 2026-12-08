using Microsoft.UI.Xaml;
using NoteBridge.App.Services;
using NoteBridge.Core.Sync;
using Windows.Graphics;

namespace NoteBridge.App;

/// <summary>初回の同期の前に、することの一覧を見せて確認を取る。閉じたら「同期しない」</summary>
public sealed partial class FirstSyncWindow : Window
{
    private readonly TaskCompletionSource<bool> _result = new();

    public FirstSyncWindow(SyncReport plan)
    {
        InitializeComponent();
        // 表示言語に合わせて日本語名と英語名を切り替える
        Title = $"{AppInfoProvider.GetProductName()} - 初回の同期";
        WindowIcon.Apply(AppWindow);
        AppWindow.Resize(new SizeInt32(720, 560));

        var lines = plan.Actions.Select(SyncActionText.Describe).ToList();
        ActionList.ItemsSource = lines.Count > 0 ? lines : ["変更はありません (ファイルとメモはすでにそろっています)"];
        var errors = plan.Actions.Count(a => a.Kind == SyncActionKind.Error);
        SummaryText.Text = $"同期すると、次の {plan.Actions.Count} 件のことをします。まだ何も書き込んでいません。" +
                           (errors > 0 ? $"\n{errors} 件は確かめられませんでした (ログを見てください)。" : "");
        Closed += (_, _) => _result.TrySetResult(false);
    }

    /// <summary>「この内容で同期する」なら true</summary>
    public Task<bool> Result => _result.Task;

    private void OnSyncClick(object sender, RoutedEventArgs e)
    {
        _result.TrySetResult(true);
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
