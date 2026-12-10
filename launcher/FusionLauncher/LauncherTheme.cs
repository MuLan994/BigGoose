using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace FusionLauncher;

internal static class LauncherTheme
{
    internal static readonly Color Canvas = Color.FromArgb(15, 21, 34);
    internal static readonly Color Sidebar = Color.FromArgb(21, 31, 49);
    internal static readonly Color Surface = Color.FromArgb(33, 46, 68);
    internal static readonly Color SurfaceHover = Color.FromArgb(44, 61, 89);
    internal static readonly Color Field = Color.FromArgb(46, 64, 93);
    internal static readonly Color Accent = Color.FromArgb(94, 165, 255);
    internal static readonly Color AccentDeep = Color.FromArgb(72, 140, 238);
    internal static readonly Color Mint = Color.FromArgb(105, 232, 197);
    internal static readonly Color Gold = Color.FromArgb(255, 196, 92);
    internal static readonly Color Text = Color.FromArgb(246, 249, 254);
    internal static readonly Color Muted = Color.FromArgb(188, 204, 224);
    internal static readonly Color Border = Color.FromArgb(60, 82, 114);

    internal static GraphicsPath Round(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var r = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (r <= 0) { path.AddRectangle(bounds); return path; }
        path.AddArc(bounds.Left, bounds.Top, r, r, 180, 90);
        path.AddArc(bounds.Right - r, bounds.Top, r, r, 270, 90);
        path.AddArc(bounds.Right - r, bounds.Bottom - r, r, r, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - r, r, r, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class SoftPanel : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int CornerRadius { get; set; } = 13;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool DrawBorder { get; set; } = true;

    internal SoftPanel()
    {
        DoubleBuffered = true;
        BackColor = LauncherTheme.Surface;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width < 2 || Height < 2) return;
        using var path = LauncherTheme.Round(new Rectangle(0, 0, Width, Height), CornerRadius);
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Keep the card background a FLAT colour. A gradient here looks fine on its own,
        // but transparent child Labels make Windows repaint their patch through this
        // method with a shifted origin, so the gradient restart shows as a mismatched
        // rectangle behind the title ("sticker" artifact). Flat colour has no origin
        // dependence, so repaints blend seamlessly.
        base.OnPaintBackground(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 2 || Height < 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = LauncherTheme.Round(new Rectangle(0, 0, Width - 1, Height - 1), CornerRadius);
        if (!DrawBorder) return;
        using var pen = new Pen(LauncherTheme.Border);
        e.Graphics.DrawPath(pen, path);
    }
}

internal sealed class HeroPanel : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Eyebrow { get; set; } = "BIGGOOSE  /  CONTROL CENTER";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Heading { get; set; } = "";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Subtitle { get; set; } = "";

    internal HeroPanel()
    {
        DoubleBuffered = true;
        BackColor = LauncherTheme.Sidebar;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width < 2 || Height < 2) return;
        using var path = LauncherTheme.Round(new Rectangle(0, 0, Width, Height), 15);
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var bounds = ClientRectangle;
        if (bounds.Width == 0 || bounds.Height == 0) return;
        using var background = new LinearGradientBrush(bounds,
            Color.FromArgb(28, 47, 72), Color.FromArgb(19, 31, 49), LinearGradientMode.Horizontal);
        e.Graphics.FillRectangle(background, bounds);
        // Soft radial glow (fades to fully transparent) instead of hard-edged filled
        // ellipses, which read as pasted-on circles.
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        DrawGlow(e.Graphics, bounds.Right - 130, bounds.Top + 6, 300, 240, 46,
            Color.FromArgb(96, 171, 255));
        DrawGlow(e.Graphics, bounds.Right - 60, bounds.Top + 96, 170, 170, 30,
            Color.FromArgb(111, 226, 198));
    }

