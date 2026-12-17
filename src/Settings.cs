using Microsoft.Win32;

namespace UaSwitch;

/// <summary>Налаштування у файлі %APPDATA%\UaSwitch\settings.ini (формат ключ=значення).</summary>
internal sealed class Settings
{
    public bool Enabled { get; set; } = true;
    public bool PauseHotkeys { get; set; } = true;
    /// <summary>Клавіша «виправити слово чи виділене». Віртуальний код; за замовчуванням Pause/Break.</summary>
    public int PauseKey { get; set; } = 0x13;
    /// <summary>Літера чи цифра для Ctrl+Alt+… (транслітерація, сума прописом).</summary>
    public int TranslitKey { get; set; } = 'T';
    public int AmountKey { get; set; } = 'S';
    public int CaseKey { get; set; } = 'R';
    public bool DoubleShift { get; set; } = true;
    public bool DoubleCtrl { get; set; } = true;
    public bool AutoMode { get; set; } = true;
    public bool FixCaps { get; set; } = true;
    public bool EarlySwitch { get; set; } = true;
    public bool AutoComma { get; set; } = true;
    public bool SpaceAfterPunct { get; set; } = true;
    public bool CapsSwitch { get; set; } = false;
    public bool HotkeyTranslit { get; set; } = true;
    public bool HotkeyAmount { get; set; } = true;
    public bool AutoReplace { get; set; } = true;
    public bool FixTwoCaps { get; set; } = true;
    public bool SentenceCaps { get; set; } = true;
    public bool FixApostrophe { get; set; } = true;
    public bool FixG { get; set; } = true;
    /// <summary>Українська, набрана в російській розкладці («привыт» → «привіт»), і англійська в ній («руддщ» → «hello»).</summary>
    public bool FixOtherCyrillic { get; set; } = true;
    /// <summary>Бета: «привыт» → «привіт» (українська в російській розкладці). За замовчуванням вимкнено.</summary>
    public bool FixUaInRu { get; set; } = false;
    /// <summary>Вигляд іконки: text, flags, mono, dot.</summary>
    public string IconStyle { get; set; } = "text";
    /// <summary>Тема вікна налаштувань: system, light, dark.</summary>
    public string Theme { get; set; } = "system";
    /// <summary>Привітальне сповіщення вже показано (показуємо лише при першому запуску).</summary>
    public bool WelcomeShown { get; set; }
    /// <summary>Не виправляти нічого в полях паролів і в «словах» з цифрами чи символами.</summary>
    public bool SkipPasswords { get; set; } = true;
    /// <summary>Backspace одразу після автовиправлення скасовує його (інакше Backspace — звичайний, скасувати можна гарячою клавішею).</summary>
    public bool BackspaceUndo { get; set; } = true;
    /// <summary>Скасоване виправлення додає слово у винятки.</summary>
    public bool UndoAddsException { get; set; } = true;
    /// <summary>Раз на добу перевіряти на GitHub, чи вийшла нова версія. За замовчуванням вимкнено.</summary>
    public bool CheckUpdates { get; set; }
    public string SkippedVersion { get; set; } = "";
    public string LastUpdateCheck { get; set; } = "";
    /// <summary>Мітка мови біля курсора: off, switch (на мить після перемикання), text (над полями вводу), always.</summary>
    public string IndicatorMode { get; set; } = "switch";
    public bool IndicatorBig { get; set; }
    public bool IndicatorNumLock { get; set; }
    public bool IndicatorHideFullScreen { get; set; } = true;
    /// <summary>Перше слово після ручного перемикання мови не перекладати.</summary>
    public bool RespectManual { get; set; } = true;
    /// <summary>Повна пауза, коли гра чи інша програма працює на весь екран.</summary>
    public bool PauseInGames { get; set; } = true;
    /// <summary>Не показувати вікно «Залипання клавіш» після кількох подвійних Shift.</summary>
    public bool NoStickyPrompt { get; set; } = true;
    public bool HotkeyCase { get; set; } = true;
    /// <summary>Мова для програм: «Telegram=UA;Code=EN».</summary>
    public string AppLanguages { get; set; } = "";
    /// <summary>Готові скорочення .дата і .час уже додано (один раз, щоб не повертати видалені).</summary>
    public bool ReplaceDefaultsAdded { get; set; }

