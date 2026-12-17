using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace UaSwitch;

/// <summary>Вікно налаштувань: загальні, гарячі клавіші, програми-винятки, слова-винятки.</summary>
internal sealed class SettingsForm : Form
{
    private readonly Settings _s;
    private readonly Exceptions _ex;
    private readonly ForceList _force;
    private readonly Converter? _converter;
    private readonly Stats? _stats;
    private readonly TextBox _sandboxInput = new();
    private readonly Label _sandboxResult = new(), _sandboxReason = new();
    private readonly CheckBox _enabled, _auto, _early, _comma, _space, _caps, _twoCaps, _sentence, _apostrophe, _g, _cyrEn, _cyrUa, _passwords, _bsUndo, _undoExc, _sound, _flash, _updates, _autostart, _pause, _dShift, _dCtrl, _capsSwitch, _translit, _amount, _case, _replaceOn,
        _indBig, _indNum, _indFull, _manual, _games, _sticky;
    private readonly AutoReplace _replace;
    private readonly ListView _replaceList = new();
    private readonly ListBox _apps = new(), _words = new(), _forceWords = new(), _appLangs = new();
    private readonly ComboBox _appInput = new() { DropDownStyle = ComboBoxStyle.DropDown };
    private readonly TextBox _wordInput = new(), _forceInput = new();
    /// <summary>Будь-яка зміна вже збережена — застосувати її.</summary>
    public event Action? Changed;
    /// <summary>Натиснуто «Перевірити оновлення».</summary>
    public event Action? CheckUpdatesRequested;
    /// <summary>Імпортовано налаштування — програму треба перезапустити.</summary>
    public event Action? RestartRequested;
    private bool _ready;

