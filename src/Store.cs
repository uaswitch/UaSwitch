using System.Runtime.InteropServices;
using System.Text;

namespace UaSwitch;

/// <summary>
/// Версія з Microsoft Store (пакет MSIX) — той самий exe, але запущений із пакета. Відмінності:
/// оновлює Store (власної перевірки немає), автозапуск — StartupTask пакета, дані — у LocalState пакета.
/// </summary>
internal static class Store
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref int length, StringBuilder? name);

    private static readonly Lazy<string?> _family = new(() =>
    {
        try
        {
            int len = 0;
            if (GetCurrentPackageFamilyName(ref len, null) != 122) return null; // 15700 — не з пакета
            var sb = new StringBuilder(len);
            return GetCurrentPackageFamilyName(ref len, sb) == 0 ? sb.ToString() : null;
        }
        catch { return null; } // Windows 7 тощо: функції немає — точно не пакет
    });

    public static bool IsPackaged => _family.Value != null;

    /// <summary>%LOCALAPPDATA%\Packages\&lt;родина пакета&gt;\LocalState або null поза пакетом.</summary>
    public static string? DataDir => _family.Value is { } f
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", f, "LocalState")
        : null;
}
