// Best rpm for every upshift, learned while driving at full throttle.
// No SimHub dependency, so it can be tested on its own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

/// <summary>One GT7 packet as ShiftPoint needs it.</summary>
public struct DriveSample
{
    public string Car; public int Packet, Gear;     // 60 packets per second
    public double Speed, Height, Rpm, Gas, Brake, Yaw, Fuel, Limit;     // m/s, m, rpm, %, %, rad/s, litres, rpm
    public bool Assist;                             // TCS or ASM is working
    public float[] Ratios;
}

/// <summary>
/// An upshift pays off as soon as the next gear pushes harder at the same speed. Weight and drag are the same in both gears,
/// so only the shape of the engine's power curve matters. GT7 does not send it, it is measured from the gain of energy.
/// </summary>
public class ShiftPoint
{
    const int BinRpm = 100, Bins = 220, Gears = 12, Window = 8;
    const double SeenTop = 0.96;      // up to here the curve must be measured
    const double Reaction = 0.12, EndReaction = 0.45, EndGap = 80, MostWeight = 200, Drag0 = 0.0004, Roll = 0.15;

    public class Curve
    {
        public List<double[]> Cells = new List<double[]>();     // gear, bin, weight, power per kg, speed^3
        public double Peak;                                     // highest rpm reached at full throttle
        public int Hits;                                        // signs that this is the rev limiter, 6 = certain
    }
    public class CarFile
    {
        public bool Bop; public Curve Normal = new Curve(), WithBop = new Curve();
    }
    class Table
    {
        public readonly double[,] W = new double[Gears, Bins], P = new double[Gears, Bins], V = new double[Gears, Bins];
        public readonly double[] Target = new double[Gears]; public readonly int[] Percent = new int[Gears];
        public double[] Power = new double[Bins];       // smoothed, 0 = unknown
        public double Level = 1; public bool Fresh = true;
        public double Peak, Above, Base; public int Over, Hits; public readonly bool[] AtEnd = new bool[Gears]; public readonly double[] Climb = new double[Gears], Timed = new double[Gears];
    }

    readonly string dir; readonly bool inBackground; readonly object gate = new object();
    readonly DriveSample[] ring = new DriveSample[Window + 1];
    Table normal = new Table(), withBop = new Table();
    string car; float[] ratios; int top, filled, last, sinceShift, gear, fresh;
    double factor, limit, rise, gas; bool bop, dirty; int savedAt, heldFrom = -1, lit; double heldRpm; int climbFrom; double climbRpm;
    public Action<string> Log = m => { };

    public ShiftPoint(string dir, bool inBackground) { this.dir = dir; this.inBackground = inBackground; }

    Table Now { get { return bop ? withBop : normal; } }
    public bool Bop { get { return bop; } }
    /// <summary>Best rpm for the shift out of the current gear, 0 = not known yet or highest gear.</summary>
    public double Target { get { lock (gate) return At(gear); } }
    public double TargetOf(int g) { lock (gate) return At(g); }
    double At(int g) { return g >= 1 && g < top ? Now.Target[g] : 0; }
    /// <summary>How much of the needed part of the curve is measured, for the current gear.</summary>
    public int Percent { get { lock (gate) return gear >= 1 && gear < top ? Now.Percent[gear] : 0; } }
    public bool HasNext { get { return gear >= 1 && gear < top; } }

    /// <summary>Lamp on: a little early, so that the shift itself happens at the best rpm.</summary>
    public bool Due(double rpm)
    {
        double t = Target, up = rise; bool end;
        // How fast the rpm climb comes from earlier shifts in this gear: bumps and wheelspin made the flash uneven in the low gears
        lock (gate) { end = gear >= 1 && gear < top && Now.AtEnd[gear] && Certain(Now); if (gear >= 1 && gear < top && Now.Climb[gear] > 0) up = Now.Climb[gear]; }
        // Too late means the rev limiter there, a little early costs next to nothing: time to see the flash and to react
        double from = t - Math.Max(0, Math.Min(end ? 700 : 400, up * (end ? EndReaction : Reaction)));
        // Once on it stays on until the shift, a lifted throttle or clearly falling rpm
        bool on = t > 0 && gas > 50 && (rpm >= from || lit == gear && rpm >= from - 200);
        lit = on ? gear : 0;
        return on;
    }

    public void ToggleBop()
    {
        lock (gate)
        {
            if (car == null) return;
            bop = !bop; filled = 0; heldFrom = -1; dirty = true;
            Solve(); Save();
        }
    }

