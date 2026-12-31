using Microsoft.UI.Xaml;
using NoteBridge.App.Resources;
using NoteBridge.App.Services;
using NoteBridge.Core.Sync;

namespace NoteBridge.App;

/// <summary>
/// 初回の同期の前に、することの一覧を見せて確認を取る。閉じたら「同期しない」。
/// 初回の同期がまだの組をまとめて見せ、組ごとに名前 (ローカルのフォルダー ⇔ メモのフォルダー) の下に並べる
/// </summary>
public sealed partial class FirstSyncWindow : Window
{
    // 閉じる処理の中で続きが動かないようにする (同期を取りやめるときに、外から閉じることがあるため)
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal FirstSyncWindow(IReadOnlyList<FirstSyncPlan> plans)
    {
        InitializeComponent();
        // 表示言語に合わせて日本語名と英語名を切り替える
        Title = string.Format(Strings.FirstSyncWindowTitle, AppInfoProvider.GetProductName());
        WindowIcon.Apply(AppWindow);
        WindowSizer.ApplyInitialSize(this, 720, 560);
        AppAppearanceApplier.ApplyTheme(this, App.Theme);

        var lines = new List<string>();
        foreach (var plan in plans)
        {
            lines.Add(plan.Folder.Name);
            lines.AddRange(plan.Plan.Actions.Count > 0
                ? plan.Plan.Actions.Select(a => "    " + SyncActionText.Describe(a))
                : ["    " + Strings.FirstSyncNoChanges]);
        }
        ActionList.ItemsSource = lines;
        var actions = plans.Sum(p => p.Plan.Actions.Count);
        var errors = plans.Sum(p => p.Plan.Actions.Count(a => a.Kind == SyncActionKind.Error));
        SummaryText.Text = string.Format(Strings.FirstSyncSummary, actions) +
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
