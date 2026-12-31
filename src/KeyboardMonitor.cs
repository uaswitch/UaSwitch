using System.Runtime.InteropServices;

namespace UaSwitch;

internal sealed class KeyStroke
{
    public uint Vk, Scan;
    public KeyMods Mods;
    /// <summary>Розкладка, у якій символ зараз відображається на екрані.</summary>
    public IntPtr Shown;
}

internal enum CaseFix { None, Caps, TwoCaps, Sentence }

/// <summary>Останнє набране слово і пробіли після нього.</summary>
internal sealed class WordBuffer
{
    public readonly List<KeyStroke> Keys = new();
    public readonly List<char> Trailing = new();
    public IntPtr Hwnd;
    /// <summary>Однобуквене слово перед поточним (через один пробіл) — для «z ljvf» → «я вдома».</summary>
    public KeyStroke? Prev;
    /// <summary>Лічильник змін — автоперевірка відкидається, якщо користувач уже набирає далі.</summary>
    public int Version;
    /// <summary>Слово щойно виправлено автоматично; Backspace у цей момент скасовує виправлення.</summary>
    public bool AutoConverted;
    public bool PrevConverted;
    public bool AutoLayout;
    /// <summary>Розкладка, з якої слово перекладено (якщо не UA/EN) — щоб Backspace повернув саме її.</summary>
    public IntPtr AutoFrom;
    public CaseFix AutoCase;
    public string? AutoOriginal;
    /// <summary>Попередні слова рядка (як на екрані, кожне через один пробіл) — для ком і контексту мови.</summary>
    public readonly List<string> Recent = new();
    /// <summary>Як скасувати вставку коми чи пробілу: скільки символів стерти і що набрати замість них.</summary>
    public int UndoErase;
    public string? UndoText;
    public int UndoCommaAt = -1;
    /// <summary>Як слово виглядає на екрані після вставки пробілу («Привіт, як»), якщо відрізняється від набраного.</summary>
    public string? ScreenText;
    /// <summary>Автовиправлення цього слова скасовано — більше його не чіпати.</summary>
    public bool NoAuto;
    public bool CommaInserted;
    public int ArmedVersion = -1;
    /// <summary>Перед цим словом людина сама перемкнула мову — розкладку слова не виправляємо.</summary>
    public bool ManualLayout;
    /// <summary>Останнє автовиправлення — лише велика літера на початку речення (поверх уже виправленої мови).</summary>
    public bool CaseOnlyUndo;
    /// <summary>Скільки символів на екрані більше, ніж набрано клавішами (апостроф, вставлений разом із перекладом: vzx → м'яч).</summary>
    public int SpellExtra;

    public void Clear()
    {
        Keys.Clear(); Trailing.Clear(); Prev = null; Recent.Clear(); UndoErase = 0; UndoText = null; UndoCommaAt = -1; ScreenText = null; SpellExtra = 0; NoAuto = CommaInserted = ManualLayout = CaseOnlyUndo = false;
        AutoConverted = PrevConverted = AutoLayout = false; AutoCase = CaseFix.None; ArmedVersion = -1;
        Version++;
    }
}

/// <summary>
/// Глобальні хуки клавіатури та миші. Працюють в окремому потоці з власним циклом повідомлень,
/// щоб конвертація (яка чекає буфер обміну) ніколи не гальмувала введення в системі.
/// </summary>
internal sealed class KeyboardMonitor : IDisposable
{
    private const uint VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_PAUSE = 0x13, VK_CAPITAL = 0x14, VK_SPACE = 0x20;
    private const int TapMaxHoldMs = 350, DoubleTapMs = 450, MaxWord = 64;

    public readonly WordBuffer Word = new();
    public readonly object Sync = new();

    public volatile bool Enabled = true;
    public volatile bool PauseHotkeys = true;
    /// <summary>Backspace одразу після автовиправлення скасовує його.</summary>
    public volatile bool BackspaceUndo = true;
    public volatile int PauseKey = (int)VK_PAUSE;
    /// <summary>Вікно налаштувань чекає натискання клавіші для призначення — хук нічого не поглинає.</summary>
    public volatile bool HotkeyCapture;
    public volatile bool DoubleShift = true;
    public volatile bool DoubleCtrl = true;

