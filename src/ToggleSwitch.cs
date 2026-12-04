using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UaSwitch;

/// <summary>
/// Перемикач-«пігулка» в стилі Windows 11 замість звичайного чекбокса.
/// Успадковує CheckBox — уся логіка (Checked, CheckedChanged, клік, клавіатура) лишається без змін,
/// змінюється лише малювання.
/// </summary>
internal sealed class ToggleSwitch : CheckBox
{
    private const int TrackW = 36, TrackH = 18;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        AutoSize = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaintBackground(PaintEventArgs pevent) { /* фон малюється в OnPaint кольором батьківського елемента */ }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? BackColor);

        int y = Math.Max(0, (Height - TrackH) / 2);
        var track = new Rectangle(1, y, TrackW, TrackH);
        Color trackColor = Checked ? Theme.Accent : Theme.Dark ? Color.FromArgb(95, 95, 95) : Color.FromArgb(165, 165, 165);
        if (!Enabled) trackColor = Color.FromArgb(120, trackColor);
        using (var path = RoundRect(track, TrackH / 2))
        using (var b = new SolidBrush(trackColor))
            g.FillPath(b, path);

        int thumbD = TrackH - 4;
        int thumbX = Checked ? track.Right - thumbD - 2 : track.Left + 2;
        using (var tb = new SolidBrush(Color.White))
            g.FillEllipse(tb, thumbX, y + 2, thumbD, thumbD);

        if (!string.IsNullOrEmpty(Text))
        {
            Color textColor = Enabled ? Theme.Fore : Theme.GrayText;
            var textRect = new Rectangle(TrackW + 10, 0, Math.Max(0, Width - TrackW - 10), Height);
            TextRenderer.DrawText(g, Text, Font, textRect, textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    public override Size GetPreferredSize(Size proposed)
    {
        var textSize = string.IsNullOrEmpty(Text) ? Size.Empty : TextRenderer.MeasureText(Text, Font);
        int w = TrackW + 10 + textSize.Width + 4;
        int h = Math.Max(TrackH + 4, textSize.Height + 2);
        return new Size(w, h);
    }

    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    private static GraphicsPath RoundRect(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 90, 180);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        p.CloseFigure();
        return p;
    }
}
