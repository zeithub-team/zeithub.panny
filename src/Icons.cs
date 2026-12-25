using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Panny;

public enum IconShape { None, Tile, Circle }

public sealed record IconRequest(string Path, string Custom = "", string BuiltIn = "", bool Even = true, IconShape Shape = IconShape.None, bool Light = false, string Pack = "", string[]? Names = null, bool Zooms = false);

/// <summary>One icon in every size the dock needs, so it stays sharp while it grows.</summary>
public sealed class IconSet
{
    static readonly int[] Steps = [32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192];
    readonly Dictionary<int, BitmapSource> _sizes = [];
    readonly BitmapSource _master;

    public IconSet(BitmapSource master, bool zooms)
    {
        _master = master;
        if (!zooms) return;
        // made here, on the icon thread, so the first zoom does not stutter
        foreach (var s in Steps) _sizes[s] = Icons.Resize(master, s, s);
    }

    public Color? Main() => OpenMarks.Main(_master);

    /// <param name="exact">Resting icon: a copy made for exactly this pixel size. Otherwise the nearest larger step.</param>
    public ImageSource Get(double pixels, bool exact)
    {
        int px = Math.Max(1, (int)Math.Round(pixels));
        if (!exact) px = Steps.FirstOrDefault(s => s >= px, 256);
        if (px >= _master.PixelWidth) return _master;
        if (_sizes.TryGetValue(px, out var b)) return b;
        if (_sizes.Count > 60) _sizes.Clear();
        return _sizes[px] = Icons.Resize(_master, px, px);
    }
}

public static class Icons
{
    const int Size = 256;
    static readonly BlockingCollection<Action> Queue = [];