    public SettingsForm(Settings settings, Exceptions exceptions, ForceList force, Converter? converter, AutoReplace replace, Stats? stats = null)
    {
        _s = settings;
        _ex = exceptions;
        _force = force;
        _converter = converter;
        _replace = replace;
        _stats = stats;

        string version = Application.ProductVersion.Split('+')[0];
        Text = $"UaSwitch {version} — налаштування";
        SuspendLayout();
        // Розміри задано для 96 DPI; на 125–200 % вікно пропорційно збільшується
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        // Segoe UI Variable виглядає рвано — GDI (яким малює WinForms) не вміє у змінні шрифти, лише DirectWrite.
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(780, 640);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        ShowInTaskbar = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // Сторінки без смуги вкладок — перемикаються бічним меню (як у «Параметрах» Windows 11)
        var tabs = new NavTabControl { Dock = DockStyle.Fill };

        // ---- Загальне ----
        var general = Page("Загальне");
        _enabled = Check(general, "Програма увімкнена", _s.Enabled);
        _auto = Check(general, "Автоматично виправляти слова після пробілу", _s.AutoMode);
        _early = Check(general, "Виправляти слово вже на 4-й літері, не чекаючи пробілу", _s.EarlySwitch);
        _comma = Check(general, "Ставити кому перед «що», «щоб», «але», «який»…", _s.AutoComma);
        _space = Check(general, "Пробіл після коми  (Привіт,як → Привіт, як)", _s.SpaceAfterPunct);
        _caps = Check(general, "Виправляти випадковий Caps Lock  (пРИВІТ → Привіт)", _s.FixCaps);
        _twoCaps = Check(general, "Виправляти дві великі на початку  (ПРивіт → Привіт)", _s.FixTwoCaps);
        _sentence = Check(general, "Велика літера на початку речення  (так. добре → так. Добре)", _s.SentenceCaps);
        _apostrophe = Check(general, "Ставити апостроф  (мясо → м'ясо, обєкт → об'єкт)", _s.FixApostrophe);
        _g = Check(general, "Ставити ґ  (гудзик → ґудзик, агрус → аґрус)", _s.FixG);
        _passwords = Check(general, "Не виправляти в полях паролів  (і слова з цифрами: Qwe12rty)", _s.SkipPasswords);
        _sound = Check(general, "Тихий звук при виправленні", _s.Sound);
        _flash = Check(general, "Підсвічувати іконку при виправленні", _s.Flash);
        _updates = Check(general, "Повідомляти про нові версії  (раз на добу перевіряє GitHub)", _s.CheckUpdates);
        _autostart = Check(general, "Запускати разом з Windows", SafeAutostart());
        AddLink(general, "Відкрити журнал роботи", () => OpenNotepad(Log.FilePath));
        _bsUndo = Check(general, "Backspace одразу після виправлення скасовує його", _s.BackspaceUndo);
        _undoExc = Check(general, "Скасоване слово більше не виправляти (додавати у винятки)", _s.UndoAddsException);
        AddLabel(general, "\nСкасувати виправлення можна й гарячою клавішею (Pause, двічі Shift чи Ctrl) —\nтоді Backspace лишається звичайним.");

        // ---- Гарячі клавіші ----
        var keys = Page("Гарячі клавіші");
        _pause = Check(keys, "", _s.PauseHotkeys);
        KeyRow(keys, _pause, () => _s.PauseKey, v => _s.PauseKey = v, Settings.IsValidPauseKey, "Клавіша",
               "Підійдуть F1–F24, Pause, Scroll Lock, Insert, Menu — вони не друкують текст.\nНа ноутбуці без Pause — PageUp, PageDown, Home чи End (тоді вона перестане гортати текст).",
               n => $"{n} — виправити слово (або виділений текст)");
        _dShift = Check(keys, "Двічі Shift — виправити слово (або виділений текст)", _s.DoubleShift);
        _dCtrl = Check(keys, "Двічі Ctrl — те саме", _s.DoubleCtrl);
        _capsSwitch = Check(keys, "Caps Lock перемикає мову  (Shift+Caps — великі літери)", _s.CapsSwitch);
        _translit = Check(keys, "", _s.HotkeyTranslit);
        KeyRow(keys, _translit, () => _s.TranslitKey, v => _s.TranslitKey = v,
               v => Settings.IsValidLetterKey(v) && v != _s.AmountKey && v != _s.CaseKey, "Літера", "Підійде літера A–Z або цифра, відмінна від іншої гарячої клавіші.",
               n => $"Ctrl+Alt+{n} — транслітерація  (Шевченко → Shevchenko)");
        _amount = Check(keys, "", _s.HotkeyAmount);
        KeyRow(keys, _amount, () => _s.AmountKey, v => _s.AmountKey = v,
               v => Settings.IsValidLetterKey(v) && v != _s.TranslitKey && v != _s.CaseKey, "Літера", "Підійде літера A–Z або цифра, відмінна від іншої гарячої клавіші.",
               n => $"Ctrl+Alt+{n} — сума прописом  (1250,50 → Одна тисяча…)");
        _case = Check(keys, "", _s.HotkeyCase);
        KeyRow(keys, _case, () => _s.CaseKey, v => _s.CaseKey = v,
               v => Settings.IsValidLetterKey(v) && v != _s.TranslitKey && v != _s.AmountKey, "Літера", "Підійде літера A–Z або цифра, відмінна від іншої гарячої клавіші.",
               n => $"Ctrl+Alt+{n} — регістр  (привіт → ПРИВІТ → Привіт)");
        AddLabel(keys, "\nЯкщо щойно набрано слово — виправляється воно,\nінакше виділений текст.\n\nТранслітерація — за постановою КМУ №55 (як у паспорті).\n" +
                       "Сума прописом — у гривнях і копійках, для актів і рахунків.\n" +
                       "Регістр — останнього слова або виділеного тексту.\n" +
                       "Усі три працюють і з меню іконки.\n\n" +
                       "Повторне натискання повертає слово як було.\n" +
                       "Подвійне натискання — два короткі натискання поспіль,\nбез інших клавіш між ними.\n" +
                       "Клавіша і два подвійні натискання — це три способи тієї самої дії:\nзалиште зручний, решту можна вимкнути.");
        var resetKeys = new Button { Text = "Повернути гарячі клавіші як були", AutoSize = true, MinimumSize = new Size(0, 32), Margin = new Padding(3, 10, 3, 3) };
        resetKeys.Click += (_, _) => ResetHotkeys();
        Flow(keys).Controls.Add(resetKeys);

        // ---- Програми ----
        var apps = Page("Програми");
        AddLabel(apps, "У цих програмах UaSwitch повністю відключається (сюди — ігри у вікні):");
        foreach (var a in _s.ExcludedAppList) _apps.Items.Add(a);
        foreach (var name in RunningApps()) _appInput.Items.Add(name);
        ListEditor(apps, _apps, _appInput, () => _appInput.Text, Save, 150);
        BuildAppLanguages(apps);

        // ---- Слова-винятки ----
        var words = Page("Слова-винятки");
        AddLabel(words, "Ці слова не виправляються автоматично (як набрано):");
        foreach (var w in _ex.GetAll()) _words.Items.Add(w);
        ListEditor(words, _words, _wordInput, () => _wordInput.Text, Save, 120);

        AddLabel(words, "\nЦі слова перекладаються примусово, навіть якщо звичайна перевірка\nїх не розпізнає. Пишіть як хочете: «gta» чи «пеф» — спрацює однаково:");
        foreach (var w in _force.GetAll()) _forceWords.Items.Add(w);
        ListEditor(words, _forceWords, _forceInput, () => _forceInput.Text, Save, 120);

        // ---- Перевірка (пісочниця) ----
        var sandbox = Page("Перевірка");
        AddLabel(sandbox, "Введіть слово — побачите, що зробить UaSwitch і чому (без реального набору):");
        _sandboxInput.Width = 300;
        _sandboxInput.Font = new Font(_sandboxInput.Font!.FontFamily, 12);
        Flow(sandbox).Controls.Add(_sandboxInput);
        _sandboxResult.AutoSize = true;
        _sandboxResult.Font = new Font(_sandboxResult.Font, FontStyle.Bold);
        _sandboxResult.Margin = new Padding(3, 10, 3, 3);
        Flow(sandbox).Controls.Add(_sandboxResult);
        _sandboxReason.AutoSize = true;
        _sandboxReason.MaximumSize = new Size(420, 0);
        _sandboxReason.ForeColor = SystemColors.GrayText;
        Flow(sandbox).Controls.Add(_sandboxReason);
        _sandboxInput.TextChanged += (_, _) =>
        {
            if (_converter == null || _sandboxInput.Text.Length == 0) { _sandboxResult.Text = ""; _sandboxReason.Text = ""; return; }
            var (result, reason) = _converter.Explain(_sandboxInput.Text);
            _sandboxResult.Text = result == _sandboxInput.Text ? $"Без змін: «{result}»" : $"«{_sandboxInput.Text}» → «{result}»";
            _sandboxReason.Text = reason;
        };

        // ---- Статистика ----
        var statsPage = Page("Статистика");
        if (_stats == null || _stats.Total == 0)
        {
            AddLabel(statsPage, "Ще немає даних — зберігається лише локально, на цьому комп'ютері.");
        }
        else
        {
            AddLabel(statsPage, $"Всього виправлено: {_stats.Total}");
            AddLabel(statsPage, $"Користуєтесь з: {FormatDay(_stats.FirstDay)}  ({_stats.DaysUsed} {DaysWord(_stats.DaysUsed)} з виправленнями)");
            var recent = _stats.Recent(14);
            var chart = new PictureBox { Image = DrawStatsChart(recent), SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(3, 10, 3, 3) };
            Flow(statsPage).Controls.Add(chart);
            AddLabel(statsPage, "Останні 14 днів. Нічого нікуди не надсилається — дані лише у вас на диску.");
        }

        // ---- Автозаміна ----
        var repl = Page("Автозаміна");
        _replaceOn = Check(repl, "Замінювати скорочення текстом після пробілу чи Enter", _s.AutoReplace);
        BuildReplaceEditor(repl);

        // ---- Вигляд: іконка й мітка біля курсора ----
        var look = Page("Вигляд");
        AddLabel(look, "Тема вікна налаштувань:");
        RadiosPreview(look, _s.Theme, v => { _s.Theme = v; Theme.SetMode(v); Theme.Apply(this); },
               ThemeSwatch,
               ("system", "Як у Windows"), ("light", "Світла"), ("dark", "Темна"));
        AddLabel(look, "\nІконка біля годинника:");
        RadiosPreview(look, _s.IconStyle, v => { _s.IconStyle = v; }, style => TrayApp.DrawIconPreview("UA", style),
               ("text", "Текст  UA / EN"), ("flags", "Прапори"),
               ("mono", "Однотонна, під колір панелі завдань"), ("dot", "Лише кольорова крапка"));
        AddLabel(look, "\nМітка мови біля курсора (видно, яка мова, ще до набору):");
        RadiosPreview(look, _s.IndicatorMode, v => _s.IndicatorMode = v,
               mode => mode == "off" ? new Bitmap(1, 1) : LangIndicator.Pill("UA", "", 96, _s.IndicatorBig, "switch"),
               ("off", "Не показувати"),
               ("switch", "На мить, коли мова чи Caps Lock змінилися"),
               ("text", "Над полями для тексту і під час набору"), ("always", "Завжди"));
        _indBig = Check(look, "Більша мітка", _s.IndicatorBig);
        _indNum = Check(look, "Показувати # , коли ввімкнено Num Lock  (⇪ для Caps Lock — завжди)", _s.IndicatorNumLock);
        _indFull = Check(look, "Ховати в іграх і відео на весь екран", _s.IndicatorHideFullScreen);
        AddLabel(look, "Під час набору мітка стоїть біля текстового курсора (якщо програма\nйого показує), інакше — біля вказівника миші.\n\nІдея мітки — Language Cursor від SanekxArcs, дякуємо!");

        // ---- Додатково ----
        var extra = Page("Додатково");
        _manual = Check(extra, "Не перекладати перше слово після ручного перемикання мови", _s.RespectManual);
        _games = Check(extra, "Пауза в іграх та програмах на весь екран (UaSwitch повністю відключається)", _s.PauseInGames);
        _sticky = Check(extra, "Не показувати вікно «Залипання клавіш» після подвійних Shift  (системний параметр — лише поки працює UaSwitch)", _s.NoStickyPrompt);
        AddLabel(extra, "\nЯкщо в системі є ще російська (чи білоруська) розкладка:");
        _cyrEn = Check(extra, "Англійське слово, набране нею, виправляти  (руддщ → hello)", _s.FixOtherCyrillic);
        _cyrUa = Check(extra, "Українське слово, набране нею, виправляти  (привыт → привіт) — бета", _s.FixUaInRu);
        AddLabel(extra, "Звичайний текст цією мовою програма не чіпає.");
        AddLabel(extra, "\nПеренести на інший комп\'ютер (налаштування, винятки, автозаміна):");
        var io = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        var exp = new Button { Text = "Експортувати…", Size = new Size(150, 30) };
        var imp = new Button { Text = "Імпортувати…", Size = new Size(150, 30) };
        exp.Click += (_, _) => ExportSettings();
        imp.Click += (_, _) => ImportSettings();
        io.Controls.Add(exp); io.Controls.Add(imp);
        Flow(extra).Controls.Add(io);

        tabs.TabPages.AddRange(new[] { general, keys, apps, words, sandbox, statsPage, repl, look, extra });

        // Нижня смужка: версія ліворуч, підказка про автозбереження праворуч
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48 };
        const string update = "Перевірити оновлення", site = "uaswitch.github.io";
        var about = new LinkLabel
        {
            Text = $"Версія {version} · {update}\nRuslan Pichkar · {site}",
            AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(8, 6, 0, 0), LinkColor = SystemColors.GrayText,
        };
        about.Links.Clear();
        about.Links.Add(about.Text.IndexOf(update), update.Length, "update");
        about.Links.Add(about.Text.IndexOf(site), site.Length, "https://uaswitch.github.io/UaSwitch/");
        about.LinkClicked += (_, e) => { if ((string)e.Link.LinkData == "update") { CheckUpdatesRequested?.Invoke(); return; } try { Process.Start(new ProcessStartInfo((string)e.Link.LinkData) { UseShellExecute = true }); } catch { } };
        var hint = new Label
        {
            Text = "Зміни зберігаються одразу", AutoSize = true, Dock = DockStyle.Right,
            Padding = new Padding(0, 15, 10, 0), ForeColor = SystemColors.GrayText,
        };
        bottom.Controls.Add(about);
        bottom.Controls.Add(hint);