    public volatile bool AutoMode = true;
    public volatile bool CapsSwitch;
    public volatile bool ReplaceEnabled = true;
    /// <summary>Чи є таке скорочення автозаміни (перевіряється прямо в хуку, щоб не затримувати кожен Enter).</summary>
    public Func<string, bool>? IsAbbrev;

    /// <summary>Ручне виправлення: щойно набране слово або, якщо його нема, виділений текст.</summary>
    public event Action? ConvertRequested;
    public event Action<int>? AutoCheckRequested;
    public event Action<int>? EarlyCheckRequested;
    /// <summary>Почалося нове слово — час заздалегідь з'ясувати, чи це поле пароля.</summary>
    public event Action? WordStarted;
    public event Action? UndoRequested;
    public event Action? LayoutToggleRequested;
    public event Action<int>? ReplaceOnEnterRequested;
    /// <summary>Чи треба слову апостроф («мясо»). Тоді пробіл затримується, щоб Word не встиг зробити свою автозаміну.</summary>
    public Func<string, bool>? NeedsApostrophe;
    public event Action<int>? ApostropheOnSpaceRequested;

    private readonly Layouts _layouts;
    private readonly SynchronizationContext _ui;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _kbHook, _mouseHook;
    private Native.HookProc? _kbProc, _mouseProc;

    private bool _shift, _ctrl, _alt, _win, _caps, _capsSwallowed, _capsHeld;

    /// <summary>Чи програма вікна в списку «не виправляти» (рахується в потоці інтерфейсу).</summary>
    public Func<IntPtr, bool>? IsExcludedWindow;
    private IntPtr _exclHwnd;
    /// <summary>Вікно, в якому востаннє друкували (для команд з меню іконки).</summary>
    public IntPtr LastWindow => _exclHwnd;
    private volatile bool _excluded;

    /// <summary>
    /// У програмах зі списку виключень (ігри тощо) UaSwitch повністю «прозорий»: жодних гарячих клавіш,
    /// Caps Lock не перемикає мову — клавіші йдуть у програму без затримок.
    /// </summary>
    /// <summary>Перерахувати «прозорість» для поточного вікна (гра могла перейти на весь екран). Викликати з потоку інтерфейсу.</summary>
    public void RefreshExcluded()
    {
        var f = IsExcludedWindow;
        var h = _exclHwnd;
        if (f != null && h != IntPtr.Zero) _excluded = f(h);
    }

    /// <summary>Час останнього натискання звичайної клавіші (для індикатора біля текстового курсора).</summary>
    public volatile int LastKeyTick;
    /// <summary>Клавіші гарячих комбінацій Ctrl+Alt+… самої програми — не вважати їх набором тексту.</summary>
    public volatile uint[] OwnHotkeys = new uint[0];
    private IntPtr _lastHkl, _lastHklHwnd;