    public Dictionary<string, string> AppLanguageMap
    {
        get
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in AppLanguages.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) d[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim().ToUpperInvariant();
            }
            return d;
        }
        set => AppLanguages = string.Join(";", value.Select(kv => kv.Key + "=" + kv.Value));
    }

    public bool Sound { get; set; } = true;
    public bool Flash { get; set; } = true;
    /// <summary>Програми (імена процесів без .exe), де автовиправлення вимкнено.</summary>
    public string ExcludedApps { get; set; } = "mstsc,vmconnect,KeePass,KeePassXC,1Password,Bitwarden,cmd,powershell,pwsh,WindowsTerminal";
    /// <summary>
    /// Клавіші, які можна віддати під «виправити слово»: не друкують текст. F1–F24, Pause, Scroll Lock, Insert, Menu,
    /// а також PageUp/PageDown/Home/End (на ноутбуках без Pause) — тоді вони перестають гортати текст.
    /// </summary>
    public static bool IsValidPauseKey(int vk) =>
        vk is >= 0x70 and <= 0x87 or 0x13 or 0x91 or 0x2D or 0x5D or >= 0x21 and <= 0x24;

    /// <summary>Літера A–Z або цифра 0–9 (для Ctrl+Alt+…).</summary>
    public static bool IsValidLetterKey(int vk) => vk is >= 'A' and <= 'Z' or >= '0' and <= '9';

    /// <summary>Людська назва клавіші: «Pause», «F9», «T».</summary>
    public static string KeyName(int vk) => vk is >= 'A' and <= 'Z' or >= '0' and <= '9' ? ((char)vk).ToString()
        : vk switch
        {
            0x13 => "Pause", 0x91 => "Scroll Lock", 0x5D => "Menu", 0x2D => "Insert",
            0x21 => "PageUp", 0x22 => "PageDown", 0x23 => "End", 0x24 => "Home", // Keys.Prior == Keys.PageUp: ToString дав би «Prior»
            _ => ((Keys)vk).ToString(),
        };

    public bool IsExcluded(string app) => ExcludedAppList.Contains(app, StringComparer.OrdinalIgnoreCase);

    public void SetExcluded(string app, bool excluded)
    {
        var list = ExcludedAppList.Where(a => !a.Equals(app, StringComparison.OrdinalIgnoreCase)).ToList();
        if (excluded) list.Add(app);
        ExcludedApps = string.Join(",", list);
    }

    public string[] ExcludedAppList => ExcludedApps.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();

    private static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UaSwitch");
    public static string FilePath => Path.Combine(Dir, "settings.ini");

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            if (!File.Exists(FilePath)) return s;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0 || line.TrimStart().StartsWith("#")) continue;
                string key = line.Substring(0, eq).Trim();
                string raw = line.Substring(eq + 1).Trim();
                bool val = raw.Equals("true", StringComparison.OrdinalIgnoreCase);
                switch (key)
                {
                    case nameof(Enabled): s.Enabled = val; break;
                    case nameof(PauseHotkeys): s.PauseHotkeys = val; break;
                    case nameof(PauseKey): if (int.TryParse(raw, out int pk) && IsValidPauseKey(pk)) s.PauseKey = pk; break;
                    case nameof(TranslitKey): if (int.TryParse(raw, out int tk) && IsValidLetterKey(tk)) s.TranslitKey = tk; break;
                    case nameof(AmountKey): if (int.TryParse(raw, out int ak) && IsValidLetterKey(ak)) s.AmountKey = ak; break;
                    case nameof(CaseKey): if (int.TryParse(raw, out int ck) && IsValidLetterKey(ck)) s.CaseKey = ck; break;
                    case nameof(DoubleShift): s.DoubleShift = val; break;
                    case nameof(DoubleCtrl): s.DoubleCtrl = val; break;
                    case nameof(AutoMode): s.AutoMode = val; break;
                    case nameof(FixCaps): s.FixCaps = val; break;
                    case nameof(EarlySwitch): s.EarlySwitch = val; break;
                    case nameof(AutoComma): s.AutoComma = val; break;
                    case nameof(SpaceAfterPunct): s.SpaceAfterPunct = val; break;
                    case nameof(CapsSwitch): s.CapsSwitch = val; break;
                    case nameof(HotkeyTranslit): s.HotkeyTranslit = val; break;
                    case nameof(HotkeyAmount): s.HotkeyAmount = val; break;
                    case nameof(AutoReplace): s.AutoReplace = val; break;
                    case nameof(FixTwoCaps): s.FixTwoCaps = val; break;
                    case nameof(SentenceCaps): s.SentenceCaps = val; break;
                    case nameof(FixApostrophe): s.FixApostrophe = val; break;
                    case nameof(FixG): s.FixG = val; break;
                    case nameof(FixOtherCyrillic): s.FixOtherCyrillic = val; break;
                    case nameof(FixUaInRu): s.FixUaInRu = val; break;
                    case nameof(IconStyle): s.IconStyle = raw; break;
                    case nameof(Theme): s.Theme = raw; break;
                    case nameof(WelcomeShown): s.WelcomeShown = val; break;
                    case nameof(SkipPasswords): s.SkipPasswords = val; break;
                    case nameof(BackspaceUndo): s.BackspaceUndo = val; break;
                    case nameof(UndoAddsException): s.UndoAddsException = val; break;
                    case nameof(CheckUpdates): s.CheckUpdates = val; break;
                    case nameof(SkippedVersion): s.SkippedVersion = raw; break;
                    case nameof(LastUpdateCheck): s.LastUpdateCheck = raw; break;
                    case nameof(Sound): s.Sound = val; break;
                    case nameof(IndicatorMode): s.IndicatorMode = raw; break;
                    case nameof(IndicatorBig): s.IndicatorBig = val; break;
                    case nameof(IndicatorNumLock): s.IndicatorNumLock = val; break;
                    case nameof(IndicatorHideFullScreen): s.IndicatorHideFullScreen = val; break;
                    case nameof(RespectManual): s.RespectManual = val; break;
                    case nameof(PauseInGames): s.PauseInGames = val; break;
                    case nameof(NoStickyPrompt): s.NoStickyPrompt = val; break;
                    case nameof(HotkeyCase): s.HotkeyCase = val; break;
                    case nameof(AppLanguages): s.AppLanguages = raw; break;
                    case nameof(ReplaceDefaultsAdded): s.ReplaceDefaultsAdded = val; break;
                    case nameof(Flash): s.Flash = val; break;
                    case nameof(ExcludedApps): s.ExcludedApps = raw; break;
                }
            }
        }
        catch { }
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllLines(FilePath, new[]
            {
                $"{nameof(Enabled)}={Enabled.ToString().ToLower()}",
                $"{nameof(PauseHotkeys)}={PauseHotkeys.ToString().ToLower()}",
                $"{nameof(PauseKey)}={PauseKey}",
                $"{nameof(TranslitKey)}={TranslitKey}",
                $"{nameof(AmountKey)}={AmountKey}",
                $"{nameof(CaseKey)}={CaseKey}",
                $"{nameof(DoubleShift)}={DoubleShift.ToString().ToLower()}",
                $"{nameof(DoubleCtrl)}={DoubleCtrl.ToString().ToLower()}",
                $"{nameof(AutoMode)}={AutoMode.ToString().ToLower()}",
                $"{nameof(FixCaps)}={FixCaps.ToString().ToLower()}",
                $"{nameof(EarlySwitch)}={EarlySwitch.ToString().ToLower()}",
                $"{nameof(AutoComma)}={AutoComma.ToString().ToLower()}",
                $"{nameof(SpaceAfterPunct)}={SpaceAfterPunct.ToString().ToLower()}",
                $"{nameof(CapsSwitch)}={CapsSwitch.ToString().ToLower()}",
                $"{nameof(HotkeyTranslit)}={HotkeyTranslit.ToString().ToLower()}",
                $"{nameof(HotkeyAmount)}={HotkeyAmount.ToString().ToLower()}",
                $"{nameof(AutoReplace)}={AutoReplace.ToString().ToLower()}",
                $"{nameof(FixTwoCaps)}={FixTwoCaps.ToString().ToLower()}",
                $"{nameof(SentenceCaps)}={SentenceCaps.ToString().ToLower()}",
                $"{nameof(FixApostrophe)}={FixApostrophe.ToString().ToLower()}",
                $"{nameof(FixG)}={FixG.ToString().ToLower()}",
                $"{nameof(FixOtherCyrillic)}={FixOtherCyrillic.ToString().ToLower()}",
                $"{nameof(FixUaInRu)}={FixUaInRu.ToString().ToLower()}",
                $"{nameof(IconStyle)}={IconStyle}",
                $"{nameof(Theme)}={Theme}",
                $"{nameof(WelcomeShown)}={WelcomeShown.ToString().ToLower()}",
                $"{nameof(SkipPasswords)}={SkipPasswords.ToString().ToLower()}",
                $"{nameof(BackspaceUndo)}={BackspaceUndo.ToString().ToLower()}",
                $"{nameof(UndoAddsException)}={UndoAddsException.ToString().ToLower()}",
                $"{nameof(CheckUpdates)}={CheckUpdates.ToString().ToLower()}",
                $"{nameof(SkippedVersion)}={SkippedVersion}",
                $"{nameof(LastUpdateCheck)}={LastUpdateCheck}",
                $"{nameof(Sound)}={Sound.ToString().ToLower()}",
                $"{nameof(IndicatorMode)}={IndicatorMode}",
                $"{nameof(IndicatorBig)}={IndicatorBig.ToString().ToLower()}",
                $"{nameof(IndicatorNumLock)}={IndicatorNumLock.ToString().ToLower()}",
                $"{nameof(IndicatorHideFullScreen)}={IndicatorHideFullScreen.ToString().ToLower()}",
                $"{nameof(RespectManual)}={RespectManual.ToString().ToLower()}",
                $"{nameof(PauseInGames)}={PauseInGames.ToString().ToLower()}",
                $"{nameof(NoStickyPrompt)}={NoStickyPrompt.ToString().ToLower()}",
                $"{nameof(HotkeyCase)}={HotkeyCase.ToString().ToLower()}",
                $"{nameof(ReplaceDefaultsAdded)}={ReplaceDefaultsAdded.ToString().ToLower()}",
                "# Мова для програм (процес=UA чи EN, через крапку з комою):",
                $"{nameof(AppLanguages)}={AppLanguages}",
                $"{nameof(Flash)}={Flash.ToString().ToLower()}",
                "# Програми без автовиправлення (імена процесів через кому):",
                $"{nameof(ExcludedApps)}={ExcludedApps}",
            });
        }
        catch { }
    }

    // ---------- Експорт / імпорт ----------

    private static readonly string[] DataFiles = { "settings.ini", "exceptions.txt", "autoreplace.txt", "force.txt" };
    private const string Marker = "@@@ ";

    /// <summary>Налаштування, слова-винятки й автозаміна — в один текстовий файл.</summary>
    public static void Export(string path)
    {
        var lines = new List<string> { "# UaSwitch — експорт налаштувань " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") };
        foreach (var f in DataFiles)
        {
            string full = Path.Combine(Dir, f);
            lines.Add(Marker + f);
            if (File.Exists(full)) lines.AddRange(File.ReadAllLines(full));
        }
        File.WriteAllLines(path, lines, new System.Text.UTF8Encoding(true));
    }

    /// <summary>Записує файли з експорту. Повертає кількість відновлених файлів.</summary>
    public static int Import(string path)
    {
        var parts = new Dictionary<string, List<string>>();
        List<string>? cur = null;
        foreach (var line in File.ReadAllLines(path))
        {
            if (line.StartsWith(Marker))
            {
                string name = line.Substring(Marker.Length).Trim();
                cur = DataFiles.Contains(name) ? (parts[name] = new List<string>()) : null;
            }
            else cur?.Add(line);
        }
        if (parts.Count == 0) throw new InvalidDataException("Це не файл експорту UaSwitch.");
        Directory.CreateDirectory(Dir);
        foreach (var kv in parts) File.WriteAllLines(Path.Combine(Dir, kv.Key), kv.Value);
        return parts.Count;
    }

    // ---------- Автозапуск ----------
    // Запис у реєстрі HKCU\...\Run — так роблять Viber, Chrome, Google Drive. Ярлик у папці «Автозавантаження»
    // (версії 0.6–0.7.1) Windows могла не запускати для файлів, завантажених з інтернету, — його переносимо в реєстр.
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "UaSwitch";
    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "UaSwitch.lnk");

    // Narrow seams for startup refresh/migration tests. Normal builds use HKCU and real files.
    internal sealed class RawRunValue
    {
        public bool Exists;
        public RegistryValueKind Kind;
        public object? Value;
    }

    internal interface IRunStore
    {
        RawRunValue Read();
        void Write(string exe);
    }

    private sealed class RegistryRunStore : IRunStore
    {
        public RawRunValue Read()
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            if (k == null || !k.GetValueNames().Any(n => string.Equals(n, RunName, StringComparison.OrdinalIgnoreCase)))
                return new RawRunValue();
            return new RawRunValue { Exists = true, Kind = k.GetValueKind(RunName), Value = k.GetValue(RunName) };
        }

        public void Write(string exe) => SetRunKey(exe);
    }

    internal static IRunStore RunStore = new RegistryRunStore();
    internal static Func<string> CurrentExe = () => Application.ExecutablePath;
    internal static Func<string, FileAttributes> RunTargetAttributes = File.GetAttributes;
    internal static Func<string, bool> RunDriveReady = IsDriveReady;
    internal static Func<string, (string? ProductName, string? FileVersion)> RunTargetVersion = path =>
    {
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
        return (info.ProductName, info.FileVersion);
    };

    public static bool Autostart
    {
        get => RunKeyExists() || File.Exists(ShortcutPath);
        set
        {
            if (value) SetRunKey(Application.ExecutablePath);
            else RemoveRunKey();
            try { if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath); } catch { }
        }
    }

    /// <summary>Переносить автозапуск зі старого ярлика в реєстр (один раз, тихо).</summary>
    public static void MigrateAutostart()
    {
        try { if (File.Exists(ShortcutPath)) { Autostart = true; Log.Write("Автозапуск перенесено з ярлика в реєстр"); } }
        catch (Exception e) { Log.Write("Перенесення автозапуску: " + e.Message); }
    }

    /// <summary>Програму запущено з тимчасової папки (прямо з архіву) — після закриття архіву файлу вже не буде.</summary>
    public static bool RunningFromTemp =>
        CurrentExe().StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Відновлює відсутній шлях або оновлює застарілу копію UaSwitch. Інші та невизначені копії не перехоплюємо.
    /// </summary>
    public static void RefreshAutostart()
    {
        try
        {
            var raw = RunStore.Read();
            if (!raw.Exists || raw.Kind != RegistryValueKind.String || !TryGetRunTarget(raw.Value as string, out var target)) return;
            string exe = CurrentExe();
            Log.Write($"Автозапуск: реєстр веде на «{target}»");
            if (RunningFromTemp || PathsEqual(target, exe)) return;
            if (IsRunTargetDefinitelyMissing(target))
            {
                RunStore.Write(exe);
                Log.Write($"Автозапуск: оновлено на «{exe}»");
                return;
            }
            if (!TryGetUaSwitchVersion(target, out var previous) ||
                !TryGetUaSwitchVersion(exe, out var current) || previous >= current) return;
            RunStore.Write(exe);
            Log.Write($"Автозапуск: оновлено на «{exe}»");
        }
        catch (Exception e) { Log.Write("Оновлення автозапуску: " + e.Message); }
    }

    private static bool TryGetUaSwitchVersion(string path, out Version version)
    {
        version = new Version(0, 0);
        try
        {
            var metadata = RunTargetVersion(path);
            return string.Equals(metadata.ProductName, "UaSwitch", StringComparison.Ordinal) &&
                Version.TryParse(metadata.FileVersion, out version);
        }
        catch { return false; }
    }

    private static bool TryGetRunTarget(string? command, out string target)
    {
        target = "";
        if (string.IsNullOrWhiteSpace(command)) return false;
        string value = command!.Trim();
        if (value[0] == '"')
        {
            int end = value.IndexOf('"', 1);
            if (end < 2 || value.Substring(end + 1).Trim().Length != 0) return false;
            target = value.Substring(1, end - 1);
        }
        else
        {
            // Unquoted values with whitespace are ambiguous: they may contain arguments.
            if (value.Any(char.IsWhiteSpace)) return false;
            target = value;
        }
        return IsFullyQualified(target) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRunTargetDefinitelyMissing(string path)
    {
        // An unavailable UNC path may be a temporary network outage, so never claim it here.
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try { if (!RunDriveReady(path)) return false; }
        catch { return false; }
        try
        {
            RunTargetAttributes(path);
            return false;
        }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch { return false; }
    }

    private static bool IsDriveReady(string path)
    {
        string root = Path.GetPathRoot(path) ?? "";
        if (root.Length >= 3 && root[1] == ':' && (root[2] == '\\' || root[2] == '/'))
        {
            try { return new DriveInfo(root).IsReady; }
            catch { return false; }
        }
        return root.Length != 0;
    }

    private static bool IsFullyQualified(string path) =>
        (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/')) ||
        path.StartsWith(@"\\", StringComparison.Ordinal);

    private static bool PathsEqual(string left, string right)
    {
        try { left = Path.GetFullPath(left); right = Path.GetFullPath(right); } catch { }
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Стоїть галочка «Запускати від імені адміністратора» (Властивості → Сумісність).
    /// Такі програми Windows мовчки не запускає під час входу в систему.
    /// </summary>
    public static bool RunAsAdminFlag()
    {
        const string layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = hive.OpenSubKey(layers);
                if (k?.GetValue(Application.ExecutablePath) is string v && v.IndexOf("RUNASADMIN", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            catch { }
        }
        return false;
    }

    private static void SetRunKey(string exe)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        k.SetValue(RunName, "\"" + exe + "\"");
    }

    private static bool RunKeyExists()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) is string;
    }

    private static void RemoveRunKey()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
        k?.DeleteValue(RunName, false);
    }
}
