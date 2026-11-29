using System.Drawing.Drawing2D;
using HIDMaestro;

namespace XboxControllerEmu;

internal sealed class ControllerView : Control
{
    private const float CanvasWidth = 420, CanvasHeight = 260;
    private static readonly PointF DpadCenter = new(167, 157);
    private static readonly Color Accent = Color.FromArgb(137, 232, 174);
    private readonly Action<PadControl> select;
    private readonly ToolTip hints;
    private readonly Font buttonFont = new("Segoe UI", 10, FontStyle.Bold);
    private readonly Font shoulderFont = new("Segoe UI", 8, FontStyle.Bold);
    private Bitmap? shellLayer;
    private PadState state;
    private PadControl? capture;
    private PadControl? hover;

    private static readonly (PadControl Control, RectangleF Bounds)[] Targets =
    [
        (PadControl.LT, new(67, 12, 68, 39)),
        (PadControl.RT, new(285, 12, 68, 39)),
        (PadControl.LB, new(46, 39, 99, 29)),
        (PadControl.RB, new(275, 39, 99, 29)),
        (PadControl.Xbox, new(193, 53, 34, 34)),
        (PadControl.View, new(169, 97, 22, 22)),
        (PadControl.Menu, new(229, 97, 22, 22)),
        (PadControl.Share, new(200, 124, 20, 20)),
        (PadControl.LS, new(82, 81, 59, 59)),
        (PadControl.RS, new(226, 143, 59, 59)),
        (PadControl.Y, new(294, 77, 25, 25)),
        (PadControl.B, new(319, 102, 25, 25)),
        (PadControl.X, new(269, 102, 25, 25)),
        (PadControl.A, new(294, 127, 25, 25))
    ];

    private static readonly PadControl[] DpadDirections =
        [PadControl.DpadUp, PadControl.DpadRight, PadControl.DpadDown, PadControl.DpadLeft];

    public ControllerView(Action<PadControl> select, ToolTip hints)
    {
        this.select = select;
        this.hints = hints;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "Схема Xbox Series X|S";
    }

    public void UpdateState(PadState value, PadControl? selected)
    {
        if (value == state && selected == capture)
            return;
        state = value;
        capture = selected;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var (offset, scale) = Viewport();
        g.TranslateTransform(offset.X, offset.Y);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        using var ground = new GraphicsPath();
        ground.AddEllipse(26, 209, 368, 47);
        using var shadow = new PathGradientBrush(ground)
        {
            CenterColor = Color.FromArgb(170, 2, 4, 7),
            SurroundColors = [Color.Transparent]
        };
        g.FillPath(shadow, ground);

        DrawShoulder(g, PadControl.LT, BoundsFor(PadControl.LT));
        DrawShoulder(g, PadControl.RT, BoundsFor(PadControl.RT));
        DrawShellLayer(g, scale);
        DrawShoulder(g, PadControl.LB, BoundsFor(PadControl.LB));
        DrawShoulder(g, PadControl.RB, BoundsFor(PadControl.RB));
        DrawDpad(g);

        foreach (var (control, bounds) in Targets.AsSpan(4))
        {
            if (control is PadControl.LS or PadControl.RS)
                DrawStick(g, control, bounds);
            else
                DrawButton(g, control, bounds);
        }
    }

    private static RectangleF BoundsFor(PadControl control) => Targets.First(item => item.Control == control).Bounds;

    private void DrawShellLayer(Graphics g, float scale)
    {
        int width = (int)Math.Ceiling(CanvasWidth * Math.Max(1, scale));
        int height = (int)Math.Ceiling(CanvasHeight * Math.Max(1, scale));
        if (shellLayer is null || shellLayer.Width != width || shellLayer.Height != height)
        {
            shellLayer?.Dispose();
            shellLayer = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var layer = Graphics.FromImage(shellLayer);
            layer.SmoothingMode = SmoothingMode.AntiAlias;
            layer.ScaleTransform(width / CanvasWidth, height / CanvasHeight);
            DrawShell(layer);
        }
        g.DrawImage(shellLayer, new RectangleF(0, 0, CanvasWidth, CanvasHeight));
    }

