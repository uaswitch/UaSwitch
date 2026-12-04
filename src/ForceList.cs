namespace UaSwitch;

/// <summary>
/// Слова, які UaSwitch завжди перекладає примусово, навіть якщо звичайна евристика
/// їх не розпізнає (короткі слова типу «gta», «пеф»). %APPDATA%\UaSwitch\force.txt.
/// </summary>
internal sealed class ForceList
{
    public static string FilePath => Path.Combine(Log.Dir, "force.txt");
    private readonly HashSet<string> _set = new(StringComparer.Ordinal);
    private DateTime _loadedAt;

    public void Load()
    {
        lock (_set)
        {
            _set.Clear();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (var line in File.ReadAllLines(FilePath))
                    {
                        var w = line.Trim();
                        if (w.Length > 0 && !w.StartsWith("#") && Norm(w) is { Length: > 0 } n) _set.Add(n);
                    }
                    _loadedAt = File.GetLastWriteTimeUtc(FilePath);
                }
            }
            catch { }
        }
    }

    public bool Contains(string word)
    {
        ReloadIfChanged();
        lock (_set) return _set.Contains(Norm(word));
    }

    public List<string> GetAll()
    {
        ReloadIfChanged();
        lock (_set) return _set.OrderBy(x => x).ToList();
    }

    public void SetAll(IEnumerable<string> words)
    {
        lock (_set)
        {
            _set.Clear();
            foreach (var w in words) if (Norm(w) is { Length: > 0 } n) _set.Add(n);
            try
            {
                Directory.CreateDirectory(Log.Dir);
                var lines = new List<string> { "# Слова, які UaSwitch завжди перекладає примусово (по одному в рядку)" };
                lines.AddRange(_set.OrderBy(x => x));
                File.WriteAllLines(FilePath, lines);
                _loadedAt = File.GetLastWriteTimeUtc(FilePath);
            }
            catch { }
        }
    }

    private void ReloadIfChanged()
    {
        try
        {
            if (File.Exists(FilePath) && File.GetLastWriteTimeUtc(FilePath) != _loadedAt) Load();
        }
        catch { }
    }

    private static string Norm(string w) => w.Trim().TrimEnd(".,!?;:\"»)…".ToCharArray()).ToLowerInvariant();
}
