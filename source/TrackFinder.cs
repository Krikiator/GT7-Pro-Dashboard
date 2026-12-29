// Recognises the track from the driven line alone. No SimHub dependency, so it can be tested on its own.
// Every layout is a hypothesis: it is followed along its line and given up as soon as the car drives somewhere else
// or another layout fits clearly better. The track is known when a single hypothesis is left.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

public class TrackFinder
{
    const double Step = 8;                  // metres between two looks at the lines
    const double Width = 22;                // farther away from the line than this is not on the track
    const double OffLimit = 30;             // metres in a row off the line until a layout is given up
    const double Better = 9;                // metres: average distance by which another layout must fit better
    const int Window = 14;                  // looks the average is taken over
    const double Enough = 500, EnoughStraight = 2500, Turn = 60;    // metres / metres without corners / degrees

    const double TopSpeed = 120, Grid = 1500, Ahead = 900;          // m/s, metres before the line, metres after it (rolling starts)
    const double LineTolerance = 300;       // some lines start a little beside the real finish line
    const double Earlier = 100;             // metres: layouts that joined later than this explain less and do not count

    class Line
    {
        public string Id, Name;
        public double[] X, Z, D;            // closed: the last point is the first one again
        public double Len, After;           // After: a layout missing in the list leaves the line before this distance
    }

    class Guess
    {
        public Line L;
        public bool On, Passed;
        public double Pos, Followed, Off, Turned, Sum;
        public readonly Queue<double> Last = new Queue<double>();
        public double Mean { get { return Last.Count == 0 ? 0 : Last.Average(); } }
        public void Drop() { On = Passed = false; Followed = Off = Turned = Sum = 0; Last.Clear(); }
    }

    readonly List<Guess> all = new List<Guess>();
    Guess found;
    double lastX, lastZ, dirX, dirZ;
    bool started;

    public string Id, Name;                 // null while unknown
    public string LikelyId, LikelyName;     // only this one is left, but a similar layout is missing in the list
    public double Progress = -1;            // 0..1 along the lap, -1 while unknown
    public int Count { get { return all.Count; } }

    public TrackFinder(string file)
    {
        foreach (var t in JObject.Parse(File.ReadAllText(file))["tracks"])
        {
            var p = t["line"].Select(v => (double)v).ToArray();
            double after = (double?)t["after"] ?? 0;
            Add((string)t["id"], (string)t["name"], p, after);
            if (t["reverseId"] == null) continue;
            var r = new double[p.Length];
            for (int i = 0; i < p.Length; i += 2) { r[i] = p[p.Length - 2 - i]; r[i + 1] = p[p.Length - 1 - i]; }
            Add((string)t["reverseId"], (string)t["reverseName"], r, 0);
        }
    }

    void Add(string id, string name, double[] p, double after)
    {
        int n = p.Length / 2;
        var l = new Line { Id = id, Name = name, X = new double[n + 1], Z = new double[n + 1], D = new double[n + 1], After = after };
        for (int i = 0; i <= n; i++)
        {
            l.X[i] = p[i % n * 2]; l.Z[i] = p[i % n * 2 + 1];
            if (i > 0) l.D[i] = l.D[i - 1] + Math.Sqrt(Sq(l.X[i] - l.X[i - 1]) + Sq(l.Z[i] - l.Z[i - 1]));
        }
        l.Len = l.D[n];
        all.Add(new Guess { L = l });
    }

    static double Sq(double v) { return v * v; }

    public void Reset()
    {
        foreach (var g in all) g.Drop();
        found = null; Id = Name = LikelyId = LikelyName = null; Progress = -1; started = false; dirX = dirZ = 0;
    }

    /// <summary>lapTime: seconds since the start of the lap, negative while unknown.</summary>
    public void Update(double x, double z, double lapTime)
    {
        if (!started) { lastX = x; lastZ = z; started = true; return; }
        double dx = x - lastX, dz = z - lastZ, moved = Math.Sqrt(dx * dx + dz * dz);
        if (moved < Step) return;
        lastX = x; lastZ = z;
        if (moved > 150)                    // put somewhere else, or a long gap in the data
        {
            dirX = dirZ = 0;
            if (found != null) found.On = false; else foreach (var g in all) g.Drop();
            return;
        }
        dx /= moved; dz /= moved;
        double turn = dirX == 0 && dirZ == 0 ? 0 : Math.Abs(Math.Atan2(dirX * dz - dirZ * dx, dirX * dx + dirZ * dz)) * 180 / Math.PI;
        dirX = dx; dirZ = dz;

        if (found != null)
        {
            Follow(found, x, z, moved, turn);
            if (found.On) Progress = Math.Min(0.999, found.Pos / found.L.Len);
            return;
        }
        foreach (var g in all)
        {
            Follow(g, x, z, moved, turn);
            // Nobody is that far around the lap after so little time. The end of the lap is left out, cars start from there.
            if (g.On && lapTime >= 0 && g.Pos < g.L.Len - Grid && g.Pos > lapTime * TopSpeed + Ahead) g.Drop();
        }
        Decide();
    }

