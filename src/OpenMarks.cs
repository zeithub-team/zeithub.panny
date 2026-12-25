using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Panny;

/// <summary>How open programs are marked. Classic is the pair of settings from before: a lit plate and a dot or a bar.</summary>
public enum OpenLook { Classic, Bar, ColorBar, Beam, Plate, Glass, Ring, Halo, Neon, Corners, Tab, Badge, Focus, None }
/// <summary>Auto: what suits the look, the colour of the program for a halo and green for the rest.</summary>
public enum OpenPaint { Auto, Panel, Icon, Own }

/// <summary>Draws the mark of one open program; the dock and the samples in the settings share it.</summary>
public sealed class OpenMarks
{
    public OpenLook Look;
    public Edge Edge;
    /// <summary>The panel at rest: marks at the edge of the screen hang on it.</summary>
    public Rect Body;
    /// <summary>Panel corners the marks must not stick out of; negative: nothing to keep to.</summary>
    public double Corner = -1;
    public double Pad, Spacing, Px = 1, Power = 1;
    /// <summary>A light panel wants dark neutral lines.</summary>
    public bool Light, Round;

    /// <summary>One program: its icon, how open (0..1) and how active (0..1) it is.</summary>
    public readonly record struct One(Rect Icon, Color Color, double On, double Lit, int Windows);

    public static readonly Color Green = Color.FromRgb(0x00, 0xF5, 0xA0), DarkGreen = Color.FromRgb(0x00, 0x9A, 0x6A);

    bool Vertical => Edge is Edge.Left or Edge.Right;
    Color Neutral => Light ? Color.FromRgb(0x20, 0x24, 0x2C) : Colors.White;

