using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace UaSwitch;

/// <summary>Світла/темна тема для вікна налаштувань і трей-меню. «system» — як у Windows.</summary>
internal static class Theme
{
    public static bool Dark { get; private set; }
    public static Color Back { get; private set; } = SystemColors.Control;
    public static Color ControlBack { get; private set; } = Color.White;
    public static Color Fore { get; private set; } = Color.Black;
    public static Color GrayText { get; private set; } = SystemColors.GrayText;
    public static Color Border { get; private set; } = Color.FromArgb(229, 229, 229);
    /// <summary>Синій UaSwitch (прапорний #0057B7; у темній темі — світліший, щоб читався).</summary>
    public static Color Accent { get; private set; } = Color.FromArgb(0, 87, 183);
    /// <summary>Жовта смужка вибраного пункту меню.</summary>
    public static readonly Color Indicator = Color.FromArgb(255, 205, 0);
    public static Color NavHover { get; private set; } = Color.FromArgb(234, 234, 234);
    public static Color NavSelected { get; private set; } = Color.FromArgb(228, 233, 242);

    public static void SetMode(string mode)
    {
        Dark = mode == "dark" || (mode != "light" && SystemIsDark());
        if (Dark)
        {
            Back = Color.FromArgb(32, 32, 32);
            ControlBack = Color.FromArgb(43, 43, 43);
            Fore = Color.FromArgb(240, 240, 240);
            GrayText = Color.FromArgb(160, 160, 160);
            Border = Color.FromArgb(58, 58, 58);
            Accent = Color.FromArgb(92, 166, 255);
            NavHover = Color.FromArgb(45, 45, 45);
            NavSelected = Color.FromArgb(48, 54, 66);
        }
        else
        {
            // Палітра «Параметрів» Windows 11 (а не системний сіро-бежевий Control)
            Back = Color.FromArgb(243, 243, 243);
            ControlBack = Color.FromArgb(251, 251, 251);
            Fore = Color.FromArgb(27, 27, 27);
            GrayText = Color.FromArgb(96, 96, 96);
            Border = Color.FromArgb(229, 229, 229);
            Accent = Color.FromArgb(0, 87, 183);
            NavHover = Color.FromArgb(234, 234, 234);
            NavSelected = Color.FromArgb(228, 233, 242);
        }
    }

