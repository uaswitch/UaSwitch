using System.Runtime.InteropServices;

namespace UaSwitch;

/// <summary>Виконує конвертацію останнього слова (вручну та автоматично) і виділеного тексту.</summary>
internal sealed class Converter
{
    private const ushort VK_SPACE = 0x20, VK_BACK = 0x08, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_CAPITAL = 0x14, VK_C = 0x43, VK_V = 0x56, VK_LEFT = 0x25;
    /// <summary>Punto-стиль: повторне швидке натискання гарячої клавіші розширює виправлення ще на одне слово ліворуч.</summary>
    private const int ExtendWindowMs = 1500;
    private string? _extTail; // вже виправлений «хвіст» праворуч, який не чіпаємо при наступному розширенні
    private int _extTick;
    private IntPtr _extFg;
    private readonly Layouts _layouts;
    private readonly KeyboardMonitor _monitor;
    private readonly AutoDetector _detector;
    private readonly Exceptions _exceptions;
    private readonly ForceList _force;
    private readonly Settings _settings;
    private readonly AutoReplace _replace;
    private readonly Dictionary<uint, string> _procNames = new();
    private bool _busy;

    /// <summary>Слово виправлено (для звуку та підсвічування іконки).</summary>
    public event Action? Corrected;
    /// <summary>Слово додано у винятки (після скасування Backspace) — щоб людина знала, куди воно поділося.</summary>
    public event Action<string>? ExceptionAdded;

    public Converter(Layouts layouts, KeyboardMonitor monitor, AutoDetector detector, Exceptions exceptions, ForceList force, Settings settings, AutoReplace replace)
    {
        _replace = replace;
        _layouts = layouts;
        _monitor = monitor;
        _detector = detector;
        _exceptions = exceptions;
        _force = force;
        _settings = settings;
    }

    // ---------- Вручну: слово або виділене ----------

    /// <summary>Щойно набрано слово (нічого не виділяли, не клікали) — виправляємо його, інакше виділений текст.</summary>
    public void ConvertSmart()
    {
        var fg = Native.GetForegroundWindow();
        bool typed;
        lock (_monitor.Sync) typed = _monitor.Word.Keys.Count > 0 && _monitor.Word.Hwnd == fg;
        if (!typed && _extTail != null && fg == _extFg && Environment.TickCount - _extTick <= ExtendWindowMs)
        {
            ExtendBackward(fg);
            return;
        }
        _extTail = null;
        if (typed) ConvertLastWord(); else ConvertSelection();
    }

    /// <summary>Чергове натискання одразу після ConvertSelection (без нового набору) — беремо ще одне слово ліворуч.</summary>
    private async void ExtendBackward(IntPtr fg)
    {
        if (_busy || !_layouts.Ready) return;
        _busy = true;
        var shifts = HeldShifts();
        try
        {
            await WaitModifiersReleased();
            var backup = ClipboardBackup.Save();
            uint seq = Native.GetClipboardSequenceNumber();

            SendSelectLeftWord(shifts);
            SendChord(VK_CONTROL, VK_C, shifts);
            if (!await WaitClipboardChange(seq, 700)) { backup.Restore(); _extTail = null; return; }

            string? text = TryGetText();
            string tail = _extTail!;
            if (text == null || !text.EndsWith(tail, StringComparison.Ordinal) || text.Length == tail.Length)
            { backup.Restore(); _extTail = null; return; } // виділення зсунулося не так, як очікували — не чіпаємо

            string newPart = text.Substring(0, text.Length - tail.Length);
            string convertedPart = _layouts.ConvertText(newPart, out _);
            string combined = convertedPart + tail;
            if (combined != text)
            {
                seq = Native.GetClipboardSequenceNumber();
                TrySetText(combined);
                await WaitClipboardChange(seq, 300);
                SendChord(VK_CONTROL, VK_V, shifts);
                await Task.Delay(250);
            }
            backup.Restore();
            _extTail = combined;
            _extTick = Environment.TickCount;
            _extFg = fg;
            Corrected?.Invoke();
        }
        catch { _extTail = null; }
        finally { RestoreShifts(shifts); _busy = false; }
    }

    private static void SendSelectLeftWord(ushort[] shifts)
    {
        var inputs = new List<Native.INPUT>();
        foreach (var s in shifts) inputs.Add(Key(s, true));
        inputs.Add(Key(VK_CONTROL, false));
        inputs.Add(Key(VK_SHIFT, false));
        inputs.Add(Key(VK_LEFT, false));
        inputs.Add(Key(VK_LEFT, true));
        inputs.Add(Key(VK_SHIFT, true));
        inputs.Add(Key(VK_CONTROL, true));
        Send(inputs);
    }

    public void ConvertLastWord()
    {
        if (_busy || !_layouts.Ready) return;
        var fg = Native.GetForegroundWindow();
        string tail;
        lock (_monitor.Sync)
        {
            var w = _monitor.Word;
            if (w.Keys.Count == 0 || w.Hwnd != fg) return;
            if (w.AutoConverted) { RevertAuto(w, fg); return; }
            tail = Toggle(w, fg, withPrev: false, switchLayout: true);
        }
        _extTail = tail; _extTick = Environment.TickCount; _extFg = fg;
        Corrected?.Invoke();
    }

    /// <summary>Backspace одразу після автовиправлення.</summary>
    public void UndoAuto()
    {
        var fg = Native.GetForegroundWindow();
        lock (_monitor.Sync)
        {
            var w = _monitor.Word;
            if (w.Hwnd != fg || w.Keys.Count == 0) return;
            if (w.CommaInserted) RevertComma(w);
            else if (w.CaseOnlyUndo && w.AutoCase == CaseFix.Sentence)
            {
                ApplyCaseFix(w.Keys, CaseFix.Sentence); // та сама операція повертає малу літеру
                Toggle(w, fg, withPrev: false, switchLayout: false);
                w.AutoCase = CaseFix.None;
                w.CaseOnlyUndo = false;
                w.ArmedVersion = -1;
                w.NoAuto = true;
            }
            else if (w.AutoConverted) RevertAuto(w, fg);
        }
    }

    private void RevertAuto(WordBuffer w, IntPtr fg)
    {
        ApplyCaseFix(w.Keys, w.AutoCase); // та сама операція повертає регістр назад
        Toggle(w, fg, w.PrevConverted, w.AutoLayout, w.AutoFrom != IntPtr.Zero ? w.AutoFrom : null);
        w.AutoFrom = IntPtr.Zero;
        if (w.AutoOriginal != null && _settings.UndoAddsException)
        {
            _exceptions.Add(w.AutoOriginal); // запам'ятовуємо: це слово більше не виправляти
            Log.Write("Скасовано автовиправлення, слово додано у винятки");
            ExceptionAdded?.Invoke(w.AutoOriginal);
        }
        w.AutoConverted = w.PrevConverted = w.AutoLayout = false;
        w.AutoCase = CaseFix.None;
        w.ArmedVersion = -1;
        w.NoAuto = true; // це слово більше не чіпаємо (ні за префіксом, ні після пробілу)
    }

    // ---------- Останнє слово: автоматично ----------

    public void AutoCheck(int version)
    {
        string reason = AutoCheckCore(version);
        if (reason.Length > 0) Log.Write("Авто-перевірка: " + reason);
    }

