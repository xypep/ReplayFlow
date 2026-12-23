using System.Drawing.Drawing2D;

namespace Replayflow;

/// <summary>Draws the tray menu in the look of the window.</summary>
internal sealed class DarkMenuRenderer : ToolStripRenderer
{
    public static readonly Color Surface = Color.FromArgb(26, 26, 27);
    public static readonly Color Hover = Color.FromArgb(52, 52, 55);
    public static readonly Color Line = Color.FromArgb(58, 58, 60);
    public static readonly Color Text = Color.FromArgb(237, 238, 238);
    public static readonly Color TextDim = Color.FromArgb(139, 140, 142);
    public static readonly Color Accent = Color.FromArgb(31, 166, 74);

    /// <summary>Applies the look to a menu; its submenus need a call of their own.</summary>
    public static void Apply(ToolStripDropDownMenu menu)
    {
        menu.Renderer = new DarkMenuRenderer();
        menu.BackColor = Surface;
        menu.ShowImageMargin = false;
        menu.Font = new Font("Segoe UI", 9.5f);
        menu.Padding = new Padding(4, 6, 4, 6);
        foreach (ToolStripItem item in menu.Items) AddSpacing(item);
        menu.ItemAdded += (_, e) => AddSpacing(e.Item!);
        menu.HandleCreated += (_, _) => NativeMethods.RoundCorners(menu.Handle);
    }

    private static void AddSpacing(ToolStripItem item)
    {
        if (item is ToolStripMenuItem) item.Padding = new Padding(0, 4, 0, 4);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Surface);

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Line);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Hover);
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(new Rectangle(2, 0, e.Item.Width - 5, e.Item.Height - 1), new Size(8, 8));
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // Shortcuts are drawn by the same method as the text of their item.
        bool isShortcut = e.Text != e.Item.Text;
        var area = new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height);
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, area,
            e.Item.Enabled && !isShortcut ? Text : TextDim, e.TextFormat | TextFormatFlags.VerticalCenter);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = TextDim;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Line);
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }
}
