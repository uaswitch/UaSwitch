using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UaSwitch;

/// <summary>
/// Панель-«картка» із заокругленими кутами — такою Windows 11 Settings групує розділи
/// (світліша картка на дещо темнішому тлі сторінки). Фон під округленими кутами — це
/// звичайний BackColor панелі (Theme.Back, застосовує Theme.Apply), а сама картка
/// малюється зверху кольором Theme.ControlBack.
/// </summary>
internal sealed class Card : Panel
{
    public Card()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 2 || Height < 2) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = RoundRect(r, 10);
        using (var b = new SolidBrush(Theme.ControlBack))
            g.FillPath(b, path);
        using var pen = new Pen(Theme.Border);
        g.DrawPath(pen, path);
    }

    private static GraphicsPath RoundRect(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
