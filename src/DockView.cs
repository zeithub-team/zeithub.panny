using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Panny;

/// <summary>An item on screen: the saved item plus its icon, windows and running animations.</summary>
public sealed class Slot(DockItem item)
{
    public DockItem Item = item;
    public bool Pinned = true, Leaving, Hidden, Placeholder;
    public string Key = "";
    public IconSet? Icon;
    public Target Target = new();
    public List<AppWindow> Windows = [];
    /// <summary>Running without a window, next to the clock.</summary>
    public TrayPanel.App? Back;
    /// <summary>0..1, grows when the item appears and shrinks when it leaves.</summary>
    public double Presence = 1;
    /// <summary>Remaining distance to the place it belongs, after a reorder.</summary>
    public double Shift;
    public double Bounce = -1;
    /// <summary>Set for the contents of a folder unfolded inside the dock.</summary>
    public Slot? Parent;
    public double Delay;
    /// <summary>For one window out of the unfolded "Running" folder.</summary>
    public IntPtr Window;
    /// <summary>A number in the corner; 0: none.</summary>
    public int Badge;
    /// <summary>How open and how active the program is drawn, 0..1; negative: not drawn yet.</summary>
    public double On = -1, Lit;
    /// <summary>0..1: drawn small, as a background program.</summary>
    public double Small = -1;
    /// <summary>Free room before it, for the line in front of the background programs.</summary>
    public double Lead;
    (IconSet? of, Color? color) _main;
    /// <summary>The main colour of the icon, worked out once.</summary>
    public Color? Main { get { if (_main.of != Icon) _main = (Icon, Icon?.Main()); return _main.color; } }
    public double Left, Right; // resting cell, along the edge
    public Rect Drawn;
}

/// <summary>
/// Draws the dock and runs its animation. Works in two coordinates: "along" the screen edge and "depth" from it,
/// so all four edges share one code path.
/// </summary>
public sealed class DockView : FrameworkElement
{
    public Config Cfg = null!;
    public DockStyle Style_ = null!;
    public readonly List<Slot> Slots = [];
    public IntPtr Foreground;

    /// <summary>Cursor in this view's units, or null when it must be ignored.</summary>
    public Func<Point?> Pointer = () => null;
    public event Action<Rect>? BodyMoved;

    public bool WantHidden, Dragging;
    public Slot? Hover { get; private set; }
    public bool Inside { get; private set; }
    public double HideAmount { get; private set; }
    /// <summary>Resting panel along the edge.</summary>
    public double RestFrom { get; private set; }
    public double RestTo { get; private set; }
    public Rect Body { get; private set; } = Rect.Empty;

    double _zoom, _mouse, _k = 1, _label;
    Slot? _labelSlot;
    bool _running;
    TimeSpan _last;
    readonly Dictionary<string, FormattedText> _texts = [];

