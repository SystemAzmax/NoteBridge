using System.Globalization;
using Microsoft.VisualBasic.FileIO;
using NoteBridge.Core.Conversion;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Local;

/// <summary>同期フォルダーのファイル 1 つ</summary>
/// <param name="RelativePath">同期フォルダーからの相対パス (初版はファイル名だけ)</param>
/// <param name="Text">内容 (改行は LF。最後の改行は含まない)</param>
public sealed record LocalFile(string RelativePath, string Text, TextFileFormat Format, bool IsReadOnly);

/// <summary>
/// 同期フォルダーの読み書き (開発指示書 6.1、6.6、6.8、7 章)。
/// サブフォルダーは見ない。ファイルを完全に削除する処理は持たない。
/// </summary>
public sealed class LocalFolderStore
{
    private readonly HashSet<string> _extensions;
    private readonly HashSet<string>? _selectedFiles;
    private readonly TimeProvider _time;
    private readonly Action<string> _retireHistoryFile;

    /// <param name="retireHistoryFile">世代数を超えた履歴のファイルを片付ける処理。既定は Windows のごみ箱へ送る (テストで差し替える)</param>
    /// <param name="selectedFiles">同期するファイルの名前。null ならフォルダーの (拡張子と除外の規則に合う) ファイルをすべて同期する</param>
    public LocalFolderStore(string root, IEnumerable<string> extensions, TextFileFormat newFileFormat, int historyGenerations,
        TimeProvider? time = null, Action<string>? retireHistoryFile = null, IEnumerable<string>? selectedFiles = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(extensions);

        Root = Path.GetFullPath(root);
        _extensions = new HashSet<string>(extensions.Select(NormalizeExtension), StringComparer.OrdinalIgnoreCase);
        NewFileFormat = newFileFormat ?? throw new ArgumentNullException(nameof(newFileFormat));
        HistoryGenerations = Math.Max(0, historyGenerations);
        _time = time ?? TimeProvider.System;
        _retireHistoryFile = retireHistoryFile ?? SendToRecycleBin;
        _selectedFiles = selectedFiles is null ? null : new HashSet<string>(selectedFiles, StringComparer.OrdinalIgnoreCase);
    }

    public string Root { get; }

    public TextFileFormat NewFileFormat { get; }

    public int HistoryGenerations { get; }

    private string WorkFolder => Path.Combine(Root, AppPaths.WorkFolderName);

    /// <summary>フォルダーのファイルをすべて同期する (同期するファイルを選んでいない)</summary>
    public bool SelectsAllFiles => _selectedFiles is null;

    /// <summary>同期するファイルとして選んだものか (ファイルを選んでいなければ常に true)</summary>
    public bool IsSelected(string relativePath) => _selectedFiles?.Contains(relativePath) ?? true;

    /// <summary>同期の対象にする拡張子か</summary>
    public bool IsTargetExtension(string extension) => _extensions.Contains(NormalizeExtension(extension));

    /// <summary>
    /// ファイルを書く・移す直前に知らせる (相対パスと、書いたあとの内容のハッシュ。移すときは null)。
    /// 自分の書き込みを、利用者の保存と見分けるため
    /// </summary>
    public event Action<string, string?>? Writing;