    /// <summary>Повертає причину для журналу (лише технічну, без набраного тексту) або порожній рядок.</summary>
    private string AutoCheckCore(int version)
    {
        if (_busy) return "зайнято";
        if (!_layouts.Ready) return "розкладки не знайдено";
        var fg = Native.GetForegroundWindow();
        if (IsExcludedApp(fg, out _)) return "";
        if (InPasswordField(fg)) return "поле пароля";

        bool corrected;
        lock (_monitor.Sync)
        {
            var w = _monitor.Word;
            if (w.Version != version || w.Keys.Count == 0 || w.Trailing.Count != 1 || w.NoAuto || w.Hwnd != fg)
                return "";
            if (_settings.AutoReplace && TryAutoReplace(w, sendEnter: false)) { corrected = true; goto done; }
            if (!_settings.AutoMode) return "";
            if (!_detector.Ready) return "словники ще не завантажені";
            if (w.AutoConverted) // слово вже виправлено за першими буквами — лишається велика літера чи кома
            {
                // Windows не встигла перемкнути мову, і кінець слова надруковано старою розкладкою («Hellщ»)
                int odd = w.Keys.FindIndex(k => k.Shown != w.Keys[0].Shown);
                if (odd > 0 && w.Keys.Skip(odd).All(k => (k.Mods & KeyMods.AltGr) == 0))
                {
                    FixTail(w, fg, odd);
                    corrected = true;
                    goto done;
                }
                string? now = TextOf(w.Keys, w.Keys[0].Shown);
                if (w.AutoCase == CaseFix.None && now != null && WantsSentenceCap(w, now))
                {
                    ApplyCaseFix(w.Keys, CaseFix.Sentence);
                    Toggle(w, fg, withPrev: false, switchLayout: false);
                    w.AutoCase = CaseFix.Sentence;
                    w.CaseOnlyUndo = true; // Backspace прибере лише велику літеру, мова слова лишиться
                    w.ArmedVersion = w.Version;
                    corrected = true;
                }
                else corrected = TryComma(w);
                goto done;
            }

            var cur = w.Keys[0].Shown;
            if (w.Keys.Any(k => k.Shown != cur || k.Mods.HasFlag(KeyMods.AltGr))) return "";
            bool curIsUa = _layouts.IsUa(cur);
            if (!curIsUa && Native.LangId(cur) != Native.LangId(_layouts.En))
            {
                if ((_settings.FixOtherCyrillic || _settings.FixUaInRu) && !(w.ManualLayout && _settings.RespectManual) && TryOtherCyrillic(w, fg, cur)) { corrected = true; goto done; }
                return $"розкладка 0x{(long)cur:X} не UA/EN";
            }
            var alt = _layouts.Other(cur);

            string? curText = TextOf(w.Keys, cur), altText = TextOf(w.Keys, alt);
            if (curText == null || altText == null) return "не вдалося прочитати символи";
            // Слово-виняток: розкладку й регістр не чіпаємо, але велику літеру на початку речення, апостроф і кому — так
            bool excepted = _exceptions.Blocks(curText);
            if (_settings.SkipPasswords && PasswordGuard.LooksLikeSecret(curText)) return ""; // «Qwe12rty», «p@ss»
            // «D;t» — це «Вже» в іншій розкладці (ж на клавіші «;»), а не два слова через крапку з комою
            bool wholeAltWord = !excepted && altText.All(IsWordChar) && _detector.ShouldConvert(curText, altText, curIsUa);
            if (!wholeAltWord && TrySpaceAfterPunct(w, curText, curIsUa)) { corrected = true; goto done; }
            if (HasInnerPunct(curText) && !altText.All(IsWordChar) || LooksLikeFileOrDomain(curText))
            {
                corrected = TryComma(w); // «Привіт,як» чи «file.txt» — розкладку не чіпаємо
                goto done;
            }

            // Стан Caps Lock розійшовся з Windows — регістр літер у слові невідомий, тож нічого не чіпаємо
            bool realCaps = Native.CapsLockOn();
            if (w.Keys.Any(k => ((k.Mods & KeyMods.Caps) != 0) != realCaps))
            {
                _monitor.SetCaps(realCaps);
                return "стан Caps Lock уточнено — слово пропущено";
            }

            // Регістр: випадковий Caps Lock (пРИВІТ) або дві великі на початку (ПРивіт)
            var fix = CaseFix.None;
            if (excepted) { }
            else if (_settings.FixCaps && _monitor.CapsOn && (IsCapsPattern(curText) || IsCapsPattern(altText)))
                fix = CaseFix.Caps;
            else if (_settings.FixTwoCaps && (IsTwoCapsPattern(curText) || IsTwoCapsPattern(altText)))
                fix = CaseFix.TwoCaps;

            string curFixed = curText, altFixed = altText;
            if (fix != CaseFix.None)
            {
                var tmp = w.Keys.Select(k => new KeyStroke { Vk = k.Vk, Scan = k.Scan, Mods = k.Mods, Shown = k.Shown }).ToList();
                ApplyCaseFix(tmp, fix);
                curFixed = TextOf(tmp, cur) ?? curText;
                altFixed = TextOf(tmp, alt) ?? altText;
            }

            var (ctxUa, ctxEn) = AutoDetector.Context(w.Recent);
            // Людина щойно сама перемкнула мову — перше слово не перекладаємо (але регістр, апостроф, кому — так)
            bool manual = w.ManualLayout && _settings.RespectManual;
            // Слово зі списку примусового перекладу (налаштування → Слова-винятки) — завжди конвертуємо, навіть без ручного перемикання і попри звичайну евристику.
            // У списку може бути і «gta» (що отримати), і «пеф» (як воно набирається) — обидва варіанти працюють
            bool forced = !excepted && (_force.Contains(altFixed) || TypedForced(curFixed, altFixed, curIsUa));
            bool layout = !excepted && (forced || !manual && _detector.ShouldConvert(curFixed, altFixed, curIsUa, ctxUa, ctxEn));
            if (!layout && fix == CaseFix.TwoCaps && !_detector.IsKnownWord(curFixed, curIsUa)) fix = CaseFix.None;
            if (fix == CaseFix.None && WantsSentenceCap(w, layout ? altText : curText)) fix = CaseFix.Sentence;
            if (!layout && fix == CaseFix.None)
            {
                corrected = curIsUa && TryApostrophe(w, curText) || TryComma(w);
                goto done;
            }

            bool withPrev = false;
            if (layout && w.Prev != null && w.Prev.Shown == cur)
            {
                string? pc = TextOf(new[] { w.Prev }, cur), pa = TextOf(new[] { w.Prev }, alt);
                withPrev = pc != null && pa != null && !_exceptions.Contains(pc)
                           && AutoDetector.SingleLetterWord(pa, !curIsUa) && !AutoDetector.SingleLetterWord(pc, curIsUa);
            }

            // Скасування лише великої літери не повинно додавати слово у винятки
            w.AutoOriginal = layout || fix != CaseFix.Sentence ? curText.ToLowerInvariant() : null;
            ApplyCaseFix(w.Keys, fix);
            Toggle(w, fg, withPrev, layout, spell: layout);
            if (fix == CaseFix.Caps) TurnCapsOff();
            w.AutoConverted = true;
            w.PrevConverted = withPrev;
            w.AutoLayout = layout;
            w.AutoCase = fix;
            w.ArmedVersion = w.Version;
            corrected = true;
        }
    done:
        if (corrected) Corrected?.Invoke();
        return "";
    }

    // ---------- Пісочниця «Перевірка» ----------

