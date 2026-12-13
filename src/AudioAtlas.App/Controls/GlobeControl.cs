using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AudioAtlas.Core;

namespace AudioAtlas.App.Controls;

/// <summary>The globe's colours (Radio Atlas's map colours, with the theme's accent and text).</summary>
public sealed record GlobeColors(Color Background, Color Sphere, Color Land, Color Grid, Color Outline, Color Signal, Color Accent, Color Text)
{
    public static GlobeColors For(ThemePalette p) => p.Dark
        ? new(Color.Parse("#090a0c"), Color.Parse("#11151a"), Color.Parse("#283039"), Color.Parse("#7d8791"), Color.Parse("#9099a3"),
              Color.Parse("#d9dee3"), Color.Parse(p.Accent), Color.Parse(p.BrightForeground))
        : new(Color.Parse("#e7e6e1"), Color.Parse("#d2d0ca"), Color.Parse("#a9aaa6"), Color.Parse("#3f454a"), Color.Parse("#3c4247"),
              Color.Parse("#202428"), Color.Parse(p.Accent), Color.Parse(p.Foreground));
}

/// <summary>
/// The interactive globe, after Radio Atlas's: an orthographic world with countries, a graticule and
/// a dot ("signal") per station. Drag or flick to turn it (a flick coasts, then highlights the
/// station it lands near), scroll or use the buttons to zoom, click a signal to play it or a country
/// to browse it. Everything is drawn here from <see cref="GlobeView"/> projections each frame.
/// </summary>
public sealed class GlobeControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<Station>?> StationsProperty =
        AvaloniaProperty.Register<GlobeControl, IReadOnlyList<Station>?>(nameof(Stations));
    public static readonly StyledProperty<string?> SelectedUuidProperty =
        AvaloniaProperty.Register<GlobeControl, string?>(nameof(SelectedUuid));
    public static readonly StyledProperty<string?> ActiveCountryProperty =
        AvaloniaProperty.Register<GlobeControl, string?>(nameof(ActiveCountry));
    public static readonly StyledProperty<GlobeColors?> ColorsProperty =
        AvaloniaProperty.Register<GlobeControl, GlobeColors?>(nameof(Colors));
    public static readonly StyledProperty<FontFamily> MonoFontProperty =
        AvaloniaProperty.Register<GlobeControl, FontFamily>(nameof(MonoFont), FontFamily.Default);

    private const double HitRadius = 12;
    private const double TapSlop = 4;

    private static readonly float[][] s_grid = BuildGrid();
    private Point _pressPoint;
    private Point _lastPoint;
    private bool _pressed, _dragging, _caughtCoast;
    private readonly List<(long Ticks, Point Point)> _samples = [];
    private double _vx, _vy;
    private bool _coasting;
    private TimeSpan? _lastFrame;
    private bool _frameRequested;
    private (double From, double To, TimeSpan Start, TimeSpan Length)? _zoomAnimation;
    private (double FromLat, double FromLon, double ToLat, double ToLon, TimeSpan Start, TimeSpan Length)? _focusAnimation;
    private bool _detail;
    private Station? _hovered;
    private Point _hoverPoint;
    private Station? _landing;
    private (Station Station, double X, double Y)[] _visible = [];
    private int _visibleCount;

    static GlobeControl()
    {
        AffectsRender<GlobeControl>(StationsProperty, SelectedUuidProperty, ActiveCountryProperty, ColorsProperty);
        FocusableProperty.OverrideDefaultValue<GlobeControl>(true);
    }

    public GlobeControl()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.SizeAll);
    }

    public IReadOnlyList<Station>? Stations { get => GetValue(StationsProperty); set => SetValue(StationsProperty, value); }
    public string? SelectedUuid { get => GetValue(SelectedUuidProperty); set => SetValue(SelectedUuidProperty, value); }
    public string? ActiveCountry { get => GetValue(ActiveCountryProperty); set => SetValue(ActiveCountryProperty, value); }
    public GlobeColors? Colors { get => GetValue(ColorsProperty); set => SetValue(ColorsProperty, value); }
    public FontFamily MonoFont { get => GetValue(MonoFontProperty); set => SetValue(MonoFontProperty, value); }

    public double CentreLatitude { get; private set; } = 18;
    public double CentreLongitude { get; private set; } = -20;
    public double Scale { get; private set; } = 1;

    public bool CanZoomIn => TargetScale < Globe.MaximumScale - 0.001;
    public bool CanZoomOut => TargetScale > Globe.MinimumScale + 0.001;
    private double TargetScale => _zoomAnimation?.To ?? Scale;

    /// <summary>A signal was clicked.</summary>
    public event Action<Station>? StationActivated;
    /// <summary>A country was clicked (its code and name).</summary>
    public event Action<string, string>? CountryActivated;
    /// <summary>The view moved or zoomed (for the zoom buttons' state).</summary>
    public event Action? ViewChanged;

    // ---- Moving the view ---------------------------------------------------------------------

    public void ZoomIn() => ZoomBy(1.5);
    public void ZoomOut() => ZoomBy(1 / 1.5);

    public void ZoomBy(double factor)
    {
        StopCoasting(clearLanding: true);
        _hovered = null;
        var target = Math.Clamp(TargetScale * factor, Globe.MinimumScale, Globe.MaximumScale);
        if (Math.Abs(target - Scale) < 0.001) { _zoomAnimation = null; return; }
        _zoomAnimation = (Scale, target, TimeSpan.Zero, TimeSpan.FromMilliseconds(180)); // starts at the next frame
        RequestFrame();
        ViewChanged?.Invoke();
    }

    /// <summary>Turns the globe to put a place in the middle (a short glide unless <paramref name="instant"/>).</summary>
    public void Focus(double latitude, double longitude, bool instant = false)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude)) return;
        StopCoasting(clearLanding: true);
        latitude = Math.Clamp(latitude, -Globe.MaximumLatitude, Globe.MaximumLatitude);
        longitude = Globe.WrapLongitude(longitude);
        if (instant || !IsEffectivelyVisible || Bounds.Width <= 0)
        {
            _focusAnimation = null;
            (CentreLatitude, CentreLongitude) = (latitude, longitude);
            InvalidateVisual();
            return;
        }
        // Go the short way round.
        var toLon = CentreLongitude + Globe.WrapLongitude(longitude - CentreLongitude);
        _focusAnimation = (CentreLatitude, CentreLongitude, latitude, toLon, TimeSpan.Zero, TimeSpan.FromMilliseconds(420));
        RequestFrame();
    }

    public void FocusCountry(string code)
    {
        if (WorldMap.Detailed.Centre(code) is { } c) Focus(c.Latitude, c.Longitude);
    }

    /// <summary>Sets the view outright (for pictures and tests).</summary>
    public void SetView(double latitude, double longitude, double scale)
    {
        StopCoasting(clearLanding: true);
        _zoomAnimation = null;
        _focusAnimation = null;
        CentreLatitude = Math.Clamp(latitude, -Globe.MaximumLatitude, Globe.MaximumLatitude);
        CentreLongitude = Globe.WrapLongitude(longitude);
        Scale = Math.Clamp(scale, Globe.MinimumScale, Globe.MaximumScale);
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    /// <summary>Shows a station's name beside its signal, as when the pointer rests on it (for pictures).</summary>
    public void ShowTip(Station? station)
    {
        _landing = station;
        InvalidateVisual();
    }

    private void StopCoasting(bool clearLanding)
    {
        _coasting = false;
        _vx = _vy = 0;
        if (clearLanding) _landing = null;
    }

    private void RequestFrame()
    {
        if (_frameRequested) return;
        if (TopLevel.GetTopLevel(this) is not { } top) { InvalidateVisual(); return; }
        _frameRequested = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan time)
    {
        _frameRequested = false;
        var seconds = _lastFrame is { } last ? (time - last).TotalSeconds : 0;
        _lastFrame = time;
        var more = false;

        if (_zoomAnimation is { } z)
        {
            if (z.Start == TimeSpan.Zero) _zoomAnimation = z = z with { Start = time };
            var t = Math.Clamp((time - z.Start) / z.Length, 0, 1);
            var eased = 1 - Math.Pow(1 - t, 3);
            Scale = z.From + (z.To - z.From) * eased;
            if (t >= 1) _zoomAnimation = null; else more = true;
            ViewChanged?.Invoke();
        }

        if (_focusAnimation is { } f)
        {
            if (f.Start == TimeSpan.Zero) _focusAnimation = f = f with { Start = time };
            var t = Math.Clamp((time - f.Start) / f.Length, 0, 1);
            var eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            CentreLatitude = f.FromLat + (f.ToLat - f.FromLat) * eased;
            CentreLongitude = Globe.WrapLongitude(f.FromLon + (f.ToLon - f.FromLon) * eased);
            if (t >= 1) _focusAnimation = null; else more = true;
        }

        if (_coasting)
        {
            if (seconds is > 0 and <= 0.1)
            {
                var step = Globe.Coast(CentreLatitude, CentreLongitude, _vx, _vy, seconds, Scale);
                (CentreLatitude, CentreLongitude, _vx, _vy) = (step.Latitude, step.Longitude, step.Vx, step.Vy);
                if (!step.Active) FinishCoasting();
            }
            else if (seconds > 0.1) FinishCoasting(); // the app stalled: don't jump
            if (_coasting) more = true;
        }

        InvalidateVisual();
        if (more) RequestFrame();
        else _lastFrame = null;
    }

    private void FinishCoasting()
    {
        _coasting = false;
        _vx = _vy = 0;
        _hovered = null;
        if (Stations is { } stations)
            _landing = Globe.NearestVisible(stations, new GlobeView(CentreLatitude, CentreLongitude), SelectedUuid, Bounds.Width, Bounds.Height, Scale);
    }

    // ---- Pointer -----------------------------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        Focus();
        _caughtCoast = _coasting;
        StopCoasting(clearLanding: true);
        _zoomAnimation = null;
        _focusAnimation = null;
        _pressed = true;
        _dragging = false;
        _pressPoint = _lastPoint = point.Position;
        _samples.Clear();
        _samples.Add((DateTime.UtcNow.Ticks, point.Position));
        _hovered = null;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_pressed)
        {
            if (!_dragging && Distance(position, _pressPoint) > TapSlop)
            {
                _dragging = true;
                Cursor = new Cursor(StandardCursorType.DragMove);
            }
            if (_dragging)
            {
                var delta = position - _lastPoint;
                (CentreLatitude, CentreLongitude) = Globe.Rotate(CentreLatitude, CentreLongitude, delta.X, delta.Y, Scale);
                var now = DateTime.UtcNow.Ticks;
                _samples.Add((now, position));
                _samples.RemoveAll(s => now - s.Ticks > TimeSpan.TicksPerMillisecond * 100);
                InvalidateVisual();
            }
            _lastPoint = position;
            return;
        }
        _hoverPoint = position;
        var hovered = StationAt(position);
        if (!ReferenceEquals(hovered, _hovered))
        {
            _hovered = hovered;
            Cursor = new Cursor(hovered is null ? StandardCursorType.SizeAll : StandardCursorType.Hand);
            InvalidateVisual();
        }
        else if (hovered is not null) InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pressed) return;
        _pressed = false;
        e.Pointer.Capture(null);
        Cursor = new Cursor(StandardCursorType.SizeAll);
        var position = e.GetPosition(this);
        if (!_dragging)
        {
            if (!_caughtCoast) ActivateAt(position);
            return;
        }
        _dragging = false;
        // The release velocity: over the last 100 ms of movement.
        var now = DateTime.UtcNow.Ticks;
        _samples.RemoveAll(s => now - s.Ticks > TimeSpan.TicksPerMillisecond * 100);
        if (_samples.Count >= 2)
        {
            var (t0, p0) = _samples[0];
            var seconds = (now - t0) / (double)TimeSpan.TicksPerSecond;
            if (seconds > 0.004)
            {
                var (vx, vy) = Globe.LaunchVelocity((position.X - p0.X) / seconds, (position.Y - p0.Y) / seconds);
                if (vx != 0 || vy != 0)
                {
                    (_vx, _vy, _coasting) = (vx, vy, true);
                    _lastFrame = null;
                    RequestFrame();
                    return;
                }
            }
        }
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hovered is null) return;
        _hovered = null;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        StopCoasting(clearLanding: true);
        _zoomAnimation = null;
        _hovered = null;
        // One notch is a delta of 1 here (120 in Qt's units, where Radio Atlas divides by 720).
        Scale = Math.Clamp(Scale * Math.Exp(e.Delta.Y / 6), Globe.MinimumScale, Globe.MaximumScale);
        InvalidateVisual();
        ViewChanged?.Invoke();
        e.Handled = true;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private void ActivateAt(Point position)
    {
        _landing = null;
        if (StationAt(position) is { } station)
        {
            StationActivated?.Invoke(station);
            return;
        }
        var radius = Globe.Radius(Bounds.Width, Bounds.Height, Scale);
        var view = new GlobeView(CentreLatitude, CentreLongitude);
        if (view.Unproject((position.X - Bounds.Width / 2) / radius, -(position.Y - Bounds.Height / 2) / radius) is not { } place) return;
        var map = _detail ? WorldMap.Detailed : WorldMap.World;
        if (map.CountryAt(place.Latitude, place.Longitude) is { } country) CountryActivated?.Invoke(country.Code, country.Name);
        InvalidateVisual();
    }

    /// <summary>The signal under a point (the nearest within 12 px), from the last frame drawn.</summary>
    public Station? StationAt(Point p)
    {
        Station? nearest = null;
        var best = HitRadius * HitRadius;
        for (var i = 0; i < _visibleCount; i++)
        {
            var (s, x, y) = _visible[i];
            var d = (x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y);
            if (d > best) continue;
            best = d;
            nearest = s;
        }
        return nearest;
    }

    /// <summary>Where a station's signal is drawn, or null when it's on the far side or off screen.</summary>
    public Point? PointOf(Station station)
    {
        if (station.Latitude is not { } lat || station.Longitude is not { } lon) return null;
        var p = new GlobeView(CentreLatitude, CentreLongitude).Project(lat, lon);
        if (!p.Visible) return null;
        var r = Globe.Radius(Bounds.Width, Bounds.Height, Scale);
        return new Point(Bounds.Width / 2 + p.X * r, Bounds.Height / 2 - p.Y * r);
    }

    // ---- Drawing -----------------------------------------------------------------------------

    public override void Render(DrawingContext ctx)
    {
        var colors = Colors ?? GlobeColors.For(BuiltInThemes.Dark);
        var (w, h) = (Bounds.Width, Bounds.Height);
        ctx.FillRectangle(new SolidColorBrush(colors.Background), new Rect(Bounds.Size));
        var radius = Globe.Radius(w, h, Scale);
        if (!(radius > 0) || !double.IsFinite(radius)) return;
        var centre = new Point(w / 2, h / 2);
        var view = new GlobeView(CentreLatitude, CentreLongitude);
        _detail = Globe.UseDetail(_detail, Scale);

        // The sphere, lit from the upper left.
        var sphere = new RadialGradientBrush
        {
            GradientOrigin = new RelativePoint(0.5 - 0.28 / 2, 0.5 - 0.32 / 2, RelativeUnit.Relative),
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Lighter(colors.Sphere, 1.7), 0),
                new GradientStop(colors.Sphere, 0.62),
                new GradientStop(Darker(colors.Sphere, 1.8), 1),
            },
        };
        ctx.DrawEllipse(sphere, null, centre, radius, radius);

        DrawGrid(ctx, view, centre, radius, colors);
        DrawCountries(ctx, view, centre, radius, colors, w, h);
        DrawSignals(ctx, view, centre, radius, colors, w, h);
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(colors.Outline, 0.52), 1.1), centre, radius, radius);
        DrawTip(ctx, colors, w, h);
    }

    private static float[][] BuildGrid()
    {
        var lines = new List<float[]>();
        for (var lat = -60; lat <= 60; lat += 30)
        {
            var line = new List<float>();
            for (var lon = -180; lon <= 180; lon += 3) Add(line, lat, lon);
            lines.Add([.. line]);
        }
        for (var lon = -150; lon <= 180; lon += 30)
        {
            var line = new List<float>();
            for (var lat = -90; lat <= 90; lat += 3) Add(line, lat, lon);
            lines.Add([.. line]);
        }
        return [.. lines];

        static void Add(List<float> line, double lat, double lon)
        {
            var v = Vec3.FromLatLon(lat, lon);
            line.Add((float)v.X); line.Add((float)v.Y); line.Add((float)v.Z);
        }
    }

    private static void DrawGrid(DrawingContext ctx, GlobeView view, Point centre, double radius, GlobeColors colors)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            foreach (var line in s_grid)
            {
                var drawing = false;
                for (var i = 0; i < line.Length; i += 3)
                {
                    var p = view.Project(line[i], line[i + 1], line[i + 2]);
                    if (!p.Visible)
                    {
                        if (drawing) g.EndFigure(false);
                        drawing = false;
                        continue;
                    }
                    var point = new Point(centre.X + p.X * radius, centre.Y - p.Y * radius);
                    if (!drawing) g.BeginFigure(point, false); else g.LineTo(point);
                    drawing = true;
                }
                if (drawing) g.EndFigure(false);
            }
        }
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(colors.Grid, 0.18), Math.Min(1.5, Math.Max(0.7, radius / 500))), geometry);
    }

    private void DrawCountries(DrawingContext ctx, GlobeView view, Point centre, double radius, GlobeColors colors, double w, double h)
    {
        var map = _detail ? WorldMap.Detailed : WorldMap.World;
        var active = ActiveCountry?.ToUpperInvariant();
        var fill = new StreamGeometry();
        var coast = new StreamGeometry();
        StreamGeometry? activeFill = null, activeCoast = null;
        using (var f = fill.Open())
        using (var c = coast.Open())
        {
            f.SetFillRule(FillRule.NonZero);
            foreach (var country in map.Countries)
            {
                if (country.Code == active)
                {
                    activeFill = new StreamGeometry();
                    activeCoast = new StreamGeometry();
                    using var af = activeFill.Open();
                    using var ac = activeCoast.Open();
                    af.SetFillRule(FillRule.NonZero);
                    foreach (var polygon in country.Polygons) Ring(af, ac, polygon, view, centre, radius, w, h);
                    continue;
                }
                foreach (var polygon in country.Polygons) Ring(f, c, polygon, view, centre, radius, w, h);
            }
        }
        ctx.DrawGeometry(new SolidColorBrush(colors.Land, 0.9), null, fill);
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(colors.Outline, 0.34), 0.7), coast);
        if (activeFill is not null && activeCoast is not null)
        {
            // Clip the active country: its thicker outline would spill past the globe's edge.
            using (ctx.PushGeometryClip(new EllipseGeometry(new Rect(centre.X - radius + 0.5, centre.Y - radius + 0.5, 2 * radius - 1, 2 * radius - 1))))
            {
                ctx.DrawGeometry(new SolidColorBrush(colors.Accent, 0.38), null, activeFill);
                ctx.DrawGeometry(null, new Pen(new SolidColorBrush(colors.Accent, 0.95), 1.5), activeCoast);
            }
        }
    }

    /// <summary>
    /// One outline: the visible stretches of coast, and for the fill each stretch closed along the
    /// globe's edge (the shorter way round), so land that runs over the horizon fills to the edge.
    /// </summary>
    private static void Ring(StreamGeometryContext fill, StreamGeometryContext coast, CountryPolygon polygon, GlobeView view, Point centre, double radius, double w, double h)
    {
        if (view.IsCulled(polygon.Cap, centre.X, centre.Y, radius, w, h)) return;
        var ring = polygon.Outline;
        var n = ring.Length / 3;
        if (n < 3) return;
        Span<double> px = n <= 2048 ? stackalloc double[n] : new double[n];
        Span<double> py = n <= 2048 ? stackalloc double[n] : new double[n];
        Span<double> pd = n <= 2048 ? stackalloc double[n] : new double[n];
        var hidden = -1;
        for (var i = 0; i < n; i++)
        {
            var p = view.Project(ring[3 * i], ring[3 * i + 1], ring[3 * i + 2]);
            (px[i], py[i], pd[i]) = (p.X, p.Y, p.Depth);
            if (p.Depth < 0 && hidden < 0) hidden = i;
        }
        Point Screen(double x, double y) => new(centre.X + x * radius, centre.Y - y * radius);

        if (hidden < 0)
        {
            fill.BeginFigure(Screen(px[0], py[0]), true);
            coast.BeginFigure(Screen(px[0], py[0]), false);
            for (var i = 1; i < n; i++)
            {
                fill.LineTo(Screen(px[i], py[i]));
                coast.LineTo(Screen(px[i], py[i]));
            }
            coast.LineTo(Screen(px[0], py[0]));
            fill.EndFigure(true);
            coast.EndFigure(false);
            return;
        }

        var (prevX, prevY, prevD) = (px[hidden], py[hidden], pd[hidden]);
        var drawing = false;
        var startAngle = 0.0;
        Point enter = default;
        for (var step = 1; step <= n; step++)
        {
            var i = (hidden + step) % n;
            var (x, y, d) = (px[i], py[i], pd[i]);
            var prevVisible = prevD >= 0;
            var visible = d >= 0;
            if (!prevVisible && visible)
            {
                var t = prevD / (prevD - d);
                var (ex, ey) = Normalise(prevX + (x - prevX) * t, prevY + (y - prevY) * t);
                startAngle = Math.Atan2(-ey, ex);
                enter = Screen(ex, ey);
                fill.BeginFigure(enter, true);
                coast.BeginFigure(enter, false);
                fill.LineTo(Screen(x, y));
                coast.LineTo(Screen(x, y));
                drawing = true;
            }
            else if (prevVisible && visible && drawing)
            {
                fill.LineTo(Screen(x, y));
                coast.LineTo(Screen(x, y));
            }
            else if (prevVisible && !visible && drawing)
            {
                var t = prevD / (prevD - d);
                var (lx, ly) = Normalise(prevX + (x - prevX) * t, prevY + (y - prevY) * t);
                var endAngle = Math.Atan2(-ly, lx);
                var leave = Screen(lx, ly);
                fill.LineTo(leave);
                coast.LineTo(leave);
                coast.EndFigure(false);
                // Back to where this stretch came over the horizon, along the edge the short way.
                var clockwise = ((startAngle - endAngle) % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
                fill.ArcTo(enter, new Size(radius, radius), 0, false, clockwise > Math.PI ? SweepDirection.CounterClockwise : SweepDirection.Clockwise);
                fill.EndFigure(true);
                drawing = false;
            }
            (prevX, prevY, prevD) = (x, y, d);
        }
        if (drawing)
        {
            fill.EndFigure(true);
            coast.EndFigure(false);
        }
    }

    private static (double, double) Normalise(double x, double y)
    {
        var length = Math.Sqrt(x * x + y * y);
        return length > 0 ? (x / length, y / length) : (x, y);
    }

    private void DrawSignals(DrawingContext ctx, GlobeView view, Point centre, double radius, GlobeColors colors, double w, double h)
    {
        var stations = Stations ?? [];
        if (_visible.Length < stations.Count) _visible = new (Station, double, double)[stations.Count];
        _visibleCount = 0;
        // Dots are bucketed by depth (nearer is bigger and brighter) so each bucket is one draw.
        // Stations placed by estimate (no published position) are hollow rings in their own buckets.
        const int Buckets = 8;
        var geometries = new StreamGeometry[2 * Buckets];
        var contexts = new StreamGeometryContext[2 * Buckets];
        for (var b = 0; b < 2 * Buckets; b++)
        {
            contexts[b] = (geometries[b] = new StreamGeometry()).Open();
            contexts[b].SetFillRule(FillRule.NonZero); // overlapping dots stay solid
        }
        (Station Station, Point At)? selected = null, highlighted = null;
        var selectedUuid = SelectedUuid;
        var landing = _landing;
        foreach (var s in stations)
        {
            if (s.Latitude is not { } lat || s.Longitude is not { } lon) continue;
            var p = view.Project(lat, lon);
            if (!p.Visible) continue;
            var x = centre.X + p.X * radius;
            var y = centre.Y - p.Y * radius;
            if (x < -HitRadius || x > w + HitRadius || y < -HitRadius || y > h + HitRadius) continue;
            _visible[_visibleCount++] = (s, x, y);
            if (s.Uuid == selectedUuid) { selected = (s, new Point(x, y)); continue; }
            if (landing is not null && s.Uuid == landing.Uuid) { highlighted = (s, new Point(x, y)); continue; }
            var bucket = Math.Min(Buckets - 1, (int)(p.Depth * Buckets));
            var depth = (bucket + 0.5) / Buckets;
            if (s.EstimatedLocation) Circle(contexts[Buckets + bucket], x, y, 1.5 + depth * 1.25);
            else Circle(contexts[bucket], x, y, 1.7 + depth * 1.25);
        }
        for (var b = 0; b < 2 * Buckets; b++) contexts[b].Dispose();
        using (ctx.PushGeometryClip(new EllipseGeometry(new Rect(centre.X - radius + 0.5, centre.Y - radius + 0.5, 2 * radius - 1, 2 * radius - 1))))
        {
            for (var b = 0; b < Buckets; b++)
            {
                var depth = (b + 0.5) / Buckets;
                ctx.DrawGeometry(new SolidColorBrush(colors.Signal, 0.42 + depth * 0.48), null, geometries[b]);
                ctx.DrawGeometry(null, new Pen(new SolidColorBrush(colors.Signal, 0.36 + depth * 0.46), 1), geometries[Buckets + b]);
            }
            var accent = new SolidColorBrush(colors.Accent);
            if (highlighted is { } hl)
            {
                ctx.DrawEllipse(accent, null, hl.At, 3.7, 3.7);
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(colors.Accent, 0.92), 1.4), hl.At, 7.5, 7.5);
            }
            if (selected is { } sel)
            {
                ctx.DrawEllipse(accent, null, sel.At, 4.2, 4.2);
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(colors.Accent, 0.72), 1.2), sel.At, 8.5, 8.5);
            }
        }
    }

    private static void Circle(StreamGeometryContext g, double x, double y, double r)
    {
        g.BeginFigure(new Point(x - r, y), true);
        g.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise);
        g.ArcTo(new Point(x - r, y), new Size(r, r), 0, false, SweepDirection.Clockwise);
        g.EndFigure(true);
    }

    /// <summary>The station under the pointer, or where a flick landed: its name in a small box beside it.</summary>
    private void DrawTip(DrawingContext ctx, GlobeColors colors, double w, double h)
    {
        if (_pressed || _coasting) return;
        var station = _hovered ?? _landing;
        if (station is null) return;
        var landing = _hovered is null;
        Point anchor;
        if (landing)
        {
            if (PointOf(station) is not { } at) return;
            anchor = at;
        }
        else anchor = _hoverPoint;

        var typeface = new Typeface(MonoFont);
        var title = (landing ? "Landed near · " : "") + station.Name;
        var main = new FormattedText(title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 12, new SolidColorBrush(colors.Text))
        {
            MaxTextWidth = 330, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };
        var detailText = StationText.Join(station.LocationNote, station.Meta);
        var detail = new FormattedText(detailText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, new SolidColorBrush(colors.Text, 0.66))
        {
            MaxTextWidth = 330, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };
        var boxW = Math.Min(350, Math.Max(main.Width, detailText.Length > 0 ? detail.Width : 0) + 20);
        var boxH = main.Height + (detailText.Length > 0 ? detail.Height + 2 : 0) + 14;
        var x = Math.Min(w - boxW - 8, Math.Max(8, anchor.X + 14));
        var y = Math.Min(h - boxH - 8, Math.Max(8, anchor.Y + 14));
        var box = new Rect(x, y, boxW, boxH);
        ctx.DrawRectangle(new SolidColorBrush(colors.Background, 0.94), new Pen(new SolidColorBrush(colors.Outline, 0.5), 1), box, 2, 2);
        ctx.DrawText(main, new Point(x + 10, y + 7));
        if (detailText.Length > 0) ctx.DrawText(detail, new Point(x + 10, y + 7 + main.Height + 2));
    }

    private static Color Lighter(Color c, double factor) => Hsv(c, v => Math.Min(1, v * factor));
    private static Color Darker(Color c, double factor) => Hsv(c, v => v / factor);

    private static Color Hsv(Color c, Func<double, double> value)
    {
        var hsv = c.ToHsv();
        return HsvColor.ToRgb(hsv.H, hsv.S, value(hsv.V), c.A / 255.0);
    }
}
