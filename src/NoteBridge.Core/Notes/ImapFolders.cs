using MailKit;
using MailKit.Net.Imap;

namespace NoteBridge.Core.Notes;

/// <summary>メモを同期できる IMAP フォルダーを探す (設定画面の一覧に使う)</summary>
public static class ImapFolders
{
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
        var notes = names.Where(n => n.Equals("Notes", StringComparison.OrdinalIgnoreCase) ||
                                     n.StartsWith("Notes/", StringComparison.OrdinalIgnoreCase)).ToList();
        return (notes.Count > 0 ? notes : names).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>メモの同期に使えるフォルダーか (INBOX と [Gmail] の下は使わない)</summary>
    public static bool IsSyncable(string folderName) =>
        !string.IsNullOrWhiteSpace(folderName) &&
        !folderName.Equals("INBOX", StringComparison.OrdinalIgnoreCase) &&
        !folderName.StartsWith("[Gmail]", StringComparison.OrdinalIgnoreCase);
}