    static SolidColorBrush Br(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    Color A(Color c, double a) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(a * Power, 0, 1)), c.R, c.G, c.B);
    static double Mix(double a, double b, double t) => a + (b - a) * t;
    static Color Mix(Color a, Color b, double t) => Color.FromArgb((byte)Mix(a.A, b.A, t), (byte)Mix(a.R, b.R, t), (byte)Mix(a.G, b.G, t), (byte)Mix(a.B, b.B, t));
    static Rect Grow(Rect r, double by) { r.Inflate(by, by); return r; }

    /// <summary>How far a mark may reach around the icon: neither into the neighbour nor out of the panel.</summary>
    double Margin(Rect icon) => Math.Max(1.5, Math.Min(Math.Min(Pad * 0.6, Spacing / 2 - 0.5), icon.Width * 0.14));
    double Radius(Rect icon, double m) => Round ? icon.Width / 2 + m : icon.Width * 0.25 + m;

    Rect Snap(Rect r) => new(new Point(Math.Round(r.Left * Px) / Px, Math.Round(r.Top * Px) / Px), new Point(Math.Round(r.Right * Px) / Px, Math.Round(r.Bottom * Px) / Px));

    /// <summary>A strip along the screen edge, centred on the icon: from and to are depths into the panel.</summary>
    Rect Strip(Rect icon, double length, double from, double to)
    {
        double x = icon.X + icon.Width / 2 - length / 2, y = icon.Y + icon.Height / 2 - length / 2;
        return Edge switch
        {
            Edge.Bottom => new(x, Body.Bottom - to, length, to - from),
            Edge.Top => new(x, Body.Top + from, length, to - from),
            Edge.Left => new(Body.Left + from, y, to - from, length),
            _ => new(Body.Right - to, y, to - from, length)
        };
    }

    /// <summary>From the screen edge to the far side of the icon.</summary>
    double Far(Rect icon) => Edge switch { Edge.Bottom => Body.Bottom - icon.Top, Edge.Top => icon.Bottom - Body.Top, Edge.Left => icon.Right - Body.Left, _ => Body.Right - icon.Left };

    /// <summary>Keep to the rounded corners at the screen edge; the far side stays free for grown icons.</summary>
    bool PushCorner(DrawingContext dc)
    {
        if (Corner < 0) return false;
        const double more = 400;
        var r = Edge switch
        {
            Edge.Bottom => new Rect(Body.X, Body.Y - more, Body.Width, Body.Height + more),
            Edge.Top => new Rect(Body.X, Body.Y, Body.Width, Body.Height + more),
            Edge.Left => new Rect(Body.X, Body.Y, Body.Width + more, Body.Height),
            _ => new Rect(Body.X - more, Body.Y, Body.Width + more, Body.Height)
        };
        double c = Math.Min(Corner, Math.Min(Body.Width, Body.Height) / 2);
        dc.PushClip(new RectangleGeometry(r, c, c));
        return true;
    }

    /// <summary>Everything behind the icons.</summary>
    public void Under(DrawingContext dc, One o)
    {
        if (o.On <= 0 || o.Icon.IsEmpty || o.Icon.Width < 6) return;
        var c = o.Color;
        double m = Margin(o.Icon), lit = o.Lit;
        dc.PushOpacity(o.On);
        switch (Look)
        {
            case OpenLook.Beam when lit > 0:
            {
                bool clip = PushCorner(dc);
                var r = Snap(Strip(o.Icon, o.Icon.Width + 2 * m, 0, Far(o.Icon) + m));
                var b = new LinearGradientBrush(A(c, 0.72 * lit), A(c, 0), 0);
                (b.StartPoint, b.EndPoint) = Edge switch { Edge.Bottom => (new Point(0, 1), new Point(0, 0)), Edge.Top => (new Point(0, 0), new Point(0, 1)), Edge.Left => (new Point(0, 0), new Point(1, 0)), _ => (new Point(1, 0), new Point(0, 0)) };
                double q = Math.Min(Radius(o.Icon, m), r.Width / 2);
                dc.DrawRoundedRectangle(b, null, r, q, q);
                if (clip) dc.Pop();
                break;
            }
            case OpenLook.Plate:
            {
                double q = Radius(o.Icon, m);
                dc.DrawRoundedRectangle(Br(Mix(A(Neutral, 0.13), A(c, 1), lit)), null, Snap(Grow(o.Icon, m)), q, q);
                break;
            }
            case OpenLook.Glass:
            {
                double q = Radius(o.Icon, m), t = 1 / Px;
                var r = Snap(Grow(o.Icon, m));
                if (Light && c.R + c.G + c.B > 700)
                {
                    // white glass on a white panel: it is the edge and the shade under it that show
                    dc.DrawRoundedRectangle(Br(A(Neutral, Mix(0.05, 0.16, lit))), null, new Rect(r.X, r.Y + 1, r.Width, r.Height), q, q);
                    dc.DrawRoundedRectangle(new LinearGradientBrush(A(c, Mix(0.5, 1, lit)), A(c, Mix(0.2, 0.7, lit)), 90), new Pen(Br(A(Neutral, Mix(0.14, 0.42, lit))), t), Grow(r, -t / 2), q, q);
                    break;
                }
                var b = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
                b.GradientStops.Add(new(A(c, Mix(0.12, 0.55, lit)), 0));
                b.GradientStops.Add(new(A(c, Mix(0.06, 0.26, lit)), 0.5));
                b.GradientStops.Add(new(A(c, Mix(0.04, 0.16, lit)), 1));
                dc.DrawRoundedRectangle(b, new Pen(new LinearGradientBrush(A(c, Mix(0.35, 0.95, lit)), A(c, Mix(0.12, 0.35, lit)), 90), t), Grow(r, -t / 2), q, q);
                break;
            }
            case OpenLook.Ring:
            {
                double t = Mix(1.2, Math.Clamp(o.Icon.Width * 0.055, 2, 4), lit), g = m - t / 2;
                dc.DrawRoundedRectangle(null, new Pen(Br(Mix(A(Neutral, 0.42), A(c, 1), lit)), t), Grow(o.Icon, g), Radius(o.Icon, g), Radius(o.Icon, g));
                break;
            }
            case OpenLook.Halo:
                Soft(dc, o.Icon, c, Mix(0.36, 0.8, lit), Mix(0.2, 0.36, lit) * o.Icon.Width);
                break;
            case OpenLook.Neon:
            {
                double g = m - 1.2, q = Radius(o.Icon, g);
                var r = Grow(o.Icon, g);
                // the light around the tube, then the tube with a hot core
                for (int i = 6; i > 0 && lit > 0; i--) dc.DrawRoundedRectangle(null, new Pen(Br(A(c, 0.10 * lit)), 1.6 + i * o.Icon.Width * 0.042), r, q, q);
                dc.DrawRoundedRectangle(null, new Pen(Br(A(c, Mix(0.5, 1, lit))), Mix(1.2, 3, lit)), r, q, q);
                if (lit > 0) dc.DrawRoundedRectangle(null, new Pen(Br(A(Mix(c, Colors.White, 0.8), lit)), 1.3), r, q, q);
                break;
            }
            case OpenLook.Corners:
            {
                double t = Mix(1.4, 2.6, lit), g = Math.Max(m - t / 2, 1), k = Math.Min(o.Icon.Width * 0.16, 9);
                var r = Grow(o.Icon, g);
                double arm = r.Width * Mix(0.22, 0.28, lit), l = Math.Max(0, arm - k);
                var pen = new Pen(Br(Mix(A(Neutral, 0.5), A(c, 1), lit)), t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                var f = new StreamGeometry();
                using (var x = f.Open())
                    foreach (var (px, py, sx, sy) in new[] { (r.Left, r.Top, 1, 1), (r.Right, r.Top, -1, 1), (r.Right, r.Bottom, -1, -1), (r.Left, r.Bottom, 1, -1) })
                    {
                        x.BeginFigure(new(px, py + sy * (k + l)), false, false);
                        x.LineTo(new(px, py + sy * k), true, true);
                        x.ArcTo(new(px + sx * k, py), new(k, k), 0, false, sx * sy > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, true);
                        x.LineTo(new(px + sx * (k + l), py), true, true);
                    }
                f.Freeze();
                dc.DrawGeometry(null, pen, f);
                break;
            }
            case OpenLook.Tab when lit > 0:
            {
                bool clip = PushCorner(dc);
                dc.PushOpacity(lit);
                dc.DrawGeometry(Br(A(c, 1)), null, TabShape(o.Icon, m));
                dc.Pop();
                if (clip) dc.Pop();
                break;
            }
        }
        dc.Pop();
    }

    /// <summary>Marks at the screen edge and in the corner of the icon.</summary>
    public void Over(DrawingContext dc, One o)
    {
        if (o.On <= 0 || o.Icon.IsEmpty || o.Icon.Width < 6) return;
        dc.PushOpacity(o.On);
        switch (Look)
        {
            case OpenLook.Bar or OpenLook.Beam or OpenLook.Tab: Bars(dc, o, 0.55, Look != OpenLook.Tab); break;
            case OpenLook.ColorBar: Bars(dc, o, 0.75, true); break;
            case OpenLook.Focus when o.Lit > 0:
            {
                double t = Math.Clamp(Pad * 0.3, 2, 3.5);
                dc.DrawRoundedRectangle(Br(A(o.Color, o.Lit)), null, Snap(Strip(o.Icon, o.Icon.Width * 0.42 * o.Lit, 1.5, 1.5 + t)), t / 2, t / 2);
                break;
            }
            case OpenLook.Badge: Corner_(dc, o); break;
        }
        dc.Pop();
    }

    /// <summary>One short dash per window, flowing into a single long line on the active program.</summary>
    void Bars(DrawingContext dc, One o, double wide, bool line)
    {
        double t = Math.Clamp(Pad * 0.34, 2.5, 4.5), from = (Pad - t) / 2, w = o.Icon.Width;
        int n = Math.Clamp(o.Windows, 1, 4);
        double one = Math.Max(t, w * 0.13), gap = Math.Max(2, w * 0.06), all = n * one + (n - 1) * gap;
        if (o.Lit < 1)
            for (int i = 0; i < n; i++)
            {
                var s = Strip(o.Icon, one, from, from + t);
                double at = (i * (one + gap) + one / 2 - all / 2) * (1 - o.Lit * 0.5);
                if (Vertical) s.Y += at; else s.X += at;
                dc.DrawRoundedRectangle(Br(A(o.Color, 0.72 * (1 - o.Lit))), Edging(1 - o.Lit), Snap(s), t / 2, t / 2);
            }
        if (o.Lit > 0 && line) dc.DrawRoundedRectangle(Br(A(o.Color, o.Lit)), Edging(o.Lit), Snap(Strip(o.Icon, Mix(all, w * wide, o.Lit), from, from + t)), t / 2, t / 2);
    }

    /// <summary>Without a panel behind it a mark needs a dark edge to be seen on any wallpaper.</summary>
    public bool Bare;
    Pen? Edging(double a) => Bare ? new Pen(Br(Color.FromArgb((byte)(70 * a), 0, 0, 0)), 1 / Px) : null;

    /// <summary>Fused with the edge of the panel: rounded at the far side, flowing out at the near one.</summary>
    Geometry TabShape(Rect icon, double m)
    {
        double len = icon.Width + 2 * m, far = Far(icon) + m, q = Math.Min(Radius(icon, m), len / 2), f = Math.Max(4, Math.Min(Spacing + 2, Pad));
        double mid = Vertical ? icon.Y + icon.Height / 2 : icon.X + icon.Width / 2, a = mid - len / 2, b = mid + len / 2;
        Point P(double along, double deep) => Edge switch
        {
            Edge.Bottom => new(along, Body.Bottom - deep),
            Edge.Top => new(along, Body.Top + deep),
            Edge.Left => new(Body.Left + deep, along),
            _ => new(Body.Right - deep, along)
        };
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(P(a - f, 0), true, true);
            x.QuadraticBezierTo(P(a, 0), P(a, f), true, true);
            x.LineTo(P(a, far - q), true, true);
            x.BezierTo(P(a, far - q * 0.45), P(a + q * 0.45, far), P(a + q, far), true, true);
            x.LineTo(P(b - q, far), true, true);
            x.BezierTo(P(b - q * 0.45, far), P(b, far - q * 0.45), P(b, far - q), true, true);
            x.LineTo(P(b, f), true, true);
            x.QuadraticBezierTo(P(b, 0), P(b + f, 0), true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>Light around the icon: many faint layers instead of a blur, which would cost a bitmap per frame.</summary>
    void Soft(DrawingContext dc, Rect icon, Color c, double strength, double spread)
    {
        const int n = 12;
        double sum = 0;
        for (int i = 0; i < n; i++) sum += Fall(i);
        for (int i = n - 1; i >= 0; i--)
        {
            double g = spread * ((i + 1.0) / n) - 1;
            // each layer adds its share, so what is left at the outer rim is next to nothing
            dc.DrawRoundedRectangle(Br(A(c, 1 - Math.Pow(1 - Math.Min(strength, 0.97), Fall(i) / sum))), null, Grow(icon, g), Radius(icon, Math.Max(0, g)), Radius(icon, Math.Max(0, g)));
        }
        static double Fall(int i) => Math.Sin(Math.PI * Math.Pow((i + 0.7) / (n + 0.7), 0.75));
    }

    void Corner_(DrawingContext dc, One o)
    {
        double w = o.Icon.Width, d = w * Mix(0.24, 0.32, o.Lit);
        var grey = Light ? Color.FromRgb(0x6C, 0x75, 0x85) : Color.FromRgb(0xA3, 0xAC, 0xBB);
        var c = Mix(grey, o.Color, o.Lit);
        var rim = new Pen(Br(Light ? Colors.White : Color.FromRgb(0x14, 0x17, 0x1D)), Math.Max(1.5, w * 0.045));
        var at = new Point(o.Icon.Right - w * 0.1, o.Icon.Bottom - w * 0.1);
        if (o.Windows < 2) { dc.DrawEllipse(Br(A(c, 1)), rim, at, d / 2, d / 2); return; }
        d = w * 0.36;
        bool dark = (c.R * 299 + c.G * 587 + c.B * 114) / 1000 > 140;
        var t = new FormattedText(o.Windows > 9 ? "9+" : o.Windows.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), d * 0.72, dark ? Br(Color.FromRgb(0x10, 0x14, 0x1C)) : Brushes.White, Px);
        double wide = Math.Max(d, t.Width + d * 0.5);
        var r = new Rect(at.X + d * 0.5 - wide, at.Y - d / 2, wide, d);
        dc.DrawRoundedRectangle(Br(A(c, 1)), rim, r, d / 2, d / 2);
        dc.DrawText(t, new Point(r.X + (wide - t.Width) / 2, r.Y + (d - t.Height) / 2));
    }

    // ---- colour ----

    public static Color Parse(string s, Color or)
    {
        try { return s.Trim() is { Length: > 0 } x && ColorConverter.ConvertFromString(x.StartsWith('#') ? x : "#" + x) is Color c ? Color.FromRgb(c.R, c.G, c.B) : or; }
        catch (FormatException) { return or; }
    }

    public static Color Pick(Config c, bool light, Color panel, Func<Color?> icon)
    {
        var paint = c.OpenLook == OpenLook.ColorBar ? OpenPaint.Icon : c.OpenPaint != OpenPaint.Auto ? c.OpenPaint : c.OpenLook == OpenLook.Halo ? OpenPaint.Icon : c.OpenLook is OpenLook.Glass or OpenLook.Focus ? OpenPaint.Panel : OpenPaint.Auto;
        var green = light ? DarkGreen : Green;
        return paint switch
        {
            OpenPaint.Icon => icon() is { } i ? Readable(i, light) : Solid(panel),
            OpenPaint.Panel => c.OpenLook == OpenLook.Glass && c.OpenPaint == OpenPaint.Auto ? Colors.White : Solid(panel),
            OpenPaint.Own => Parse(c.OpenColor, green),
            _ => green
        };
    }

    static Color Solid(Color c) => Color.FromRgb(c.R, c.G, c.B);

    /// <summary>A nearly black logo would not be seen on a dark panel, nor a pale one on a light panel.</summary>
    static Color Readable(Color c, bool light)
    {
        double y = (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) / 255;
        if (!light && y < 0.45) return Mix(c, Colors.White, (0.45 - y) / (1 - y));
        if (light && y > 0.5) return Mix(c, Colors.Black, 1 - 0.5 / y);
        return c;
    }

    /// <summary>The colour people would name when asked about this icon; null for a grey one.</summary>
    public static Color? Main(BitmapSource s)
    {
        BitmapSource b = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0);
        if (s.PixelWidth > 48) b = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform(48.0 / s.PixelWidth, 48.0 / s.PixelHeight)), PixelFormats.Bgra32, null, 0);
        int w = b.PixelWidth, h = b.PixelHeight;
        var p = new byte[w * h * 4];
        b.CopyPixels(p, w * 4, 0);
        // hues in 12 bins; the heaviest one wins
        var sum = new double[12, 4];
        double seen = 0;
        for (int i = 0; i < p.Length; i += 4)
        {
            double B = p[i] / 255.0, G = p[i + 1] / 255.0, R = p[i + 2] / 255.0, a = p[i + 3] / 255.0;
            seen += a;
            double hi = Math.Max(R, Math.Max(G, B)), lo = Math.Min(R, Math.Min(G, B)), d = hi - lo;
            if (a < 0.5 || d < 0.12) continue;
            double hue = hi == R ? ((G - B) / d + 6) % 6 : hi == G ? (B - R) / d + 2 : (R - G) / d + 4, k = a * d * d;
            int n = (int)Math.Round(hue * 2) % 12;
            sum[n, 0] += R * k; sum[n, 1] += G * k; sum[n, 2] += B * k; sum[n, 3] += k;
        }
        int best = 0;
        for (int i = 1; i < 12; i++) if (sum[i, 3] > sum[best, 3]) best = i;
        double all = sum[best, 3];
        if (seen == 0 || all / seen < 0.004) return null;
        byte V(int j) => (byte)Math.Round(255 * sum[best, j] / all);
        return Color.FromRgb(V(0), V(1), V(2));
    }

    /// <summary>Names for the settings.</summary>
    public static (OpenLook look, string name)[] All =>
    [
        (OpenLook.Classic, Loc.T("Обычный", "Classic")), (OpenLook.Bar, Loc.T("Чёрточка", "Dash")), (OpenLook.ColorBar, Loc.T("Цветная черта", "Colour dash")), (OpenLook.Beam, Loc.T("Луч от края", "Beam")),
        (OpenLook.Plate, Loc.T("Плашка", "Plate")), (OpenLook.Glass, Loc.T("Стекло", "Glass")), (OpenLook.Ring, Loc.T("Кольцо", "Ring")), (OpenLook.Halo, Loc.T("Ореол", "Halo")),
        (OpenLook.Neon, Loc.T("Неон", "Neon")), (OpenLook.Corners, Loc.T("Уголки", "Corners")), (OpenLook.Tab, Loc.T("Вкладка", "Tab")), (OpenLook.Badge, Loc.T("Значок", "Badge")),
        (OpenLook.Focus, Loc.T("Фокус", "Focus")), (OpenLook.None, Loc.T("Не отмечать", "No mark"))
    ];
}