        // Бічне меню: іконки Segoe Fluent Icons / MDL2 Assets
        var nav = new NavBar { Dock = DockStyle.Left, Width = 200 };
        var glyphs = new[] { "", "", "", "", "", "", "", "", "" };
        for (int i = 0; i < tabs.TabPages.Count; i++) nav.Add(glyphs[i], tabs.TabPages[i].Text);
        var title = new Label
        {
            Text = tabs.TabPages[0].Text, Dock = DockStyle.Top, Height = 52, AutoSize = false,
            Font = new Font("Segoe UI Semibold", 16f), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(2, 6, 0, 0),
        };
        nav.SelectedChanged += i => { tabs.SelectedIndex = i; title.Text = tabs.TabPages[i].Text; };
        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 0, 0) };
        content.Controls.Add(tabs);
        content.Controls.Add(title);
        Controls.Add(content);
        Controls.Add(nav);
        Controls.Add(bottom);

        // Автозбереження: кожна галочка зберігається й застосовується одразу
        foreach (var c in new[] { _enabled, _auto, _early, _comma, _space, _caps, _twoCaps, _sentence, _apostrophe, _g, _cyrEn, _cyrUa, _passwords, _bsUndo, _undoExc, _sound, _flash, _updates,
                                  _pause, _dShift, _dCtrl, _capsSwitch, _translit, _amount, _case, _replaceOn,
                                  _indBig, _indNum, _indFull, _manual, _games, _sticky })
            c.CheckedChanged += (_, _) => Save();
        _autostart.CheckedChanged += (_, _) =>
        {
            if (!_ready) return;
            try { Settings.Autostart = _autostart.Checked; } catch (Exception e) { Log.Write("Автозапуск: " + e.Message); }
            if (_autostart.Checked && Settings.RunningFromTemp)
                MessageBox.Show(this, "Програму запущено прямо з архіву, з тимчасової папки. Після перезавантаження цього файлу вже не буде.\n\n" +
                    "Розпакуйте архів у постійну папку (наприклад, Документи), запустіть UaSwitch звідти — і автозапуск запрацює.",
                    "UaSwitch — автозапуск", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        ResumeLayout(true);
        MinimumSize = Size;
        Theme.SetMode(_s.Theme);
        Theme.Apply(this);
        _ready = true;
    }

    private void Save()
    {
        if (!_ready) return;
        SaveAll();
        Changed?.Invoke();
    }

    private void SaveAll()
    {
        _s.Enabled = _enabled.Checked;
        _s.AutoMode = _auto.Checked;
        _s.FixCaps = _caps.Checked;
        _s.EarlySwitch = _early.Checked;
        _s.AutoComma = _comma.Checked;
        _s.SpaceAfterPunct = _space.Checked;
        _s.FixTwoCaps = _twoCaps.Checked;
        _s.SentenceCaps = _sentence.Checked;
        _s.FixApostrophe = _apostrophe.Checked;
        _s.FixG = _g.Checked;
        _s.FixOtherCyrillic = _cyrEn.Checked;
        _s.FixUaInRu = _cyrUa.Checked;
        _s.CheckUpdates = _updates.Checked;
        _s.SkipPasswords = _passwords.Checked;
        _s.BackspaceUndo = _bsUndo.Checked;
        _s.UndoAddsException = _undoExc.Checked;
        _s.Sound = _sound.Checked;
        _s.Flash = _flash.Checked;
        _s.PauseHotkeys = _pause.Checked;
        _s.DoubleShift = _dShift.Checked;
        _s.DoubleCtrl = _dCtrl.Checked;
        _s.CapsSwitch = _capsSwitch.Checked;
        _s.HotkeyTranslit = _translit.Checked;
        _s.HotkeyAmount = _amount.Checked;
        _s.AutoReplace = _replaceOn.Checked;
        _s.HotkeyCase = _case.Checked;
        _s.IndicatorBig = _indBig.Checked;
        _s.IndicatorNumLock = _indNum.Checked;
        _s.IndicatorHideFullScreen = _indFull.Checked;
        _s.RespectManual = _manual.Checked;
        _s.PauseInGames = _games.Checked;
        _s.NoStickyPrompt = _sticky.Checked;
        _s.AppLanguages = string.Join(";", _appLangs.Items.Cast<string>().Select(x =>
        {
            int i = x.LastIndexOf(" — ");
            return x.Substring(0, i) + "=" + (x.EndsWith("українська") ? "UA" : "EN");
        }));
        _s.ExcludedApps = string.Join(",", _apps.Items.Cast<string>());
        _s.Save();
        _ex.SetAll(_words.Items.Cast<string>());
        _force.SetAll(_forceWords.Items.Cast<string>());
        _replace.SetAll(_replaceList.Items.Cast<ListViewItem>()
            .Select(i => new KeyValuePair<string, string>(i.Text, (string)i.Tag)));
    }

    // ---------- Вибір клавіші ----------

    /// <summary>Вікно чекає клавішу: хук програми нічого не поглинає (інакше Pause чи F-клавіша не дійшли б сюди).</summary>
    public event Action<bool>? CaptureChanged;
    private Button? _capBtn;
    private Action<int>? _capSet;
    private Func<int, bool>? _capValid;
    private string _capHint = "";
    private Action? _capRefresh;

    private void KeyRow(TabPage p, CheckBox check, Func<int> get, Action<int> set, Func<int, bool> valid,
                        string caption, string hint, Func<string, string> text)
    {
        var btn = new Button { AutoSize = true, MinimumSize = new Size(150, 28), Margin = new Padding(0, 0, 0, 2) };
        void Refresh() { string n = Settings.KeyName(get()); check.Text = text(n); btn.Text = n + "   ·   змінити…"; }
        Refresh();
        btn.Click += (_, _) => BeginCapture(btn, v => { set(v); Refresh(); Save(); }, valid, hint, Refresh);
        _keyRefresh.Add(Refresh);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(24, 0, 0, 4) };
        row.Controls.Add(new Label { Text = caption + ":", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        row.Controls.Add(btn);
        Flow(p).Controls.Add(row);
    }

    private readonly List<Action> _keyRefresh = new();

    /// <summary>Усі гарячі клавіші — як після встановлення (Pause, двічі Shift/Ctrl, Ctrl+Alt+T/S/R; Caps Lock не перемикає мову).</summary>
    private void ResetHotkeys()
    {
        EndCapture();
        var d = new Settings();
        _s.PauseKey = d.PauseKey; _s.TranslitKey = d.TranslitKey; _s.AmountKey = d.AmountKey; _s.CaseKey = d.CaseKey;
        _pause.Checked = d.PauseHotkeys; _dShift.Checked = d.DoubleShift; _dCtrl.Checked = d.DoubleCtrl;
        _capsSwitch.Checked = d.CapsSwitch; _translit.Checked = d.HotkeyTranslit; _amount.Checked = d.HotkeyAmount; _case.Checked = d.HotkeyCase;
        foreach (var r in _keyRefresh) r();
        Save();
    }

    private void BeginCapture(Button btn, Action<int> set, Func<int, bool> valid, string hint, Action refresh)
    {
        EndCapture();
        _capBtn = btn; _capSet = set; _capValid = valid; _capHint = hint; _capRefresh = refresh;
        btn.Text = "Натисніть клавішу…  (Esc — скасувати)";
        CaptureChanged?.Invoke(true);
    }

    private void EndCapture()
    {
        if (_capBtn == null) return;
        _capBtn = null;
        _capRefresh?.Invoke();
        CaptureChanged?.Invoke(false);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_capBtn == null || (keyData & Keys.Modifiers) != 0) return base.ProcessCmdKey(ref msg, keyData);
        var key = keyData & Keys.KeyCode;
        if (key is Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin) return true; // самі модифікатори не рахуємо
        if (key == Keys.Escape) { EndCapture(); return true; }
        int vk = (int)key;
        if (!_capValid!(vk))
        {
            Log.Write($"Гаряча клавіша: відхилено {Settings.KeyName(vk)} (0x{vk:X2})");
            Dialogs.Info($"Клавіша «{Settings.KeyName(vk)}» (код 0x{vk:X2}) не підходить.\n" + _capHint, "UaSwitch");
            return true;
        }
        var set = _capSet!;
        EndCapture();
        set(vk);
        return true;
    }

    protected override void OnDeactivate(EventArgs e) { EndCapture(); base.OnDeactivate(e); }
    protected override void OnFormClosed(FormClosedEventArgs e) { EndCapture(); base.OnFormClosed(e); }

    // ---------- Автозаміна: редактор ----------

    private void BuildReplaceEditor(TabPage p)
    {
        _replaceList.View = View.Details;
        _replaceList.FullRowSelect = true;
        _replaceList.HideSelection = false;
        _replaceList.Size = new Size(450, 150);
        _replaceList.Columns.Add("Скорочення", 110);
        _replaceList.Columns.Add("Текст", 300);
        foreach (var kv in _replace.GetAll()) _replaceList.Items.Add(Row(kv.Key, kv.Value));

        var abbr = new TextBox { Width = 150 };
        var text = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Size = new Size(450, 76) };
        var add = new Button { Text = "Додати / змінити", Size = new Size(160, 32) };
        var remove = new Button { Text = "Видалити вибране", Size = new Size(160, 32) };

        _replaceList.SelectedIndexChanged += (_, _) =>
        {
            if (_replaceList.SelectedItems.Count != 1) return;
            var it = _replaceList.SelectedItems[0];
            abbr.Text = it.Text;
            text.Text = ((string)it.Tag).Replace("\n", Environment.NewLine);
        };
        add.Click += (_, _) =>
        {
            string a = abbr.Text.Trim(), t = AutoReplace.Normalize(text.Text);
            if (a.Length == 0 || t.Trim().Length == 0 || a.Contains(' ')) return;
            foreach (var it in _replaceList.Items.Cast<ListViewItem>().Where(i => i.Text.Equals(a, StringComparison.OrdinalIgnoreCase)).ToList())
                _replaceList.Items.Remove(it);
            _replaceList.Items.Add(Row(a, t));
            abbr.Text = text.Text = "";
            Save();
        };
        remove.Click += (_, _) =>
        {
            foreach (var it in _replaceList.SelectedItems.Cast<ListViewItem>().ToList()) _replaceList.Items.Remove(it);
            Save();
        };

        var flow = Flow(p);
        flow.Controls.Add(_replaceList);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        row.Controls.Add(new Label { Text = "Скорочення:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        row.Controls.Add(abbr);
        flow.Controls.Add(row);
        flow.Controls.Add(new Label { Text = "Текст (можна в кілька рядків):", AutoSize = true, Margin = new Padding(3, 6, 3, 2) });
        flow.Controls.Add(text);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        buttons.Controls.Add(add);
        buttons.Controls.Add(remove);
        flow.Controls.Add(buttons);
        AddLabel(p, "Наприклад: .зп → «З повагою, Руслан».\n" +
                    "У тексті можна писати {дата}, {час}, {буфер}.\n" +
                    "Скорочення краще починати з крапки, щоб вони\n" +
                    "не збігалися зі звичайними словами.\n" +
                    "Backspace одразу після заміни — скасувати.");
    }

    private static ListViewItem Row(string abbr, string text)
    {
        var it = new ListViewItem(abbr) { Tag = text };
        it.SubItems.Add(text.Replace("\n", " ⏎ "));
        return it;
    }

    // ---------- Побудова інтерфейсу ----------

    private static TabPage Page(string title)
    {
        var p = new TabPage(title) { Padding = new Padding(0, 0, 16, 14) };
        // Вміст вкладки — у заокругленій картці (відступ TabPage.Padding лишає рамку сторінки видимою навколо неї).
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(14) };
        card.Controls.Add(new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true
        });
        p.Controls.Add(card);
        return p;
    }

    private static FlowLayoutPanel Flow(TabPage p) => (FlowLayoutPanel)((Control)p.Controls[0]).Controls[0];

    private static CheckBox Check(TabPage p, string text, bool value)
    {
        var c = new ToggleSwitch { Text = text, Checked = value, AutoSize = true, Margin = new Padding(3, 6, 3, 6) };
        Flow(p).Controls.Add(c);
        return c;
    }

    private static void AddLabel(TabPage p, string text) =>
        Flow(p).Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 6, 3, 6) });

    private static void AddLink(TabPage p, string text, Action onClick)
    {
        var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
        l.LinkClicked += (_, _) => onClick();
        Flow(p).Controls.Add(l);
    }

    private static void ListEditor(TabPage p, ListBox list, Control input, Func<string> value, Action changed, int height = 220)
    {
        list.Size = new Size(420, height);
        list.SelectionMode = SelectionMode.MultiExtended;
        input.Width = 300;
        var add = new Button { Text = "Додати", Size = new Size(76, 30) };
        var remove = new Button { Text = "Видалити вибране", Size = new Size(160, 30) };
        add.Click += (_, _) =>
        {
            var v = value().Trim();
            if (v.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) v = v.Substring(0, v.Length - 4);
            if (v.Length > 0 && !list.Items.Cast<string>().Any(x => x.Equals(v, StringComparison.OrdinalIgnoreCase)))
                list.Items.Add(v);
            input.Text = "";
            changed();
        };
        remove.Click += (_, _) =>
        {
            foreach (var item in list.SelectedItems.Cast<object>().ToList()) list.Items.Remove(item);
            changed();
        };
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        row.Controls.Add(input);
        row.Controls.Add(add);
        var flow = Flow(p);
        flow.Controls.Add(list);
        flow.Controls.Add(row);
        flow.Controls.Add(remove);
    }

    private void Radios(TabPage p, string current, Action<string> set, params (string key, string text)[] items)
    {
        // Кожна група — в окремій панелі, інакше Windows вважає всі перемикачі вкладки однією групою
        var group = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        Flow(p).Controls.Add(group);
        foreach (var (key, text) in items)
        {
            var rb = new RadioButton { Text = text, AutoSize = true, Checked = current == key, Margin = new Padding(12, 2, 3, 2), Tag = key };
            rb.CheckedChanged += (o, _) => { if (((RadioButton)o!).Checked) { set((string)((RadioButton)o!).Tag); Save(); } };
            group.Controls.Add(rb);
        }
    }

    /// <summary>
    /// Як Radios(), але поруч із кожним варіантом — маленька жива картинка того, що саме він робить.
    /// Кожен варіант — у своїй панелі (щоб картинка стояла поруч), тому Windows НЕ вважає їх
    /// однією групою перемикачів — ексклюзивність (лише один вибраний) керуємо вручну:
    /// AutoCheck=false, і по кліку знімаємо позначку з решти цієї групи.
    /// </summary>
    private void RadiosPreview(TabPage p, string current, Action<string> set, Func<string, Bitmap> preview, params (string key, string text)[] items)
    {
        var group = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        Flow(p).Controls.Add(group);
        var radios = new List<RadioButton>();
        foreach (var (key, text) in items)
        {
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
            var rb = new RadioButton { Text = text, AutoSize = true, AutoCheck = false, Checked = current == key, Margin = new Padding(12, 2, 3, 2), Tag = key };
            rb.Click += (o, _) =>
            {
                foreach (var r in radios) r.Checked = false;
                rb.Checked = true;
                set(key);
                Save();
            };
            radios.Add(rb);
            Bitmap bmp;
            try { bmp = preview(key); } catch { bmp = new Bitmap(1, 1); }
            var pic = new PictureBox { Image = bmp, SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(6, 0, 0, 0) };
            row.Controls.Add(rb);
            row.Controls.Add(pic);
            group.Controls.Add(row);
        }
    }

    private static Bitmap ThemeSwatch(string mode)
    {
        // Для «Як у Windows» показуємо нейтральний зразок (не лізти в реєстр лише заради картинки)
        var back = mode == "dark" ? Color.FromArgb(32, 32, 32) : mode == "light" ? Color.White : Color.FromArgb(230, 230, 230);
        var fore = mode == "dark" ? Color.White : Color.Black;
        var bmp = new Bitmap(48, 24);
        using var g = Graphics.FromImage(bmp);
        using var b = new SolidBrush(back);
        g.FillRectangle(b, 0, 0, 48, 24);
        using var pen = new Pen(Color.Gray);
        g.DrawRectangle(pen, 0, 0, 47, 23);
        using var fb = new SolidBrush(fore);
        g.FillRectangle(fb, 6, 6, 20, 3);
        g.FillRectangle(fb, 6, 12, 12, 3);
        return bmp;
    }

    private static string FormatDay(string? day) =>
        day != null && DateTime.TryParse(day, out var d) ? d.ToString("dd.MM.yyyy") : "?";

    private static string DaysWord(int n)
    {
        int m10 = n % 10, m100 = n % 100;
        if (m100 is >= 11 and <= 14) return "днів";
        return m10 switch { 1 => "день", >= 2 and <= 4 => "дні", _ => "днів" };
    }

    private static Bitmap DrawStatsChart(List<(string Day, int Count)> recent)
    {
        const int w = 420, h = 110, barW = 22, gap = 6;
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        int max = Math.Max(1, recent.Count == 0 ? 1 : recent.Max(r => r.Count));
        using var bar = new SolidBrush(Color.FromArgb(0, 120, 215));
        using var font = new Font("Segoe UI", 7f);
        using var textBrush = new SolidBrush(Color.Gray);
        for (int i = 0; i < recent.Count; i++)
        {
            int x = i * (barW + gap);
            int barH = (int)(70.0 * recent[i].Count / max);
            if (recent[i].Count > 0) g.FillRectangle(bar, x, 80 - barH, barW, Math.Max(1, barH));
            else g.FillRectangle(Brushes.LightGray, x, 78, barW, 2);
            string lbl = recent[i].Day.Substring(8, 2); // день місяця
            g.DrawString(lbl, font, textBrush, x, 84);
        }
        return bmp;
    }

    private void BuildAppLanguages(TabPage p)
    {
        AddLabel(p, "\nМова для програм (вмикається, щойно переходите в програму):");
        foreach (var kv in _s.AppLanguageMap) _appLangs.Items.Add($"{kv.Key} — {(kv.Value == "UA" ? "українська" : "англійська")}");
        _appLangs.Size = new Size(420, 90);
        _appLangs.SelectionMode = SelectionMode.MultiExtended;
        var app = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 200 };
        foreach (var name in _appInput.Items) app.Items.Add(name);
        var lang = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        lang.Items.AddRange(new object[] { "українська", "англійська" });
        lang.SelectedIndex = 0;
        var add = new Button { Text = "Додати", Size = new Size(76, 30) };
        var remove = new Button { Text = "Видалити вибране", Size = new Size(160, 30) };
        add.Click += (_, _) =>
        {
            var v = app.Text.Trim();
            if (v.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) v = v.Substring(0, v.Length - 4);
            if (v.Length == 0 || v.Contains('=') || v.Contains(';')) return;
            foreach (var old in _appLangs.Items.Cast<string>().Where(x => x.StartsWith(v + " — ", StringComparison.OrdinalIgnoreCase)).ToList())
                _appLangs.Items.Remove(old);
            _appLangs.Items.Add($"{v} — {lang.Text}");
            app.Text = "";
            Save();
        };
        remove.Click += (_, _) =>
        {
            foreach (var item in _appLangs.SelectedItems.Cast<object>().ToList()) _appLangs.Items.Remove(item);
            Save();
        };
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        row.Controls.Add(app); row.Controls.Add(lang); row.Controls.Add(add);
        var flow = Flow(p);
        flow.Controls.Add(_appLangs);
        flow.Controls.Add(row);
        flow.Controls.Add(remove);
        AddLabel(p, "Те саме — у меню іконки: «Мова для …».");
    }

    private void ExportSettings()
    {
        using var d = new SaveFileDialog { Filter = "Налаштування UaSwitch|*.uaswitch|Усі файли|*.*", FileName = "UaSwitch-налаштування.uaswitch" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SaveAll();
            Settings.Export(d.FileName);
            MessageBox.Show(this, "Готово. Скопіюйте цей файл на інший комп\'ютер і там натисніть «Імпортувати…».", "UaSwitch");
        }
        catch (Exception e) { MessageBox.Show(this, "Не вдалося зберегти: " + e.Message, "UaSwitch"); }
    }

    private void ImportSettings()
    {
        using var d = new OpenFileDialog { Filter = "Налаштування UaSwitch|*.uaswitch|Усі файли|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (MessageBox.Show(this, "Поточні налаштування, слова-винятки й автозаміна будуть замінені тими, що у файлі. UaSwitch перезапуститься.\n\nПродовжити?",
                "UaSwitch — імпорт", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            Settings.Import(d.FileName);
            Log.Write("Налаштування імпортовано — перезапуск");
            RestartRequested?.Invoke();
        }
        catch (Exception e) { MessageBox.Show(this, "Не вдалося імпортувати: " + e.Message, "UaSwitch"); }
    }

    private static IEnumerable<string> RunningApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { if (p.MainWindowHandle != IntPtr.Zero) names.Add(p.ProcessName); }
            catch { }
            finally { p.Dispose(); }
        }
        return names;
    }

    private static bool SafeAutostart() { try { return Settings.Autostart; } catch { return false; } }

    private static void OpenNotepad(string path)
    {
        try { Process.Start("notepad.exe", $"\"{path}\""); } catch { }
    }
}
