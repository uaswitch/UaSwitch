using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace UaSwitch;

/// <summary>TabControl без смуги вкладок і рамки: сторінками керує бічне меню NavBar.</summary>
internal sealed class NavTabControl : TabControl
{
    private const int TCM_ADJUSTRECT = 0x1328;

    public NavTabControl()
    {
        // Запасний варіант (і для Mono): вкладки нульової висоти
        Appearance = TabAppearance.FlatButtons;
        ItemSize = new Size(0, 1);
        SizeMode = TabSizeMode.Fixed;
    }

    protected override void WndProc(ref Message m)
    {
        // Windows: сторінка займає весь контрол — ні вкладок, ні системної рамки (яка не темніє)
        if (m.Msg == TCM_ADJUSTRECT && !DesignMode) { m.Result = (IntPtr)1; return; }
        base.WndProc(ref m);
    }
}

/// <summary>
/// Бічне меню в дусі «Параметрів» Windows 11: іконка + назва, м'яке підсвічування,
/// у вибраного пункту — жовта смужка (синьо-жовтий акцент UaSwitch).
/// </summary>
internal sealed class NavBar : Control
{
    private readonly List<(string Glyph, string Text)> _items = new();
    private int _selected, _hover = -1;
    private const int ItemH = 38, Top0 = 64;
    private static Font? _iconFont;
    private static bool _iconTried;

    public event Action<int>? SelectedChanged;

    public NavBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public void Add(string glyph, string text) { _items.Add((glyph, text)); Invalidate(); }

    public int Selected
    {
        get => _selected;
        set { if (value < 0 || value >= _items.Count || value == _selected) return; _selected = value; Invalidate(); SelectedChanged?.Invoke(value); }
    }

    /// <summary>Segoe Fluent Icons (Windows 11) або Segoe MDL2 Assets (Windows 10) — ті самі коди символів.</summary>
    private static Font? IconFont()
    {
        if (_iconTried) return _iconFont;
        _iconTried = true;
        foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            try { _iconFont = new Font(new FontFamily(name), 11f); break; } catch { }
        }
        return _iconFont;
    }

    private Rectangle ItemRect(int i) => new(8, Top0 + i * (ItemH + 2), Width - 16, ItemH);

    private int HitTest(Point p)
    {
        for (int i = 0; i < _items.Count; i++) if (ItemRect(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) { int h = HitTest(e.Location); if (h != _hover) { _hover = h; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (FindForm() is { } f) f.Deactivate += (_, _) => { _hover = -1; Invalidate(); };
    }
    protected override void OnMouseDown(MouseEventArgs e) { int h = HitTest(e.Location); if (h >= 0) Selected = h; Focus(); base.OnMouseDown(e); }

    protected override bool IsInputKey(Keys k) => k is Keys.Up or Keys.Down || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down) Selected = Math.Min(_items.Count - 1, _selected + 1);
        else if (e.KeyCode == Keys.Up) Selected = Math.Max(0, _selected - 1);
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // Шапка: значок UA/EN + назва
        using (var logo = TrayApp.DrawIconPreview("UA", "text"))
            g.DrawImage(logo, 18, 20, 24, 24);
        using (var head = new Font(Font.FontFamily, 11f, FontStyle.Bold))
            TextRenderer.DrawText(g, "UaSwitch", head, new Rectangle(50, 18, Width - 56, 28), Theme.Fore, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);

        var icon = IconFont();
        // Підсвітка «під мишею» лише якщо миша справді тут (MouseLeave не приходить, коли вікно перекрили)
        int hover = _hover >= 0 && ClientRectangle.Contains(PointToClient(Cursor.Position)) ? _hover : -1;
        for (int i = 0; i < _items.Count; i++)
        {
            var r = ItemRect(i);
            bool sel = i == _selected;
            if (sel || i == hover)
            {
                using var path = Round(r, 6);
                using var b = new SolidBrush(sel ? Theme.NavSelected : Theme.NavHover);
                g.FillPath(b, path);
            }
            if (sel)
            {
                using var pill = Round(new Rectangle(r.X, r.Y + 11, 3, r.Height - 22), 1);
                using var pb = new SolidBrush(Theme.Indicator);
                g.FillPath(pb, pill);
            }
            if (sel && Focused && ShowFocusCues) // рамка фокусу — лише для клавіатури, не після кліку
            {
                using var pen = new Pen(Theme.Fore) { DashStyle = DashStyle.Dot };
                g.DrawRectangle(pen, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
            }
            int textX = r.X + 14;
            if (icon != null)
            {
                TextRenderer.DrawText(g, _items[i].Glyph, icon, new Rectangle(r.X + 12, r.Y, 24, r.Height), sel ? Theme.Accent : Theme.Fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                textX = r.X + 44;
            }
            TextRenderer.DrawText(g, _items[i].Text, Font, new Rectangle(textX, r.Y, r.Right - textX - 4, r.Height), Theme.Fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    private static GraphicsPath Round(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        int d = Math.Max(1, rad * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
