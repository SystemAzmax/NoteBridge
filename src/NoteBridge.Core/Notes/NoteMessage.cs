using MimeKit.Utils;
using MimeKit;
using NoteBridge.Core.Conversion;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Notes;

/// <summary>メモ 1 件の内容 (MIME から取り出したもの)</summary>
/// <param name="Uuid">X-Universally-Unique-Identifier (大文字)</param>
/// <param name="Text">本文のテキスト (正規化済み)</param>
/// <param name="IsReadOnly">画像・添付などテキストにすると失われる内容があり、上書きしてはいけないメモ</param>
public sealed record NoteContent(string Uuid, string Text, bool IsReadOnly, DateTimeOffset? CreatedAt, DateTimeOffset? ModifiedAt)
{
    /// <summary>メモのタイトル (本文の 1 行目)</summary>
    public string Title => NoteMessage.TitleOf(Text);
}

/// <summary>
/// Apple メモの MIME の組み立てと解析 (開発指示書 5 章、docs/note-format.md)。
/// 形式の知識はここに閉じ込める。
/// </summary>
public static class NoteMessage
{
    public const string TypeHeader = "X-Uniform-Type-Identifier";
    public const string NoteType = "com.apple.mail-note";
    public const string UuidHeader = "X-Universally-Unique-Identifier";
    public const string CreatedDateHeader = "X-Mail-Created-Date";

    /// <summary>Apple メモのメッセージか</summary>
    public static bool IsNote(MimeMessage message) =>
        string.Equals(message.Headers[TypeHeader]?.Trim(), NoteType, StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(message.Headers[UuidHeader]);

    /// <summary>UUID を、ヘッダーと同じ大文字の形にそろえる</summary>
    public static string NormalizeUuid(string uuid) => uuid.Trim().ToUpperInvariant();

    /// <summary>メモの内容を取り出す。Apple メモでなければ例外にする</summary>
    public static NoteContent Parse(MimeMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!IsNote(message))
        {
            throw new FormatException(Strings.NotAppleNote);
        }

        var uuid = NormalizeUuid(message.Headers[UuidHeader]!);
        string text;
        bool isReadOnly;
        switch (message.Body)
        {
            case null:
                // 新規作成した直後の版は本文が空
                text = "";
                isReadOnly = false;
                break;
            case TextPart { IsHtml: true } html:
                var body = html.Text ?? "";
                text = NoteHtmlConverter.ToText(body);
                isReadOnly = NoteHtmlConverter.ContainsUnsupportedContent(body);
                break;
            case TextPart plain:
                text = plain.Text ?? "";
                isReadOnly = false;
                break;
            default:
                // multipart (画像入りなど) は読み取り専用。テキストは HTML のパートから取る
                var htmlBody = message.HtmlBody;
                text = htmlBody is null ? message.TextBody ?? "" : NoteHtmlConverter.ToText(htmlBody);
                isReadOnly = true;
                break;
        }

        return new NoteContent(
            uuid,
            TextNormalizer.Normalize(text),
            isReadOnly,
            ParseDate(message.Headers[CreatedDateHeader]),
            message.Headers[HeaderId.Date] is null ? null : message.Date);
    }

    /// <summary>テキストから、iPhone が保存するのと同じ形のメモのメッセージを作る</summary>
    /// <param name="fromAddress">アカウントのメールアドレス</param>
    public static MimeMessage Build(string uuid, string text, DateTimeOffset createdAt, DateTimeOffset modifiedAt, string fromAddress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uuid);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromAddress);

        var normalized = TextNormalizer.Normalize(text);
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(fromAddress));
        message.Headers.Add(TypeHeader, NoteType);
        message.Date = modifiedAt;
        message.Headers.Add(CreatedDateHeader, DateUtils.FormatDate(createdAt));
        message.Subject = TitleOf(normalized);
        message.Headers.Add(UuidHeader, NormalizeUuid(uuid));
        message.MessageId = MimeUtils.GenerateMessageId(DomainOf(fromAddress));
        message.Body = new TextPart("html")
        {
            Text = NoteHtmlConverter.ToHtml(normalized),
            ContentTransferEncoding = ContentEncoding.QuotedPrintable,
        };
        return message;
    }

    /// <summary>
    /// メモのタイトル (空白だけでない最初の行)。iPhone も 1 行目が空のメモでは次の行を Subject にする (docs/note-format.md 9 章)
    /// </summary>
    public static string TitleOf(string text) =>
        TextNormalizer.Normalize(text).Split('\n').FirstOrDefault(line => !string.IsNullOrWhiteSpace(line)) ?? "";

    /// <summary>本文の 1 行目 (空でもそのまま返す)</summary>
    public static string FirstLineOf(string text)
    {
        var normalized = TextNormalizer.Normalize(text);
        var end = normalized.IndexOf('\n');
        return end < 0 ? normalized : normalized[..end];
    }

    private static DateTimeOffset? ParseDate(string? value) =>
        value is not null && DateUtils.TryParse(value, out var date) ? date : null;

    private static string DomainOf(string address)
    {
        var at = address.LastIndexOf('@');
        return at < 0 ? "localhost" : address[(at + 1)..];
    }
}
