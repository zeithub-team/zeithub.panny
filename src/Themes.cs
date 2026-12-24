using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Panny;

/// <summary>An image cut into nine parts: corners keep their size, sides stretch.</summary>
public sealed class NineSlice
{
    readonly ImageSource?[] _p = new ImageSource?[9];
    readonly Thickness _m;

    public NineSlice(BitmapSource b, Thickness m)
    {
        int w = b.PixelWidth, h = b.PixelHeight;
        int l = (int)Math.Clamp(m.Left, 0, w), r = (int)Math.Clamp(m.Right, 0, w - l), t = (int)Math.Clamp(m.Top, 0, h), bt = (int)Math.Clamp(m.Bottom, 0, h - t);
        _m = new Thickness(l, t, r, bt);
        int[] xs = [0, l, w - r, w], ys = [0, t, h - bt, h];
        for (int i = 0; i < 9; i++)
        {
            int x = xs[i % 3], y = ys[i / 3], cw = xs[i % 3 + 1] - x, ch = ys[i / 3 + 1] - y;
            if (cw <= 0 || ch <= 0) continue;
            var c = new CroppedBitmap(b, new Int32Rect(x, y, cw, ch));
            c.Freeze();
            _p[i] = c;
        }
    }

    /// <param name="px">Device pixels per unit: the parts are snapped to whole pixels, otherwise seams show.</param>
    public void Draw(DrawingContext dc, Rect r, double px)
    {
        double Snap(double v) => Math.Round(v * px) / px;
        // a dock smaller than the corners: shrink them instead of overlapping
        double k = Math.Min(1, Math.Min(r.Width / Math.Max(1, _m.Left + _m.Right), r.Height / Math.Max(1, _m.Top + _m.Bottom)));
        double[] xs = [Snap(r.Left), Snap(r.Left + _m.Left * k), Snap(r.Right - _m.Right * k), Snap(r.Right)];
        double[] ys = [Snap(r.Top), Snap(r.Top + _m.Top * k), Snap(r.Bottom - _m.Bottom * k), Snap(r.Bottom)];
        for (int i = 0; i < 9; i++)
        {
            double w = xs[i % 3 + 1] - xs[i % 3], h = ys[i / 3 + 1] - ys[i / 3];
            if (_p[i] is { } p && w > 0 && h > 0) dc.DrawImage(p, new Rect(xs[i % 3], ys[i / 3], w, h));
        }
    }
}

/// <summary>What the panel is made of.</summary>
public enum Form { Panel, Islands, Cells, Shelf, Line, Bevel, None }

public sealed class DockStyle
{
    public string Id = "", Name = "";
    /// <summary>Panel fill, one or more colours; Across runs along the dock instead of top to bottom.</summary>
    public Color[] Fill = [];
    public Color Border, Shine, Dot, LabelBack, LabelText;
    public Color Glow = Color.FromArgb(120, 0, 0, 0);
    public bool Glass, Shadow = true, Across;
    public Form Form;
    /// <summary>Corner radius the style insists on; negative leaves it to the user's setting.</summary>
    public double Round = -1;
    public double Stroke = 1;
    public string? SkinDir;
    // RocketDock skin parts, turned for the current screen edge
    public NineSlice? Skin;
    public Thickness SkinOutside;
    public BitmapSource? SkinSeparator;

    public bool NoBody => Form is Form.None or Form.Line;

    static Color C(string s) => (Color)ColorConverter.ConvertFromString(s);

    /// <summary>Every style has a dark and a light look: "fill,fill|border|shine|dots".</summary>
    static DockStyle Make(bool light, string id, string name, string dark, string lite, Action<DockStyle>? more = null)
    {
        var p = (light ? lite : dark).Split('|');
        var s = new DockStyle
        {
            Id = id, Name = name, Fill = [.. p[0].Split(',').Select(C)], Border = C(p[1]), Shine = C(p[2]), Dot = C(p[3]),
            LabelBack = light ? C("#F7FFFFFF") : C("#F2181A1F"), LabelText = light ? C("#1B1D22") : C("#F4F5F7"),
            Glow = light ? Color.FromArgb(70, 20, 30, 50) : Color.FromArgb(120, 0, 0, 0)
        };
        more?.Invoke(s);
        return s;
    }