    public void Update(DriveSample s)
    {
        lock (gate)
        {
            if (string.IsNullOrEmpty(s.Car)) return;
            if (s.Car != car) { Save(); Load(s.Car); }
            if (s.Packet == last) return;
            if (s.Packet < last || s.Packet - last > 3) filled = 0;
            int step = Math.Max(1, Math.Min(3, s.Packet - last));
            if (filled > 0 && s.Gear == gear) rise += ((s.Rpm - ring[filled - 1].Rpm) / step * 60 - rise) * 0.15; else rise = 0;
            last = s.Packet; gas = s.Gas;
            Gearbox(s);
            if (s.Gear != gear) { gear = s.Gear; sinceShift = s.Packet; heldFrom = -1; climbFrom = 0; }
            Limiter(s);
            Climbing(s);
            if (!Usable(s)) { filled = 0; ring[0] = s; return; }
            if (s.Gear > 1) Highest(Now, s.Rpm);
            if (filled > 0 && s.Rpm < ring[filled - 1].Rpm - 30) filled = 0;        // rev limiter
            if (filled > Window) { Array.Copy(ring, 1, ring, 0, Window); filled = Window; }
            ring[filled++] = s;
            if (filled <= Window || s.Packet % 2 != 0) return;
            Learn();
            if (++fresh >= 40) { fresh = 0; Solve(); }
            if (Math.Abs(s.Packet - savedAt) > 60 * 120) { savedAt = s.Packet; Save(); }
        }
    }

    // --- Measuring ---
    void Gearbox(DriveSample s)
    {
        if (s.Limit > 1000 && Math.Abs(s.Limit - limit) > 1) { limit = s.Limit; Solve(); }
        var r = s.Ratios;
        if (r == null) return;
        bool same = ratios != null && ratios.Length == r.Length;
        for (int i = 0; same && i < r.Length; i++) same = Math.Abs(ratios[i] - r[i]) < 0.0005;
        if (same) return;
        ratios = (float[])r.Clone(); factor = 0; filled = 0; top = 0;
        while (top < r.Length && top < Gears - 1 && r[top] > 0.05 && (top == 0 || r[top] < r[top - 1])) top++;
        Solve();
    }

    bool Usable(DriveSample s)
    {
        if (s.Gear < 1 || s.Gear > top || top < 2 || s.Packet - sinceShift < 20 || s.Speed < 12) return false;
        // Rpm that does not fit the speed: clutch or spinning wheels
        double k = s.Rpm / (s.Speed * ratios[s.Gear - 1]);
        if (factor <= 0) factor = k;
        bool fits = Math.Abs(k / factor - 1) < 0.04;
        factor += (k - factor) * (fits ? 0.02 : 0.005);
        return fits && s.Gas >= 99 && s.Brake < 1 && !s.Assist && Math.Abs(s.Yaw) * s.Speed < 3.5 && s.Rpm > 1000 && s.Rpm < (Bins - 1) * BinRpm;
    }

    /// <summary>A few samples above the old value move it up, a single odd one does not.</summary>
    static void Highest(Table T, double rpm)
    {
        if (rpm <= T.Peak) return;
        T.Above = T.Over == 0 ? rpm : Math.Min(T.Above, rpm);
        if (++T.Over >= 6) { T.Peak = T.Above; T.Over = 0; if (T.Peak > T.Base + 30) { T.Hits = 0; T.Base = T.Peak; } }
    }

    /// <summary>
    /// The real rev limiter: gear after gear ends at the same highest rpm (1 sign each), or the rpm stay there at full throttle
    /// for a third of a second (3 signs). Before the end is certain the driver is asked to rev a little higher.
    /// </summary>
    void Limiter(DriveSample s)
    {
        var T = Now;
        if (s.Gear < 1 || s.Gear >= top || s.Gas < 99 || s.Brake >= 1 || s.Assist || s.Packet - sinceShift < 20) { heldFrom = -1; return; }
        if (T.Peak <= 0 || s.Rpm < T.Peak - 60) return;
        if (heldFrom == -1) { heldFrom = s.Packet; heldRpm = s.Rpm; Sign(T, 1); return; }
        if (heldFrom < 0 || s.Packet - heldFrom < 20 || s.Rpm - heldRpm > (s.Packet - heldFrom) * 0.75) return;
        heldFrom = -2;      // once per gear
        Sign(T, 3);
    }