    /// <summary>
    /// Для вкладки «Перевірка» в налаштуваннях: що станеться з цим словом/текстом і чому —
    /// без реального введення, лише за символами (без клавіш і реальної розкладки на екрані).
    /// Правила з контекстом речення (велика літера на початку речення) тут не враховуються.
    /// </summary>
    public (string Result, string Reason) Explain(string raw)
    {
        string curText = raw.Trim();
        if (curText.Length == 0) return (raw, "Порожньо — нічого перевіряти.");
        if (curText.Any(char.IsWhiteSpace))
            return (curText, "Пісочниця перевіряє одне слово за раз — введіть без пробілів.");

        string altText = _layouts.ConvertText(curText, out bool toUa);
        bool curIsUa = !toUa;

        if (curText.Any(char.IsDigit) || curText.Contains('@'))
            return (curText, "Є цифри чи «@» — мову не чіпаємо.");
        if (_settings.SkipPasswords && PasswordGuard.LooksLikeSecret(curText))
            return (curText, "Схоже на пароль (цифри й літери впереміш) — не чіпаємо.");
        if (_exceptions.Blocks(curText))
            return (curText, "Слово у списку винятків — мову й регістр не чіпаємо (велику літеру на початку речення — так, тут не показано).");
        if (LooksLikeFileOrDomain(curText) || (HasInnerPunct(curText) && !altText.All(IsWordChar)))
            return (curText, "Схоже на ім'я файлу чи домен (крапка між літерами) — мову не чіпаємо.");

        if (_force.Contains(altText.ToLowerInvariant()) || TypedForced(curText, altText, curIsUa))
            return (altText, "У списку примусового перекладу (Слова-винятки → Примусовий переклад) — перекладаємо завжди.");

        if (curIsUa && (_settings.FixApostrophe || _settings.FixG))
        {
            var fixedWord = _detector.FixSpelling(curText.TrimEnd(".,!?;:\")»".ToCharArray()), '\'', _settings.FixApostrophe, _settings.FixG);
            if (fixedWord != null) return (fixedWord, "Апостроф чи «ґ» за словником.");
        }

        if (_detector.ShouldConvert(curText, altText, curIsUa))
            return (curIsUa ? altText : SpellUa(altText) ?? altText, curIsUa ? "Розпізнано як англійське слово — перекладемо на EN." : "Розпізнано як українське слово — перекладемо на UA.");

        if (_settings.FixCaps && (IsCapsPattern(curText) || IsCapsPattern(altText)))
            return (SwapCase(curText), "Схоже на випадковий Caps Lock (пРИВІТ) — виправимо регістр.");
        if (_settings.FixTwoCaps && (IsTwoCapsPattern(curText) || IsTwoCapsPattern(altText)) && _detector.IsKnownWord(curText, curIsUa))
            return (SwapSecondLetter(curText), "Дві великі літери на початку (ПРивіт) — виправимо другу.");

        return (curText, "Жодне правило не спрацювало — лишаємо як набрано.");
    }

    private static string SwapCase(string s) => new string(s.Select(c =>
        char.IsUpper(c) ? char.ToLower(c) : char.IsLower(c) ? char.ToUpper(c) : c).ToArray());

    private static string SwapSecondLetter(string s) => s.Length < 2 ? s
        : s.Substring(0, 1) + (char.IsUpper(s[1]) ? char.ToLower(s[1]) : char.ToUpper(s[1])) + s.Substring(2);

    // ---------- Автозаміна ----------

    /// <summary>Enter після скорочення: хук затримав Enter — підставляємо текст і лише тоді натискаємо Enter.</summary>
    public void ReplaceOnEnter(int version)
    {
        bool done = false;
        try
        {
            var fg = Native.GetForegroundWindow();
            if (!_busy && _settings.AutoReplace && !IsExcludedApp(fg, out _) && !InPasswordField(fg))
                lock (_monitor.Sync)
                {
                    var w = _monitor.Word;
                    if (w.Version == version && w.Keys.Count > 0 && w.Trailing.Count == 0 && w.Hwnd == fg)
                        done = TryAutoReplace(w, sendEnter: true);
                }
        }
        catch { }
        if (!done) { var inputs = new List<Native.INPUT>(); AddKey(inputs, VK_RETURN); Send(inputs); }
        _monitor.ResetWord();
        if (done) Corrected?.Invoke();
    }

    /// <summary>Скорочення → текст. Скорочення, набране не в тій розкладці, теж спрацьовує. Під замком.</summary>
    /// <summary>
    /// Активна російська (чи білоруська) розкладка, а набрано не нею:
    /// «привыт» → «привіт» (є ы/э/ъ/ё, а українське прочитання — відоме слово), «руддщ» → «hello».
    /// Звичайний російський текст не чіпається: для нього немає ні українського, ні англійського слова.
    /// </summary>
    private bool TryOtherCyrillic(WordBuffer w, IntPtr fg, IntPtr cur)
    {
        int lang = Native.LangId(cur) & 0x3FF;
        if (lang is not (0x19 or 0x23)) return false; // російська, білоруська
        string? ru = TextOf(w.Keys, cur), ua = TextOf(w.Keys, _layouts.Ua), en = TextOf(w.Keys, _layouts.En);
        if (ru == null || ua == null || en == null || ru.Length < 3) return false;
        if (_exceptions.Blocks(ru) || PasswordGuard.LooksLikeSecret(ru)) return false;
        string punct = ".,!?;:\")»";
        string ruCore = ru.TrimEnd(punct.ToCharArray()), uaCore = ua.TrimEnd(punct.ToCharArray()), enCore = en.TrimEnd(punct.ToCharArray());

        IntPtr target;
        if (_settings.FixUaInRu && ruCore.ToLowerInvariant().IndexOfAny("ыэъё".ToCharArray()) >= 0
            && !_detector.IsRussianWord(ruCore) && _detector.IsKnownWord(uaCore, true))
            target = _layouts.Ua;
        else if (_settings.FixOtherCyrillic && _detector.IsKnownWord(enCore, false) && _detector.ShouldConvert(ua, en, true))
            target = _layouts.En;
        else return false;

        w.AutoOriginal = ru.ToLowerInvariant();
        Toggle(w, fg, withPrev: false, switchLayout: true, to: target);
        w.AutoFrom = cur;
        w.AutoLayout = true;
        w.AutoCase = CaseFix.None;
        w.ArmedVersion = w.Version;
        Log.Write(target == _layouts.Ua ? "Українське слово з російської розкладки" : "Англійське слово з російської розкладки");
        return true;
    }

    /// <summary>Змінні в тексті автозаміни: {дата}, {час}, {буфер} (і англійською: {date}, {time}, {clipboard}).</summary>
    private static string ExpandVars(string text)
    {
        if (text.IndexOf('{') < 0) return text;
        var now = DateTime.Now;
        text = text.Replace("{дата}", now.ToString("dd.MM.yyyy")).Replace("{date}", now.ToString("dd.MM.yyyy"))
                   .Replace("{час}", now.ToString("HH:mm")).Replace("{time}", now.ToString("HH:mm"));
        if (text.Contains("{буфер}") || text.Contains("{clipboard}"))
        {
            string clip = TryGetText() ?? "";
            text = text.Replace("{буфер}", clip).Replace("{clipboard}", clip);
        }
        return text;
    }

    private bool TryAutoReplace(WordBuffer w, bool sendEnter)
    {
        var shown = w.Keys[0].Shown;
        if (w.Keys.Any(k => k.Shown != shown)) return false;
        string? typed = TextOf(w.Keys, shown);
        if (typed == null) return false;
        if (!_replace.TryMatch(typed, out var repl, out var suffix))
        {
            string? alt = TextOf(w.Keys, _layouts.Other(shown));
            if (alt == null) return false;
            // Крапку на початку скорочення («.дата») набирають тією клавішею, де вона є в поточній розкладці
            string? dotAlt = typed.StartsWith(".") && alt.Length > 1 ? "." + alt.Substring(1) : null;
            bool altOk = alt.Substring(alt.StartsWith(".") ? 1 : 0).IndexOfAny(AutoReplace.TrailPunct) < 0;
            if (!(altOk && _replace.TryMatch(alt, out repl, out suffix))
                && !(dotAlt != null && dotAlt.IndexOfAny(AutoReplace.TrailPunct, 1) < 0 && _replace.TryMatch(dotAlt, out repl, out suffix)))
                return false;
        }
        repl = ExpandVars(repl);
        string trailing = new string(w.Trailing.ToArray());
        string newText = repl + suffix + trailing;
        var inputs = new List<Native.INPUT>();
        for (int i = 0; i < typed.Length + trailing.Length; i++) AddKey(inputs, VK_BACK);
        AddText(inputs, newText);
        if (sendEnter) AddKey(inputs, VK_RETURN);
        Send(inputs);

        w.UndoErase = AutoReplace.EraseCount(newText);
        w.UndoText = typed + trailing;
        w.ScreenText = (repl + suffix).Replace('\n', ' ');
        w.CommaInserted = true; // спільний механізм скасування через Backspace
        w.ArmedVersion = w.Version;
        return true;
    }