    static DockStyle Make(bool light, string id, string name) => Make(light, id, name, "#00000000|#00000000|#00000000|#E6FFFFFF", "#00000000|#00000000|#00000000|#CC1B1D22", s => s.Shadow = false);

    public static List<DockStyle> BuiltIn(bool light)
    {
        const string W = "#E6FFFFFF", K = "#CC1B1D22";
        DockStyle M(string id, string ru, string en, string dark, string lite, Action<DockStyle>? more = null) => Make(light, id, Loc.T(ru, en), dark, lite, more);
        void Blur(DockStyle s) { s.Glass = true; s.Shadow = false; }
        return
        [
            M("graphite", "Графит", "Graphite", $"#33363D,#1D1F24|#66000000|#38FFFFFF|{W}", $"#FFFFFF,#E6E9EE|#30000000|#FFFFFF|{K}"),
            M("glass", "Стекло", "Glass", $"#16181D|#0000|#0000|{W}", $"#F3F4F7|#0000|#0000|{K}", Blur),
            M("glass-blue", "Синее стекло", "Blue glass", $"#0B2A55|#0000|#0000|#FF8CC4FF", $"#CFE4FF|#0000|#0000|#FF1460B8", Blur),
            M("glass-rose", "Розовое стекло", "Rose glass", $"#4A1230|#0000|#0000|#FFFFA9CC", $"#FFD9E8|#0000|#0000|#FFB02A66", Blur),
            M("night", "Контраст", "Contrast", $"#000000|#FF3A3D42|#0000|{W}", $"#FFFFFF|#FFB9BEC6|#0000|{K}"),
            M("mint", "Мята", "Mint", "#123B2F,#081A15|#80000000|#6600F5A0|#FF00F5A0", "#E6FBF2,#BFEBD8|#40186B4C|#FFFFFF|#FF0B7A50"),
            M("ocean", "Океан", "Ocean", "#0E4A6B,#0A2342|#80000814|#5587D7FF|#FF7FD4FF", "#E3F4FF,#B5DAF4|#40205A86|#FFFFFF|#FF155F97"),
            M("dusk", "Закат", "Dusk", "#6B2D5C,#B4483E,#D98A3D|#66200018|#66FFE0C0|#FFFFE3B8", "#FFD6E4,#FFD9C2,#FFEBB8|#40A0503A|#FFFFFF|#FFA8432F", s => s.Across = true),
            M("aurora", "Аврора", "Aurora", "#0F5C4D,#1F4A8C,#5A2C8C|#66000820|#66C8FFE9|#FFB6FFE3", "#C9F7E6,#CFE0FF,#E6D3FF|#40405090|#FFFFFF|#FF4A3FA0", s => s.Across = true),
            M("lagoon", "Лагуна", "Lagoon", "#0B6E6E,#134E86|#66001018|#5590FFF0|#FF9AF5EA", "#CFF5EF,#CDE6FA|#40206070|#FFFFFF|#FF0E6C74", s => s.Across = true),
            M("berry", "Ягода", "Berry", "#6A1B4D,#321027|#80180010|#55FF9AD0|#FFFF9ACB", "#FFE4F1,#F6BFD9|#40802050|#FFFFFF|#FFA82468"),
            M("lavender", "Лаванда", "Lavender", "#453B78,#231D45|#800A0620|#55C9BCFF|#FFCABDFF", "#F1EDFF,#D6CCF8|#40504090|#FFFFFF|#FF5A45B0"),
            M("forest", "Лес", "Forest", "#2F4A2A,#172814|#80060C04|#55C6F0A8|#FFBFE8A2", "#EEF6E6,#CBE0B8|#40405A28|#FFFFFF|#FF3F6B1F"),
            M("coffee", "Кофе", "Coffee", "#4B382C,#271B14|#80100804|#55F0D0B0|#FFF0CFA8", "#F7EEE4,#E2CFBB|#40604028|#FFFFFF|#FF7A4B24"),
            M("sand", "Песок", "Sand", "#6B5B3E,#3E3423|#80140E04|#55FFE9B8|#FFFFE3A6", "#FFF8E8,#F0DDB2|#40705820|#FFFFFF|#FF80601A"),
            M("nord", "Север", "Nord", "#3B4252,#2E3440|#80181C24|#4088C0D0|#FF88C0D0", "#ECEFF4,#D8DEE9|#404C566A|#FFFFFF|#FF4C6A92"),
            M("steel", "Сталь", "Steel", $"#5C626B,#3A3F47,#4A5059,#2B2F36|#A0101216|#66FFFFFF|{W}", $"#FDFDFE,#D3D8DF,#EDF0F4,#BFC6CF|#60505860|#FFFFFF|{K}"),
            M("gold", "Золото", "Gold", "#1B1810,#0D0B07|#FFC9A24B|#40FFE6A0|#FFFFD36B", "#FFFDF5,#F6ECD2|#FFBE9638|#FFFFFF|#FF8C6914", s => s.Stroke = 1.5),
            M("ember", "Уголёк", "Ember", "#26190F,#120B08|#FFFF7A2F|#30FFC090|#FFFF9A55", "#FFF6F0,#FFE2CF|#FFF08040|#FFFFFF|#FFB84A10", s => { s.Stroke = 1.5; s.Glow = Color.FromArgb(light ? (byte)60 : (byte)130, 0xFF, 0x6A, 0x20); }),
            M("neon", "Неон", "Neon", "#0A0716|#FFB44CFF|#5000E5FF|#FF38E8FF", "#FAF5FF|#FF9A35F0|#FFFFFF|#FF7A1FD0", s => { s.Stroke = 2; s.Glow = Color.FromArgb(light ? (byte)90 : (byte)190, 0xA0, 0x40, 0xFF); }),
            M("outline", "Контур", "Outline", $"#30000000|#D9FFFFFF|#0000|{W}", $"#40FFFFFF|#D01B1D22|#0000|{K}", s => { s.Stroke = 1.5; s.Shadow = false; }),
            M("pill", "Капсула", "Capsule", $"#2C2F36,#24262C|#50000000|#30FFFFFF|{W}", $"#FFFFFF,#F1F3F6|#28000000|#FFFFFF|{K}", s => s.Round = 999),
            M("flat", "Плоский", "Flat", $"#23262C|#0000|#0000|{W}", $"#F1F3F6|#0000|#0000|{K}", s => { s.Round = 0; s.Shadow = false; }),
            M("islands", "Острова", "Islands", $"#33363D,#1F2126|#66000000|#38FFFFFF|{W}", $"#FFFFFF,#E9ECF1|#30000000|#FFFFFF|{K}", s => s.Form = Form.Islands),
            M("cells", "Ячейки", "Cells", $"#3A3E47,#272A31|#50000000|#38FFFFFF|{W}", $"#FFFFFF,#E9ECF1|#30000000|#FFFFFF|{K}", s => s.Form = Form.Cells),
            M("shelf", "Полка", "Shelf", $"#8A96A6,#3C434E|#A0FFFFFF|#0000|{W}", $"#FFFFFF,#BAC4D0|#90708090|#0000|{K}", s => s.Form = Form.Shelf),
            M("retro", "Ретро", "Retro", $"#4A4E57|#FF24262B|#FF7E838E|{W}", $"#C6C6C6|#FF6E6E6E|#FFFFFFFF|{K}", s => { s.Form = Form.Bevel; s.Round = 0; s.Shadow = false; }),
            M("line", "Линия", "Line", "#FFFFFF|#0000|#0000|#FF00F5A0", "#1B1D22|#0000|#0000|#FF00855A", s => { s.Form = Form.Line; s.Shadow = false; }),
            M("clear", "Без фона", "No panel", $"#0000|#0000|#0000|{W}", $"#0000|#0000|#0000|{K}", s => { s.Form = Form.None; s.Shadow = false; })
        ];
    }

