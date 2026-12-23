namespace Replayflow;

/// <summary>Error message in the look of the window, for problems the window itself cannot show.</summary>
internal sealed class ErrorDialog : Form
{
    private const int TextWidth = 420;

    private ErrorDialog(string title, string text)
    {
        Text = "Replayflow";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        TopMost = true;
        BackColor = DarkMenuRenderer.Line; // Shines through the padding as a border of one pixel.
        Padding = new Padding(1);
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var close = new PlainButton
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(31, 107, 57),
            ForeColor = DarkMenuRenderer.Text,
            Size = new Size(88, 32),
            Anchor = AnchorStyles.Right,
        };
        close.FlatAppearance.BorderSize = 0;

        var layout = new TableLayoutPanel
        {
            BackColor = DarkMenuRenderer.Surface,
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            Padding = new Padding(20, 18, 20, 18),
        };
        layout.Controls.Add(CreateLabel(title, DarkMenuRenderer.Text, new Font("Segoe UI", 12, FontStyle.Bold)));
        layout.Controls.Add(CreateLabel(text, Color.FromArgb(185, 186, 187), Font));
        layout.Controls.Add(close);
        Controls.Add(layout);
        AcceptButton = CancelButton = close;
    }

    public static void Show(string title, string text)
    {
        using var dialog = new ErrorDialog(title, text);
        dialog.ShowDialog();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.RoundCorners(Handle);
    }

    /// <summary>Button without the dotted focus frame of WinForms.</summary>
    private sealed class PlainButton : Button
    {
        protected override bool ShowFocusCues => false;

        public override void NotifyDefault(bool value) => base.NotifyDefault(false);
    }

    private static Label CreateLabel(string text, Color color, Font font) => new()
    {
        Text = text,
        ForeColor = color,
        Font = font,
        AutoSize = true,
        MaximumSize = new Size(TextWidth, 0),
        Margin = new Padding(0, 0, 0, 14),
        UseMnemonic = false,
    };
}