    private static void DrawGlow(Graphics g, int x, int y, int w, int h, int alpha, Color color)
    {
        var rect = new Rectangle(x, y, w, h);
        using var path = new GraphicsPath();
        path.AddEllipse(rect);
        using var brush = new PathGradientBrush(path);
        brush.CenterPoint = new PointF(x + w / 2f, y + h / 2f);
        brush.CenterColor = Color.FromArgb(alpha, color);
        brush.SurroundColors = new[] { Color.FromArgb(0, color) };
        g.FillPath(brush, path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var eyebrowFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        using var headingFont = new Font("Microsoft YaHei UI", 22f, FontStyle.Bold);
        using var subtitleFont = new Font("Microsoft YaHei UI", 10.5f);
        using var accentBar = new SolidBrush(LauncherTheme.Mint);
        e.Graphics.FillRectangle(accentBar, 0, 18, 4, 52);
        TextRenderer.DrawText(e.Graphics, Eyebrow, eyebrowFont, new Rectangle(24, 10, Width - 45, 22),
            LauncherTheme.Mint, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(e.Graphics, Heading, headingFont, new Rectangle(26, 36, Width - 45, 41),
            LauncherTheme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(e.Graphics, Subtitle, subtitleFont, new Rectangle(26, 82, Width - 45, 23),
            LauncherTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

internal sealed class SoftButton : Button
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool IsNavigation { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool IsSelected { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool IsPrimary { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Glyph { get; set; } = "";
    private bool hovered;
    private bool pressed;

    internal SoftButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        // A custom-painted Button does not get the native background pass.
        // Clear the pixels outside its rounded shape with the actual parent colour.
        e.Graphics.Clear(Parent?.BackColor ?? LauncherTheme.Sidebar);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        var fill = IsPrimary ? Color.FromArgb(36, 91, 112) :
            IsNavigation ? (IsSelected ? Color.FromArgb(35, 55, 75) : hovered ? LauncherTheme.Surface : LauncherTheme.Sidebar) :
            hovered ? LauncherTheme.SurfaceHover : LauncherTheme.Surface;
        if (!Enabled) fill = LauncherTheme.Surface;
        using var path = LauncherTheme.Round(bounds, IsNavigation ? 9 : 11);
        using (var brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, path);
        if (pressed) { using var shade = new SolidBrush(Color.FromArgb(28, 0, 0, 0)); e.Graphics.FillPath(shade, path); }
        if (IsNavigation && IsSelected)
        {
            using var marker = new SolidBrush(LauncherTheme.Mint);
            e.Graphics.FillRectangle(marker, 0, 12, 3, Math.Max(8, Height - 24));
        }
        using var border = new Pen(IsPrimary ? LauncherTheme.Mint : LauncherTheme.Border);
        if (!IsNavigation) e.Graphics.DrawPath(border, path);
        var textColor = Enabled ? LauncherTheme.Text : LauncherTheme.Muted;
        var flags = TextFormatFlags.VerticalCenter |
            (IsNavigation ? TextFormatFlags.Left | TextFormatFlags.WordBreak :
                TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
        var textBounds = Rectangle.Inflate(bounds, -13, -5);
        if (IsNavigation && Glyph.Length > 0)
        {
            TextRenderer.DrawText(e.Graphics, Glyph, Font, new Rectangle(17, 0, 24, Height),
                IsSelected ? LauncherTheme.Mint : LauncherTheme.Muted, TextFormatFlags.VerticalCenter);
            textBounds.X = 47;
            textBounds.Width = Math.Max(1, Width - 56);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, textColor, flags);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -5, -5), textColor, fill);
    }
}

internal sealed class BrandMark : Control
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string TitleText { get; set; } = "BigGoose";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string SubText { get; set; } = "FUSION CONTROL";

    internal BrandMark()
    {
        DoubleBuffered = true;
        // Use the parent's solid sidebar colour instead of Color.Transparent:
        // setting a transparent BackColor before SupportsTransparentBackColor is
        // active throws "Control does not support transparent background colors".
        // The parent (navigation) is already painted in Sidebar, so this is visually identical.
        BackColor = LauncherTheme.Sidebar;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var logo = new Rectangle(0, 3, 34, 34);
        using var path = LauncherTheme.Round(logo, 10);
        using var gradient = new LinearGradientBrush(logo, LauncherTheme.Accent,
            LauncherTheme.Mint, LinearGradientMode.ForwardDiagonal);
        e.Graphics.FillPath(gradient, path);
        using var markFont = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);
        TextRenderer.DrawText(e.Graphics, "B", markFont, logo, LauncherTheme.Canvas,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        using var titleFont = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);
        using var subFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        TextRenderer.DrawText(e.Graphics, TitleText, titleFont, new Rectangle(44, 1, Width - 44, 28),
            LauncherTheme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(e.Graphics, SubText, subFont, new Rectangle(45, 30, Width - 45, 18),
            LauncherTheme.Mint, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
    }
}