    // ---------- Caps Lock перемикає мову ----------

    // Остання мова, яку ми попросили ввімкнути: Windows оновлює розкладку вікна із затримкою,
    // і при швидкому повторному натисканні ми б «перемкнули» на ту саму мову
    private static IntPtr _lastTarget, _lastFg;
    private static DateTime _lastSwitch;

    public void ToggleLayout()
    {
        if (!_layouts.Ready) return;
        var hkl = Native.ForegroundLayout(out var fg);
        if (fg == _lastFg && (DateTime.UtcNow - _lastSwitch).TotalMilliseconds < 1500 && _lastTarget != IntPtr.Zero)
            hkl = _lastTarget;
        SwitchLayout(fg, _layouts.Other(hkl));
        OwnTarget = IntPtr.Zero; // Caps Lock натиснула людина — це її вибір мови
    }

    // ---------- Перемикання за першими буквами ----------

    public void EarlyCheck(int version)
    {
        if (_busy || !_layouts.Ready || !_detector.Ready || !_settings.AutoMode || !_settings.EarlySwitch) return;
        var fg = Native.GetForegroundWindow();
        if (IsExcludedApp(fg, out _) || InPasswordField(fg)) return;

        lock (_monitor.Sync)
        {
            var w = _monitor.Word;
            if (w.Version != version || w.Keys.Count < 4 || w.Trailing.Count != 0 || w.AutoConverted || w.NoAuto || w.Hwnd != fg
                || w.ManualLayout && _settings.RespectManual)
                return;
            var cur = w.Keys[0].Shown;
            if (w.Keys.Any(k => k.Shown != cur || k.Mods.HasFlag(KeyMods.AltGr))) return;
            bool realCaps = Native.CapsLockOn();
            if (w.Keys.Any(k => ((k.Mods & KeyMods.Caps) != 0) != realCaps)) { _monitor.SetCaps(realCaps); return; }
            bool curIsUa = _layouts.IsUa(cur);
            if (!curIsUa && Native.LangId(cur) != Native.LangId(_layouts.En)) return;
            var alt = _layouts.Other(cur);

            string? curText = TextOf(w.Keys, cur), altText = TextOf(w.Keys, alt);
            if (curText == null || altText == null || _exceptions.Blocks(curText)) return;
            if (_settings.AutoReplace && (_replace.IsPrefix(curText) || _replace.IsPrefix(altText)
                || curText.StartsWith(".") && _replace.IsPrefix("." + altText.Substring(1)))) return; // набирається скорочення
            if (!_detector.ShouldSwitchEarly(curText, altText, curIsUa)) return;

            bool withPrev = false;
            if (w.Prev != null && w.Prev.Shown == cur)
            {
                string? pc = TextOf(new[] { w.Prev }, cur), pa = TextOf(new[] { w.Prev }, alt);
                withPrev = pc != null && pa != null && !_exceptions.Contains(pc)
                           && AutoDetector.SingleLetterWord(pa, !curIsUa) && !AutoDetector.SingleLetterWord(pc, curIsUa);
            }

            w.AutoOriginal = curText.ToLowerInvariant();
            Toggle(w, fg, withPrev, switchLayout: true);
            w.AutoConverted = true;
            w.PrevConverted = withPrev;
            w.AutoLayout = true;
            w.AutoCase = CaseFix.None;
            w.ArmedVersion = w.Version;
        }
        Corrected?.Invoke();
    }

    // ---------- Кома перед сполучником ----------

    /// <summary>Кома перед підрядним (див. CommaRules). Викликається під замком одразу після пробілу за словом.</summary>
    private bool TryComma(WordBuffer w)
    {
        if (!_settings.AutoComma || w.CommaInserted) return false;
        var shown = w.Keys[0].Shown;
        if (!_layouts.IsUa(shown) || w.Keys.Any(k => k.Shown != shown)) return false;
        string? word = TextOf(w.Keys, shown);
        if (word == null) return false;
        int where = CommaRules.Where(w.Recent, word);
        if (where < 0) return false;

        // Хвіст рядка, який переписуємо: « [попереднє] слово » → «, [попереднє] слово »
        string trailing = new string(w.Trailing.ToArray());
        string tail = (where == 1 ? w.Recent[w.Recent.Count - 1] + " " : "") + word + trailing;
        Replace(" " + tail, ", " + tail);
        w.UndoErase = tail.Length + 2;
        w.UndoText = " " + tail;
        int target = w.Recent.Count - 1 - where;          // слово, після якого стала кома
        if (target >= 0 && target < w.Recent.Count) { w.Recent[target] += ","; w.UndoCommaAt = target; }
        w.CommaInserted = true;
        w.ArmedVersion = w.Version;
        return true;
    }

    /// <summary>«Привіт,як» → «Привіт, як»: обидві частини мають бути словами зі словника.</summary>
    private bool TrySpaceAfterPunct(WordBuffer w, string text, bool isUa)
    {
        if (!_settings.SpaceAfterPunct) return false;
        int p = -1;
        for (int i = 1; i < text.Length - 1; i++)
            if (",;!?".IndexOf(text[i]) >= 0) { if (p >= 0) return false; p = i; }
        if (p < 0) return false;
        string left = text.Substring(0, p), right = text.Substring(p + 1);
        if (!left.All(IsWordChar) || !right.All(IsWordChar)) return false;
        if (!_detector.IsKnownWord(left, isUa) || !_detector.IsKnownWord(right, isUa)) return false;

        string trailing = new string(w.Trailing.ToArray());
        string fixedText = left + text[p] + " " + right + trailing;
        Replace(text + trailing, fixedText);
        w.UndoErase = fixedText.Length;
        w.UndoText = text + trailing;
        w.ScreenText = left + text[p] + " " + right;
        w.CommaInserted = true; // той самий механізм скасування через Backspace
        w.ArmedVersion = w.Version;
        return true;
    }

    private static bool IsWordChar(char c) => char.IsLetter(c) || c == '\'' || c == '’';

    /// <summary>Розділовий знак усередині слова між літерами: «Привіт,як», «file.txt».</summary>
    private static bool HasInnerPunct(string s)
    {
        for (int i = 1; i < s.Length - 1; i++)
            if (!IsWordChar(s[i]) && char.IsLetter(s[i - 1]) && char.IsLetter(s[i + 1]) && s[i] != '-') return true;
        return false;
    }