    private void CheckForeground()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == _exclHwnd) return;
        _exclHwnd = fg;
        _excluded = false;
        var f = IsExcludedWindow;
        if (f != null) _ui.Post(_ => { if (_exclHwnd == fg) _excluded = f(fg); }, null);
    }
    private enum Mod { None, Shift, Ctrl, Alt, Win }
    private Mod _downMod = Mod.None;      // модифікатор, натиснутий першим (кандидат на «тап»)
    private bool _otherSinceDown;
    private int _downAt;
    private Mod _lastTap = Mod.None;
    private int _lastTapAt;

    public KeyboardMonitor(Layouts layouts, SynchronizationContext ui)
    {
        _layouts = layouts;
        _ui = ui;
    }

    public void Start()
    {
        _caps = (Native.GetKeyState((int)VK_CAPITAL) & 1) != 0;
        var started = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            try { HookThread(started); }
            catch (Exception ex) { Log.Write($"ПОМИЛКА (потік хуків): {ex}"); started.Set(); }
        }) { IsBackground = true, Name = "UaSwitch hooks",
             // Windows чекає відповіді хука на КОЖНЕ натискання й рух миші; коли гра вантажить процесор,
             // потік зі звичайним пріоритетом стоїть у черзі — і ввід у грі «підвисає». Тому найвищий пріоритет.
             Priority = ThreadPriority.Highest };
        _thread.Start();
        started.Wait();
        if (_kbHook == IntPtr.Zero)
            throw new InvalidOperationException($"Не вдалося встановити хук клавіатури (код Win32: {_hookError}).");
    }

    private int _hookError;

    private void HookThread(ManualResetEventSlim started)
    {
        {
            _threadId = Native.GetCurrentThreadId();
            _kbProc = KeyboardProc;
            _mouseProc = MouseProc;
            var mod = Native.GetModuleHandle(null);
            _kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _kbProc, mod, 0);
            if (_kbHook == IntPtr.Zero) _hookError = Marshal.GetLastWin32Error();
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, mod, 0);
            Log.Write($"Хук клавіатури: {(_kbHook != IntPtr.Zero ? "OK" : "ПОМИЛКА " + _hookError)}, хук миші: {(_mouseHook != IntPtr.Zero ? "OK" : "ПОМИЛКА")}");
            started.Set();
            while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WM_HOOKS)
                {
                    if (msg.wParam == (IntPtr)2) { RemoveHooks(); if (_hooksWanted) InstallHooks(); } // перевстановити
                    else if (msg.wParam != IntPtr.Zero) InstallHooks(); else RemoveHooks();
                    continue;
                }
                Native.TranslateMessage(ref msg);
                Native.DispatchMessage(ref msg);
            }
            RemoveHooks();
        }
    }

    private const uint WM_HOOKS = 0x8000 + 0x55; // WM_APP + 0x55
    private volatile bool _hooksWanted = true;

    /// <summary>Чи стоять зараз перехоплення клавіатури й миші.</summary>
    public bool HooksActive => _hooksWanted;

    /// <summary>
    /// Повністю зняти (false) чи повернути (true) перехоплення клавіатури й миші. Знімаємо в іграх на весь екран
    /// і в програмах-виключеннях: тоді жодне натискання чи рух миші взагалі не проходить через UaSwitch.
    /// </summary>
    public void SetHooksActive(bool on)
    {
        if (_hooksWanted == on || _threadId == 0) return;
        _hooksWanted = on;
        Native.PostThreadMessage(_threadId, WM_HOOKS, (IntPtr)(on ? 1 : 0), IntPtr.Zero);
    }

    /// <summary>
    /// Зняти й поставити хуки заново. Після сну чи перемикання користувача Windows іноді мовчки знімає
    /// низькорівневі хуки (процес не встиг відповісти) — і Caps Lock знову просто вмикає великі літери.
    /// </summary>
    public void ReinstallHooks()
    {
        if (_threadId != 0) Native.PostThreadMessage(_threadId, WM_HOOKS, (IntPtr)2, IntPtr.Zero);
    }

    private void InstallHooks()
    {
        var mod = Native.GetModuleHandle(null);
        if (_kbHook == IntPtr.Zero) _kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _kbProc, mod, 0);
        if (_mouseHook == IntPtr.Zero) _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, mod, 0);
        // Поки хуків не було, клавіші могли натиснути й відпустити — беремо стан із системи
        _shift = (Native.GetAsyncKeyState(0x10) & 0x8000) != 0;
        _ctrl = (Native.GetAsyncKeyState(0x11) & 0x8000) != 0;
        _alt = (Native.GetAsyncKeyState(0x12) & 0x8000) != 0;
        _win = (Native.GetAsyncKeyState(0x5B) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x5C) & 0x8000) != 0;
        _caps = (Native.GetKeyState((int)VK_CAPITAL) & 1) != 0;
        _capsHeld = _capsSwallowed = false;
        _lastTap = Mod.None;
        _downMod = Mod.None;
        _exclHwnd = IntPtr.Zero;
        ResetWord();
    }

    private void RemoveHooks()
    {
        if (_kbHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_kbHook); _kbHook = IntPtr.Zero; }
        if (_mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
    }

    public void Dispose()
    {
        if (_threadId != 0) Native.PostThreadMessage(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(1000);
    }

    public void ResetWord() { lock (Sync) Word.Clear(); }

    private string? TextOf(List<KeyStroke> keys)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var k in keys)
        {
            var c = _layouts.CharFor(k.Vk, k.Scan, k.Mods, k.Shown);
            if (c == null) return null;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private string? TextIn(List<KeyStroke> keys, IntPtr hkl)
    {
        if (hkl == IntPtr.Zero) return null;
        var sb = new System.Text.StringBuilder();
        foreach (var k in keys)
        {
            var c = _layouts.CharFor(k.Vk, k.Scan, k.Mods, hkl);
            if (c == null) return null;
            sb.Append(c);
        }
        return sb.ToString();
    }

    public bool CapsOn => _caps;
    public void SetCaps(bool on) => _caps = on;

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int m = (int)wParam;
            if (m is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN or Native.WM_MBUTTONDOWN)
            {
                CheckForeground(); // до кліку по іконці в треї тут ще вікно, де виділено текст
                ResetWord();
                _lastTap = Mod.None;
                _otherSinceDown = true;
            }
        }
        return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
        try
        {
            var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            int msg = (int)wParam;
            bool down = msg is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
            bool up = msg is Native.WM_KEYUP or Native.WM_SYSKEYUP;

            // Власний синтетичний ввід (і будь-який інший інжектований) не записуємо.
            // Виняток — обрана клавіша виправлення: утиліти перепризначення клавіш (для клавіатур без Pause) шлють її як інжектовану.
            bool foreign = k.dwExtraInfo != Native.OwnInputMarker && (k.flags & Native.LLKHF_INJECTED) != 0;
            if (k.dwExtraInfo == Native.OwnInputMarker || foreign && k.vkCode != PauseKey)
            {
                // Навігація з такої утиліти (Home, стрілки тощо) теж означає «курсор пішов»: слово більше не «щойно набране»
                if (foreign && down && k.vkCode is >= 0x21 and <= 0x28 or 0x2E) ResetWord();
                return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            CheckForeground();

            var mod = ModOf(k.vkCode);
            if (mod != Mod.None)
            {
                bool wasDown = IsModDown(mod);
                SetModDown(mod, down);
                if (_excluded) { _lastTap = Mod.None; } // у виключених програмах подвійний Shift/Ctrl не діє
                else if (down && !wasDown) OnModifierDown(mod);
                else if (up) OnModifierUp(mod);
                return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            if (k.vkCode == VK_CAPITAL)
            {
                if (up)
                {
                    _capsHeld = false;
                    // Відпускання Caps Lock, натискання якого ми перехопили для перемикання мови
                    if (_capsSwallowed) { _capsSwallowed = false; return (IntPtr)1; }
                    return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
                }
                if (down)
                {
                    bool repeat = _capsHeld; // автоповтор: Windows перемикає Caps лише на першому натисканні
                    _capsHeld = true;
                    _otherSinceDown = true;
                    _lastTap = Mod.None;
                    // Caps Lock перемикає мову; Shift+Caps Lock — звичайні великі літери
                    if (CapsSwitch && Enabled && !_excluded && !_shift && !_ctrl && !_alt && !_win)
                    {
                        if (!_capsSwallowed) { _capsSwallowed = true; Post(LayoutToggleRequested); }
                        return (IntPtr)1;
                    }
                    if (!repeat) _caps = !_caps;
                }
                return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            if (!down) return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);

            // Будь-яка звичайна клавіша скасовує «тап» модифікатора
            _otherSinceDown = true;
            _lastTap = Mod.None;
            LastKeyTick = Environment.TickCount;

            // Ctrl+Alt+T/S/R — наші гарячі клавіші: слово перед ними не губимо
            if (_ctrl && _alt && !_win && Array.IndexOf(OwnHotkeys, k.vkCode) >= 0)
                return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);

            if (_excluded)
            {
                if (Word.Keys.Count > 0) ResetWord();
                return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
            }

            if (!Enabled || HotkeyCapture) return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);

            // Клавіша й Shift+клавіша — та сама дія (Shift+Insert теж не доходить до програми)
            // PageUp/PageDown/Home/End із Shift лишаємо програмі — це виділення тексту
            if (k.vkCode == PauseKey && PauseHotkeys && !_ctrl && !_alt && !_win && !(_shift && k.vkCode is >= 0x21 and <= 0x24))
            {
                Post(ConvertRequested);
                return (IntPtr)1; // поглинаємо клавішу
            }

            if (Record(k)) return (IntPtr)1;
        }
        catch { /* хук ніколи не повинен падати */ }
        return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    /// <summary>Записує натискання в буфер слова. Повертає true, якщо клавішу треба поглинути.</summary>
    private bool Record(Native.KBDLLHOOKSTRUCT k)
    {
        bool altGr = _ctrl && _alt;
        lock (Sync)
        {
            if (_win || ((_ctrl || _alt) && !altGr)) { Word.Clear(); return false; } // гарячі клавіші програм

            uint vk = k.vkCode;
            if (vk == VK_BACK)
            {
                // Backspace одразу після автовиправлення — скасувати його
                if (BackspaceUndo && (Word.AutoConverted || Word.CommaInserted) && Word.ArmedVersion == Word.Version)
                {
                    Word.ArmedVersion = -1;
                    Post(UndoRequested);
                    return true;
                }
                if (Word.Trailing.Count > 0) Word.Trailing.RemoveAt(Word.Trailing.Count - 1);
                else if (Word.Keys.Count > 0) Word.Keys.RemoveAt(Word.Keys.Count - 1);
                else { Word.Prev = null; Word.Recent.Clear(); } // стирають уже попередні слова: рядок не такий, як ми пам'ятаємо
                Word.Version++;
                return false;
            }
            if (vk is VK_SPACE or VK_TAB)
            {
                if (vk == VK_SPACE && AutoMode && NeedsApostrophe != null && Word.Keys.Count > 1 && Word.Trailing.Count == 0 && !Word.NoAuto)
                {
                    string? cur = TextOf(Word.Keys);
                    var h = ApostropheOnSpaceRequested;
                    if (cur != null && h != null && NeedsApostrophe(cur))
                    {
                        int ver = Word.Version;
                        _ui.Post(_ => h(ver), null);
                        return true; // пробіл надрукує Converter уже після апострофа
                    }
                }
                if (Word.Keys.Count > 0 && Word.Trailing.Count < 8)
                {
                    Word.Trailing.Add(vk == VK_SPACE ? ' ' : '\t');
                    Word.Version++;
                    if (vk == VK_SPACE && Word.Trailing.Count == 1 && (AutoMode || ReplaceEnabled) && !Word.NoAuto)
                    {
                        int ver = Word.Version;
                        var h = AutoCheckRequested;
                        if (h != null) _ui.Post(_ => h(ver), null);
                        else Log.Write("Авто: немає обробника");
                    }
                }
                else Word.Clear();
                return false;
            }
            if (vk == VK_RETURN)
            {
                // Скорочення автозаміни перед Enter: Enter затримуємо, спершу підставляємо текст
                if (ReplaceEnabled && IsAbbrev != null && Word.Keys.Count > 0 && Word.Trailing.Count == 0 && !Word.NoAuto)
                {
                    string? cur = TextOf(Word.Keys);
                    var other = _layouts.Other(Word.Keys[0].Shown);
                    string? alt = TextIn(Word.Keys, other);
                    if (cur != null && (IsAbbrev(cur.TrimEnd(AutoReplace.TrailPunct)) || alt != null && IsAbbrev(alt)))
                    {
                        int ver = Word.Version;
                        var h = ReplaceOnEnterRequested;
                        if (h != null) { _ui.Post(_ => h(ver), null); return true; }
                    }
                }
                Word.Clear();
                return false;
            }

            var hkl = Native.ForegroundLayout(out var hwnd);
            var mods = (_shift ? KeyMods.Shift : 0) | (_caps ? KeyMods.Caps : 0) | (altGr ? KeyMods.AltGr : 0);
            if (_layouts.CharFor(vk, k.scanCode, mods, hkl) == null)
            {
                Word.Clear(); // стрілки, Home/End, F-клавіші, Delete, мертві клавіші тощо
                return false;
            }

            if (hwnd != Word.Hwnd || Word.Trailing.Count > 0 || Word.Keys.Count >= MaxWord)
            {
                // Однобуквене слово, за яким іде рівно один пробіл, запам'ятовуємо як попереднє
                bool oneSpace = hwnd == Word.Hwnd && Word.Keys.Count > 0 && Word.Trailing.Count == 1 && Word.Trailing[0] == ' ';
                KeyStroke? prev = oneSpace && Word.Keys.Count == 1 && !Word.AutoConverted ? Word.Keys[0] : null;
                string? prevText = oneSpace ? Word.ScreenText ?? TextOf(Word.Keys) : null;
                var recent = new List<string>();
                if (oneSpace && prevText != null)
                {
                    recent.AddRange(Word.Recent);
                    recent.AddRange(prevText.Split(' '));
                    while (recent.Count > 8) recent.RemoveAt(0);
                }
                Word.Clear();
                Word.Hwnd = hwnd;
                Word.Prev = prev;
                Word.Recent.AddRange(recent);
            }
            // Мова змінилася між словами в тому самому вікні, і це зробила не програма — отже, людина сама
            if (Word.Keys.Count == 0 && _lastHkl != IntPtr.Zero && hkl != _lastHkl && hwnd == _lastHklHwnd)
                if (hkl != Converter.OwnTarget) Word.ManualLayout = true;
            if (hkl == Converter.OwnTarget) Converter.OwnTarget = IntPtr.Zero;
            _lastHkl = hkl; _lastHklHwnd = hwnd;
            Word.Keys.Add(new KeyStroke { Vk = vk, Scan = k.scanCode, Mods = mods, Shown = hkl });
            Word.Version++;
            if (Word.Keys.Count == 1 && WordStarted is { } ws) _ui.Post(_ => ws(), null);
            if (AutoMode && Word.Keys.Count >= 4 && !Word.AutoConverted && !Word.NoAuto)
            {
                int ver = Word.Version;
                var h = EarlyCheckRequested;
                if (h != null) _ui.Post(_ => h(ver), null);
            }
            return false;
        }
    }

    private void OnModifierDown(Mod mod)
    {
        _downMod = mod; // комбінації модифікаторів відсіюються в OnModifierUp
        _otherSinceDown = false;
        _downAt = Environment.TickCount;
    }

    private void OnModifierUp(Mod mod)
    {
        int now = Environment.TickCount;
        bool isTap = mod == _downMod && !_otherSinceDown && now - _downAt <= TapMaxHoldMs
                     && !_shift && !_ctrl && !_alt && !_win;
        _downMod = Mod.None;
        if (!isTap || !Enabled || mod is not (Mod.Shift or Mod.Ctrl)) { _lastTap = Mod.None; return; }

        if (_lastTap == mod && now - _lastTapAt <= DoubleTapMs)
        {
            _lastTap = Mod.None;
            if (mod == Mod.Shift && DoubleShift || mod == Mod.Ctrl && DoubleCtrl) Post(ConvertRequested);
        }
        else
        {
            _lastTap = mod;
            _lastTapAt = now;
        }
    }

    private void Post(Action? a) { if (a != null) _ui.Post(_ => a(), null); }

    private static Mod ModOf(uint vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => Mod.Shift,
        0x11 or 0xA2 or 0xA3 => Mod.Ctrl,
        0x12 or 0xA4 or 0xA5 => Mod.Alt,
        0x5B or 0x5C => Mod.Win,
        _ => Mod.None
    };

    /// <summary>Shift фізично натиснуто (за справжніми подіями клавіатури, без нашого штучного вводу).</summary>
    public bool ShiftHeld => _shift;
    private bool IsModDown(Mod m) => m switch { Mod.Shift => _shift, Mod.Ctrl => _ctrl, Mod.Alt => _alt, Mod.Win => _win, _ => false };

    private void SetModDown(Mod m, bool v)
    {
        switch (m)
        {
            case Mod.Shift: _shift = v; break;
            case Mod.Ctrl: _ctrl = v; break;
            case Mod.Alt: _alt = v; break;
            case Mod.Win: _win = v; break;
        }
    }
}