    private static void DrawShell(Graphics g)
    {
        using var shell = new GraphicsPath();
        shell.StartFigure();
        shell.AddBezier(130, 42, 102, 36, 78, 42, 60, 62);
        shell.AddBezier(60, 62, 34, 84, 21, 134, 17, 184);
        shell.AddBezier(17, 184, 12, 227, 26, 251, 51, 245);
        shell.AddBezier(51, 245, 80, 238, 94, 215, 113, 207);
        shell.AddBezier(113, 207, 123, 202, 134, 203, 149, 204);
        shell.AddBezier(149, 204, 178, 206, 242, 206, 271, 204);
        shell.AddBezier(271, 204, 286, 203, 297, 202, 307, 207);
        shell.AddBezier(307, 207, 326, 215, 340, 238, 369, 245);
        shell.AddBezier(369, 245, 394, 251, 408, 227, 403, 184);
        shell.AddBezier(403, 184, 399, 134, 386, 84, 360, 62);
        shell.AddBezier(360, 62, 342, 42, 318, 36, 290, 42);
        shell.AddBezier(290, 42, 257, 49, 163, 49, 130, 42);
        shell.CloseFigure();

        using var under = new SolidBrush(Color.FromArgb(210, 7, 10, 15));
        g.TranslateTransform(0, 3);
        g.FillPath(under, shell);
        g.TranslateTransform(0, -3);

        using var matte = new LinearGradientBrush(new RectangleF(0, 38, 420, 211),
            Color.FromArgb(94, 105, 121), Color.FromArgb(18, 23, 32), LinearGradientMode.Vertical)
        {
            InterpolationColors = new ColorBlend
            {
                Positions = [0, 0.27f, 0.66f, 1],
                Colors =
                [
                    Color.FromArgb(94, 105, 121), Color.FromArgb(68, 78, 93),
                    Color.FromArgb(39, 46, 59), Color.FromArgb(24, 31, 42)
                ]
            }
        };
        g.FillPath(matte, shell);

        var saved = g.Save();
        g.SetClip(shell);
        using var lightShape = new GraphicsPath();
        lightShape.AddEllipse(39, 27, 342, 186);
        using var light = new PathGradientBrush(lightShape)
        {
            CenterPoint = new PointF(210, 76),
            CenterColor = Color.FromArgb(64, 170, 189, 215),
            SurroundColors = [Color.Transparent]
        };
        g.FillPath(light, lightShape);
        DrawGrip(g, right: false);
        DrawGrip(g, right: true);
        using var topRim = new Pen(Color.FromArgb(112, 163, 179, 199), 1);
        g.DrawBezier(topRim, 75, 65, 115, 33, 147, 55, 210, 53);
        g.DrawBezier(topRim, 210, 53, 273, 55, 305, 33, 345, 65);
        g.Restore(saved);
        using var edge = new Pen(Color.FromArgb(100, 134, 152, 177), 1);
        g.DrawPath(edge, shell);
    }

