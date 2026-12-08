using MailKit;
using MailKit.Net.Imap;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Notes;

/// <summary>メモを同期できる IMAP フォルダーを探す・作る (設定画面で使う)</summary>
public static class ImapFolders
{
    /// <summary>iPhone が Gmail のメモを置くフォルダー</summary>
    public const string NotesFolder = "Notes";
    /// <summary>
    /// iPhone が Gmail のメモを置くフォルダー (Notes とその下) の名前。Notes が無ければ、INBOX と [Gmail] の下を除くすべて
    /// </summary>
    public static async Task<IReadOnlyList<string>> ListNoteFoldersAsync(ImapClient client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var names = new List<string>();
        foreach (var ns in client.PersonalNamespaces)
        {
            var folders = await client.GetFoldersAsync(ns, StatusItems.None, subscribedOnly: false, cancellationToken);
            names.AddRange(folders
                .Where(f => !f.Attributes.HasFlag(FolderAttributes.NonExistent) && !f.Attributes.HasFlag(FolderAttributes.NoSelect))
                .Select(f => f.FullName)
                .Where(IsSyncable));
        }
        var notes = names.Where(n => n.Equals(NotesFolder, StringComparison.OrdinalIgnoreCase) ||
                                     n.StartsWith(NotesFolder + "/", StringComparison.OrdinalIgnoreCase)).ToList();
        return (notes.Count > 0 ? notes : names).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// <see cref="NotesFolder"/> の下に、メモのフォルダーを作る。Gmail では Notes の下の入れ子のラベルになり、
    /// iPhone のメモアプリでも Gmail のフォルダーとして出る (iPhone のメモアプリでは Gmail の下にフォルダーを作れない)。
    /// 同じ名前のフォルダーが (大文字と小文字の違いを除いて) もうあれば、作らずにそれを返す。
    /// </summary>
    /// <param name="name">作るフォルダーの名前 (Notes/ は付けても付けなくてもよい)</param>
    /// <exception cref="ArgumentException">名前が空か、使えない文字を含む</exception>
    /// <exception cref="FolderNotFoundException">Notes が無い (iPhone で Gmail のメモがオンになっていない)</exception>
    public static async Task<CreatedNoteFolder> CreateNoteFolderAsync(ImapClient client, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var error = ValidateNewFolderName(name);
        if (error is not null)
        {
            throw new ArgumentException(error, nameof(name));
        }
        var leaf = TrimNotesPrefix(name);

        var notes = await client.GetFolderAsync(NotesFolder, cancellationToken);
        var subfolders = await notes.GetSubfoldersAsync(subscribedOnly: false, cancellationToken);
        var existing = subfolders.FirstOrDefault(f => f.Name.Equals(leaf, StringComparison.OrdinalIgnoreCase)
                                                      && !f.Attributes.HasFlag(FolderAttributes.NonExistent));
        if (existing is not null)
        {
            return new CreatedNoteFolder(existing.FullName, Created: false);
        }
        var created = await notes.CreateAsync(leaf, isMessageFolder: true, cancellationToken);
        // MailKit は作ったフォルダーを返せないとき null を返す。そのときは名前を組み立てる
        return new CreatedNoteFolder(created?.FullName ?? notes.FullName + notes.DirectorySeparator + leaf, Created: true);
    }

    /// <summary>作るフォルダーの名前を確かめる。使えなければ理由を返す (使えれば null)</summary>
    public static string? ValidateNewFolderName(string? name)
    {
        var leaf = TrimNotesPrefix(name ?? "");
        if (leaf.Length == 0)
        {
            return Strings.ImapFolderNameEmpty;
        }
        if (leaf.Contains('/') || leaf.Any(char.IsControl))
        {
            return Strings.ImapFolderNameInvalid;
        }
        return null;
    }

    /// <summary>先頭の Notes/ と前後の空白を除く</summary>
    private static string TrimNotesPrefix(string name)
    {
        var trimmed = name.Trim();
        return trimmed.StartsWith(NotesFolder + "/", StringComparison.OrdinalIgnoreCase)
            ? trimmed[(NotesFolder.Length + 1)..].Trim()
            : trimmed;
    }

    /// <summary>メモの同期に使えるフォルダーか (INBOX と [Gmail] の下は使わない)</summary>
    public static bool IsSyncable(string folderName) =>
        !string.IsNullOrWhiteSpace(folderName) &&
        !folderName.Equals("INBOX", StringComparison.OrdinalIgnoreCase) &&
        !folderName.StartsWith("[Gmail]", StringComparison.OrdinalIgnoreCase);
}

/// <summary>作ったメモのフォルダー</summary>
/// <param name="FullName">フォルダーの名前 (例: Notes/Windows)</param>
/// <param name="Created">新しく作った。false なら、同じ名前のフォルダーがもうあった</param>
public sealed record CreatedNoteFolder(string FullName, bool Created);
