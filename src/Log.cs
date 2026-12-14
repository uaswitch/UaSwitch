namespace UaSwitch;

/// <summary>Журнал запуску та помилок: %APPDATA%\UaSwitch\uaswitch.log</summary>
internal static class Log
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UaSwitch");
    public static string FilePath => Path.Combine(Dir, "uaswitch.log");
    private static readonly object Sync = new();
    /// <summary>Тестовий шов: якщо задано, записи йдуть сюди й не торкаються %APPDATA%.</summary>
    internal static Action<string>? Sink = null;

    public static void Write(string msg)
    {
        var sink = Sink;
        if (sink != null) { sink(msg); return; }
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Dir);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 512 * 1024) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }

    public static void Fatal(string where, Exception ex)
    {
        Write($"ПОМИЛКА ({where}): {ex}");
        try
        {
            Dialogs.Error(
                $"UaSwitch не зміг запуститися.\n\n{ex.GetType().Name}: {ex.Message}\n\n" +
                $"Повний текст помилки записано у файл:\n{FilePath}\n\nНадішліть його для виправлення.",
                "UaSwitch — помилка");
        }
        catch { }
    }
}