/// <summary>
/// A living sample: the user's own panel in small with a real dock view inside. The first program is closed, the active one keeps changing.
/// </summary>
sealed class OpenPreview : FrameworkElement
{
    static readonly IconSet[] Pictures = [.. new[] { ("#F2B43C", 0), ("#2F7BEA", 1), ("#E0603F", 2) }.Select(x => Draw(x.Item1, x.Item2))];
    readonly DockView _v;
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(1.7) };
    int _on = 2;

    public OpenPreview(Config c, OpenLook look, double icon = 20)
    {
        var small = c.Sample(look, icon);
        _v = new DockView { Cfg = small, Style_ = DockStyle.Load(c.Style, Edge.Bottom, c.Light) };
        _v.Style_.Shadow = false;
        for (int i = 0; i < 3; i++)
            _v.Slots.Add(new Slot(new DockItem { Name = "", Path = "sample" }) { Icon = Pictures[i], Windows = i == 0 ? [] : [.. Enumerable.Range(0, i == 1 ? 2 : 1).Select(_ => new AppWindow(i, "", null, null))] });
        _v.Foreground = 2;
        AddVisualChild(_v);
        IsHitTestVisible = false;
        _t.Tick += (_, _) => { _on = 3 - _on; _v.Foreground = _on; _v.Wake(); };
        Loaded += (_, _) => { _v.Wake(); if (SystemParameters.ClientAreaAnimation && look != OpenLook.None) _t.Start(); };
        Unloaded += (_, _) => _t.Stop();
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int i) => _v;
    protected override Size MeasureOverride(Size s) { _v.Measure(s); return new(0, 0); }
    protected override Size ArrangeOverride(Size s)
    {
        _v.Arrange(new Rect(-40, 0, s.Width + 80, s.Height)); // a dock keeps room at its ends, a sample need not
        _v.Step(1000);
        _v.InvalidateVisual(); // it was drawn before it knew where things are
        return s;
    }

    static IconSet Draw(string color, int kind)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)), null, new Rect(0, 0, 192, 192), 46, 46);
            var pen = new Pen(Brushes.White, 17) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (kind == 0) dc.DrawGeometry(Brushes.White, null, Geometry.Parse("M44,62 L82,62 L96,76 L148,76 L148,134 L44,134 Z"));
            else if (kind == 1) { dc.DrawEllipse(null, pen, new Point(96, 96), 44, 44); dc.DrawEllipse(Brushes.White, null, new Point(96, 96), 15, 15); }
            else for (int i = 0; i < 4; i++) { double a = i * Math.PI / 4, x = 48 * Math.Cos(a), y = 48 * Math.Sin(a); dc.DrawLine(pen, new Point(96 - x, 96 - y), new Point(96 + x, 96 + y)); }
        }
        var b = new RenderTargetBitmap(192, 192, 96, 96, PixelFormats.Pbgra32);
        b.Render(v); b.Freeze();
        return new IconSet(b, false);
    }
}