    private static void DrawGrip(Graphics g, bool right)
    {
        var saved = g.Save();
        if (right)
        {
            g.TranslateTransform(CanvasWidth, 0);
            g.ScaleTransform(-1, 1);
        }
        using var panel = new GraphicsPath();
        panel.AddBezier(43, 94, 61, 117, 61, 157, 51, 184);
        panel.AddBezier(51, 184, 48, 198, 78, 206, 108, 207);
        panel.AddBezier(108, 207, 80, 240, 55, 256, 17, 250);
        panel.AddLine(17, 250, 5, 160);
        panel.CloseFigure();
        using var rubber = new LinearGradientBrush(new RectangleF(5, 92, 108, 161),
            Color.FromArgb(32, 24, 30, 40), Color.FromArgb(186, 14, 19, 27), LinearGradientMode.Vertical);
        g.FillPath(rubber, panel);
        g.SetClip(panel, CombineMode.Intersect);
        using var grain = new SolidBrush(Color.FromArgb(54, 125, 142, 163));
        for (var y = 106; y < 250; y += 4)
        {
            for (var x = 12 + (y % 8) / 2; x < 109; x += 4)
                g.FillEllipse(grain, x, y, 1.1f, 1.1f);
        }
        using var seam = new Pen(Color.FromArgb(87, 127, 146, 171), 1);
        g.DrawBezier(seam, 43, 94, 61, 117, 61, 157, 51, 184);
        g.DrawBezier(seam, 51, 184, 48, 198, 78, 206, 108, 207);
        g.Restore(saved);
    }