    public DockView() { RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear); }

    bool Horizontal => Cfg.Edge is Edge.Bottom or Edge.Top;
    double Length => Horizontal ? ActualWidth : ActualHeight;
    double Px => VisualTreeHelper.GetDpi(this).DpiScaleX;
    double IconSize => Cfg.IconSize * _k;
    double Spacing => Cfg.Spacing * _k;
    double Pad => Cfg.Padding * _k;
    double ZoomRange => Cfg.Range * (Cfg.IconSize + Cfg.Spacing) * _k;

    /// <summary>How far from the edge the window must reach: grown icons, the bounce and the label.</summary>
    public static double Thickness(Config c) =>
        c.Base + c.Padding * 2 + c.IconSize * Math.Max(c.Zoom, 1.35) + (c.Edge is Edge.Bottom or Edge.Top ? 40 + c.LabelSize * 1.4 : 60 + 18 * c.LabelSize);

    Rect Map(double a0, double a1, double d0, double d1) => Cfg.Edge switch
    {
        Edge.Bottom => new(a0, ActualHeight - d1, a1 - a0, d1 - d0),
        Edge.Top => new(a0, d0, a1 - a0, d1 - d0),
        Edge.Left => new(d0, a0, d1 - d0, a1 - a0),
        _ => new(ActualWidth - d1, a0, d1 - d0, a1 - a0)
    };

    public (double along, double depth) Local(Point p) => Cfg.Edge switch
    {
        Edge.Bottom => (p.X, ActualHeight - p.Y),
        Edge.Top => (p.X, p.Y),
        Edge.Left => (p.Y, p.X),
        _ => (p.Y, ActualWidth - p.X)
    };

    static double Ease(double t) => t * t * (3 - 2 * t);

    /// <summary>Resting width before the fit-to-screen factor. Islands need room for their padding and the gap between them.</summary>
    double Natural(Slot s) => Ease(s.Presence) * (s.Item.Kind == ItemKind.Separator && !s.Placeholder ? (Style_.Form == Form.Islands ? 2 * Cfg.Padding + 8 : Cfg.Spacing + 10) : Cfg.IconSize * (1 - Less * Math.Max(0, s.Small)) + Cfg.Spacing);

    const double Less = 0.3;
    /// <summary>A program without a window that stands apart from those with one.</summary>
    public bool Aside(Slot s) => Cfg.BackApart && s is { Pinned: false, Back: not null, Windows.Count: 0 };

    void Layout(out double start, out double end)
    {
        // too many icons for this screen: make all of them smaller rather than run off it
        double full = 0;
        bool before = false, lead = false;
        foreach (var s in Slots)
        {
            s.Lead = 0;
            if (s.Small > 0 && before && !lead) { s.Lead = (Cfg.Spacing + 4) * s.Small * Ease(s.Presence); lead = true; }
            if (s.Small <= 0 && !s.Leaving) before = true;
            full += Natural(s) + s.Lead;
        }
        double extra = (Cfg.Zoom - 1) * Cfg.Range * (Cfg.IconSize + Cfg.Spacing) + 2 * Cfg.Padding + 24;
        _k = Math.Clamp(Length / Math.Max(1, full + extra), 0.2, 1);
        double total = Math.Max(full * _k, IconSize * 0.6);
        double room = Math.Max(0, (Length - total) / 2 - Pad - 4);
        start = (Length - total) / 2 + room * Cfg.Offset / 100;
        end = start + total;
        RestFrom = start - Pad; RestTo = end + Pad;
        double x = start;
        foreach (var s in Slots) { x += s.Lead * _k; s.Left = x; s.Right = x += Natural(s) * _k; }
    }

    /// <summary>
    /// Magnification as a stretch of the axis around the cursor. The point under the cursor never moves, so an icon
    /// cannot slide away from the mouse, and neighbours flow apart without jumps.
    /// </summary>
    double Stretch(double x)
    {
        double z = (Cfg.Zoom - 1) * _zoom, r = ZoomRange, d = Math.Abs(x - _mouse);
        double g = d < r ? d + z * (d / 2 + r / (2 * Math.PI) * Math.Sin(Math.PI * d / r)) : d + z * r / 2;
        return _mouse + Math.Sign(x - _mouse) * g;
    }

    public void Wake()
    {
        if (_running) return;
        _running = true;
        _last = TimeSpan.Zero;
        CompositionTarget.Rendering += Frame;
    }

    void Frame(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        double dt = _last == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        bool busy = Step(dt);
        InvalidateVisual();
        if (!busy)
        {
            _running = false;
            CompositionTarget.Rendering -= Frame;
        }
    }

    static bool Approach(ref double v, double to, double dt, double tau)
    {
        if (v == to) return false;
        if (dt > 100) { v = to; return true; }
        v += (to - v) * (1 - Math.Exp(-dt / tau));
        if (Math.Abs(v - to) < 0.002) v = to;
        return true;
    }

    /// <summary>Is the cursor over the panel or over a grown icon?</summary>
    public bool Hit(Point p)
    {
        var (a, d) = Local(p);
        if (d < Cfg.Stack || Body.IsEmpty) return false;
        var (b0, _) = Local(Body.TopLeft); var (b1, _) = Local(Body.BottomRight);
        double lo = Math.Min(b0, b1), hi = Math.Max(b0, b1);
        if (a < lo || a > hi) return false;
        if (d <= Cfg.Base + 2 * Pad + IconSize) return true;
        foreach (var s in Slots) if (_zoom > 0.05 && s.Drawn.Contains(p)) return true;
        return false;
    }

    /// <summary>The icon seen at this point right now. Hover is only as fresh as the last frame, which is too old for a quick press.</summary>
    /// <param name="lines">Separators too: they can be dragged, but not clicked.</param>
    public Slot? At(Point p, bool lines = false)
    {
        if (!Hit(p) || HideAmount >= 0.5) return null;
        double a = Local(p).along;
        foreach (var s in Slots)
        {
            if (s.Leaving || s.Placeholder || s.Item.Kind == ItemKind.Separator && !lines || s.Drawn.IsEmpty) continue;
            double x = Local(s.Drawn.TopLeft).along, y = Local(s.Drawn.BottomRight).along, half = Cfg.Spacing / 2.0;
            if (a >= Math.Min(x, y) - half && a <= Math.Max(x, y) + half) return s;
        }
        return null;
    }

    /// <summary>Advance the animation; false when everything has come to rest.</summary>
    public bool Step(double dt)
    {
        bool busy = false;
        double real = dt, hideDt = Cfg.HideSpeed <= 0 ? 1000 : dt * Cfg.HideSpeed;
        dt = Cfg.Speed <= 0 ? 1000 : dt * Cfg.Speed; // zero speed: jump straight to the end
        Layout(out var start, out var end);
        var cur = Pointer();
        Inside = cur is { } c && HideAmount < 0.5 && Hit(c);
        Hover = null;
        if (Inside)
        {
            double a = Math.Clamp(Local(cur!.Value).along, start, end);
            if (_zoom < 0.05) _mouse = a;
            else if (Math.Abs(a - _mouse) > 0.05) { _mouse += (a - _mouse) * (1 - Math.Exp(-real / 0.012)); busy = true; }
            // a point on screen belongs to the item whose stretched cell covers it
            if (!Dragging) Hover = Slots.FirstOrDefault(s => !s.Leaving && !s.Placeholder && a >= Stretch(s.Left) && a <= Stretch(s.Right));
        }
        if (Hover?.Item.Kind == ItemKind.Separator) Hover = null;

        busy |= Approach(ref _zoom, Inside && !Dragging ? 1 : 0, dt, 0.06);
        double h = HideAmount;
        busy |= Approach(ref h, WantHidden ? 1 : 0, hideDt, 0.07);
        HideAmount = h;
        if (Hover != null) _labelSlot = Hover;
        busy |= Approach(ref _label, Hover != null && Cfg.Labels ? 1 : 0, dt, 0.05);

        for (int i = Slots.Count - 1; i >= 0; i--)
        {
            var s = Slots[i];
            double to = s.Leaving ? 0 : 1;
            if (s.Delay > 0) { s.Delay -= dt; busy = true; if (!s.Leaving) continue; }
            if (s.Presence != to)
            {
                s.Presence = Math.Clamp(s.Presence + Math.Sign(to - s.Presence) * dt / 0.2, 0, 1);
                busy = true;
                if (s.Leaving && s.Presence == 0) { Slots.RemoveAt(i); continue; }
            }
            double on = s.Windows.Count > 0 ? 1 : s.Back != null && !Cfg.BackApart ? 0.5 : 0, lit = Active(s) ? 1 : 0;
            double small = Aside(s) ? 1 : 0;
            if (s.Small < 0) { s.Small = small; busy = true; } else busy |= Approach(ref s.Small, small, dt, 0.07);
            if (s.On < 0 || !Cfg.OpenFade) { if (s.On != on || s.Lit != lit) busy = true; s.On = on; s.Lit = lit; }
            else { busy |= Approach(ref s.On, on, dt, 0.09); busy |= Approach(ref s.Lit, lit, dt, 0.09); }
            if (s.Shift != 0) { s.Shift *= Math.Exp(-dt / 0.06); if (Math.Abs(s.Shift) < 0.2) s.Shift = 0; busy = true; }
            if (s.Bounce >= 0) { s.Bounce += real; busy = true; if (s.Bounce > 1.5) s.Bounce = -1; }
        }
        Layout(out start, out end);
        Place(start, end);
        return busy;
    }

    void Place(double start, double end)
    {
        double slide = Ease(HideAmount) * (Cfg.Base + 2 * Pad + IconSize + 30);
        var b = Map(Stretch(start) - Pad, Stretch(end) + Pad, Cfg.Base - slide, Cfg.Base + 2 * Pad + IconSize - slide);
        bool rest = _zoom == 0;
        double px = Px;
        foreach (var s in Slots)
        {
            double l = Stretch(s.Left), r = Stretch(s.Right), w = s.Right - s.Left;
            double k = w > 0.01 ? (r - l) / w : 1, less = Less * Math.Max(0, s.Small), size = IconSize * (1 - less) * k * (0.4 + 0.6 * Ease(s.Presence));
            double mid = (l + r) / 2 + s.Shift, d = Cfg.Base + Pad - slide + IconSize * less / 2;
            if (s.Bounce >= 0) d += Math.Abs(Math.Sin(s.Bounce / 0.5 * Math.PI)) * IconSize * 0.3 * (1 - s.Bounce / 1.5);
            if (Cfg.OpenLook == OpenLook.Focus && s.Lit > 0 && _zoom < 1)
            {
                // the active one is larger, as far as the neighbours leave room
                double more = Math.Min(size * 0.16, Spacing + size * 0.04) * s.Lit * (1 - _zoom);
                size += more; d -= Math.Min(more / 2, Pad * 0.3);
            }
            var q = Map(mid - size / 2, mid + size / 2, d, d + size);
            // whole pixels at rest: this is what keeps small icons sharp
            if (rest && s.Shift == 0) { double n = Math.Round(size * px) / px; q = new Rect(Math.Round(q.X * px) / px, Math.Round(q.Y * px) / px, n, n); }
            s.Drawn = q;
        }
        if (b != Body) { Body = b; BodyMoved?.Invoke(b); }
    }

    /// <summary>Where a dropped item would go: index in Slots.</summary>
    public int IndexAt(Point p)
    {
        double a = Local(p).along;
        for (int i = 0; i < Slots.Count; i++) if (a < (Slots[i].Left + Slots[i].Right) / 2) return i;
        return Slots.Count;
    }

    /// <summary>Move an item in the list and let every item glide from where it was.</summary>
    public void Move(Slot s, int to)
    {
        int from = Slots.IndexOf(s);
        if (to > from) to--;
        if (to == from) return;
        var old = Slots.ToDictionary(x => x, x => x.Left + x.Shift);
        Slots.RemoveAt(from);
        Slots.Insert(Math.Clamp(to, 0, Slots.Count), s);
        Layout(out _, out _);
        foreach (var x in Slots) x.Shift = old[x] - x.Left;
        Wake();
    }

    bool Active(Slot s) => Foreground != IntPtr.Zero && s.Windows.Any(w => w.Handle == Foreground);

    /// <summary>In the focus look closed programs step back until the mouse comes; folders and tools stay as they are.</summary>
    double Dim(Slot s) => s is { Pinned: false, Back: not null, Windows.Count: 0 } ? 1 - (1 - _zoom) * 0.4 : Cfg.OpenLook != OpenLook.Focus || s.Item.Kind != ItemKind.App || s.Target.Folder != null || Quick.Is(s.Item.Path) || s.Parent != null ? 1
        : 1 - (1 - _zoom) * (1 - (0.45 + 0.4 * Math.Max(0, s.On) + 0.15 * s.Lit));

    bool LightPanel => (Style_.Dot.R + Style_.Dot.G + Style_.Dot.B) / 3 < 110; // dark marks: a light panel

    OpenMarks Marks()
    {
        bool plain = Style_ is { Form: Form.Panel, Skin: null, Glass: false };
        return new()
        {
            Look = Cfg.OpenLook, Edge = Cfg.Edge, Pad = Pad, Spacing = Spacing, Px = Px, Power = Cfg.OpenPower, Light = LightPanel, Round = Cfg.Shape == IconShape.Circle,
            Body = Body, Corner = plain ? (Style_.Round >= 0 ? Style_.Round : Cfg.Radius * _k) : Style_.Glass ? 8 : -1, Bare = Style_.Glass || Style_.NoBody || Style_.Skin != null
        };
    }

    OpenMarks.One Mark_(Slot s) => new(s.Drawn, OpenMarks.Pick(Cfg, LightPanel, Style_.Dot, () => s.Main), Math.Max(0, s.On) * Ease(s.Presence), s.Lit, s.Windows.Count);

    static SolidColorBrush Br(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    protected override void OnRender(DrawingContext dc)
    {
        if (Cfg == null || Body.IsEmpty || HideAmount >= 1) return;
        double px = Px;
        // nearly invisible, but it catches the mouse: the panel itself and the strip down to the screen edge
        var (a0, _) = Local(Body.TopLeft); var (a1, _) = Local(Body.BottomRight);
        if (HideAmount < 0.5) dc.DrawRectangle(Br(Color.FromArgb(1, 0, 0, 0)), null, Map(Math.Min(a0, a1), Math.Max(a0, a1), Cfg.Stack, Cfg.Base + 2 * Pad + IconSize));

        Style_.DrawBody(dc, Body, Cfg.Radius * _k, Cfg.Opacity, px, Cfg.Edge, Style_.Form is Form.Islands or Form.Cells ? Parts() : null);

        // an unfolded folder and its contents share one background
        for (int i = 0; i < Slots.Count; i++)
        {
            int n = i;
            while (n + 1 < Slots.Count && Slots[n + 1].Parent == Slots[i]) n++;
            if (n == i) continue;
            double slide = Ease(HideAmount) * (Cfg.Base + 2 * Pad + IconSize + 30), m = Math.Min(Pad * 0.55, 7);
            var c = Style_.Dot; c.A = 34;
            dc.DrawRoundedRectangle(Br(c), null, Map(Stretch(Slots[i].Left), Stretch(Slots[n].Right), Cfg.Base + Pad - m - slide, Cfg.Base + Pad + IconSize + m - slide), 12 * _k, 12 * _k);
            i = n;
        }

        bool classic = Cfg.OpenLook == OpenLook.Classic;
        var marks = classic || Cfg.OpenLook == OpenLook.None ? null : Marks();
        bool Marked(Slot s) => s is { Hidden: false, Placeholder: false, Presence: > 0, On: > 0 } && s.Item.Kind != ItemKind.Separator;
        if (classic && Cfg.Glow) DrawOpen(dc, px);
        else if (marks != null) foreach (var s in Slots) if (Marked(s)) marks.Under(dc, Mark_(s));

        if (Slots.FirstOrDefault(s => s.Lead > 0) is { } first)
        {
            double slide = Ease(HideAmount) * (Cfg.Base + 2 * Pad + IconSize + 30), lo = Cfg.Base + Pad - slide, m = Stretch(first.Left - first.Lead * _k / 2);
            var c = Style_.Dot; c.A = (byte)(80 * Math.Clamp(first.Small, 0, 1)); m = Math.Round(m * px) / px;
            dc.DrawRectangle(Br(c), null, Map(m, m + Math.Max(1, Math.Round(1.25 * px)) / px, lo + IconSize * 0.2, lo + IconSize * 0.8));
        }
        foreach (var s in Slots)
        {
            if (s.Hidden || s.Placeholder || s.Presence <= 0) continue;
            double seen = Ease(s.Presence) * Dim(s);
            if (seen < 1) dc.PushOpacity(seen);
            if (s.Item.Kind == ItemKind.Separator) DrawSeparator(dc, s, px);
            else if (s.Icon != null) dc.DrawImage(s.Icon.Get(s.Drawn.Width * px, _zoom == 0 && s.Presence == 1 && s.Small is 0 or 1 && (Cfg.OpenLook != OpenLook.Focus || s.Lit is 0 or 1)), s.Drawn);
            else dc.DrawRoundedRectangle(Br(Color.FromArgb(60, 140, 145, 155)), null, s.Drawn, 10, 10);
            if (s.Badge > 0) DrawBadge(dc, s, px);
            if (classic && Cfg.Mark != Mark.None && s.Windows.Count > 0) DrawDot(dc, s, px);
            if (seen < 1) dc.Pop();
            if (marks != null && Marked(s)) marks.Over(dc, Mark_(s));
        }
        if (_label > 0.01 && _labelSlot is { } ls && Slots.Contains(ls)) DrawLabel(dc, ls, px);
    }

    /// <summary>
    /// Open programs stand out: those that are only running share one plate, a kept one has its own, and the active one is lit brighter.
    /// </summary>
    void DrawOpen(DrawingContext dc, double px)
    {
        double slide = Ease(HideAmount) * (Cfg.Base + 2 * Pad + IconSize + 30), m = Math.Min(Pad * 0.6, 7), r = 12 * _k;
        bool light = (Style_.Dot.R + Style_.Dot.G + Style_.Dot.B) / 3 < 110; // dark marks: a light panel
        var glow = light ? Color.FromRgb(0x00, 0x9A, 0x6A) : Color.FromRgb(0x00, 0xF5, 0xA0);
        // an icon that is only appearing is still narrower than the gaps around it: nothing to light up yet
        bool Open(Slot s) => s is { Leaving: false, Hidden: false, Parent: null } && s.Windows.Count > 0 && Stretch(s.Right) - Stretch(s.Left) > Cfg.Spacing;
        // whole pixels, and never into the neighbour's cell
        Rect Plate(int a, int b)
        {
            double side = Math.Min(m, Cfg.Spacing / 2.0 - 0.5);
            var q = Map(Stretch(Slots[a].Left) + Slots[a].Shift + Cfg.Spacing / 2.0 - side, Stretch(Slots[b].Right) + Slots[b].Shift - Cfg.Spacing / 2.0 + side, Cfg.Base + Pad - m - slide, Cfg.Base + Pad + IconSize + m - slide);
            return new Rect(new Point(Math.Round(q.Left * px) / px, Math.Round(q.Top * px) / px), new Point(Math.Round(q.Right * px) / px, Math.Round(q.Bottom * px) / px));
        }
        Color A(byte a) => Color.FromArgb(a, glow.R, glow.G, glow.B);
        for (int i = 0; i < Slots.Count; i++)
        {
            if (!Open(Slots[i])) continue;
            int n = i;
            if (!Slots[i].Pinned) while (n + 1 < Slots.Count && Open(Slots[n + 1]) && !Slots[n + 1].Pinned) n++;
            dc.DrawRoundedRectangle(Br(A(38)), new Pen(Br(A(70)), 1 / px), Plate(i, n), r, r);
            for (int j = i; j <= n; j++)
                if (Slots[j].Windows.Any(w => w.Handle == Foreground)) dc.DrawRoundedRectangle(Br(A(80)), new Pen(Br(A(230)), 1.5), Plate(j, j), r, r);
            i = n;
        }
    }

    void DrawBadge(DrawingContext dc, Slot s, double px)
    {
        double d = s.Drawn.Width * 0.42;
        var t = new FormattedText(s.Badge > 99 ? "99" : s.Badge.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), d * 0.66, Brushes.White, px);
        double w = Math.Max(d, t.Width + d * 0.45);
        var r = new Rect(s.Drawn.Right - w + d * 0.22, s.Drawn.Top - d * 0.18, w, d);
        dc.DrawRoundedRectangle(Br(Color.FromRgb(0xE5, 0x3E, 0x4F)), new Pen(Br(Color.FromArgb(90, 0, 0, 0)), 1 / px), r, d / 2, d / 2);
        dc.DrawText(t, new Point(r.Left + (w - t.Width) / 2, r.Top + (d - t.Height) / 2));
    }

    /// <summary>Separate pieces of the panel: groups between separators, or one piece per icon.</summary>
    List<Rect> Parts()
    {
        var res = new List<Rect>();
        double slide = Ease(HideAmount) * (Cfg.Base + 2 * Pad + IconSize + 30), d0 = Cfg.Base - slide, d1 = d0 + 2 * Pad + IconSize;
        if (Style_.Form == Form.Cells)
        {
            foreach (var s in Slots)
                if (s is { Hidden: false, Placeholder: false } && s.Item.Kind != ItemKind.Separator && s.Presence > 0.3)
                { var r = s.Drawn; double g = Math.Max(1, Math.Min(Pad * 0.55, Spacing / 2 - 1)); r.Inflate(g, g); res.Add(r); }
            return res;
        }
        double? from = null; double to = 0;
        foreach (var s in Slots)
        {
            if (s.Item.Kind == ItemKind.Separator && !s.Placeholder && s.Presence > 0.5)
            {
                if (from is { } f) res.Add(Map(f - Pad, to + Pad, d0, d1));
                from = null;
                continue;
            }
            from ??= Stretch(s.Left); to = Stretch(s.Right);
        }
        if (from is { } l) res.Add(Map(l - Pad, to + Pad, d0, d1));
        return res;
    }

    /// <summary>What a separator looks like while it is carried.</summary>
    public ImageSource Line()
    {
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 100, 100));
            // light with a dark edge: seen over any window
            dc.DrawRoundedRectangle(Brushes.White, new Pen(Br(Color.FromArgb(120, 0, 0, 0)), 1.5), Horizontal ? new Rect(47, 10, 6, 80) : new Rect(10, 47, 80, 6), 3, 3);
        }
        var img = new DrawingImage(g); img.Freeze();
        return img;
    }

    void DrawSeparator(DrawingContext dc, Slot s, double px)
    {
        if (Style_.Form == Form.Islands) return;
        double slide = Ease(HideAmount) * (Cfg.Base + 2 * Pad + IconSize + 30);
        double mid = (Stretch(s.Left) + Stretch(s.Right)) / 2 + s.Shift, lo = Cfg.Base + Pad - slide, hi = lo + IconSize;
        if (Style_.SkinSeparator is { } img)
        {
            double w = Horizontal ? img.PixelWidth * IconSize / img.PixelHeight : img.PixelHeight * IconSize / img.PixelWidth;
            w = Math.Min(w, Spacing + 10 * _k);
            dc.DrawImage(img, Map(mid - w / 2, mid + w / 2, lo, hi));
            return;
        }
        var c = Style_.Dot; c.A = 60;
        double t = Math.Max(1, Math.Round(1.25 * px)) / px, m = Math.Round(mid * px) / px;
        dc.DrawRectangle(Br(c), null, Map(m, m + t, lo + IconSize * 0.14, hi - IconSize * 0.14));
    }

    void DrawDot(DrawingContext dc, Slot s, double px)
    {
        bool active = s.Windows.Any(w => w.Handle == Foreground);
        double slide = Ease(HideAmount) * (Cfg.Base + 2 * Pad + IconSize + 30);
        double t = Math.Clamp(Pad * 0.32, 2.5, 4), len = Cfg.Mark == Mark.Bar ? (active ? IconSize * 0.5 : IconSize * 0.22) : active ? t * 4 : t;
        double mid = (Stretch(s.Left) + Stretch(s.Right)) / 2 + s.Shift, d = Cfg.Base + (Pad - t) / 2 - slide;
        mid = Math.Round((mid - len / 2) * px) / px;
        var c = Style_.Dot; if (!active) c.A = (byte)(c.A * 0.7);
        var r = Map(mid, mid + len, d, d + t);
        dc.DrawRoundedRectangle(Br(c), Style_.Glass || Style_.NoBody || Style_.Skin != null ? new Pen(Br(Color.FromArgb(50, 0, 0, 0)), 1 / px) : null, r, t / 2, t / 2);
    }

    void DrawLabel(DrawingContext dc, Slot s, double px)
    {
        var text = s.Windows.Count == 1 && !s.Pinned ? s.Windows[0].Title : s.Item.Name;
        if (text == "") return;
        if (_texts.Count > 100) _texts.Clear();
        if (!_texts.TryGetValue(text + px + "/" + Cfg.LabelSize, out var ft))
            _texts[text + px + "/" + Cfg.LabelSize] = ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal), Cfg.LabelSize, Brushes.White, px)
            { MaxTextWidth = 18 * Cfg.LabelSize, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        ft.SetForegroundBrush(Br(Style_.LabelText));
        double w = ft.Width + 22, h = ft.Height + 11;
        var i = s.Drawn;
        const double g = 9;
        var (x, y) = Cfg.Edge switch
        {
            Edge.Bottom => (i.X + i.Width / 2 - w / 2, i.Top - g - h),
            Edge.Top => (i.X + i.Width / 2 - w / 2, i.Bottom + g),
            Edge.Left => (i.Right + g, i.Y + i.Height / 2 - h / 2),
            _ => (i.Left - g - w, i.Y + i.Height / 2 - h / 2)
        };
        x = Math.Clamp(x, 4, Math.Max(4, ActualWidth - w - 4));
        x = Math.Round(x * px) / px; y = Math.Round(y * px) / px;
        dc.PushOpacity(_label);
        dc.DrawRoundedRectangle(Br(Style_.LabelBack), new Pen(Br(Color.FromArgb(40, 128, 128, 128)), 1 / px), new Rect(x, y, w, h), 8, 8);
        dc.DrawText(ft, new Point(x + 11, y + 5));
        dc.Pop();
    }
}
