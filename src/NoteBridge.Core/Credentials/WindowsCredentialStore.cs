using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Credentials;

/// <summary>
/// Windows の資格情報マネージャー (「Windows 資格情報」の汎用資格情報) にパスワードを保存する。
/// Win32 の CredWriteW / CredReadW / CredDeleteW を直接呼ぶ。CLI とトレイアプリで同じ保存先を使う。
/// パスワードはログにも例外メッセージにも含めない。
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class WindowsCredentialStore
{
    /// <summary>IMAP のアプリパスワードを保存するときのターゲット名</summary>
    public static string ImapTargetName(ImapSettings imap) =>
        $"NoteBridge:imap:{imap.UserName}@{imap.Host}";

    /// <summary>保存したパスワードを読む。保存されていなければ null</summary>
    public static string? Read(string targetName)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);

        if (!CredReadW(targetName, CredTypeGeneric, 0, out var credentialPtr))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == ErrorNotFound)
            {
                return null;
            }
            throw new Win32Exception(error, string.Format(Strings.CredentialReadFailed, targetName));
        }

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(credentialPtr);
            if (credential.CredentialBlobSize == 0 || credential.CredentialBlob == IntPtr.Zero)
            {
                return "";
            }
            return Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / sizeof(char));
        }
        finally
        {
            CredFree(credentialPtr);
        }
    }

    /// <summary>パスワードを保存する。同じターゲット名があれば上書きする</summary>
    public static void Write(string targetName, string userName, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        ArgumentNullException.ThrowIfNull(userName);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var blob = Encoding.Unicode.GetBytes(password);
        if (blob.Length > MaxCredentialBlobSize)
        {
            throw new ArgumentException(Strings.CredentialPasswordTooLong, nameof(password));
        }

        var targetPtr = Marshal.StringToCoTaskMemUni(targetName);
        var userPtr = Marshal.StringToCoTaskMemUni(userName);
        var blobPtr = Marshal.AllocCoTaskMem(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var credential = new Credential
            {
                Type = CredTypeGeneric,
                TargetName = targetPtr,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blobPtr,
                // このユーザーとこの PC に保存する (ドメインの移動プロファイルには載せない)
                Persist = CredPersistLocalMachine,
                UserName = userPtr,
            };
            if (!CredWriteW(credential, 0))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), string.Format(Strings.CredentialWriteFailed, targetName));
            }
        }
        finally
        {
            // パスワードの写しをメモリーに残さない
            Array.Clear(blob);
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            Marshal.FreeCoTaskMem(blobPtr);
            Marshal.FreeCoTaskMem(userPtr);
            Marshal.FreeCoTaskMem(targetPtr);
        }
    }

    /// <summary>保存したパスワードを消す。消したら true、保存されていなければ false</summary>
    public static bool Delete(string targetName)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);

        if (CredDeleteW(targetName, CredTypeGeneric, 0))
        {
            return true;
        }
        var error = Marshal.GetLastPInvokeError();
        if (error == ErrorNotFound)
        {
            return false;
        }
        throw new Win32Exception(error, string.Format(Strings.CredentialDeleteFailed, targetName));
    }

    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int MaxCredentialBlobSize = 5 * 512;

    /// <summary>CREDENTIALW 構造体</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public uint LastWrittenLow;
        public uint LastWrittenHigh;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredReadW(string targetName, uint type, uint flags, out IntPtr credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredWriteW(in Credential credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDeleteW(string targetName, uint type, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredFree")]
    private static partial void CredFree(IntPtr buffer);
}