    private void DrawShoulder(Graphics g, PadControl control, RectangleF bounds)
    {
        bool trigger = control is PadControl.LT or PadControl.RT;
        float level = control switch { PadControl.LT => state.LT, PadControl.RT => state.RT, _ => IsActive(control) ? 1 : 0 };
        bool highlighted = IsHighlighted(control) || level > 0;
        float x = bounds.X, y = bounds.Y, w = bounds.Width, h = bounds.Height;
        using var shape = ShoulderShape(bounds);

        var saved = g.Save();
        if (control is PadControl.RT or PadControl.RB)
        {
            g.TranslateTransform(x * 2 + w, 0);
            g.ScaleTransform(-1, 1);
        }
        using var molded = new LinearGradientBrush(bounds,
            highlighted ? Color.FromArgb(60, 117, 93) : Color.FromArgb(60, 71, 88),
            Color.FromArgb(10, 15, 22), LinearGradientMode.Vertical);
        using var edge = new Pen(highlighted ? Accent : Color.FromArgb(100, 119, 145), 0.9f);
        g.FillPath(molded, shape);
        g.DrawPath(edge, shape);
        using var bevel = new Pen(Color.FromArgb(122, 163, 181, 208), 0.85f);
        g.DrawBezier(bevel, x + 7, y + 13, x + w * 0.25f, y + 2, x + w * 0.74f, y + 2, x + w - 9, y + 9);
        g.Restore(saved);

        if (level > 0)
        {
            using var meter = new Pen(Accent, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float left = x + w * 0.23f, length = w * 0.54f;
            float start = control is PadControl.RT or PadControl.RB ? left + length * (1 - level) : left;
            float meterY = y + h - (trigger ? 17 : 5);
            g.DrawLine(meter, start, meterY, start + length * level, meterY);
        }

        var labelBounds = new RectangleF(x, y + (trigger ? 0 : 1), w, trigger ? h - 12 : h - 4);
        DrawLabel(g, control.ToString(), labelBounds, shoulderFont, highlighted ? Accent : Color.FromArgb(209, 219, 234));
    }

    private static GraphicsPath ShoulderShape(RectangleF bounds)
    {
        float x = bounds.X, y = bounds.Y, w = bounds.Width, h = bounds.Height;
        var shape = new GraphicsPath();
        shape.AddBezier(x, y + h - 5, x, y + 10, x + w * 0.19f, y + 2, x + w * 0.41f, y + 2);
        shape.AddBezier(x + w * 0.41f, y + 2, x + w * 0.66f, y - 1, x + w - 2, y + 3, x + w, y + 13);
        shape.AddBezier(x + w, y + 13, x + w - 1, y + h - 3, x + w - 7, y + h, x + w - 15, y + h);
        shape.AddBezier(x + w - 15, y + h, x + w * 0.55f, y + h - 5, x + 9, y + h + 2, x, y + h - 5);
        shape.CloseFigure();
        return shape;
    }

    private void DrawStick(Graphics g, PadControl control, RectangleF bounds)
    {
        bool highlighted = IsHighlighted(control) || IsActive(control);
        var (horizontal, vertical) = control == PadControl.LS ? (state.LX, state.LY) : (state.RX, state.RY);
        PointF home = Center(bounds);
        PointF position = new(home.X + (horizontal - 0.5f) * 22, home.Y + (vertical - 0.5f) * 22);
        using var well = new LinearGradientBrush(bounds, Color.FromArgb(11, 16, 23), Color.FromArgb(66, 77, 94), 90f);
        using var rim = new Pen(highlighted ? Accent : Color.FromArgb(120, 139, 163), highlighted ? 1.5f : 0.9f);
        g.FillEllipse(well, bounds);
        g.DrawEllipse(rim, bounds);
        using var socket = new SolidBrush(Color.FromArgb(13, 19, 28));
        g.FillEllipse(socket, Around(home, 25));

        var cap = Around(position, IsActive(control) ? 20 : 21);
        using var castShadow = new SolidBrush(Color.FromArgb(178, 4, 8, 13));
        var shadow = cap;
        shadow.Offset(1, 2);
        g.FillEllipse(castShadow, shadow);
        using var rubber = new LinearGradientBrush(cap,
            highlighted ? Color.FromArgb(88, 140, 115) : Color.FromArgb(105, 119, 138),
            Color.FromArgb(27, 34, 44), 110f);
        g.FillEllipse(rubber, cap);
        using var knurl = new SolidBrush(Color.FromArgb(174, 156, 173, 197));
        for (var index = 0; index < 34; index++)
        {
            float angle = MathF.Tau * index / 34;
            float radius = cap.Width / 2 - 2.1f;
            g.FillEllipse(knurl, position.X + MathF.Cos(angle) * radius - 0.6f,
                position.Y + MathF.Sin(angle) * radius - 0.6f, 1.2f, 1.2f);
        }
        var bowl = Around(position, cap.Width / 2 - 4.3f);
        using var concave = new LinearGradientBrush(bowl, Color.FromArgb(26, 34, 46), Color.FromArgb(76, 88, 107), 95f);
        using var bowlRim = new Pen(Color.FromArgb(122, 142, 166), 0.7f);
        g.FillEllipse(concave, bowl);
        g.DrawEllipse(bowlRim, bowl);
        g.DrawArc(rim, cap, 203, 137);
    }

    private void DrawDpad(Graphics g)
    {
        var well = Around(DpadCenter, 30);
        using var recess = new LinearGradientBrush(well, Color.FromArgb(11, 16, 24), Color.FromArgb(70, 82, 101), 90f);
        using var edge = new Pen(Color.FromArgb(90, 115, 139), 0.8f);
        g.FillEllipse(recess, well);
        g.DrawEllipse(edge, well);

        using var facetEdge = new Pen(Color.FromArgb(151, 16, 21, 29), 0.8f);
        for (var index = 0; index < DpadDirections.Length; index++)
        {
            var control = DpadDirections[index];
            bool highlighted = IsHighlighted(control) || IsActive(control);
            var saved = g.Save();
            g.TranslateTransform(DpadCenter.X, DpadCenter.Y);
            g.RotateTransform(90 * index);
            PointF[] quadrant = [new(-17.5f, -17.5f), new(-10, -25), new(10, -25), new(17.5f, -17.5f), new(0, 0)];
            using var baseFacet = new LinearGradientBrush(new RectangleF(-25, -25, 50, 25),
                highlighted ? Color.FromArgb(90, 174, 131) : Color.FromArgb(78, 91, 111),
                highlighted ? Color.FromArgb(38, 83, 69) : Color.FromArgb(27, 35, 47),
                LinearGradientMode.Vertical);
            g.FillPolygon(baseFacet, quadrant);
            g.DrawPolygon(facetEdge, quadrant);
            using var top = new LinearGradientBrush(new RectangleF(-10, -24, 20, 14),
                highlighted ? Accent : Color.FromArgb(105, 121, 145),
                highlighted ? Color.FromArgb(66, 141, 107) : Color.FromArgb(54, 63, 80), LinearGradientMode.Vertical);
            g.FillPolygon(top, [new PointF(-9, -24), new PointF(9, -24), new PointF(9, -11), new PointF(-9, -11)]);
            using var glyph = new Pen(highlighted ? Color.FromArgb(12, 43, 30) : Color.FromArgb(191, 205, 227), 1.1f);
            g.DrawLines(glyph, [new PointF(-3, -16), new PointF(0, -19), new PointF(3, -16)]);
            g.Restore(saved);
        }
        using var center = new SolidBrush(Color.FromArgb(42, 52, 68));
        g.FillPolygon(center,
        [
            new PointF(DpadCenter.X, DpadCenter.Y - 6), new PointF(DpadCenter.X + 6, DpadCenter.Y),
            new PointF(DpadCenter.X, DpadCenter.Y + 6), new PointF(DpadCenter.X - 6, DpadCenter.Y)
        ]);
    }

    private void DrawButton(Graphics g, PadControl control, RectangleF bounds)
    {
        bool pressed = IsActive(control);
        bool highlighted = pressed || IsHighlighted(control);
        PointF center = Center(bounds);
        var well = Around(center, bounds.Width / 2 + 2.2f);
        using var recess = new SolidBrush(Color.FromArgb(15, 20, 28));
        g.FillEllipse(recess, well);

        var face = Around(new PointF(center.X, center.Y + (pressed ? 0.8f : 0)), bounds.Width / 2 - (pressed ? 1 : 0));
        using var plastic = new LinearGradientBrush(face,
            highlighted ? Color.FromArgb(61, 112, 95) : Color.FromArgb(67, 79, 97),
            Color.FromArgb(14, 20, 29), 97f);
        using var edge = new Pen(highlighted ? Accent : Color.FromArgb(109, 128, 154), highlighted ? 1.25f : 0.8f);
        g.FillEllipse(plastic, face);
        g.DrawEllipse(edge, face);
        using var shine = new Pen(Color.FromArgb(93, 171, 193, 224), 0.85f);
        g.DrawArc(shine, RectangleF.Inflate(face, -2, -2), 207, 125);

        var ink = control switch
        {
            PadControl.A => Color.FromArgb(158, 234, 162), PadControl.B => Color.FromArgb(255, 145, 142),
            PadControl.X => Color.FromArgb(147, 199, 252), PadControl.Y => Color.FromArgb(250, 214, 128),
            _ => highlighted || control == PadControl.Xbox ? Accent : Color.FromArgb(217, 227, 241)
        };
        switch (control)
        {
            case PadControl.Xbox:
                using (var logo = new Pen(ink, 2.05f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawBezier(logo, center.X - 8, center.Y + 6, center.X - 7, center.Y + 2,
                        center.X + 3, center.Y - 7, center.X + 8, center.Y - 5);
                    g.DrawBezier(logo, center.X + 8, center.Y + 6, center.X + 7, center.Y + 2,
                        center.X - 3, center.Y - 7, center.X - 8, center.Y - 5);
                }
                break;
            case PadControl.View or PadControl.Menu or PadControl.Share:
                DrawUtilityGlyph(g, control, center, ink);
                break;
            default:
                DrawLabel(g, control.ToString(), face, buttonFont, ink);
                break;
        }
    }

    private static void DrawUtilityGlyph(Graphics g, PadControl control, PointF center, Color ink)
    {
        using var pen = new Pen(ink, 1);
        float x = center.X, y = center.Y;
        if (control == PadControl.View)
        {
            g.DrawLines(pen, [new PointF(x - 5, y + 1), new PointF(x - 5, y - 4), new PointF(x + 1, y - 4)]);
            g.DrawRectangle(pen, x - 2, y - 2, 6, 5);
        }
        else if (control == PadControl.Menu)
        {
            for (int offset = -3; offset <= 3; offset += 3)
                g.DrawLine(pen, x - 4, y + offset, x + 4, y + offset);
        }
        else
        {
            g.DrawLines(pen, [new PointF(x - 3, y - 1), new PointF(x, y - 4), new PointF(x + 3, y - 1)]);
            g.DrawLine(pen, x, y - 4, x, y + 2);
            g.DrawLine(pen, x - 4, y + 4, x + 4, y + 4);
        }
    }

    private static void DrawLabel(Graphics g, string text, RectangleF bounds, Font font, Color color)
    {
        using var ink = new SolidBrush(color);
        using var alignment = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, ink, bounds, alignment);
    }

    private bool IsHighlighted(PadControl control) => hover == control || capture == control;

    private bool IsActive(PadControl control)
    {
        var button = Binding.All[(int)control].Button;
        return button != HMButton.None ? (state.Buttons & button) != 0 : control switch
        {
            PadControl.DpadUp => state.Hat is HMHat.North or HMHat.NorthEast or HMHat.NorthWest,
            PadControl.DpadRight => state.Hat is HMHat.East or HMHat.NorthEast or HMHat.SouthEast,
            PadControl.DpadDown => state.Hat is HMHat.South or HMHat.SouthEast or HMHat.SouthWest,
            PadControl.DpadLeft => state.Hat is HMHat.West or HMHat.NorthWest or HMHat.SouthWest,
            _ => false
        };
    }

    private static PointF Center(RectangleF bounds) => new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
    private static RectangleF Around(PointF center, float radius) => new(center.X - radius, center.Y - radius, radius * 2, radius * 2);

    private (PointF Offset, float Scale) Viewport()
    {
        float scale = Math.Max(0.01f, Math.Min(Width / CanvasWidth, Height / CanvasHeight));
        return (new((Width - CanvasWidth * scale) / 2, (Height - CanvasHeight * scale) / 2), scale);
    }

    private PadControl? FindTarget(Point pixel)
    {
        var (offset, scale) = Viewport();
        PointF point = new((pixel.X - offset.X) / scale, (pixel.Y - offset.Y) / scale);
        // Front shoulder buttons are drawn over the triggers.
        for (int index = Targets.Length - 1; index >= 0; index--)
        {
            var (control, bounds) = Targets[index];
            if (!bounds.Contains(point))
                continue;
            if (index < 4)
            {
                using var shape = ShoulderShape(bounds);
                float xPosition = control is PadControl.RT or PadControl.RB ? bounds.Left + bounds.Right - point.X : point.X;
                if (shape.IsVisible(xPosition, point.Y))
                    return control;
                continue;
            }
            var center = Center(bounds);
            float x = point.X - center.X, y = point.Y - center.Y;
            if (x * x + y * y <= bounds.Width * bounds.Width / 4)
                return control;
        }

        float dx = point.X - DpadCenter.X, dy = point.Y - DpadCenter.Y;
        if (dx * dx + dy * dy <= 30 * 30)
            return Math.Abs(dx) > Math.Abs(dy)
                ? dx > 0 ? PadControl.DpadRight : PadControl.DpadLeft
                : dy > 0 ? PadControl.DpadDown : PadControl.DpadUp;
        return null;
    }

    public bool IsOverTarget(Point screenPoint) => FindTarget(PointToClient(screenPoint)) is not null;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var target = FindTarget(e.Location);
        if (target == hover)
            return;
        hover = target;
        Cursor = target is null ? Cursors.Default : Cursors.Hand;
        hints.SetToolTip(this, target is { } control ? Binding.All[(int)control].Name : "");
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hover is null)
            return;
        hover = null;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && FindTarget(e.Location) is { } control)
            select(control);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            buttonFont.Dispose();
            shoulderFont.Dispose();
            shellLayer?.Dispose();
        }
        base.Dispose(disposing);
    }
}