    static Icons()
    {
        // the shell wants an STA thread, and a slow icon must not freeze the dock
        var t = new Thread(() => { foreach (var a in Queue.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "icons" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>Small pictures of programs for the folder windows: there are a hundred and more, and they are shown again and again.</summary>
    static readonly ConcurrentDictionary<string, IconSet> Seen = [];

    public static void Load(IconRequest r, Action<IconSet?> done)
    {
        bool keep = !r.Zooms && r.Path.StartsWith("shell:AppsFolder") && r is { Custom: "", Pack: "", BuiltIn: "" };
        if (keep && Seen.TryGetValue(r.Path, out var had)) { done(had); return; }
        var ui = Application.Current.Dispatcher;
        Queue.Add(() =>
        {
            IconSet? set = null;
            try
            {
                BitmapSource? m = null;
                if (r.Custom != "" && File.Exists(r.Custom)) m = FromFile(r.Custom);
                if (m == null && r.Pack != "" && IconPack.Find(r.Pack, r.Names ?? []) is { } f) m = FromFile(f);
                if (m == null && r.BuiltIn != "") m = r.BuiltIn == "preview" ? Drawn.Preview(r.Path) ?? Drawn.Get("folder") : Drawn.Get(r.BuiltIn);
                m ??= FromShell(r.Path);
                if (m != null && keep && m.PixelWidth > 128) m = Resize(m, 128, 128 * m.PixelHeight / m.PixelWidth);
                if (m != null) set = new IconSet(Fit(m, r), r.Zooms);
                if (set != null && keep) Seen[r.Path] = set;
            }
            catch (Exception e) { App.Log(e); }
            ui.BeginInvoke(() => done(set));
        });
    }

    static BitmapSource? FromFile(string f)
    {
        if (Path.GetExtension(f).ToLowerInvariant() is not (".png" or ".ico" or ".jpg" or ".jpeg" or ".bmp" or ".gif")) return FromShell(f);
        using var s = File.OpenRead(f);
        return BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.MaxBy(x => x.PixelWidth * (x.Format.BitsPerPixel >= 32 ? 2 : 1));
    }

    public static BitmapSource? FromShell(string path)
    {
        if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            // a link has no icon of its own: borrow the one Windows gives to .url files
            var tmp = Path.Combine(Path.GetTempPath(), "panny-link.url");
            if (!File.Exists(tmp)) File.WriteAllText(tmp, "[InternetShortcut]\r\nURL=https://example.com/\r\n");
            path = tmp;
        }
        var px = Native.ShellIcon(path, Size, out var w, out var h);
        if (px != null)
        {
            // no program for this file type: the shell answers with an almost empty placeholder
            int solid = 0;
            for (int i = 3; i < px.Length; i += 4) if (px[i] > 90) solid++;
            // an old program may have nothing but a small picture, which the shell puts into a large empty frame: take it from the file
            if (solid < w * h * 0.06 && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Native.SmallIcon(path) is { } small) return small;
            if (solid < w * h * 0.06) return (Programs.Spare(path) is { } own ? FromFile(own) : null) ?? Drawn.Document(Path.GetExtension(path).TrimStart('.'));
        }
        return px == null ? null : BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
    }

    static byte[] Pixels(BitmapSource b)
    {
        if (b.Format != PixelFormats.Pbgra32) b = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
        var px = new byte[b.PixelWidth * b.PixelHeight * 4];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px;
    }

    // ---- resampling: WPF skips smoothing when it shrinks a picture off screen, which leaves jagged edges ----

    static double Lanczos(double x)
    {
        x = Math.Abs(x);
        if (x < 1e-6) return 1;
        if (x >= 3) return 0;
        double p = Math.PI * x;
        return 3 * Math.Sin(p) * Math.Sin(p / 3) / (p * p);
    }

    static (int from, float[] w)[] Kernel(int src, int dst)
    {
        double k = (double)src / dst, wide = Math.Max(1, k);
        var res = new (int, float[])[dst];
        for (int i = 0; i < dst; i++)
        {
            double c = (i + 0.5) * k - 0.5;
            int a = Math.Max(0, (int)Math.Ceiling(c - 3 * wide)), b = Math.Min(src - 1, (int)Math.Floor(c + 3 * wide));
            var w = new float[b - a + 1];
            double sum = 0;
            for (int j = a; j <= b; j++) sum += w[j - a] = (float)Lanczos((j - c) / wide);
            for (int j = 0; j < w.Length; j++) w[j] = (float)(w[j] / sum);
            res[i] = (a, w);
        }
        return res;
    }

    public static BitmapSource Resize(BitmapSource b, int dw, int dh)
    {
        int w = b.PixelWidth, h = b.PixelHeight;
        var src = Pixels(b);
        var kx = Kernel(w, dw); var ky = Kernel(h, dh);
        var mid = new float[dw * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < dw; x++)
            {
                var (from, k) = kx[x];
                float c0 = 0, c1 = 0, c2 = 0, c3 = 0;
                for (int j = 0, p = (y * w + from) * 4; j < k.Length; j++, p += 4) { c0 += src[p] * k[j]; c1 += src[p + 1] * k[j]; c2 += src[p + 2] * k[j]; c3 += src[p + 3] * k[j]; }
                int o = (y * dw + x) * 4;
                mid[o] = c0; mid[o + 1] = c1; mid[o + 2] = c2; mid[o + 3] = c3;
            }
        var dst = new byte[dw * dh * 4];
        for (int y = 0; y < dh; y++)
        {
            var (from, k) = ky[y];
            for (int x = 0; x < dw; x++)
            {
                float c0 = 0, c1 = 0, c2 = 0, c3 = 0;
                for (int j = 0, p = (from * dw + x) * 4; j < k.Length; j++, p += dw * 4) { c0 += mid[p] * k[j]; c1 += mid[p + 1] * k[j]; c2 += mid[p + 2] * k[j]; c3 += mid[p + 3] * k[j]; }
                int o = (y * dw + x) * 4;
                float a = Math.Clamp(c3, 0, 255); // premultiplied: a colour can never exceed its alpha
                dst[o] = (byte)(Math.Clamp(c0, 0, a) + 0.5f); dst[o + 1] = (byte)(Math.Clamp(c1, 0, a) + 0.5f); dst[o + 2] = (byte)(Math.Clamp(c2, 0, a) + 0.5f); dst[o + 3] = (byte)(a + 0.5f);
            }
        }
        var r = BitmapSource.Create(dw, dh, 96, 96, PixelFormats.Pbgra32, null, dst, dw * 4);
        r.Freeze();
        return r;
    }

    // ---- making a row of unrelated icons look like one set ----

    /// <summary>A rounded square with continuous corners.</summary>
    static Geometry Squircle(Rect r)
    {
        var g = new StreamGeometry();
        double a = r.Width / 2, cx = r.X + a, cy = r.Y + a;
        Point P(double t)
        {
            double c = Math.Cos(t), s = Math.Sin(t);
            return new(cx + a * Math.Sign(c) * Math.Pow(Math.Abs(c), 2 / 5.0), cy + a * Math.Sign(s) * Math.Pow(Math.Abs(s), 2 / 5.0));
        }
        using (var c = g.Open()) { c.BeginFigure(P(0), true, true); for (int i = 1; i < 240; i++) c.LineTo(P(i * Math.PI / 120), false, false); }
        g.Freeze();
        return g;
    }

    static BitmapSource Fit(BitmapSource src, IconRequest q)
    {
        int w = src.PixelWidth, h = src.PixelHeight, x0 = 0, y0 = 0, x1 = w - 1, y1 = h - 1;
        var px = Pixels(src);
        double fill = 0, lum = 0, weight = 0;
        if (q.Even || q.Shape != IconShape.None)
        {
            // cut the empty margins off: every program leaves a different amount
            x0 = w; y0 = h; x1 = y1 = -1;
            int solid = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 4;
                    if (px[o + 3] < 40) continue;
                    solid++;
                    lum += 0.114 * px[o] + 0.587 * px[o + 1] + 0.299 * px[o + 2]; weight += px[o + 3];
                    if (x < x0) x0 = x; if (x > x1) x1 = x;
                    if (y < y0) y0 = y; if (y > y1) y1 = y;
                }
            if (x1 < 0) { x0 = y0 = 0; x1 = w - 1; y1 = h - 1; }
            fill = solid / (double)((x1 - x0 + 1) * (y1 - y0 + 1));
        }
        int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
        var cut = new CroppedBitmap(src, new Int32Rect(x0, y0, cw, ch));
        bool square = fill > 0.93 && Math.Abs(cw - ch) <= 0.06 * Math.Max(cw, ch); // already a tile of its own

        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            void Put(double extent)
            {
                double k = Size * extent / Math.Max(cw, ch);
                int dw = Math.Max(1, (int)Math.Round(cw * k)), dh = Math.Max(1, (int)Math.Round(ch * k));
                dc.DrawImage(Resize(cut, dw, dh), new Rect((Size - dw) / 2, (Size - dh) / 2, dw, dh));
            }
            if (q.Shape == IconShape.None)
            {
                double extent = q.Even ? Math.Clamp(1.0 - (fill - 0.6) * 0.32, 0.88, 1.0) : 1;
                if (q.Even && fill > 0.985) dc.PushClip(Squircle(new Rect(Size * (1 - extent) / 2, Size * (1 - extent) / 2, Size * extent, Size * extent)));
                Put(extent);
            }
            else
            {
                var box = new Rect(6, 6, Size - 12, Size - 12);
                Geometry shape = q.Shape == IconShape.Circle ? new EllipseGeometry(box) : Squircle(box);
                Color top, bottom;
                if (square)
                {
                    // continue the icon's own colour into the corners it leaves empty
                    int o = ((y0 + ch / 2) * w + x0 + Math.Max(1, cw / 24)) * 4;
                    double al = Math.Max(1, (int)px[o + 3]);
                    top = bottom = Color.FromRgb((byte)Math.Min(255, px[o + 2] * 255 / al), (byte)Math.Min(255, px[o + 1] * 255 / al), (byte)Math.Min(255, px[o] * 255 / al));
                }
                else
                {
                    // a dark picture needs a light tile and the other way round, whatever the theme
                    double l = weight > 0 ? lum / weight : 0.5;
                    bool light = q.Light ? l < 0.86 : l < 0.22;
                    (top, bottom) = light ? (Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xE7, 0xEA, 0xEF)) : (Color.FromRgb(0x40, 0x45, 0x4F), Color.FromRgb(0x2A, 0x2D, 0x35));
                }
                dc.DrawGeometry(new LinearGradientBrush(top, bottom, 90), null, shape);
                dc.PushClip(shape);
                Put(square ? q.Shape == IconShape.Circle ? 1.12 : 0.955 : q.Shape == IconShape.Circle ? 0.62 : 0.7);
                dc.Pop();
                dc.DrawGeometry(null, new Pen(new LinearGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(30, 0, 0, 0), 90), 3), shape);
            }
        }
        var t = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        t.Render(v);
        t.Freeze();
        return t;
    }
}