    public static List<DockStyle> All(bool light)
    {
        var l = BuiltIn(light);
        if (Directory.Exists(Config.SkinsDir))
            foreach (var d in Directory.GetDirectories(Config.SkinsDir).Order())
                if (Ini(d, "background") != null)
                {
                    var s = Make(light, "skin:" + Path.GetFileName(d), Path.GetFileName(d));
                    s.SkinDir = d;
                    l.Add(s);
                }
        return l;
    }

    public static DockStyle Load(string id, Edge edge, bool light)
    {
        var all = All(light);
        var s = all.FirstOrDefault(x => x.Id == id) ?? all[0];
        if (s.SkinDir != null)
            try { s.LoadSkin(edge); }
            catch (Exception e) { App.Log(e); return all[0]; }
        return s;
    }

    // ---- RocketDock / ObjectDock skins ----

    static string Key(string k) => k.Replace("-", "").Replace("_", "").Replace(" ", "").Trim().ToLowerInvariant();

    /// <summary>The section of a skin's ini files with that name, or null.</summary>
    static Dictionary<string, string>? Ini(string dir, string section)
    {
        foreach (var f in Directory.GetFiles(dir, "*.ini").OrderByDescending(f => Path.GetFileName(f).StartsWith(section, StringComparison.OrdinalIgnoreCase)))
        {
            Dictionary<string, string>? cur = null;
            foreach (var raw in File.ReadLines(f, Encoding.Latin1))
            {
                var line = raw.Trim().TrimStart('\u00EF', '\u00BB', '\u00BF');
                if (line.StartsWith('[')) { if (cur is { Count: > 0 }) return cur; cur = Key(line.Trim('[', ']')) == section ? [] : null; }
                else if (cur != null && line.IndexOf('=') is > 0 and var i) cur[Key(line[..i])] = line[(i + 1)..].Trim();
            }
            if (cur is { Count: > 0 }) return cur;
        }
        return null;
    }