    /// <summary>Times how fast the rpm really climb shortly before the shift, wheelspin and hills included.</summary>
    void Climbing(DriveSample s)
    {
        double t = At(s.Gear);
        if (t <= 0 || s.Gas < 99 || s.Packet - sinceShift < 12 || s.Rpm < t - 550) { climbFrom = 0; return; }
        if (climbFrom == 0) { climbFrom = s.Rpm < t - 350 ? s.Packet : -1; climbRpm = s.Rpm; return; }
        if (climbFrom < 0 || s.Rpm < t - 150 || s.Packet <= climbFrom) return;
        double up = (s.Rpm - climbRpm) * 60 / (s.Packet - climbFrom); climbFrom = -1;
        var T = Now; double old = T.Timed[s.Gear] > 0 ? T.Timed[s.Gear] : T.Climb[s.Gear];
        if (old > 0) up = Math.Max(old * 0.5, Math.Min(old * 1.5, up));      // one odd run counts little
        T.Timed[s.Gear] = T.Climb[s.Gear] = old > 0 ? old + (up - old) * 0.25 : up;
    }

    void Sign(Table T, int n)
    {
        if (T.Hits >= 6) return;
        T.Hits += n; dirty = true;
        if (T.Hits >= 6) Solve();
    }

    /// <summary>The end of the rev range is known: reported limit reached or limiter felt.</summary>
    bool Certain(Table T) { return T.Hits >= 6 || T.Peak >= limit - 50; }
    /// <summary>Real limiter below the reported limit, 0 = none known.</summary>
    public double RealLimit { get { lock (gate) return Now.Hits >= 6 && Now.Peak > 0 && Now.Peak < limit ? Now.Peak : 0; } }

    void Learn()
    {
        DriveSample a = ring[0], b = ring[filled - 1];
        double t = (b.Packet - a.Packet) / 60.0, v = 0, v3 = 0, rpm = 0;
        for (int i = 0; i < filled; i++) { double x = ring[i].Speed; v += x; v3 += x * x * x; rpm += ring[i].Rpm; }
        v /= filled; v3 /= filled; rpm /= filled;
        double p = ((b.Speed * b.Speed - a.Speed * a.Speed) / 2 + 9.81 * (b.Height - a.Height)) / t + Roll * v;
        p *= (1300 + 0.75 * Math.Max(0, b.Fuel)) / 1300;     // the tank gets lighter
        if (p < 5 || p > 1500) return;
        var T = Now; int n = (int)(rpm / BinRpm), g = b.Gear;
        // Fuel map, tyres and slipstream move the whole curve up or down. Only its shape matters, so follow the level.
        if (T.Power[n] > 0)
        {
            double q = (p + Drag0 * v3) / T.Power[n];
            if (q > 0.6 && q < 1.6) T.Level = T.Fresh ? q : T.Level + (q - T.Level) * 0.01;
            T.Fresh = false;
        }
        p /= T.Level;
        double w = Math.Min(MostWeight, T.W[g, n] + 1); T.W[g, n] = w;
        T.P[g, n] += (p - T.P[g, n]) / w; T.V[g, n] += (v3 / T.Level - T.V[g, n]) / w;
        dirty = true;
    }