/// <summary>Our own folder, file manager and bin, so that the system ones do not stand out.</summary>
static class Drawn
{
    static Brush G(string a, string b) => new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), 90);
    static Geometry P(string s) => Geometry.Parse(s);

    public static BitmapSource Get(string name)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            if (name == "more") foreach (var x in new[] { 68, 128, 188 }) dc.DrawEllipse(G("#8FA3B8", "#6B8096"), null, new Point(x, 128), 21, 21);
            else if (name == "desktop") Desktop(dc);
            else if (name == "apps") Apps(dc);
            else if (Sign(dc, name)) { }
            else if (name.StartsWith("bin")) Bin(dc, name == "bin-full"); else Folder(dc, name == "explorer");
        }
        var t = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        t.Render(v);
        t.Freeze();
        return t;
    }

    /// <summary>White signs on coloured tiles: sound, background programs, power.</summary>
    static bool Sign(DrawingContext dc, string name)
    {
        (string a, string b, string lines, string solid)? s = name switch
        {
            "sound" => ("#4DB6FF", "#2F6BE8", "M168,98 Q186,128 168,158 M194,74 Q228,128 194,182", "M56,104 H88 L136,64 V192 L88,152 H56 Z"),
            "sound-off" => ("#8794A6", "#5B6779", "M168,104 L216,152 M216,104 L168,152", "M56,104 H88 L136,64 V192 L88,152 H56 Z"),
            "mic" => ("#4DB6FF", "#2F6BE8", "M72,120 Q72,176 128,176 Q184,176 184,120 M128,176 V212 M96,212 H160", "M128,40 Q156,40 156,68 V120 Q156,148 128,148 Q100,148 100,120 V68 Q100,40 128,40 Z"),
            "mic-off" => ("#8794A6", "#5B6779", "M72,120 Q72,176 128,176 Q184,176 184,120 M128,176 V212 M96,212 H160 M56,48 L200,204", "M128,40 Q156,40 156,68 V120 Q156,148 128,148 Q100,148 100,120 V68 Q100,40 128,40 Z"),
            "tray" => ("#A07BFF", "#6A48E0", "M64,152 L128,88 L192,152", "M64,180 H192 V196 H64 Z"),
            "power" => ("#66758A", "#3A4555", "M92,76 A70,70 0 1 0 164,76 M128,48 V128", ""),
            "shutdown" => ("#FF7A6B", "#E03E48", "M92,76 A70,70 0 1 0 164,76 M128,48 V128", ""),
            "restart" => ("#FFB648", "#F0821E", "M188,100 A70,70 0 1 0 198,140", "M206,56 V114 H148 Z"),
            "sleep" => ("#7C8CFF", "#4A52D6", "", "M150,52 A80,80 0 1 0 206,160 A66,66 0 0 1 150,52 Z"),
            "signout" => ("#5FD39A", "#27A06B", "M128,60 H76 V196 H128 M116,128 H200 M168,94 L202,128 L168,162", ""),
            "lock" => ("#8FA3B8", "#5F7389", "M92,116 V88 A36,36 0 0 1 164,88 V116", "M72,116 H184 V200 H72 Z"),
            _ => null
        };
        if (s is not { } x) return false;
        dc.DrawRoundedRectangle(G(x.a, x.b), null, new Rect(0, 0, 256, 256), 56, 56);
        if (x.solid != "") dc.DrawGeometry(Brushes.White, new Pen(Brushes.White, 10) { LineJoin = PenLineJoin.Round }, P(x.solid));
        if (x.lines != "") dc.DrawGeometry(null, new Pen(Brushes.White, 20) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, P(x.lines));
        return true;
    }

    static void Desktop(DrawingContext dc)
    {
        dc.DrawGeometry(G("#9FB0C2", "#74889C"), null, P("M104,180 H152 L160,222 H96 Z"));
        dc.DrawRoundedRectangle(G("#B4C2D0", "#8497AA"), null, new Rect(72, 214, 112, 16), 8, 8);
        dc.DrawRoundedRectangle(G("#3A4656", "#232C38"), null, new Rect(16, 32, 224, 156), 18, 18);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0x35, 0xC8, 0xFF), Color.FromRgb(0x6A, 0x5C, 0xF0), 45), null, new Rect(28, 44, 200, 132), 9, 9);
        for (int i = 0; i < 6; i++) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), null, new Rect(56 + i % 3 * 54, 66 + i / 3 * 52, 36, 36), 9, 9);
    }

    static void Apps(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(G("#3A4656", "#232C38"), null, new Rect(0, 0, 256, 256), 56, 56);
        string[] c = ["#FF6B6B", "#FFB84D", "#FFE066", "#5BE584", "#35C8FF", "#6A8CFF", "#B07CFF", "#FF7CC8", "#C9D4E0"];
        for (int i = 0; i < 9; i++) dc.DrawRoundedRectangle(G(c[i], c[i]), null, new Rect(40 + i % 3 * 64, 40 + i / 3 * 64, 48, 48), 14, 14);
    }

    public static BitmapSource Document(string ext)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawGeometry(G("#FFFFFF", "#E3E8EF"), new Pen(new SolidColorBrush(Color.FromArgb(60, 40, 60, 90)), 3), P("M66,18 H152 L204,70 V222 Q204,238 188,238 H66 Q50,238 50,222 V34 Q50,18 66,18 Z"));
            dc.DrawGeometry(G("#C6D0DC", "#AEBBCA"), null, P("M152,18 L204,70 H164 Q152,70 152,58 Z"));
            if (ext.Length is > 0 and <= 5)
            {
                var t = new FormattedText(ext.ToUpperInvariant(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), ext.Length > 4 ? 36 : 44, new SolidColorBrush(Color.FromRgb(0x4A, 0x6A, 0x92)), 1);
                dc.DrawText(t, new Point(127 - t.Width / 2, 130));
            }
        }
        var b = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }

    /// <summary>A pile of what is inside: the first four things in the folder, like on a phone.</summary>
    public static BitmapSource? Preview(string dir)
    {
        List<Entry> l;
        try { l = [.. Entry.Read(dir, FolderSort.Name).DistinctBy(e => e.Path).OrderBy(e => e.Dir).Take(4)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        if (l.Count == 0) return null;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(255, 0x6F, 0x7C, 0x8E)), null, new Rect(0, 0, 256, 256), 56, 56);
            for (int i = 0; i < l.Count; i++)
                if ((l[i].Dir && !l[i].IsDrive ? Get("folder") : Icons.FromShell(l[i].Path)) is { } b)
                    {
                    // one alone is shown large, not lost in a corner
                    int z = l.Count == 1 ? 152 : 88;
                    dc.DrawImage(Icons.Resize(b, z, z), l.Count == 1 ? new Rect(52, 52, z, z) : new Rect(32 + i % 2 * 104, 32 + i / 2 * 104, z, z));
                }
        }
        var t = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        t.Render(v);
        t.Freeze();
        return t;
    }

    static void Folder(DrawingContext dc, bool explorer)
    {
        dc.DrawGeometry(explorer ? G("#1E7FE0", "#1565C0") : G("#E9A21B", "#D98A0B"), null, P("M36,48 H96 Q106,48 112,56 L122,68 H220 Q236,68 236,84 V196 Q236,212 220,212 H36 Q20,212 20,196 V64 Q20,48 36,48 Z"));
        dc.DrawRoundedRectangle(G("#FFFFFF", "#E4ECF5"), null, new Rect(40, 82, 176, 80), 8, 8);
        dc.DrawGeometry(explorer ? G("#6CC3FF", "#2A93F0") : G("#FFD968", "#FBB82A"), null, P("M36,100 H220 Q236,100 236,116 V196 Q236,212 220,212 H36 Q20,212 20,196 V116 Q20,100 36,100 Z"));
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 3), P("M24,114 Q26,102 38,102 H218 Q230,102 232,114"));
        if (explorer) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), null, new Rect(92, 168, 72, 14), 7, 7);
    }

    static void Bin(DrawingContext dc, bool full)
    {
        if (full)
        {
            dc.DrawGeometry(G("#FFFFFF", "#D9E2EC"), null, P("M76,70 L98,22 L138,38 L150,70 Z"));
            dc.DrawGeometry(G("#BFE3FF", "#7FBDF2"), null, P("M122,70 L150,26 L190,50 L184,70 Z"));
        }
        dc.DrawGeometry(G("#8FA3B8", "#5F7389"), null, P("M54,78 H202 L188,218 Q186,234 170,234 H86 Q70,234 68,218 Z"));
        var rib = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(rib, new Point(98, 112), new Point(103, 202)); dc.DrawLine(rib, new Point(128, 112), new Point(128, 202)); dc.DrawLine(rib, new Point(158, 112), new Point(153, 202));
        dc.DrawRoundedRectangle(G("#C3D0DD", "#94A7BA"), null, new Rect(40, 62, 176, 24), 12, 12);
        if (!full) dc.DrawGeometry(null, new Pen(G("#C3D0DD", "#94A7BA"), 12), P("M100,60 V48 Q100,38 110,38 H146 Q156,38 156,48 V60"));
    }
}