    /// <summary>The lap counter has just gone up: only layouts with their finish line here are possible.</summary>
    public void AtLine()
    {
        if (found != null) return;
        foreach (var g in all) if (g.On && Math.Min(g.Pos, g.L.Len - g.Pos) > LineTolerance) g.Drop();
    }

    void Follow(Guess g, double x, double z, double moved, double turn)
    {
        double pos, d;
        if (!g.On)
        {
            d = Nearest(g.L, x, z, 0, g.L.Len, out pos);
            if (d > Width) return;
            g.On = true; g.Pos = pos;
            return;
        }
        double expected = g.Pos + moved;
        d = Nearest(g.L, x, z, expected - 35, expected + 35, out pos);
        if (d > Width) { pos = expected; g.Off += moved; if (g.Off > OffLimit) { g.Drop(); return; } }
        else g.Off = 0;
        if (g.L.After > 0 && g.Followed > 150 && g.Pos < g.L.After && pos >= g.L.After) g.Passed = true;
        if (pos >= g.L.Len) pos -= g.L.Len; else if (pos < 0) pos += g.L.Len;
        g.Pos = pos; g.Followed += moved; g.Turned += turn;
        d = Math.Min(d, 40);
        g.Sum += d * moved;
        g.Last.Enqueue(d); if (g.Last.Count > Window) g.Last.Dequeue();
    }

    void Decide()
    {
        Guess best = null;
        LikelyId = LikelyName = null;
        double fit = double.MaxValue;
        foreach (var g in all) if (g.On && g.Last.Count == Window) fit = Math.Min(fit, g.Mean);
        foreach (var g in all)
        {
            if (!g.On || g.Last.Count < Window) continue;
            if (g.Mean > fit + Better) { g.Drop(); continue; }
            if (best == null || g.Followed > best.Followed + 100 || g.Followed > best.Followed - 100 && g.Sum / g.Followed < best.Sum / best.Followed - 0.01) best = g;
        }
        if (best == null || best.Followed < Enough || best.Turned < Turn && best.Followed < EnoughStraight) return;
        if (best.Followed < best.L.Len * 1.05)
        {
            foreach (var g in all) if (g != best && g.On && g.Followed > best.Followed - Earlier) return;
            if (best.L.After > 0 && !best.Passed) { LikelyId = best.L.Id; LikelyName = best.L.Name; return; }
        }
        found = best; Id = best.L.Id; Name = best.L.Name;
        Progress = Math.Min(0.999, best.Pos / best.L.Len);
    }

    /// <summary>Distance to the line between two places on it, only where it runs in the driving direction.</summary>
    double Nearest(Line l, double x, double z, double from, double to, out double pos)
    {
        double best = double.MaxValue; pos = from;
        int n = l.D.Length - 1;
        for (int lap = -1; lap <= 1; lap++)
        {
            double shift = lap * l.Len;
            if (shift + l.Len < from || shift > to) continue;
            int k = Array.BinarySearch(l.D, from - shift); if (k < 0) k = ~k; k = Math.Max(0, k - 1);
            for (; k < n && l.D[k] + shift <= to; k++)
            {
                double dx = l.X[k + 1] - l.X[k], dz = l.Z[k + 1] - l.Z[k], len = l.D[k + 1] - l.D[k];
                if (len <= 0 || (dx * dirX + dz * dirZ) / len < 0.6) continue;
                double q = Math.Max(0, Math.Min(1, ((x - l.X[k]) * dx + (z - l.Z[k]) * dz) / (len * len)));
                double e = Sq(x - l.X[k] - q * dx) + Sq(z - l.Z[k] - q * dz);
                if (e < best) { best = e; pos = l.D[k] + q * len + shift; }
            }
        }
        return best == double.MaxValue ? best : Math.Sqrt(best);
    }
}