    // --- Calculating ---
    void Solve()
    {
        var T = Now;
        for (int g = 0; g < Gears; g++) { T.Percent[g] = 0; }
        if (top < 2 || limit < 1000) { Array.Clear(T.Target, 0, Gears); return; }

        // Drag: the same rpm in different gears must give the same engine power
        const double Prior = 9e9;
        double xy = -Drag0 * Prior, xx = Prior;
        for (int n = 0; n < Bins; n++)
        {
            double w = 0, p = 0, v = 0;
            for (int g = 1; g <= top; g++) { double q = Trust(T, g, n); w += q; p += q * T.P[g, n]; v += q * T.V[g, n]; }
            if (w <= 0) continue;
            p /= w; v /= w;
            for (int g = 1; g <= top; g++) { double q = Trust(T, g, n), d = T.V[g, n] - v; xy += q * (T.P[g, n] - p) * d; xx += q * d * d; }
        }
        double drag = Math.Max(0.0001, Math.Min(0.0012, -xy / xx));

        var weight = new double[Bins]; var raw = new double[Bins];
        for (int n = 0; n < Bins; n++)
        {
            for (int g = 1; g <= top; g++) { double q = Trust(T, g, n); weight[n] += q; raw[n] += q * (T.P[g, n] + drag * T.V[g, n]); }
            if (weight[n] > 0) raw[n] /= weight[n];
        }
        var P = new double[Bins];
        for (int n = 0; n < Bins; n++) if (weight[n] >= 4) P[n] = Smooth(raw, weight, n);
        T.Power = P;
        P = (double[])P.Clone();
        double lowest = Fill(P);

        int high = Bins - 1; while (high > 0 && P[high] <= 0) high--;
        double highest = (high + 0.5) * BinRpm;
        int samples; double reach = Reach(T, out samples), top0 = Math.Max(highest, T.Peak);
        // Up to the reported limit, or often up to the same rpm a little below: the engine may not go further
        bool seenTop = top0 >= limit * SeenTop || top0 >= limit * 0.9 && samples >= 100;
        for (int g = 1; g < top; g++)
        {
            double drop = ratios[g] / ratios[g - 1], sum = 0, best = 0, bestAt = 0; bool any = false;
            int need = 0, have = 0;
            for (double r = limit * SeenTop; r > limit * drop * 0.88; r -= BinRpm) { need++; if (T.Power[(int)(r / BinRpm)] > 0) have++; }
            T.Percent[g] = Math.Min(99, need == 0 ? 0 : 100 * have / need);
            double end = Math.Min(highest, limit);
            for (double r = limit * 0.65; r <= end; r += 25)
            {
                double now = Value(P, r), next = Value(P, r * drop);
                if (now <= 0 || next <= 0) continue;
                if (!any) { any = true; bestAt = r; }
                sum += (now - next) / now;
                if (sum > best) { best = sum; bestAt = r; }
            }
            // Clearly past the best point: 200 rpm more were driven and the next gear pushed harder there
            bool past = end - bestAt >= 200 && best - sum > 0.04;
            double t = 0; bool atEnd = false;
            // The next gear must have been measured at the rpm it would start with
            if (any && lowest > 0 && lowest < bestAt * drop * 1.03 && (seenTop || past)) { atEnd = seenTop && end - bestAt < 100; t = !atEnd ? bestAt : Certain(T) ? reach - EndGap : reach; }
            T.Climb[g] = T.Timed[g] > 0 ? T.Timed[g] : ClimbAt(T, g, t);
            bool turned = T.AtEnd[g] != atEnd; T.AtEnd[g] = atEnd;
            if (t <= 0) { T.Target[g] = 0; continue; }
            T.Percent[g] = 100;
            if (T.Target[g] <= 0 || Math.Abs(t - T.Target[g]) > 60 || turned || atEnd && Math.Abs(t - T.Target[g]) > 10) T.Target[g] = t;       // calm display
        }
    }

    /// <summary>Usual gain of rpm per second shortly before the shift, 0 = not enough measured.</summary>
    static double ClimbAt(Table T, int g, double rpm)
    {
        double w = 0, sum = 0;
        for (int n = Math.Max(1, (int)(rpm / BinRpm) - 5); rpm > 0 && n <= (int)(rpm / BinRpm) && n < Bins; n++)
        {
            if (T.W[g, n] < 2 || T.V[g, n] <= 0) continue;
            double v = Math.Pow(T.V[g, n], 1 / 3.0), q = Math.Min(30, T.W[g, n]);
            sum += q * (T.P[g, n] / v - Roll) * (n + 0.5) * BinRpm / v; w += q;
        }
        return w < 10 ? 0 : Math.Max(0, sum / w);
    }

    /// <summary>
    /// Highest rpm to ask for when the engine pulls to the very end. GT7 can report a limit the engine never gets to
    /// (McLaren 650S GT3: 8000 reported, about 7750 real), so only rpm that were really driven count. Rises with the driving.
    /// </summary>
    double Reach(Table T, out int samples)
    {
        double seen = 0; int n = Bins - 1;
        for (; n > 0; n--) { for (int g = 1; g <= top; g++) seen += Trust(T, g, n); if (seen >= 10) break; }
        for (int k = n - 1; k >= 0 && k >= n - 2; k--) for (int g = 1; g <= top; g++) seen += Trust(T, g, k);
        samples = (int)seen;
        double r = Math.Max(n * BinRpm, T.Peak - 40);
        return r >= limit - 50 ? limit : r;
    }

    /// <summary>Closes gaps with a straight line, below the lowest measured rpm the torque counts as constant. Returns that rpm.</summary>
    static double Fill(double[] P)
    {
        int low = Array.FindIndex(P, p => p > 0);
        if (low < 0) return 0;
        for (int i = 0; i < low; i++) P[i] = P[low] * (i + 0.5) / (low + 0.5);
        int prev = low;
        for (int i = low + 1; i < Bins; i++)
        {
            if (P[i] <= 0) continue;
            for (int k = prev + 1; k < i; k++) P[k] = P[prev] + (P[i] - P[prev]) * (k - prev) / (i - prev);
            prev = i;
        }
        return (low + 0.5) * BinRpm;
    }