/// <summary>Icon packs: a folder of pictures named after programs, for example "chrome.png".</summary>
public static partial class IconPack
{
    public static string Root => Path.Combine(Config.Dir, "Icons");
    public static List<string> All() => Directory.Exists(Root) ? [.. Directory.GetDirectories(Root).Select(d => Path.GetFileName(d)!).Order()] : [];

    [GeneratedRegex("[^\\p{L}\\p{Nd}]+")] private static partial Regex Junk();
    [GeneratedRegex("google|microsoft|mozilla|desktop|client|launcher|browser|app$")] private static partial Regex Vendor();
    static string Key(string s) => Junk().Replace(s.ToLowerInvariant(), "");
    static readonly object Gate = new();
    static (string pack, Dictionary<string, string> files) _cache = ("", []);

    public static string? Find(string pack, string[] names)
    {
        lock (Gate)
        {
            if (_cache.pack != pack)
            {
                var dir = Path.Combine(Root, Path.GetFileName(pack));
                var map = new Dictionary<string, string>();
                if (Directory.Exists(dir))
                    foreach (var f in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
                        if (Path.GetExtension(f).ToLowerInvariant() is ".png" or ".ico")
                        {
                            var k = Key(Path.GetFileNameWithoutExtension(f));
                            // the same icon in several sizes: the heaviest file is the largest picture
                            if (!map.TryGetValue(k, out var had) || new FileInfo(f).Length > new FileInfo(had).Length) map[k] = f;
                        }
                _cache = (pack, map);
            }
            foreach (var n in names) if (_cache.files.TryGetValue(Key(n), out var f)) return f;
            foreach (var n in names)
            {
                var k = Vendor().Replace(Key(n), "");
                if (k.Length >= 3 && _cache.files.FirstOrDefault(p => Vendor().Replace(p.Key, "") == k).Value is { } f) return f;
            }
            return null;
        }
    }

    public static string Import(string source)
    {
        var name = File.Exists(source) ? Path.GetFileNameWithoutExtension(source) : Path.GetFileName(source.TrimEnd('\\'));
        var dst = Path.Combine(Root, name);
        if (File.Exists(source)) System.IO.Compression.ZipFile.ExtractToDirectory(source, dst, true);
        else
            foreach (var f in Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories))
                if (Path.GetExtension(f).ToLowerInvariant() is ".png" or ".ico")
                {
                    var to = Path.Combine(dst, Path.GetRelativePath(source, f));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(f, to, true);
                }
        lock (Gate) _cache = ("", []);
        if (!Directory.Exists(dst) || !Directory.EnumerateFiles(dst, "*.*", SearchOption.AllDirectories).Any(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".ico"))
            throw new InvalidDataException(Loc.T("В наборе нет картинок PNG или ICO.", "No PNG or ICO pictures in this pack."));
        return name;
    }
}
