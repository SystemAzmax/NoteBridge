using Microsoft.UI.Xaml;
using NoteBridge.App.Resources;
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
        Title = string.Format(Strings.FirstSyncWindowTitle, AppInfoProvider.GetProductName());
        WindowIcon.Apply(AppWindow);
        AppWindow.Resize(new SizeInt32(720, 560));

        var lines = plan.Actions.Select(SyncActionText.Describe).ToList();
        ActionList.ItemsSource = lines.Count > 0 ? lines : [Strings.FirstSyncNoChanges];
        var errors = plan.Actions.Count(a => a.Kind == SyncActionKind.Error);
        SummaryText.Text = string.Format(Strings.FirstSyncSummary, plan.Actions.Count) +
                           (errors > 0 ? "\n" + string.Format(Strings.FirstSyncUnchecked, errors) : "");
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