    /// <summary>フォルダーの中身が今見えるか (ネットワーク ドライブや USB メモリは、同期の途中でも見えなくなる)</summary>
    public bool RootExists
    {
        get
        {
            try
            {
                ReadRoot();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>フォルダーの中身が見えなければ例外にする。見えないフォルダーのファイルを「削除された」とみなさないために、削除とみなす前にも呼ぶ</summary>
    /// <exception cref="DirectoryNotFoundException">フォルダーが見つからない</exception>
    /// <exception cref="UnauthorizedAccessException">フォルダーの中身を見る権限が無い</exception>
    public void EnsureRootExists()
    {
        try
        {
            ReadRoot();
        }
        catch (IOException ex)
        {
            throw RootMissing(ex);
        }
    }

    /// <summary>
    /// 一覧の最初の 1 件を読む (空のフォルダーでもよい)。Directory.Exists では、行き先の無いジャンクションなどのリンクも「ある」ことになり、
    /// 行き先のドライブが外れたことが分からない
    /// </summary>
    private void ReadRoot() => _ = Directory.EnumerateFileSystemEntries(Root).Any();

    internal DirectoryNotFoundException RootMissing(Exception? innerException = null) =>
        new(string.Format(Strings.LocalFolderMissing, Root), innerException);

    /// <summary>同期の対象にするファイル (相対パス) の一覧</summary>
    public IReadOnlyList<string> ListFiles()
    {
        EnsureRootExists();

        return new DirectoryInfo(Root)
            .EnumerateFiles("*", System.IO.SearchOption.TopDirectoryOnly)
            .Where(IsTarget)
            .Select(f => f.Name)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>同期の対象にするファイルか (拡張子と除外の規則、開発指示書 6.1。ファイルを選んでいれば、選んだものだけ)</summary>
    public bool IsTarget(FileInfo file) => IsTargetName(file.Name) && !file.Attributes.HasFlag(FileAttributes.Hidden);

    /// <summary>ファイル名だけで判断できる範囲で、同期の対象にするファイルか (削除されたファイルの監視イベントにも使う)</summary>
    public bool IsTargetName(string name)
    {
        if (!IsSelected(name))
        {
            return false;
        }
        if (!_extensions.Contains(Path.GetExtension(name)))
        {
            return false;
        }
        return !FileNameGenerator.IsExcludedName(name);
    }

    public bool Exists(string relativePath) => File.Exists(FullPath(relativePath));

    /// <summary>ファイルを読む。無ければ null</summary>
    /// <exception cref="TextEncodingException">対応していない文字コードのファイル</exception>
    public LocalFile? Read(string relativePath)
    {
        var path = FullPath(relativePath);
        if (!File.Exists(path))
        {
            return null;
        }
        var bytes = File.ReadAllBytes(path);
        var (text, format) = TextFileFormat.Decode(bytes);
        var isReadOnly = File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);
        return new LocalFile(relativePath, text, format, isReadOnly);
    }

    /// <summary>
    /// 対応していない文字コードのファイルを、Shift_JIS とみなして読んだ内容のハッシュ。読めなければ null。
    /// 改名を見分けるためだけに使い、メモには送らない。
    /// 1.1.0 までは、このようなファイルも Shift_JIS として同期していたので、そのころの対応付けとも比べられる
    /// </summary>
    public string? HashOfUnsupported(string relativePath)
    {
        try
        {
            return TextNormalizer.Hash(TextFileFormat.ShiftJis.GetString(File.ReadAllBytes(FullPath(relativePath))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 既存のファイルを書き換える。元の文字コード・改行・BOM を保ち、書き換える前の内容を履歴に残す。
    /// 元の文字コードで書けない文字があれば、UTF-8 (BOM 付き) で書く。
    /// 読み取り専用の属性が付いていれば、書くときだけ外して付け直す。
    /// </summary>
    public void Overwrite(string relativePath, string text)
    {
        var path = FullPath(relativePath);
        var bytes = File.ReadAllBytes(path);
        var (_, format) = TextFileFormat.Decode(bytes);
        SaveHistory(relativePath, bytes);

        var attributes = File.GetAttributes(path);
        var wasReadOnly = attributes.HasFlag(FileAttributes.ReadOnly);
        if (wasReadOnly)
        {
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }
        try
        {
            Writing?.Invoke(relativePath, TextNormalizer.Hash(text));
            WriteAtomically(path, format.ForText(text).Encode(text));
        }
        finally
        {
            if (wasReadOnly)
            {
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            }
        }
    }

    /// <summary>新しいファイルを作る。同名があれば「名前 (2).txt」のようにずらし、作ったファイルの相対パスを返す</summary>
    /// <param name="format">null なら新規ファイルの設定の形。その文字コードで書けない文字があれば、UTF-8 (BOM 付き) で書く</param>
    public string CreateNew(string baseName, string extension, string text, TextFileFormat? format = null, ISet<string>? reservedNames = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseName);

        var ext = NormalizeExtension(extension);
        var name = FileNameGenerator.MakeUnique(baseName, ext,
            candidate => File.Exists(FullPath(candidate)) || (reservedNames?.Contains(candidate) ?? false));
        var path = FullPath(name);
        Writing?.Invoke(name, TextNormalizer.Hash(text));
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        {
            stream.Write((format ?? NewFileFormat).ForText(text).Encode(text));
        }
        return name;
    }

    /// <summary>ファイルを .notebridge/trash/ へ移す (完全には削除しない)。移した先のパスを返す</summary>
    public string MoveToTrash(string relativePath)
    {
        var source = FullPath(relativePath);
        var trash = CreateWorkFolder(AppPaths.TrashFolderName);

        var name = Path.GetFileName(relativePath);
        var destination = Path.Combine(trash, name);
        if (File.Exists(destination))
        {
            destination = Path.Combine(trash,
                $"{Path.GetFileNameWithoutExtension(name)}.{Timestamp()}{Path.GetExtension(name)}");
        }
        Writing?.Invoke(relativePath, null);
        File.Move(source, destination);
        return destination;
    }

    /// <summary>読み取り専用の属性を付ける・外す</summary>
    public void SetReadOnly(string relativePath, bool readOnly)
    {
        var path = FullPath(relativePath);
        var attributes = File.GetAttributes(path);
        var updated = readOnly ? attributes | FileAttributes.ReadOnly : attributes & ~FileAttributes.ReadOnly;
        if (updated != attributes)
        {
            File.SetAttributes(path, updated);
        }
    }

    private string FullPath(string relativePath)
    {
        // 初版はサブフォルダーを扱わない。相対パスはファイル名だけにする
        var name = Path.GetFileName(relativePath);
        if (name.Length == 0 || name != relativePath)
        {
            throw new ArgumentException(string.Format(Strings.LocalFolderFileNameRequired, relativePath), nameof(relativePath));
        }
        return Path.Combine(Root, name);
    }

    /// <summary>書き換える前の内容を .notebridge/history/ に残し (最新の履歴と同じなら足さない)、古い世代はごみ箱 (Windows) に送る</summary>
    private void SaveHistory(string relativePath, byte[] bytes)
    {
        if (HistoryGenerations == 0)
        {
            return;
        }
        var history = CreateWorkFolder(AppPaths.HistoryFolderName);

        var baseName = Path.GetFileNameWithoutExtension(relativePath);
        var ext = Path.GetExtension(relativePath);
        // 上書きに失敗すると、次の同期でやり直す。そのたびに足すと、同じ内容で埋まって前の世代が押し出されるので、最新と同じなら足さない
        if (HistoryOf(history, baseName, ext).FirstOrDefault() is not { } latest || !HasContent(latest, bytes))
        {
            File.WriteAllBytes(Path.Combine(history, $"{baseName}.{Timestamp()}{ext}"), bytes);
        }
        foreach (var path in HistoryOf(history, baseName, ext).Skip(HistoryGenerations))
        {
            _retireHistoryFile(path);
        }
    }

    /// <summary>
    /// ファイルの履歴を、新しい順に返す。大文字と小文字だけが違う名前の履歴も混ざる (Windows では同じ名前) ので、
    /// 名前を除いた日時の部分で並べる
    /// </summary>
    private static IEnumerable<string> HistoryOf(string history, string baseName, string ext) =>
        Directory.EnumerateFiles(history, $"{baseName}.*{ext}")
            .Where(p => IsHistoryOf(Path.GetFileName(p), baseName, ext))
            .OrderByDescending(p => Path.GetFileName(p)[(baseName.Length + 1)..], StringComparer.Ordinal);

    /// <summary>ファイルの内容が同じか。使用中などで読めなければ false</summary>
    private static bool HasContent(string path, byte[] bytes)
    {
        try
        {
            return new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>完全には削除せず、Windows のごみ箱へ送る</summary>
    private static void SendToRecycleBin(string path) =>
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);

    private static bool IsHistoryOf(string fileName, string baseName, string ext)
    {
        if (fileName.Length < baseName.Length + 1 + ext.Length)
        {
            return false;
        }
        var middle = fileName[(baseName.Length + 1)..^ext.Length];
        return middle.Length == "yyyyMMdd-HHmmssfff".Length &&
               DateTime.TryParseExact(middle, "yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private string Timestamp() => _time.GetLocalNow().ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture);

    /// <summary>
    /// 履歴やゴミ箱のフォルダーを作り、パスを返す。同期フォルダーが見えないときは作らない
    /// (同期フォルダーまで空で作ってしまうと、次の同期で、すべてのファイルが削除されたように見えるため)
    /// </summary>
    private string CreateWorkFolder(string relativePath)
    {
        EnsureRootExists();
        var folder = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(folder);
        HideWorkFolder();
        return folder;
    }

    private void HideWorkFolder()
    {
        var info = new DirectoryInfo(WorkFolder);
        if (info.Exists && !info.Attributes.HasFlag(FileAttributes.Hidden))
        {
            info.Attributes |= FileAttributes.Hidden;
        }
    }

    /// <summary>
    /// 一時ファイルに書いてから置き換える (書きかけの状態をエディターや同期に見せない)。
    /// File.Replace は元のファイルの作成日時や属性を引き継ぐ。
    /// </summary>
    private static void WriteAtomically(string path, byte[] content)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $"~{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllBytes(temp, content);
        try
        {
            File.Replace(temp, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        catch
        {
            // 自分で作った一時ファイルだけを消す
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
            throw;
        }
    }

    private static string NormalizeExtension(string extension)
    {
        var ext = extension.Trim();
        return ext.StartsWith('.') ? ext : "." + ext;
    }
}
