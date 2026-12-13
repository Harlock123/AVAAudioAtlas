namespace AudioAtlas.Core;

/// <summary>A point on the unit sphere: x towards 0°N 0°E, y towards 0°N 90°E, z towards the north pole.</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 FromLatLon(double latitude, double longitude)
    {
        var phi = latitude * Globe.Radians;
        var lambda = longitude * Globe.Radians;
        var c = Math.Cos(phi);
        return new Vec3(c * Math.Cos(lambda), c * Math.Sin(lambda), Math.Sin(phi));
    }
}

/// <summary>Where a point lands on screen: x right and y up from the globe's centre in globe radii, and depth (0 at the edge, 1 facing you; below 0 is the far side).</summary>
public readonly record struct Projected(double X, double Y, double Depth)
{
    public bool Visible => Depth >= 0;
}

/// <summary>
/// The globe seen from above a centre point (orthographic, as Radio Atlas draws it). One view is
/// computed per frame and every point goes through <see cref="Project"/>: a handful of multiplies.
/// </summary>
public readonly struct GlobeView
{
    private readonly double _sinLat, _cosLat, _sinLon, _cosLon;

    public GlobeView(double centreLatitude, double centreLongitude)
    {
        CentreLatitude = centreLatitude;
        CentreLongitude = centreLongitude;
        _sinLat = Math.Sin(centreLatitude * Globe.Radians);
        _cosLat = Math.Cos(centreLatitude * Globe.Radians);
        _sinLon = Math.Sin(centreLongitude * Globe.Radians);
        _cosLon = Math.Cos(centreLongitude * Globe.Radians);
    }

    public double CentreLatitude { get; }
    public double CentreLongitude { get; }

    public Projected Project(Vec3 p) => Project(p.X, p.Y, p.Z);

    public Projected Project(double x, double y, double z)
    {
        var horizontal = x * _cosLon + y * _sinLon;
        return new Projected(y * _cosLon - x * _sinLon, _cosLat * z - _sinLat * horizontal, _sinLat * z + _cosLat * horizontal);
    }

    public Projected Project(double latitude, double longitude) => Project(Vec3.FromLatLon(latitude, longitude));

    /// <summary>The latitude and longitude under a point given in globe radii (x right, y up), or null off the globe.</summary>
    public (double Latitude, double Longitude)? Unproject(double x, double y)
    {
        var rho2 = x * x + y * y;
        if (rho2 > 1) return null;
        var z = Math.Sqrt(Math.Max(0, 1 - rho2));
        var latitude = Math.Asin(Math.Clamp(y * _cosLat + z * _sinLat, -1, 1));
        var longitude = CentreLongitude * Globe.Radians + Math.Atan2(x, z * _cosLat - y * _sinLat);
        return (latitude * Globe.Degrees, Globe.WrapLongitude(longitude * Globe.Degrees));
    }

    /// <summary>
    /// True when a ring can't change the picture: wholly on the far side, or wholly on the near side
    /// and off the canvas. A ring that may cross the edge of the globe is never skipped.
    /// </summary>
    public bool IsCulled(in RingCap cap, double centreX, double centreY, double radius, double width, double height)
    {
        var p = Project(cap.X, cap.Y, cap.Z);
        if (p.Depth < -cap.Edge) return true;
        if (p.Depth <= cap.Edge) return false;
        var sx = centreX + p.X * radius;
        var sy = centreY - p.Y * radius;
        var reach = cap.Reach * radius + 2;
        return sx + reach < 0 || sx - reach > width || sy + reach < 0 || sy - reach > height;
    }
}

/// <summary>A cap around a ring: the unit vector at its middle, and how far out its farthest point lies (as a sine and a chord).</summary>
public readonly record struct RingCap(double X, double Y, double Z, double Edge, double Reach)
{
    public static readonly RingCap Never = new(0, 0, 1, 2, 2);

    /// <summary>For points stored [x, y, z, x, y, z...]; a cap of 90° or more is never skipped.</summary>
    public static RingCap Of(ReadOnlySpan<float> world)
    {
        var points = world.Length / 3;
        double x = 0, y = 0, z = 0;
        for (var i = 0; i < points; i++) { x += world[i * 3]; y += world[i * 3 + 1]; z += world[i * 3 + 2]; }
        var length = Math.Sqrt(x * x + y * y + z * z);
        if (!(length > 1e-9)) return Never;
        x /= length; y /= length; z /= length;
        var nearest = 1.0;
        for (var i = 0; i < points; i++) nearest = Math.Min(nearest, x * world[i * 3] + y * world[i * 3 + 1] + z * world[i * 3 + 2]);
        // A little slack keeps rounding from ever hiding a point that is drawn.
        var angle = Math.Acos(Math.Clamp(nearest, -1, 1)) + 1e-4;
        if (angle >= Math.PI / 2) return Never;
        return new RingCap(x, y, z, Math.Sin(angle), 2 * Math.Sin(angle / 2));
    }
}