    // First gear is mostly about grip
    static double Trust(Table T, int g, int n) { double w = T.W[g, n]; return w < 2 ? 0 : g == 1 ? w * 0.1 : w; }

    static double Value(double[] P, double rpm)
    {
        double x = rpm / BinRpm - 0.5; int i = (int)Math.Floor(x); double f = x - i;
        if (i < 0 || i + 1 >= P.Length) return 0;
        if (P[i] <= 0 && P[i + 1] <= 0) return 0;
        if (P[i] <= 0) return P[i + 1]; if (P[i + 1] <= 0) return P[i];
        return P[i] + (P[i + 1] - P[i]) * f;
    }

    /// <summary>Straight line through the neighbours, so the end of the curve is not bent.</summary>
    static double Smooth(double[] y, double[] w, int at)
    {
        double s = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
        for (int i = Math.Max(0, at - 5); i <= Math.Min(Bins - 1, at + 5); i++)
        {
            if (w[i] <= 0) continue;
            double x = i - at, q = Math.Min(w[i], 60) * Math.Exp(-x * x / (2 * 1.7 * 1.7));
            s += q; sx += q * x; sy += q * y[i]; sxx += q * x * x; sxy += q * x * y[i];
        }
        double d = s * sxx - sx * sx;
        return d < 1e-6 * s * s ? sy / s : (sy * sxx - sx * sxy) / d;
    }

    // --- Files: one per car, with and without BoP ---
    string FileOf(string id) { return Path.Combine(dir, string.Concat(id.Where(char.IsLetterOrDigit)) + ".json"); }

    void Load(string id)
    {
        car = id; normal = new Table(); withBop = new Table(); bop = false; ratios = null; top = 0; limit = 0; factor = 0; filled = 0; gear = 0; fresh = 0; dirty = false; heldFrom = -1;
        try
        {
            string f = FileOf(id);
            if (!File.Exists(f)) return;
            var c = JsonConvert.DeserializeObject<CarFile>(File.ReadAllText(f));
            if (c == null) return;
            bop = c.Bop; Fill(normal, c.Normal); Fill(withBop, c.WithBop);
        }
        catch (Exception ex) { Log("shift points not readable: " + ex.Message); }
    }

    static void Fill(Table T, Curve c)
    {
        if (c == null || c.Cells == null) return;
        foreach (var x in c.Cells)
        {
            if (x == null || x.Length < 5) continue;
            int g = (int)x[0], n = (int)x[1];
            if (g < 1 || g >= Gears || n < 0 || n >= Bins || !(x[2] > 0)) continue;
            T.Peak = T.Base = c.Peak; T.Hits = c.Hits;
            T.W[g, n] = Math.Min(MostWeight, x[2]); T.P[g, n] = x[3]; T.V[g, n] = x[4];
        }
    }

    static Curve Pack(Table T)
    {
        var c = new Curve { Peak = Math.Round(T.Peak), Hits = T.Hits };
        for (int g = 1; g < Gears; g++) for (int n = 0; n < Bins; n++)
            if (T.W[g, n] > 0) c.Cells.Add(new[] { g, n, Math.Round(T.W[g, n], 1), Math.Round(T.P[g, n], 2), Math.Round(T.V[g, n]) });
        return c;
    }

    void Save()
    {
        if (!dirty || car == null) return;
        dirty = false;
        string file = FileOf(car), text = JsonConvert.SerializeObject(new CarFile { Bop = bop, Normal = Pack(normal), WithBop = Pack(withBop) });
        if (inBackground) ThreadPool.QueueUserWorkItem(x => Write(file, text)); else Write(file, text);
    }

    readonly object disk = new object();
    void Write(string file, string text)
    {
        lock (disk)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string temp = file + ".tmp";
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
            }
            catch (Exception ex) { Log("shift points not saved: " + ex.Message); }
        }
    }

    public void Close()
    {
        string file, text;
        lock (gate)
        {
            if (!dirty || car == null) return;
            dirty = false; file = FileOf(car);
            text = JsonConvert.SerializeObject(new CarFile { Bop = bop, Normal = Pack(normal), WithBop = Pack(withBop) });
        }
        Write(file, text);
    }
}