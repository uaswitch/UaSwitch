using System.Drawing;

namespace UaSwitch;

/// <summary>
/// Заміна MessageBox.Show: нативний MessageBox не вміє в темну тему (заголовок і тло
/// завжди світлі, незалежно від теми програми), тож для власних повідомлень малюємо
/// просте вікно самі — і застосовуємо до нього Theme.Apply, як і до налаштувань.
/// </summary>
internal static class Dialogs
{
    public static void Info(string text, string title) => Show(text, title, MessageBoxIcon.Information);
    public static void Error(string text, string title) => Show(text, title, MessageBoxIcon.Error);

    private static void Show(string text, string title, MessageBoxIcon icon)
    {
        using var f = new Form
        {
            Text = title,
            Font = new Font("Segoe UI", 9f),
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            TopMost = true,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16),
        };
        try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var body = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true };
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(420, 0),
            Margin = new Padding(0, 0, 0, 16),
        };
        body.Controls.Add(label);

        var outer = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill };
        outer.Controls.Add(body);

        var ok = new Button { Text = "OK", Size = new Size(96, 30), DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right };
        var btnRow = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, WrapContents = false, AutoSize = true, Dock = DockStyle.Right };
        btnRow.Controls.Add(ok);
        outer.Controls.Add(btnRow);

        f.Controls.Add(outer);
        f.AcceptButton = ok;
        f.CancelButton = ok;

        Theme.SetMode(Settings.Load().Theme);
        Theme.Apply(f);

        f.ShowDialog();
    }
}