    private static bool SystemIsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int i && i == 0;
        }
        catch { return false; }
    }

    /// <summary>Застосувати до вікна й усіх його елементів керування (рекурсивно).</summary>
    public static void Apply(Form f)
    {
        f.BackColor = Back;
        f.ForeColor = Fore;
        ApplyRecursive(f.Controls, Back);
        if (f.IsHandleCreated) SetTitleBarDark(f.Handle, Dark);
        else f.HandleCreated += (_, _) => SetTitleBarDark(f.Handle, Dark);
    }

    /// <param name="surface">Тло, на якому лежать елементи: сторінка (Back) або картка (ControlBack).</param>
    private static void ApplyRecursive(Control.ControlCollection controls, Color surface)
    {
        foreach (Control c in controls)
        {
            switch (c)
            {
                case TextBox or ListBox or ListView or ComboBox:
                    c.BackColor = Dark ? Color.FromArgb(55, 55, 55) : Color.White; c.ForeColor = Fore;
                    // Об'ємна рамка Fixed3D у темній темі світиться білим — там тонка
                    if (c is TextBox tb) tb.BorderStyle = Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                    if (c is ListBox lb) lb.BorderStyle = Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                    if (c is ListView lv) { lv.BorderStyle = Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D; DarkHeader(lv); }
                    if (c is ComboBox cb) cb.FlatStyle = Dark ? FlatStyle.Flat : FlatStyle.Standard;
                    NativeTheme(c, c is ComboBox ? "CFD" : "Explorer");
                    break;
                case Button btn:
                    // Пласкі кнопки з тонкою рамкою, як у Windows 11 (системні 3D-сірі в темній темі виглядають чужорідно)
                    btn.FlatStyle = FlatStyle.Flat;
                    btn.FlatAppearance.BorderColor = Dark ? Color.FromArgb(75, 75, 75) : Color.FromArgb(208, 208, 208);
                    btn.FlatAppearance.MouseOverBackColor = Dark ? Color.FromArgb(60, 60, 60) : Color.FromArgb(240, 240, 240);
                    btn.FlatAppearance.MouseDownBackColor = Dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(230, 230, 230);
                    btn.BackColor = Dark ? Color.FromArgb(50, 50, 50) : Color.White; btn.ForeColor = Fore;
                    btn.Cursor = Cursors.Hand;
                    break;
                case LinkLabel link:
                    link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = Accent;
                    link.ForeColor = link.Tag as string == "hint" ? GrayText : Fore;
                    break;
                case Label lbl:
                    lbl.ForeColor = lbl.ForeColor == SystemColors.GrayText || lbl.Tag as string == "hint" ? GrayText : Fore;
                    break;
                case TabControl or TabPage or Panel or FlowLayoutPanel or GroupBox:
                    c.BackColor = surface; c.ForeColor = Fore;
                    if (c is ScrollableControl { AutoScroll: true }) NativeTheme(c, "Explorer"); // смуга прокрутки
                    break;
                default:
                    c.ForeColor = Fore;
                    break;
            }
            if (c.HasChildren) ApplyRecursive(c.Controls, c is Card ? ControlBack : surface);
        }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    /// <summary>
    /// Системна тема елемента: «DarkMode_Explorer» робить темними смуги прокрутки (Windows 10 1809+),
    /// «DarkMode_CFD» — випадний список. У світлій темі — звичайна «Explorer».
    /// </summary>
    private static void NativeTheme(Control c, string name)
    {
        void Set() { try { SetWindowTheme(c.Handle, Dark ? "DarkMode_" + name : name == "CFD" ? null : "Explorer", null); } catch { } }
        if (c.IsHandleCreated) Set(); else c.HandleCreated += (_, _) => Set();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListView, object> _hooked = new();

    /// <summary>
    /// Заголовок таблиці (ListView) сам не темніє: малюємо його самі, а останню колонку розтягуємо
    /// до правого краю, щоб не лишалося білої смуги без колонки.
    /// </summary>
    private static void DarkHeader(ListView lv)
    {
        void Stretch()
        {
            if (lv.Columns.Count == 0) return;
            int used = 0;
            for (int i = 0; i < lv.Columns.Count - 1; i++) used += lv.Columns[i].Width;
            lv.Columns[lv.Columns.Count - 1].Width = Math.Max(60, lv.ClientSize.Width - used);
        }
        if (_hooked.TryGetValue(lv, out _)) { lv.Invalidate(); Stretch(); return; }
        _hooked.Add(lv, new object());
        lv.OwnerDraw = true;
        lv.DrawItem += (_, e) => e.DrawDefault = true;
        lv.DrawSubItem += (_, e) => e.DrawDefault = true;
        lv.DrawColumnHeader += (_, e) =>
        {
            using (var b = new SolidBrush(Dark ? Color.FromArgb(50, 50, 50) : Color.FromArgb(245, 245, 245)))
                e.Graphics.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(Border))
            {
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 5);
            }
            var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", lv.Font, r, Fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        lv.Resize += (_, _) => Stretch();
        lv.HandleCreated += (_, _) => Stretch();
        Stretch();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>
    /// Рамка вікна: темний режим (Windows 10 1809+), а на Windows 11 ще й заголовок кольору тла вікна —
    /// він зливається з вмістом, як у сучасних застосунках; заокруглені кути.
    /// </summary>
    public static void SetTitleBarDark(IntPtr hwnd, bool dark)
    {
        int v = dark ? 1 : 0;
        try
        {
            if (DwmSetWindowAttribute(hwnd, 20, ref v, sizeof(int)) != 0) // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(hwnd, 19, ref v, sizeof(int)); // старіші білди Windows 10
            int round = 2;                                     // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
            int caption = ColorRef(Back), text = ColorRef(Fore), border = ColorRef(Border);
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));    // DWMWA_TEXT_COLOR
            DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));  // DWMWA_BORDER_COLOR
        }
        catch { }
    }

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    /// <summary>Кольори контекстного меню трею.</summary>
    public static ToolStripRenderer MenuRenderer() => new ToolStripProfessionalRenderer(new MenuColors());

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => ControlBack;
        public override Color ImageMarginGradientBegin => ControlBack;
        public override Color ImageMarginGradientMiddle => ControlBack;
        public override Color ImageMarginGradientEnd => ControlBack;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Accent;
        public override Color MenuItemSelected => Dark ? Color.FromArgb(60, 60, 60) : Color.FromArgb(229, 241, 251);
        public override Color MenuItemSelectedGradientBegin => MenuItemSelected;
        public override Color MenuItemSelectedGradientEnd => MenuItemSelected;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
    }
}
