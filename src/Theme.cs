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
    public static Color Border { get; private set; } = Color.FromArgb(200, 200, 200);
    public static readonly Color Accent = Color.FromArgb(0, 120, 215);

    public static void SetMode(string mode)
    {
        Dark = mode == "dark" || (mode != "light" && SystemIsDark());
        if (Dark)
        {
            Back = Color.FromArgb(32, 32, 32);
            ControlBack = Color.FromArgb(45, 45, 45);
            Fore = Color.FromArgb(240, 240, 240);
            GrayText = Color.FromArgb(155, 155, 155);
            Border = Color.FromArgb(75, 75, 75);
        }
        else
        {
            Back = SystemColors.Control;
            ControlBack = Color.White;
            Fore = Color.Black;
            GrayText = SystemColors.GrayText;
            Border = Color.FromArgb(200, 200, 200);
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
        ApplyRecursive(f.Controls);
        if (f.IsHandleCreated) SetTitleBarDark(f.Handle, Dark);
        else f.HandleCreated += (_, _) => SetTitleBarDark(f.Handle, Dark);
    }

    private static void ApplyRecursive(Control.ControlCollection controls)
    {
        foreach (Control c in controls)
        {
            switch (c)
            {
                case TextBox or ListBox or ListView or ComboBox:
                    c.BackColor = ControlBack; c.ForeColor = Fore;
                    break;
                case Button:
                    c.BackColor = ControlBack; c.ForeColor = Fore;
                    break;
                case Label lbl:
                    lbl.ForeColor = lbl.ForeColor == SystemColors.GrayText || lbl.Tag as string == "hint" ? GrayText : Fore;
                    break;
                case TabControl or TabPage or Panel or FlowLayoutPanel or GroupBox:
                    c.BackColor = Back; c.ForeColor = Fore;
                    break;
                default:
                    c.ForeColor = Fore;
                    break;
            }
            if (c.HasChildren) ApplyRecursive(c.Controls);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Темне тло заголовка вікна (Windows 10 1809+ / 11).</summary>
    public static void SetTitleBarDark(IntPtr hwnd, bool dark)
    {
        int v = dark ? 1 : 0;
        try
        {
            if (DwmSetWindowAttribute(hwnd, 20, ref v, sizeof(int)) != 0) // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(hwnd, 19, ref v, sizeof(int)); // старіші білди Windows 10
        }
        catch { }
    }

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