    static BitmapSource? Image(string dir, Dictionary<string, string> ini, string fallback)
    {
        // the name comes from a downloaded file: never leave the skin folder
        var f = Path.Combine(dir, Path.GetFileName(ini.GetValueOrDefault("image", fallback)));
        if (!File.Exists(f)) return null;
        using var s = File.OpenRead(f);
        var b = new FormatConvertedBitmap(BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Pbgra32, null, 0);
        b.Freeze();
        return b;
    }

    static Thickness Margins(Dictionary<string, string> ini, string prefix)
    {
        double V(string side) => double.TryParse(ini.GetValueOrDefault(prefix + side + "margin"), System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
        return new Thickness(V("left"), V("top"), V("right"), V("bottom"));
    }

    static BitmapSource Turn(BitmapSource b, Edge e)
    {
        int a = e switch { Edge.Left => 90, Edge.Top => 180, Edge.Right => 270, _ => 0 };
        if (a == 0) return b;
        var t = new TransformedBitmap(b, new RotateTransform(a));
        t.Freeze();
        return t;
    }

    static Thickness Turn(Thickness m, Edge e) => e switch
    {
        Edge.Left => new(m.Bottom, m.Left, m.Top, m.Right),
        Edge.Top => new(m.Right, m.Bottom, m.Left, m.Top),
        Edge.Right => new(m.Top, m.Right, m.Bottom, m.Left),
        _ => m
    };

    void LoadSkin(Edge edge)
    {
        var bg = Ini(SkinDir!, "background")!;
        var img = Image(SkinDir!, bg, "background.png") ?? throw new FileNotFoundException("Skin has no background image", SkinDir);
        Skin = new NineSlice(Turn(img, edge), Turn(Margins(bg, ""), edge));
        SkinOutside = Turn(Margins(bg, "outside"), edge);
        if (Ini(SkinDir!, "separator") is { } sep && Image(SkinDir!, sep, "separator.png") is { } si) SkinSeparator = Turn(si, edge);
    }

    /// <summary>Copy a skin (its ini, or a zip with it) into our folder; returns the style id.</summary>
    public static string Import(string file)
    {
        var name = file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(file) : Path.GetFileName(Path.GetDirectoryName(file)!);
        var dst = Path.Combine(Config.SkinsDir, name);
        string src = Path.GetDirectoryName(file)!;
        string? tmp = null;
        try
        {
            if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                tmp = Path.Combine(Path.GetTempPath(), "panny-" + Guid.NewGuid().ToString("N"));
                ZipFile.ExtractToDirectory(file, tmp);
                src = Directory.GetFiles(tmp, "*.ini", SearchOption.AllDirectories).Select(f => Path.GetDirectoryName(f)!).FirstOrDefault(d => Ini(d, "background") != null)
                      ?? throw new InvalidDataException(Loc.T("В архиве нет скина (background.ini).", "No skin (background.ini) in this archive."));
            }
            else if (Ini(src, "background") == null) throw new InvalidDataException(Loc.T("Это не скин RocketDock: нет раздела [Background].", "Not a RocketDock skin: no [Background] section."));
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                if (Path.GetExtension(f).ToLowerInvariant() is ".ini" or ".png" or ".bmp" or ".jpg" or ".txt") File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        }
        finally { if (tmp != null && Directory.Exists(tmp)) Directory.Delete(tmp, true); }
        return "skin:" + name;
    }

