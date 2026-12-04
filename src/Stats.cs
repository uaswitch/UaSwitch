namespace UaSwitch;

/// <summary>
/// Локальна статистика використання (нічого нікуди не надсилається — лише локальний файл
/// %APPDATA%\UaSwitch\stats.txt): скільки разів виправлено слово/текст, по днях.
/// </summary>
internal sealed class Stats
{
    public static string FilePath => Path.Combine(Log.Dir, "stats.txt");
    private readonly Dictionary<string, int> _byDay = new(StringComparer.Ordinal);
    private DateTime _loadedAt;

    public int Total { get; private set; }
    public string? FirstDay { get; private set; }

    private static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    public void Load()
    {
        lock (_byDay)
        {
            _byDay.Clear();
            Total = 0;
            FirstDay = null;
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (var line in File.ReadAllLines(FilePath))
                    {
                        var parts = line.Split(new[] { ' ' }, 2);
                        if (parts.Length != 2 || !int.TryParse(parts[1], out int n)) continue;
                        _byDay[parts[0]] = n;
                        Total += n;
                        if (FirstDay == null || string.CompareOrdinal(parts[0], FirstDay) < 0) FirstDay = parts[0];
                    }
                    _loadedAt = File.GetLastWriteTimeUtc(FilePath);
                }
            }
            catch { }
        }
    }

    /// <summary>Виправлено ще одне слово чи текст (виклик при кожному Converter.Corrected).</summary>
    public void RecordCorrection()
    {
        lock (_byDay)
        {
            string day = Today;
            _byDay[day] = _byDay.TryGetValue(day, out int n) ? n + 1 : 1;
            Total++;
            if (FirstDay == null) FirstDay = day;
            Save();
        }
    }

    /// <summary>Останні `days` днів (найстаріший перший), навіть якщо за якийсь день нічого не було.</summary>
    public List<(string Day, int Count)> Recent(int days)
    {
        lock (_byDay)
        {
            var list = new List<(string, int)>();
            for (int i = days - 1; i >= 0; i--)
            {
                string d = DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd");
                list.Add((d, _byDay.TryGetValue(d, out int n) ? n : 0));
            }
            return list;
        }
    }

    public int DaysUsed { get { lock (_byDay) return _byDay.Count; } }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Dir);
            var lines = _byDay.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key} {kv.Value}");
            File.WriteAllLines(FilePath, lines);
            _loadedAt = File.GetLastWriteTimeUtc(FilePath);
        }
        catch { }
    }
}