/// <summary>The globe's numbers and motion, after Radio Atlas's (its feel: drag, flick, coast, zoom).</summary>
public static class Globe
{
    public const double Radians = Math.PI / 180;
    public const double Degrees = 180 / Math.PI;

    /// <summary>The globe's radius in pixels: 44% of the smaller side at zoom 1.</summary>
    public static double Radius(double width, double height, double scale) => Math.Min(width, height) * 0.44 * scale;

    public const double MinimumScale = 0.72;
    public const double MaximumScale = 24;
    /// <summary>The detailed map takes over when zoomed in past this, and gives way below <see cref="DetailExit"/>, so a zoom resting near the limit doesn't flip maps.</summary>
    public const double DetailEnter = 1.8;
    public const double DetailExit = 1.6;
    public const double MaximumLatitude = 78;
    public const double LongitudeSensitivity = 0.22;
    public const double LatitudeSensitivity = 0.18;
    /// <summary>Pixels per second: slower releases don't coast; faster ones are capped.</summary>
    public const double KineticLaunchSpeed = 120;
    public const double KineticMaximumSpeed = 2400;
    public const double KineticDeceleration = 1800;

    public static double WrapLongitude(double value)
    {
        var wrapped = (value + 180) % 360;
        if (wrapped < 0) wrapped += 360;
        return wrapped - 180;
    }

    public static bool UseDetail(bool detailed, double scale) => scale >= (detailed ? DetailExit : DetailEnter);

    /// <summary>The centre after dragging by a number of pixels (a drag to the right turns the globe to the east... of your view).</summary>
    public static (double Latitude, double Longitude) Rotate(double latitude, double longitude, double dx, double dy, double scale) =>
        (Math.Clamp(latitude + dy * LatitudeSensitivity / scale, -MaximumLatitude, MaximumLatitude),
         WrapLongitude(longitude - dx * LongitudeSensitivity / scale));

    /// <summary>The coasting velocity a release starts with, or (0, 0) when it's too slow to coast.</summary>
    public static (double X, double Y) LaunchVelocity(double vx, double vy)
    {
        if (!double.IsFinite(vx) || !double.IsFinite(vy)) return (0, 0);
        var speed = Math.Sqrt(vx * vx + vy * vy);
        if (speed < KineticLaunchSpeed || speed <= 0) return (0, 0);
        if (speed <= KineticMaximumSpeed) return (vx, vy);
        var ratio = KineticMaximumSpeed / speed;
        return (vx * ratio, vy * ratio);
    }

    /// <summary>One frame of coasting: constant deceleration, frame-rate independent. Active is false once it has stopped.</summary>
    public static (double Latitude, double Longitude, double Vx, double Vy, bool Active) Coast(
        double latitude, double longitude, double vx, double vy, double seconds, double scale)
    {
        var speed = Math.Sqrt(vx * vx + vy * vy);
        if (!(speed > 0) || !(seconds > 0)) return (latitude, WrapLongitude(longitude), vx, vy, speed > 0);
        var active = Math.Min(seconds, speed / KineticDeceleration);
        var next = Math.Max(0, speed - KineticDeceleration * active);
        var distance = (speed + next) * active / 2;
        var (dirX, dirY) = (vx / speed, vy / speed);
        var (lat, lon) = Rotate(latitude, longitude, dirX * distance, dirY * distance, scale);
        var (nvx, nvy) = (dirX * next, dirY * next);
        if ((lat >= MaximumLatitude && nvy > 0) || (lat <= -MaximumLatitude && nvy < 0)) nvy = 0;
        return (lat, lon, nvx, nvy, Math.Sqrt(nvx * nvx + nvy * nvy) > 1e-9);
    }

    /// <summary>
    /// The station nearest the middle of the view (deepest facing you) among those on screen,
    /// preferring one other than <paramref name="excludedUuid"/>: where a flick "lands".
    /// </summary>
    public static Station? NearestVisible(IEnumerable<Station> stations, GlobeView view, string? excludedUuid, double width, double height, double scale)
    {
        var radius = Radius(width, height, scale);
        Station? nearest = null, preferred = null;
        double nearestDepth = double.NegativeInfinity, preferredDepth = double.NegativeInfinity;
        foreach (var s in stations)
        {
            if (s.Latitude is not { } lat || s.Longitude is not { } lon) continue;
            var p = view.Project(lat, lon);
            if (!p.Visible) continue;
            var sx = width / 2 + p.X * radius;
            var sy = height / 2 - p.Y * radius;
            if (sx < 0 || sx > width || sy < 0 || sy > height) continue;
            if (p.Depth > nearestDepth) { nearest = s; nearestDepth = p.Depth; }
            if (s.Uuid != excludedUuid && p.Depth > preferredDepth) { preferred = s; preferredDepth = p.Depth; }
        }
        return preferred ?? nearest;
    }
}