    // ---- drawing the panel ----

    static readonly Dictionary<(double, Color), NineSlice> Shadows = [];
    const double Blur = 18;

    static NineSlice ShadowFor(double radius, Color c)
    {
        if (Shadows.TryGetValue((radius, c), out var have)) return have;
        if (Shadows.Count > 60) Shadows.Clear(); // dragging the radius slider makes many
        double side = 2 * radius + 40, full = side + 4 * Blur;
        var v = new DrawingVisual { Effect = new BlurEffect { Radius = Blur, KernelType = KernelType.Gaussian } };
        using (var dc = v.RenderOpen()) dc.DrawRoundedRectangle(new SolidColorBrush(c), null, new Rect(2 * Blur, 2 * Blur, side, side), radius, radius);
        var b = new RenderTargetBitmap((int)full, (int)full, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return Shadows[(radius, c)] = new NineSlice(b, new Thickness(2 * Blur + radius + 15));
    }

    static Color Fade(Color c, double k) => Color.FromArgb((byte)(c.A * k), c.R, c.G, c.B);
    static SolidColorBrush Br(Color c) => new(c);

    LinearGradientBrush FillBrush(double opacity, bool vertical, Rect along)
    {
        var stops = new GradientStopCollection();
        for (int i = 0; i < Fill.Length; i++) stops.Add(new GradientStop(Fade(Fill[i], opacity), Fill.Length == 1 ? 0 : (double)i / (Fill.Length - 1)));
        if (!Across) return new LinearGradientBrush(stops, 90);
        // measured over the whole panel, so that separate pieces continue one gradient
        return new LinearGradientBrush(stops, along.TopLeft, vertical ? along.BottomLeft : along.TopRight) { MappingMode = BrushMappingMode.Absolute };
    }

    /// <param name="parts">Pieces of a divided panel; null draws one piece.</param>
    public void DrawBody(DrawingContext dc, Rect r, double radius, double opacity, double px, Edge edge = Edge.Bottom, List<Rect>? parts = null)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        if (Skin != null)
        {
            dc.PushOpacity(opacity);
            Skin.Draw(dc, new Rect(r.X - SkinOutside.Left, r.Y - SkinOutside.Top, r.Width + SkinOutside.Left + SkinOutside.Right, r.Height + SkinOutside.Top + SkinOutside.Bottom), px);
            dc.Pop();
            return;
        }
        if (Glass || Form == Form.None) return;
        if (Round >= 0) radius = Round;
        bool vertical = edge is Edge.Left or Edge.Right;
        if (Form == Form.Line)
        {
            double t = 3, a = 6;
            var l = edge switch
            {
                Edge.Bottom => new Rect(r.X + a, r.Bottom - t, Math.Max(0, r.Width - 2 * a), t),
                Edge.Top => new Rect(r.X + a, r.Y, Math.Max(0, r.Width - 2 * a), t),
                Edge.Left => new Rect(r.X, r.Y + a, t, Math.Max(0, r.Height - 2 * a)),
                _ => new Rect(r.Right - t, r.Y + a, t, Math.Max(0, r.Height - 2 * a))
            };
            dc.DrawRoundedRectangle(Br(Fade(Fill[0], opacity)), new Pen(Br(Color.FromArgb(40, 0, 0, 0)), 1 / px), l, t / 2, t / 2);
            return;
        }
        if (Form == Form.Shelf) { DrawShelf(dc, r, opacity, px, edge); return; }
        var fill = FillBrush(opacity, vertical, r);
        foreach (var part in parts ?? [r]) DrawPiece(dc, part, radius, opacity, px, fill);
    }

