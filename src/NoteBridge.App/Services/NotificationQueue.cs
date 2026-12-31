using System.Globalization;
using System.Text;

namespace NoteBridge.App.Services;

/// <summary>通知の種類 (アイコン)</summary>
public enum NotificationLevel
{
    Info,

    Warning,

    /// <summary>急ぐ知らせ (認証の失敗など)。待っているほかの通知より先に出す</summary>
    Error,
}

/// <summary>まだ出していない通知</summary>
public sealed record PendingNotification(string Title, string Message, NotificationLevel Level);

/// <summary>
/// 出すのを待っている通知。続けて出すと前の通知が表示されずに消えるので、ここにためて、間隔をあけて 1 つずつ取り出す。
/// UI スレッドだけで使う
/// </summary>
public sealed class NotificationQueue
{
    /// <summary>トレイアイコンの通知の本文の長さの上限 (Windows の決まり)</summary>
    public const int MaxMessageLength = 255;

    private readonly List<PendingNotification> _pending = [];

    /// <summary>待っている通知 (出す順)</summary>
    public IReadOnlyList<PendingNotification> Pending => _pending;

    /// <summary>
    /// 通知を足す。急ぐ知らせは、待っているほかの通知より前に入れる。
    /// 同じ通知が待っていれば足さない (同期のたびに同じことを知らせるドライランで、溜まり続けないように)
    /// </summary>
    public void Add(string title, string message, NotificationLevel level)
    {
        var notification = new PendingNotification(title, Shorten(message), level);
        if (_pending.Contains(notification))
        {
            return;
        }
        var index = level == NotificationLevel.Error
            ? _pending.TakeWhile(p => p.Level == NotificationLevel.Error).Count()
            : _pending.Count;
        _pending.Insert(index, notification);
    }

    /// <summary>次に出す通知を取り出す。無ければ null</summary>
    public PendingNotification? Take()
    {
        if (_pending.Count == 0)
        {
            return null;
        }
        var next = _pending[0];
        _pending.RemoveAt(0);
        return next;
    }

    /// <summary>長すぎる本文を、絵文字などの途中で切らないように縮める</summary>
    private static string Shorten(string message)
    {
        if (message.Length <= MaxMessageLength)
        {
            return message;
        }
        var builder = new StringBuilder();
        var elements = StringInfo.GetTextElementEnumerator(message);
        while (elements.MoveNext() && builder.Length + elements.GetTextElement().Length < MaxMessageLength)
        {
            builder.Append(elements.GetTextElement());
        }
        return builder.Append('…').ToString();
    }
}