    /// <summary>«file.txt», «google.com», «e.g» — латиниця з крапкою, після якої 1–4 літери.</summary>
    private static bool LooksLikeFileOrDomain(string s)
    {
        int dot = s.LastIndexOf('.');
        if (dot <= 0 || dot >= s.Length - 1) return false;
        string ext = s.Substring(dot + 1);
        return ext.Length <= 4 && ext.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z')
               && char.IsLetter(s[dot - 1]) && s.Any(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z');
    }

    private void RevertComma(WordBuffer w)
    {
        if (w.UndoText == null) return;
        var inputs = new List<Native.INPUT>();
        for (int i = 0; i < w.UndoErase; i++) AddKey(inputs, VK_BACK);
        AddText(inputs, w.UndoText);
        Send(inputs);
        if (w.UndoCommaAt >= 0 && w.UndoCommaAt < w.Recent.Count && w.Recent[w.UndoCommaAt].EndsWith(","))
            w.Recent[w.UndoCommaAt] = w.Recent[w.UndoCommaAt].Substring(0, w.Recent[w.UndoCommaAt].Length - 1);
        w.UndoCommaAt = -1;
        w.ScreenText = null;
        w.UndoText = null;
        w.CommaInserted = false;
        w.ArmedVersion = -1;
        w.NoAuto = true;
    }

    /// <summary>Стирає old (з кінця) і набирає new.</summary>
    private void Replace(string oldTail, string newTail)
    {
        var inputs = new List<Native.INPUT>();
        for (int i = 0; i < oldTail.Length; i++) AddKey(inputs, VK_BACK);
        AddText(inputs, newTail);
        Send(inputs);
    }

    // ---------- Регістр ----------

    /// <summary>пРИВІТ: перша літера мала, решта великі (наслідок увімкненого Caps Lock).</summary>
    private static bool IsCapsPattern(string s)
    {
        var letters = s.Where(char.IsLetter).ToList();
        return letters.Count >= 2 && char.IsLower(letters[0]) && letters.Skip(1).All(char.IsUpper);
    }

    /// <summary>ПРивіт: дві перші великі, далі щонайменше дві малі.</summary>
    private static bool IsTwoCapsPattern(string s)
    {
        if (s.Length < 4 || !char.IsLetter(s[0]) || !char.IsLetter(s[1])) return false;
        var rest = s.Skip(2).Where(char.IsLetter).ToList();
        return char.IsUpper(s[0]) && char.IsUpper(s[1]) && rest.Count >= 2 && rest.All(char.IsLower);
    }

    /// <summary>Змінює модифікатори натискань так, щоб вийшов правильний регістр. Повторний виклик скасовує зміну.</summary>
    private static void ApplyCaseFix(IList<KeyStroke> keys, CaseFix fix)
    {
        if (fix == CaseFix.Caps) foreach (var k in keys) k.Mods ^= KeyMods.Caps;
        else if (fix == CaseFix.TwoCaps && keys.Count > 1) keys[1].Mods ^= KeyMods.Shift;
        else if (fix == CaseFix.Sentence && keys.Count > 0) keys[0].Mods ^= KeyMods.Shift;
    }

    // ---------- Велика літера на початку речення ----------

    // Скорочення з крапкою, після яких речення не закінчується
    private static readonly HashSet<string> Abbr = new(StringComparer.OrdinalIgnoreCase)
    {
        "вул", "просп", "пров", "бул", "пл", "буд", "кв", "обл", "смт", "ім", "тис", "млн", "млрд", "грн", "коп",
        "див", "напр", "рис", "табл", "ст", "рр", "пп", "ін", "інш", "тел", "проф", "доц", "акад", "гр", "зам",
        "кг", "км", "см", "мм", "хв", "сек", "год", "розд", "абз", "арк", "вип", "стор", "прим", "порівн",
        "etc", "vs", "mr", "mrs", "ms", "dr", "st", "no", "jr", "sr", "inc", "ltd", "approx", "dept", "fig", "vol",
    };

    /// <summary>Чи закінчилося речення на попередньому слові: «справи.», «Так!», «чому?»</summary>
    private static bool SentenceEnded(IReadOnlyList<string> recent)
    {
        if (recent.Count == 0) return false;
        string p = recent[recent.Count - 1].TrimEnd('»', '"', ')', '\'');
        if (p.Length < 3 || ".!?".IndexOf(p[p.Length - 1]) < 0) return false;
        if (p.EndsWith("..") || p.EndsWith("…")) return false; // три крапки — часто посеред думки
        string core = p.TrimEnd('.', '!', '?').TrimStart('«', '"', '(');
        if (core.Length < 2 || core.Any(char.IsDigit) || core.IndexOf('.') >= 0) return false; // ініціали, «т.д.», «5.»
        if (!core.All(c => char.IsLetter(c) || c == '\'' || c == '’' || c == '-')) return false;
        return p[p.Length - 1] != '.' || !Abbr.Contains(core);
    }

    private bool WantsSentenceCap(WordBuffer w, string finalText)
    {
        if (!_settings.SentenceCaps || _monitor.CapsOn || finalText.Length == 0 || HasOwnAutocorrect()) return false; // Office робить це сам
        if (!char.IsLower(finalText[0])) return false;
        if (!finalText.TrimEnd(".,!?;:\")»".ToCharArray()).All(c => char.IsLetter(c) || c == '\'' || c == '’' || c == '-')) return false;
        return (w.Keys[0].Mods & KeyMods.AltGr) == 0 && SentenceEnded(w.Recent);
    }

    // Програми з власною автозаміною: там велику літеру на початку речення ставить сама програма
    private static readonly string[] OfficeApps = { "WINWORD", "OUTLOOK", "POWERPNT", "ONENOTE", "MSPUB", "EXCEL", "MSACCESS", "soffice.bin", "soffice" };
    private static uint _officePid;
    private static bool _officeIs;

    private static bool HasOwnAutocorrect()
    {
        try
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid);
            if (pid != _officePid)
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                _officeIs = OfficeApps.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase);
                _officePid = pid;
            }
            return _officeIs;
        }
        catch { return false; }
    }

    // ---------- Апостроф ----------

    private char ApostropheChar()
    {
        var ch = _layouts.CharFor(0xC0, 0x29, KeyMods.None, _layouts.Ua);
        return ch is "'" or "’" or "ʼ" ? ch[0] : '\'';
    }

    /// <summary>
    /// У списку примусових записано саме набране кирилицею «пеф» (а не «gta»). Рахуємо лише кирилицю, яка не є
    /// українським словом, і лише коли переклад — латинські літери: так «gta», набране правильно, не стане «пеф».
    /// </summary>
    private bool TypedForced(string cur, string alt, bool curIsUa) =>
        curIsUa && _force.Contains(cur) && !_detector.IsKnownWord(cur, true)
        && alt.TrimEnd(".,!?;:\")»".ToCharArray()).All(c => c < 128 && char.IsLetter(c));

    /// <summary>Апостроф і ґ за словником (з урахуванням налаштувань) для слова з можливими розділовими знаками в кінці.</summary>
    private string? SpellUa(string text)
    {
        if (!_settings.FixApostrophe && !_settings.FixG) return null;
        string core = text.TrimEnd(".,!?;:\")»".ToCharArray());
        var f = _detector.FixSpelling(core, ApostropheChar(), _settings.FixApostrophe, _settings.FixG);
        return f == null || f.Length < core.Length ? null : f + text.Substring(core.Length);
    }

    /// <summary>Запасний шлях (якщо хук не затримав пробіл): «мясо » → «м'ясо ».</summary>
    private bool TryApostrophe(WordBuffer w, string text)
    {
        if (!_settings.FixApostrophe && !_settings.FixG) return false;
        string core = text.TrimEnd(".,!?;:\")»".ToCharArray());
        string tail = text.Substring(core.Length);
        string? fixedCore = _detector.FixSpelling(core, ApostropheChar(), _settings.FixApostrophe, _settings.FixG);
        if (fixedCore == null) return false;

        string trailing = new string(w.Trailing.ToArray());
        Replace(text + trailing, fixedCore + tail + trailing);
        w.UndoErase = fixedCore.Length + tail.Length + trailing.Length;
        w.UndoText = text + trailing;
        w.ScreenText = fixedCore + tail;
        w.CommaInserted = true; // скасування — той самий Backspace
        w.ArmedVersion = w.Version;
        return true;
    }

    /// <summary>
    /// Хук затримав пробіл після «мясо»: ставимо апостроф і лише тоді друкуємо пробіл.
    /// Так Word/Excel не встигають зробити власну автозаміну, і кількість літер для стирання завжди точна.
    /// </summary>
    public void ApostropheOnSpace(int version)
    {
        bool done = false;
        try
        {
            var fg = Native.GetForegroundWindow();
            if (!_busy && (_settings.FixApostrophe || _settings.FixG) && _settings.AutoMode && !IsExcludedApp(fg, out _) && !InPasswordField(fg))
                lock (_monitor.Sync)
                {
                    var w = _monitor.Word;
                    if (w.Version == version && w.Keys.Count > 0 && w.Trailing.Count == 0 && w.Hwnd == fg)
                    {
                        string? text = TextOf(w.Keys, w.Keys[0].Shown);
                        string core = text?.TrimEnd(".,!?;:\")»".ToCharArray()) ?? "";
                        string? fixedCore = text == null ? null : _detector.FixSpelling(core, ApostropheChar(), _settings.FixApostrophe, _settings.FixG);
                        if (text != null && fixedCore != null)
                        {
                            string tail = text.Substring(core.Length);
                            var inputs = new List<Native.INPUT>();
                            for (int i = 0; i < text.Length; i++) AddKey(inputs, VK_BACK);
                            AddText(inputs, fixedCore + tail + " ");
                            Send(inputs, guard: false); // пробілу ще не було — автозаміна Word не встигла спрацювати

                            w.Trailing.Add(' ');
                            w.Version++;
                            w.UndoErase = fixedCore.Length + tail.Length + 1;
                            w.UndoText = text + " ";
                            w.ScreenText = fixedCore + tail;
                            w.CommaInserted = true; // Backspace одразу після — повернути як було
                            w.ArmedVersion = w.Version;
                            done = true;
                        }
                    }
                }
        }
        catch (Exception e) { Log.Write("Апостроф: " + e.Message); }
        if (done) { Corrected?.Invoke(); return; }

        // Апостроф не знадобився — друкуємо затриманий пробіл і робимо звичайну перевірку
        var space = new List<Native.INPUT>();
        AddKey(space, VK_SPACE);
        Send(space);
        lock (_monitor.Sync)
        {
            var w = _monitor.Word;
            if (w.Version == version && w.Keys.Count > 0) { w.Trailing.Add(' '); w.Version++; }
            version = w.Version;
        }
        AutoCheck(version);
    }

    /// <summary>Передруковує кінець слова (з позиції from) розкладкою його початку і перемикає мову ще раз.</summary>
    private void FixTail(WordBuffer w, IntPtr fg, int from)
    {
        var target = w.Keys[0].Shown;
        int erase = w.Trailing.Count;
        var text = new System.Text.StringBuilder();
        for (int i = from; i < w.Keys.Count; i++)
        {
            var k = w.Keys[i];
            string shown = _layouts.CharFor(k.Vk, k.Scan, k.Mods, k.Shown) ?? "";
            erase += shown.Length;
            text.Append(_layouts.CharFor(k.Vk, k.Scan, k.Mods, target) ?? shown);
            k.Shown = target;
        }
        text.Append(w.Trailing.ToArray());
        var inputs = new List<Native.INPUT>();
        for (int i = 0; i < erase; i++) AddKey(inputs, VK_BACK);
        AddText(inputs, text.ToString());
        Send(inputs);
        SwitchLayout(fg, target);
        w.ArmedVersion = w.Version;
        Log.Write("Дописано кінець слова: мова перемкнулася із запізненням");
    }

    private void TurnCapsOff()
    {
        // Перевіряємо справжній стан: якщо Caps уже вимкнений, натискання його б УВІМКНУЛО
        if (!Native.CapsLockOn()) { _monitor.SetCaps(false); return; }
        var inputs = new List<Native.INPUT>();
        AddKey(inputs, VK_CAPITAL);
        Send(inputs);
        _monitor.SetCaps(false);
    }

    /// <summary>Курсор у полі пароля — автоматично нічого не змінюємо (ручні клавіші працюють як завжди).</summary>
    private bool InPasswordField(IntPtr fg) => _settings.SkipPasswords && PasswordGuard.IsPasswordField(fg);

    internal bool IsExcludedApp(IntPtr fg, out string name)
    {
        name = "?";
        try
        {
            Native.GetWindowThreadProcessId(fg, out uint pid);
            if (!_procNames.TryGetValue(pid, out name))
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                name = p.ProcessName;
                if (_procNames.Count > 200) _procNames.Clear();
                _procNames[pid] = name;
            }
            return _settings.IsExcluded(name);
        }
        catch { return false; }
    }

    private string? TextOf(IEnumerable<KeyStroke> keys, IntPtr hkl)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var k in keys)
        {
            var c = _layouts.CharFor(k.Vk, k.Scan, k.Mods, hkl);
            if (c == null) return null;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Перемикає слово (і за потреби попереднє однобуквене) в іншу розкладку на екрані.</summary>
    private string Toggle(WordBuffer w, IntPtr fg, bool withPrev, bool switchLayout, IntPtr? to = null, bool spell = false)
    {
        var shownNow = w.Keys[w.Keys.Count - 1].Shown;
        var target = to ?? (switchLayout ? _layouts.Other(shownNow) : shownNow);
        // Якщо раніше разом із перекладом вставили апостроф — на екрані на стільки символів більше
        int erase = w.Trailing.Count + w.SpellExtra;
        if (w.SpellExtra > 0) { w.SpellExtra = 0; w.ScreenText = null; }
        var text = new System.Text.StringBuilder();

        var all = new List<KeyStroke>();
        if (withPrev && w.Prev != null) all.Add(w.Prev);
        all.AddRange(w.Keys);
        for (int i = 0; i < all.Count; i++)
        {
            var k = all[i];
            var shown = _layouts.CharFor(k.Vk, k.Scan, k.Mods, k.Shown) ?? "";
            erase += shown.Length;
            text.Append(_layouts.CharFor(k.Vk, k.Scan, k.Mods, target) ?? shown);
            if (withPrev && i == 0) { text.Append(' '); erase++; }
        }
        string wordText = text.ToString();
        // Переклад на українську: одразу з апострофом і ґ за словником (vzx → м'яч, а не «мяч»)
        if (spell && !withPrev && target == _layouts.Ua && SpellUa(wordText) is { } spelled)
        {
            w.SpellExtra = spelled.Length - wordText.Length;
            w.ScreenText = spelled;
            wordText = spelled;
            text.Clear().Append(spelled);
        }
        text.Append(w.Trailing.ToArray());

        var inputs = new List<Native.INPUT>();
        for (int i = 0; i < erase; i++) AddKey(inputs, VK_BACK);
        AddText(inputs, text.ToString());
        Send(inputs);

        foreach (var k in all) k.Shown = target; // повторне перемикання поверне назад
        if (withPrev && w.Prev != null && w.Recent.Count > 0)
            w.Recent[w.Recent.Count - 1] = _layouts.CharFor(w.Prev.Vk, w.Prev.Scan, w.Prev.Mods, target) ?? w.Recent[w.Recent.Count - 1];
        if (switchLayout) SwitchLayout(fg, target);
        return wordText;
    }

    // ---------- Виділений текст ----------

    /// <summary>Повідомлення для людини (заголовок, текст) — показує іконка в треї.</summary>
    public event Action<string, string>? Notify;

    public void TransliterateSelection(IntPtr restoreTo = default) => TransformSelection(t =>
        TextTools.HasCyrillic(t) ? TextTools.Transliterate(t) : null,
        "Виділіть текст українською", "Наприклад, ім'я та прізвище: «Шевченко Олександр».", restoreTo);

    /// <summary>
    /// Регістр по колу (малі → ВЕЛИКІ → З великої). Одразу після слова — змінює це слово,
    /// інакше — виділений текст.
    /// </summary>
    public void CycleCase(IntPtr restoreTo = default)
    {
        if (_busy) return;
        var fg = Native.GetForegroundWindow();
        if (restoreTo == IntPtr.Zero)
        {
            lock (_monitor.Sync)
            {
                var w = _monitor.Word;
                if (w.Keys.Count > 0 && w.Hwnd == fg && CycleWordCase(w)) { Corrected?.Invoke(); return; }
            }
        }
        TransformSelection(TextTools.CycleCase, "Виділіть текст",
            "Або натисніть одразу після слова — зміниться його регістр: малі → ВЕЛИКІ → З великої.", restoreTo);
    }

    private bool CycleWordCase(WordBuffer w)
    {
        var shown = w.Keys[0].Shown;
        if (w.ScreenText != null || w.Keys.Any(k => k.Shown != shown)) return false;
        string? text = TextOf(w.Keys, shown);
        if (text == null || text.Length != w.Keys.Count) return false;
        string? next = TextTools.CycleCase(text);
        if (next == null || next == text || next.Length != text.Length) return false;
        for (int i = 0; i < w.Keys.Count; i++)
        {
            var k = w.Keys[i];
            if (text[i] == next[i]) continue;
            foreach (var m in new[] { k.Mods ^ KeyMods.Shift, k.Mods ^ KeyMods.Caps, k.Mods ^ KeyMods.Shift ^ KeyMods.Caps })
                if (_layouts.CharFor(k.Vk, k.Scan, m, shown) == next[i].ToString()) { k.Mods = m; break; }
        }
        var inputs = new List<Native.INPUT>();
        for (int i = 0; i < text.Length + w.Trailing.Count; i++) AddKey(inputs, VK_BACK);
        AddText(inputs, next + new string(w.Trailing.ToArray()));
        Send(inputs);
        w.ArmedVersion = -1;
        w.NoAuto = true; // регістр людина обрала сама — далі слово не чіпаємо
        return true;
    }

    public void AmountSelection(IntPtr restoreTo = default) => TransformSelection(TextTools.AmountInWords,
        "Виділіть суму числом", "Наприклад: 1250,50 або 1 250.50 грн.", restoreTo);

    /// <summary>Копіює виділене, перетворює і вставляє на те саме місце. Буфер обміну відновлюється.</summary>
    private async void TransformSelection(Func<string, string?> transform, string failTitle, string failText, IntPtr restoreTo)
    {
        if (_busy) return;
        _busy = true;
        var shifts = HeldShifts();
        try
        {
            // З меню іконки: повертаємо фокус у вікно, де виділено текст (але не на панель завдань)
            if (restoreTo != IntPtr.Zero && !Native.ClassName(restoreTo).StartsWith("Shell_", StringComparison.Ordinal))
            {
                Native.SetForegroundWindow(restoreTo);
                await Task.Delay(150);
            }
            await WaitModifiersReleased();
            var fg = Native.GetForegroundWindow();
            if (IsExcludedApp(fg, out _)) return;
            var backup = ClipboardBackup.Save();

            uint seq = Native.GetClipboardSequenceNumber();
            SendChord(VK_CONTROL, VK_C, shifts);
            string? text = await WaitClipboardChange(seq, 700) ? TryGetText() : null;
            string? result = string.IsNullOrWhiteSpace(text) ? null : transform(text!);
            if (result == null || result == text)
            {
                backup.Restore();
                Notify?.Invoke(failTitle, failText);
                return;
            }
            seq = Native.GetClipboardSequenceNumber();
            TrySetText(result);
            await WaitClipboardChange(seq, 300);
            SendChord(VK_CONTROL, VK_V, shifts);
            await Task.Delay(250); // програма має встигнути прочитати буфер
            backup.Restore();
            _monitor.ResetWord();
        }
        catch { /* не заважаємо роботі користувача */ }
        finally { RestoreShifts(shifts); _busy = false; }
    }

    public async void ConvertSelection()
    {
        if (_busy || !_layouts.Ready) return;
        _busy = true;
        var shifts = HeldShifts();
        try
        {
            await WaitModifiersReleased();
            var fg = Native.GetForegroundWindow();
            var backup = ClipboardBackup.Save();

            uint seq = Native.GetClipboardSequenceNumber();
            SendChord(VK_CONTROL, VK_C, shifts);
            if (!await WaitClipboardChange(seq, 700)) { backup.Restore(); _extTail = null; return; }

            string? text = TryGetText();
            // Деякі редактори (VS Code тощо) без виділення копіюють увесь рядок — такий випадок пропускаємо
            bool wholeLineCopy = text != null && text.EndsWith("\n") && text.IndexOf('\n') == text.Length - 1;
            if (text == null || text.Length == 0 || wholeLineCopy) { backup.Restore(); _extTail = null; return; }

            string converted = _layouts.ConvertText(text, out bool toUa);
            if (converted != text)
            {
                seq = Native.GetClipboardSequenceNumber();
                TrySetText(converted);
                await WaitClipboardChange(seq, 300);
                SendChord(VK_CONTROL, VK_V, shifts);
                await Task.Delay(250); // програма має встигнути прочитати буфер
                SwitchLayout(fg, toUa ? _layouts.Ua : _layouts.En);
            }
            backup.Restore();
            _monitor.ResetWord();
            _extTail = converted; _extTick = Environment.TickCount; _extFg = fg;
        }
        catch { /* не заважаємо роботі користувача */ }
        finally { RestoreShifts(shifts); _busy = false; }
    }

    // ---------- Допоміжне ----------

    // Сучасні програми Windows 11 (Параметри, пошук «Пуску», новий Блокнот, Магазин) ігнорують WM_INPUTLANGCHANGEREQUEST
    private static readonly string[] ModernWindowClasses = { "ApplicationFrameWindow", "Windows.UI.Core.CoreWindow", "WinUIDesktopWin32WindowClass" };
    private static readonly HashSet<string> _loggedClasses = new();

    /// <summary>Розкладка, на яку щойно перемкнула сама програма (щоб не прийняти це за ручне перемикання).</summary>
    public static volatile IntPtr OwnTarget;
    /// <summary>Програма перемкнула мову — індикатор біля курсора покаже це на мить.</summary>
    public static event Action? LayoutSwitched;

    public static void SwitchLayout(IntPtr fg, IntPtr hkl)
    {
        if (hkl == IntPtr.Zero) return;
        _lastTarget = hkl; _lastFg = fg; _lastSwitch = DateTime.UtcNow;
        OwnTarget = hkl;
        LayoutSwitched?.Invoke();

        string cls = Native.ClassName(fg);
        if (_loggedClasses.Add(cls)) Log.Write($"Перемикання мови у вікні «{cls}»");

        // Для двох розкладок у сучасних програмах — системне Win+Пробіл (працює скрізь)
        if (ModernWindowClasses.Contains(cls) && Native.GetKeyboardLayoutList(0, null) == 2)
        {
            var inputs = new List<Native.INPUT>();
            inputs.Add(Key(0x5B, false)); inputs.Add(Key(VK_SPACE, false)); inputs.Add(Key(VK_SPACE, true)); inputs.Add(Key(0x5B, true));
            Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
            return;
        }

        var focus = Native.FocusWindow(fg);
        Native.PostMessage(focus, Native.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
        if (focus != fg) Native.PostMessage(fg, Native.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl); // деякі програми слухають лише головне вікно
    }

    /// <summary>Які Shift зараз натиснуті. Їх не чекаємо: на час Ctrl+C / Ctrl+V знімаємо (SendChord) і повертаємо (RestoreShifts).</summary>
    private ushort[] HeldShifts() => !_monitor.ShiftHeld ? Array.Empty<ushort>()
        : new ushort[] { 0xA0, 0xA1 }.Where(v => (Native.GetAsyncKeyState(v) & 0x8000) != 0).ToArray();

    private void RestoreShifts(ushort[] shifts)
    {
        if (shifts.Length > 0 && _monitor.ShiftHeld) Send(shifts.Select(v => Key(v, false)).ToList()); // ще тримають — повертаємо
    }

    private static async Task WaitModifiersReleased()
    {
        int[] mods = { 0x11, 0x12, 0x5B, 0x5C };
        for (int i = 0; i < 100; i++)
        {
            if (mods.All(v => (Native.GetAsyncKeyState(v) & 0x8000) == 0)) return;
            await Task.Delay(15);
        }
    }

    private static async Task<bool> WaitClipboardChange(uint seq, int timeoutMs)
    {
        for (int t = 0; t < timeoutMs; t += 20)
        {
            if (Native.GetClipboardSequenceNumber() != seq) { await Task.Delay(30); return true; }
            await Task.Delay(20);
        }
        return false;
    }

    private static string? TryGetText()
    {
        for (int i = 0; i < 5; i++)
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (ExternalException) { Thread.Sleep(40); }
        }
        return null;
    }

    private static void TrySetText(string s)
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                var d = new DataObject();
                d.SetData(DataFormats.UnicodeText, s);
                // Службовий вміст — не в історію буфера (Win+V) і не в хмарний буфер
                d.SetData("CanIncludeInClipboardHistory", new System.IO.MemoryStream(BitConverter.GetBytes(0)));
                d.SetData("CanUploadToCloudClipboard", new System.IO.MemoryStream(BitConverter.GetBytes(0)));
                Clipboard.SetDataObject(d, true);
                return;
            }
            catch (ExternalException) { Thread.Sleep(40); }
        }
    }

    private static void SendChord(ushort mod, ushort key, ushort[] shifts)
    {
        var inputs = new List<Native.INPUT>();
        // Shift автоповторюється, поки його тримають, тож знімаємо його перед кожним Ctrl+клавіша (інакше вийде Ctrl+Shift+C)
        foreach (var s in shifts) inputs.Add(Key(s, true));
        inputs.Add(Key(mod, false));
        inputs.Add(Key(key, false));
        inputs.Add(Key(key, true));
        inputs.Add(Key(mod, true));
        Send(inputs);
    }

    private static void AddKey(List<Native.INPUT> list, ushort vk)
    {
        list.Add(Key(vk, false));
        list.Add(Key(vk, true));
    }

    private static void AddText(List<Native.INPUT> list, string text)
    {
        foreach (char c in text)
        {
            if (c == '\r') continue;
            if (c == '\n')
            {
                list.Add(Key(VK_SHIFT, false));
                AddKey(list, VK_RETURN);
                list.Add(Key(VK_SHIFT, true));
                continue;
            }
            list.Add(Unicode(c, false));
            list.Add(Unicode(c, true));
        }
    }

    private static Native.INPUT Key(ushort vk, bool up) => new()
    {
        type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion { ki = new Native.KEYBDINPUT
        {
            wVk = vk, dwFlags = up ? Native.KEYEVENTF_KEYUP : 0, dwExtraInfo = Native.OwnInputMarker
        } }
    };

    private static Native.INPUT Unicode(char c, bool up) => new()
    {
        type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion { ki = new Native.KEYBDINPUT
        {
            wScan = c, dwFlags = Native.KEYEVENTF_UNICODE | (up ? Native.KEYEVENTF_KEYUP : 0), dwExtraInfo = Native.OwnInputMarker
        } }
    };

    private static void Send(List<Native.INPUT> inputs, bool guard = true)
    {
        if (inputs.Count == 0) return;
        if (inputs.Any(IsUnicode) && PasteTarget()) { SendViaPaste(inputs); return; }
        // Word, Excel, Google Docs: перший Backspace одразу після їхньої автозаміни (велика літера на початку речення)
        // не стирає символ, а скасовує автозаміну — і одна літера лишається («Мм'ясо»).
        // Тому спершу друкуємо пробіл і стираємо його: після цього всі Backspace стирають звичайно.
        if (guard && inputs[0].U.ki.wVk == VK_BACK && (inputs[0].U.ki.dwFlags & Native.KEYEVENTF_KEYUP) == 0)
            inputs.InsertRange(0, new[] { Unicode(' ', false), Unicode(' ', true), Key(VK_BACK, false), Key(VK_BACK, true) });
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
    }

    private static bool IsUnicode(Native.INPUT i) => (i.U.ki.dwFlags & Native.KEYEVENTF_UNICODE) != 0;

    /// <summary>
    /// Новий Блокнот Windows 11 (поле RichEditD2DPT): його автовиправлення ламає швидко надіслані символи
    /// («руддщ» → «llllo» замість «hello») — відома вада, так само поводиться AutoHotkey. Туди текст вставляємо з буфера.
    /// </summary>
    private static bool PasteTarget()
    {
        try { return Native.ClassName(Native.FocusWindow(Native.GetForegroundWindow())) == "RichEditD2DPT"; }
        catch { return false; }
    }

    /// <summary>
    /// Клавіші (Backspace тощо) — як є, а текст — повідомленням WM_PASTE прямо в поле. Клавіші тут не годяться:
    /// Блокнот обробляє надіслану серію із запізненням — символи стають останнім, а Ctrl «відпускається» раніше за V.
    /// Перед вставкою чекаємо, поки поле справді стерло символи (за довжиною тексту), і лише тоді вставляємо.
    /// </summary>
    private static void SendViaPaste(List<Native.INPUT> inputs)
    {
        const uint WM_GETTEXTLENGTH = 0x000E, WM_PASTE = 0x0302;
        var field = Native.FocusWindow(Native.GetForegroundWindow());
        var keys = new List<Native.INPUT>();
        var text = new System.Text.StringBuilder();
        ClipboardBackup? backup = null;
        long? expectLen = null;
        bool newlines = inputs.Any(i => i.U.ki.wVk == VK_RETURN); // Shift+Enter з AddText — Shift не потрібен

        void FlushKeys()
        {
            if (keys.Count == 0) return;
            long? before = Native.SendMessageSafe(field, WM_GETTEXTLENGTH, 200);
            int backs = keys.Count(k => k.U.ki.wVk == VK_BACK && (k.U.ki.dwFlags & Native.KEYEVENTF_KEYUP) == 0);
            bool onlyBacks = keys.All(k => k.U.ki.wVk == VK_BACK);
            Native.SendInput((uint)keys.Count, keys.ToArray(), Marshal.SizeOf<Native.INPUT>());
            keys.Clear();
            // Поле не повідомляє довжину (0/немає відповіді) — просто даємо йому трохи часу
            expectLen = before is > 0 && onlyBacks ? before - backs : null;
            if (expectLen == null) Thread.Sleep(40);
        }
        void FlushText()
        {
            if (text.Length == 0) return;
            // Чекаємо, поки Блокнот обробить Backspace (до 400 мс), інакше вставка опиниться перед ними
            int waited = 0;
            long? lenNow = null;
            if (expectLen != null)
                for (; waited < 400; waited += 10)
                {
                    lenNow = Native.SendMessageSafe(field, WM_GETTEXTLENGTH, 200);
                    if (lenNow == null || lenNow <= expectLen) break;
                    Thread.Sleep(10);
                }
            expectLen = null;
            backup ??= ClipboardBackup.Save();
            TrySetText(text.ToString());
            text.Clear();
            Native.SendMessageSafe(field, WM_PASTE, 500); // синхронно: після повернення поле вже вставило текст
        }

        foreach (var i in inputs)
        {
            ushort vk = i.U.ki.wVk;
            bool up = (i.U.ki.dwFlags & Native.KEYEVENTF_KEYUP) != 0;
            if (IsUnicode(i)) { FlushKeys(); if (!up) text.Append((char)i.U.ki.wScan); }
            else if (vk == VK_RETURN) { FlushKeys(); if (!up) text.Append("\r\n"); } // Shift+Enter з AddText — новий рядок у вставці
            else if (vk == VK_SHIFT && newlines) { }
            else { FlushText(); keys.Add(i); }
        }
        FlushText();
        FlushKeys();
        backup?.Restore();
    }
}