    void DrawPiece(DrawingContext dc, Rect r, double radius, double opacity, double px, Brush fill)
    {
        r = new Rect(Math.Round(r.X * px) / px, Math.Round(r.Y * px) / px, Math.Round(r.Width * px) / px, Math.Round(r.Height * px) / px);
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        double t = 1 / px, b = Math.Max(t, Math.Round(Stroke * px) / px);
        if (Form == Form.Bevel)
        {
            dc.DrawRectangle(fill, null, r);
            double e = Math.Max(1, Math.Round(2 * px)) / px;
            dc.DrawRectangle(Br(Fade(Shine, opacity)), null, new Rect(r.X, r.Y, r.Width, e));
            dc.DrawRectangle(Br(Fade(Shine, opacity)), null, new Rect(r.X, r.Y, e, r.Height));
            dc.DrawRectangle(Br(Fade(Border, opacity)), null, new Rect(r.X, r.Bottom - e, r.Width, e));
            dc.DrawRectangle(Br(Fade(Border, opacity)), null, new Rect(r.Right - e, r.Y, e, r.Height));
            return;
        }
        if (Shadow && opacity > 0.15)
        {
            // only around the panel: under a translucent panel the shadow would make it dirty
            var hole = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(r.X - 60, r.Y - 60, r.Width + 120, r.Height + 120)), new RectangleGeometry(r, radius, radius));
            dc.PushClip(hole);
            dc.PushOpacity(opacity);
            ShadowFor(Math.Round(radius), Glow).Draw(dc, new Rect(r.X - 2 * Blur, r.Y - 2 * Blur + 4, r.Width + 4 * Blur, r.Height + 4 * Blur), px);
            dc.Pop();
            dc.Pop();
        }
        dc.DrawRoundedRectangle(fill, Border.A == 0 ? null : new Pen(Br(Fade(Border, Math.Max(opacity, 0.5))), b),
            new Rect(r.X + b / 2, r.Y + b / 2, Math.Max(0, r.Width - b), Math.Max(0, r.Height - b)), radius, radius);
        if (Shine.A == 0) return;
        // the light edge just inside the outline
        double k = Math.Max(opacity, 0.35), n = b + t / 2;
        dc.DrawRoundedRectangle(null, new Pen(new LinearGradientBrush(Fade(Shine, k), Fade(Shine, k * 0.35), 90), t),
            new Rect(r.X + n, r.Y + n, Math.Max(0, r.Width - 2 * n), Math.Max(0, r.Height - 2 * n)), Math.Max(0, radius - b), Math.Max(0, radius - b));
    }

    /// <summary>A glass shelf seen from slightly above, the icons stand on it.</summary>
    void DrawShelf(DrawingContext dc, Rect r, double opacity, double px, Edge edge)
    {
        bool vertical = edge is Edge.Left or Edge.Right;
        double len = vertical ? r.Height : r.Width, deep = (vertical ? r.Width : r.Height) * 0.5, lip = 4, tilt = Math.Min(22, len / 6);
        // along the edge, then away from it
        Point P(double a, double d) => edge switch
        {
            Edge.Bottom => new(r.X + a, r.Bottom - d), Edge.Top => new(r.X + a, r.Y + d),
            Edge.Left => new(r.X + d, r.Y + a), _ => new(r.Right - d, r.Y + a)
        };
        Geometry Poly(params Point[] p)
        {
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(p[0], true, true); c.PolyLineTo(p[1..], true, true); }
            g.Freeze();
            return g;
        }
        var top = new LinearGradientBrush(Fade(Fill[^1], opacity * 0.55), Fade(Fill[0], opacity * 0.9), 0) { MappingMode = BrushMappingMode.Absolute, StartPoint = P(0, deep), EndPoint = P(0, lip) };
        dc.DrawGeometry(top, null, Poly(P(0, lip), P(tilt, deep), P(len - tilt, deep), P(len, lip)));
        dc.DrawGeometry(Br(Fade(Fill[^1], opacity)), null, Poly(P(0, 0), P(0, lip), P(len, lip), P(len, 0)));
        dc.DrawLine(new Pen(Br(Fade(Border, opacity)), 1 / px), P(0, lip), P(len, lip));
        dc.DrawLine(new Pen(Br(Fade(Border, opacity * 0.4)), 1 / px), P(tilt, deep), P(len - tilt, deep));
    }
}
