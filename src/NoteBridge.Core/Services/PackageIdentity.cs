using System.Runtime.InteropServices;

namespace NoteBridge.Core.Services;

/// <summary>
/// 自分のプロセスがパッケージ (ストア版の MSIX) から起動したかを調べる。
/// Core は WinRT を使わないので、Win32 の GetCurrentPackageFamilyName を直接呼ぶ。
/// </summary>
public static unsafe partial class PackageIdentity
{
    private const int ErrorInsufficientBuffer = 122;

    /// <summary>パッケージのファミリー名 (例: SystemAzmax.NoteBridge_xxxxxxxxxxxxx)。パッケージなし (exe 版、CLI) なら null</summary>
    public static string? GetCurrentFamilyName()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(8))
        {
            return null;
        }
        try
        {
            uint length = 0;
            // パッケージなしなら APPMODEL_ERROR_NO_PACKAGE (15700)。パッケージありなら、必要な長さを返して ERROR_INSUFFICIENT_BUFFER
            if (GetCurrentPackageFamilyName(ref length, null) != ErrorInsufficientBuffer || length == 0)
            {
                return null;
            }
            var buffer = new char[length];
            fixed (char* name = buffer)
            {
                if (GetCurrentPackageFamilyName(ref length, name) != 0 || length == 0)
                {
                    return null;
                }
            }
            // 長さは終わりの NUL を含む
            return new string(buffer, 0, (int)length - 1);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFamilyName(ref uint packageFamilyNameLength, char* packageFamilyName);
}