/// <summary>Зберігає та відновлює вміст буфера обміну (основні формати).</summary>
internal sealed class ClipboardBackup
{
    private static readonly string[] Formats =
    {
        DataFormats.UnicodeText, DataFormats.Text, DataFormats.Rtf, DataFormats.Html,
        DataFormats.Bitmap, DataFormats.FileDrop, DataFormats.CommaSeparatedValue
    };
    private readonly DataObject? _data;

    private ClipboardBackup(DataObject? data) => _data = data;

    public static ClipboardBackup Save()
    {
        try
        {
            var src = Clipboard.GetDataObject();
            if (src == null) return new ClipboardBackup(null);
            var copy = new DataObject();
            bool any = false;
            foreach (var f in Formats)
            {
                try
                {
                    if (!src.GetDataPresent(f, false)) continue;
                    var d = src.GetData(f, false);
                    if (d != null) { copy.SetData(f, d); any = true; }
                }
                catch { }
            }
            return new ClipboardBackup(any ? copy : null);
        }
        catch { return new ClipboardBackup(null); }
    }

    public void Restore()
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (_data != null) Clipboard.SetDataObject(_data, true);
                else Clipboard.Clear();
                return;
            }
            catch (ExternalException) { Thread.Sleep(40); }
        }
    }
}
