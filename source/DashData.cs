// Values for the GT7 Pro Dashboard: fuel calculation, track map and ready-made texts.
// No SimHub dependency, so it can be tested on its own.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

/// <summary>Fuel use per lap in percent of the tank, refuelling excluded.</summary>
public class FuelCalc
{
    int session = -1, laps;
    double lapStart, refuel, prev;
    bool whole;                                 // current lap seen from its start
    readonly List<double> used = new List<double>();

    public double Fuel, PerLap, LastUse, TankLaps, Margin;
    public bool Known, RaceKnown;               // consumption known / race distance known
    public int PitLap;

    public void Update(int sessionId, int completed, int total, double progress, double fuel)
    {
        if (sessionId != session)
        {
            session = sessionId; laps = completed; lapStart = prev = fuel; refuel = 0;
            used.Clear(); whole = completed == 0; LastUse = 0;
        }
        if (fuel > prev + 0.2) refuel += fuel - prev;
        prev = Fuel = fuel;
        double now = lapStart + refuel - fuel;
        if (completed > laps)
        {
            if (whole && completed == laps + 1) { LastUse = now; used.Add(now); if (used.Count > 5) used.RemoveAt(0); }
            laps = completed; lapStart = fuel; refuel = 0; whole = true; now = 0;
        }
        progress = Math.Max(0, Math.Min(1, progress));
        if (used.Count > 0) PerLap = used.Average();
        else PerLap = whole && progress > 0.15 && progress < 0.97 ? now / progress : 0;     // first lap: extrapolated

        Known = PerLap > 0.05;
        TankLaps = Known ? fuel / PerLap : 0;
        RaceKnown = Known && total > 0;
        Margin = RaceKnown ? fuel - Math.Max(0, total - completed - progress) * PerLap : 0;
        PitLap = RaceKnown && Margin < 0 ? Math.Max(completed + 1, completed + (int)Math.Floor(progress + TankLaps)) : 0;
    }
}

/// <summary>Draws the driven line as one picture per percent of the lap and places the car on it.</summary>
public class TrackMap
{
    public const int W = 604, H = 572, Pad = 26, Steps = 100;
    readonly string root;
    readonly bool sync;
    Trace line, ready;
    string dir = "";
    double minX, minZ, scale, offX, offY;
    int job;

    public Action<string> Log = delegate { };
    public volatile string Image = "";
    public double CarX, CarY;
    public bool HasCar;

    public TrackMap(string root, bool synchronous) { this.root = root; sync = synchronous; }

    public void Update(Trace t, string key, double x, double z, double progress)
    {
        if (t != line)
        {
            line = t; ready = null; Image = ""; HasCar = false; int id = ++job;
            if (t != null && t.HasPos && t.D.Count > 30)
            {
                if (sync) Build(t, key, id);
                else new Thread(() => Build(t, key, id)) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
            }
        }
        if (ready == null || ready != line) return;
        int step = progress < 0 ? 0 : Math.Min(Steps - 1, (int)(progress * Steps));
        string file = Path.Combine(dir, step.ToString("00") + ".png");
        if (file != Image) Image = file;
        double px = offX + (x - minX) * scale, py = offY + (z - minZ) * scale;
        HasCar = px > -20 && py > -20 && px < W + 20 && py < H + 20;
        CarX = Math.Max(0, Math.Min(W, px)); CarY = Math.Max(0, Math.Min(H, py));
    }

    void Build(Trace t, string key, int id)
    {
        try
        {
            double x0 = t.X.Min(), x1 = t.X.Max(), z0 = t.Z.Min(), z1 = t.Z.Max();
            double s = Math.Min((W - 2 * Pad) / Math.Max(1, x1 - x0), (H - 2 * Pad) / Math.Max(1, z1 - z0));
            double ox = (W - (x1 - x0) * s) / 2, oy = (H - (z1 - z0) * s) / 2;
            foreach (char ch in Path.GetInvalidFileNameChars()) key = key.Replace(ch, '-');
            string d = Path.Combine(root, key + "_" + Math.Round(t.Time * 1000).ToString(CultureInfo.InvariantCulture));
            if (!File.Exists(Path.Combine(d, "done")))
            {
                Directory.CreateDirectory(d);
                Func<int, PointF> at = i => new PointF((float)(ox + (t.X[i] - x0) * s), (float)(oy + (t.Z[i] - z0) * s));
                var pts = new List<PointF>(); var dist = new List<double>();
                for (int i = 0; i < t.D.Count; i++)
                {
                    var p = at(i);
                    if (pts.Count > 0 && Math.Abs(p.X - pts[pts.Count - 1].X) + Math.Abs(p.Y - pts[pts.Count - 1].Y) < 1.5) continue;
                    pts.Add(p); dist.Add(t.D[i]);
                }
                var all = pts.ToArray();
                for (int k = 0; k < Steps; k++)
                {
                    if (id != job) return;
                    using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(bmp))
                    using (var grey = new Pen(Color.FromArgb(0x5A, 0x57, 0x4E), 8f) { LineJoin = LineJoin.Round })
                    using (var lit = new Pen(Color.FromArgb(0xF4, 0xF1, 0xEA), 9f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawPolygon(grey, all);
                        int n = dist.Count(v => v <= t.Len * k / Steps);
                        if (k > 0 && n > 1) g.DrawLines(lit, all.Take(n).ToArray());
                        bmp.Save(Path.Combine(d, k.ToString("00") + ".png"), ImageFormat.Png);
                    }
                }
                File.WriteAllText(Path.Combine(d, "done"), "");
                foreach (var old in Directory.GetDirectories(root, key + "_*")) if (old != d) try { Directory.Delete(old, true); } catch { }
            }
            if (id != job) return;
            minX = x0; minZ = z0; scale = s; offX = ox; offY = oy; dir = d;
            ready = t;
        }
        catch (Exception ex) { Log("map failed: " + ex.Message); }
    }
}

/// <summary>Language and units, chosen in the setup and kept in Settings.json.</summary>
public class Settings
{
    public string Language = "en", Units = "metric";
    [Newtonsoft.Json.JsonIgnore] public bool German { get { return Language == "de"; } }
    [Newtonsoft.Json.JsonIgnore] public bool Imperial { get { return Units == "imperial"; } }

    public static Settings Load(string file, Action<string> log)
    {
        try { if (File.Exists(file)) return Newtonsoft.Json.JsonConvert.DeserializeObject<Settings>(File.ReadAllText(file)) ?? new Settings(); }
        catch (Exception ex) { log("settings not readable: " + ex.Message); }
        return new Settings();
    }

    static readonly CultureInfo De = new CultureInfo("de-DE"), Uk = new CultureInfo("en-GB"), Us = new CultureInfo("en-US");
    public string Clock(DateTime t) { return !German && Imperial ? t.ToString("h:mm tt", Us) : t.ToString("HH:mm", CultureInfo.InvariantCulture); }
    public string Date(DateTime t) { return German ? t.ToString("dddd, d. MMMM yyyy", De) : Imperial ? t.ToString("dddd, MMMM d, yyyy", Us) : t.ToString("dddd, d MMMM yyyy", Uk); }
}

/// <summary>Texts as the dashboard shows them. They keep their value during a dropout.</summary>
public class DashText
{
    public const int Rows = 3;
    public string PB = "–", SessionBest = "–", SessionBestDelta = "", Delta = "–", Estimate = "–", Current = "–", TopTime = "–", ClassName = "";
    public double DeltaValue;
    public bool HasDelta;
    public bool HasSpeedDiff; public double SpeedDiff;     // km/h against the lap the delta refers to
    public string TrackClock = "–", PitWord = "Pit";
    public readonly string[] LapNo = new string[Rows], LapTime = new string[Rows], LapDelta = new string[Rows];

    public static string Time(double sec)
    {
        if (sec <= 0) return "–";
        long ms = (long)Math.Round(sec * 1000);
        return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2:000}", ms / 60000, ms / 1000 % 60, ms % 1000);
    }

    public static string Signed(double sec)
    {
        double r = Math.Round(sec, 3);
        return (r < 0 ? "-" : "+") + Math.Abs(r).ToString("0.000", CultureInfo.InvariantCulture);
    }

    /// <summary>bySession: delta and estimate against the best lap of the session instead of the personal best.</summary>
    public void Update(LapEngine e, double now, bool bySession = false)
    {
        double pb = e.PB, best = e.BestLapTime.TotalSeconds;
        PB = Time(pb);
        SessionBest = Time(best);
        SessionBestDelta = Against(best, pb);
        Current = Time(now);
        double est = bySession ? e.SessionEst : e.EstTime, target = bySession ? e.SessionBest : pb;
        HasDelta = est > 0 && target > 0;
        DeltaValue = HasDelta ? est - target : 0;
        double? diff = bySession ? e.SessionSpeedDiff : e.SpeedDiff;
        HasSpeedDiff = diff.HasValue; SpeedDiff = diff ?? 0;
        Delta = HasDelta ? Signed(DeltaValue) : "–";
        Estimate = HasDelta ? Time(est) : "–";
        var laps = e.LapTimes.Length == 0 ? new string[0] : e.LapTimes.Split('|');
        var marks = e.LapMarks.Split('|');
        TopTime = Time(e.TopTime);
        ClassName = e.Class.Length == 3 && e.Class.StartsWith("GR") ? "Gr." + e.Class[2] : e.Class;
        for (int i = 0; i < Rows; i++)
        {
            int n = laps.Length - 1 - i;
            double t = 0;
            if (n >= 0) double.TryParse(laps[n], NumberStyles.Float, CultureInfo.InvariantCulture, out t);
            LapNo[i] = n >= 0 ? (n + 1).ToString() : "";
            LapTime[i] = n >= 0 ? Time(t) : "";
            LapDelta[i] = n < 0 ? "" : n < marks.Length && marks[n] == "BOX" ? PitWord : Against(t, pb);
        }
    }

    /// <summary>Time of day on the track, seconds since midnight.</summary>
    public static string Clock(double sec)
    {
        if (sec <= 0) return "–";
        int min = (int)(sec / 60) % 1440;
        return (min / 60).ToString("00") + ":" + (min % 60).ToString("00");
    }

    static string Against(double t, double pb)
    {
        if (t <= 0 || pb <= 0) return "";
        return Math.Abs(t - pb) < 0.0015 ? "PB" : Signed(t - pb);
    }
}

/// <summary>Idle screen: shown while no car is on track. Short data dropouts must not trigger it.</summary>
public class IdleState
{
    const double Hold = 10, Peek = 60;      // seconds
    double driven = double.NegativeInfinity, tapped = double.NegativeInfinity;

    public void Driving(double now) { driven = now; }
    public bool IsIdle(double now) { return now - driven > Hold && now - tapped > Peek; }

    /// <summary>Returns true when the tap was used to leave the idle screen. It comes back 60 s after the last tap.</summary>
    public bool Tap(double now)
    {
        bool was = IsIdle(now);
        if (now - driven > Hold) tapped = now;
        return was;
    }
}

/// <summary>Rev band and shift flash from GT7's own limits. SimHub only learns its red line while driving, so that one moves.</summary>
public class RevLights
{
    double active = double.NegativeInfinity, since;
    public double Percent;                      // 0..85 up to GT7's shift light, 85..100 up to the limiter
    public double Shift, Limit;

    public void Update(double now, double rpm, double min, double max, bool alert, double otherLimit, double best = 0, bool due = false)
    {
        if (max < 1000) max = otherLimit > 1000 ? otherLimit : 8000;
        if (min < 1000 || min >= max) min = max * 0.93;
        if (best > 0) { min = Math.Min(best, max * 0.99); alert = due; }      // learned shift point instead of GT7's light
        Shift = min; Limit = max;
        Percent = Math.Max(0, Math.Min(100, rpm < min ? rpm / min * 85 : 85 + (rpm - min) / (max - min) * 15));
        if (!alert && rpm < max) return;
        if (now - active > 0.12) since = now;
        active = now;
    }

    /// <summary>Blinks while GT7's shift light is on. Goes out by itself when the data stops.</summary>
    public bool Flash(double now) { return now - active <= 0.12 && (now - since) * 8 % 1 < 0.6; }
}

/// <summary>Lowest gear that stays clear of the shift light at the current speed.</summary>
public class GearAdvice
{
    string car; int last; double held, factor;  // factor = rpm per km/h and gear ratio
    public int Gear;                            // 0 = unknown

    public void Update(double now, string carId, int gear, double speed, double rpm, float[] ratios, double shift, Func<int, double> learned = null)
    {
        if (carId != car) { car = carId; factor = 0; Gear = 0; last = 0; }
        int n = 0;
        while (ratios != null && n < ratios.Length && ratios[n] > 0.05 && (n == 0 || ratios[n] < ratios[n - 1])) n++;
        if (n < 2 || shift < 1000) { Gear = 0; return; }
        if (gear != last) { last = gear; held = now; }
        if (gear >= 1 && gear <= n && speed > 25 && now - held > 0.5)
        {
            double k = rpm / (speed * ratios[gear - 1]);
            factor = factor <= 0 ? k : factor + (k - factor) * 0.03;
        }
        if (factor <= 0) return;
        Func<int, double> at = g => factor * speed * ratios[g - 1];
        Func<int, double> end = g => { double t = learned == null ? 0 : learned(g); return t > 0 ? t : shift; };
        int best = 1;
        while (best < n && at(best) > end(best) * 0.93) best++;
        // Keep the shown gear until its shift light really comes on, otherwise the number flickers
        if (Gear > 0 && Gear <= n && best == Gear + 1 && at(Gear) < end(Gear)) return;
        Gear = best;
    }
}

/// <summary>Car names from CarNames.csv (id;name). GT7 only sends the id.</summary>
public class CarNames
{
    readonly string file;
    string car;
    public Action<string> Log = delegate { };
    public string Name = "", Unknown = "Car ";

    public CarNames(string file) { this.file = file; }

    /// <summary>Reads the file again with every change of car, so edits work without a restart.</summary>
    public void Update(string id)
    {
        if (id == car) return;
        car = id;
        Name = string.IsNullOrEmpty(id) || id == "0" ? "" : Find(id) ?? Unknown + id;
    }

    /// <summary>Second column of the file for one id, null when it is not listed.</summary>
    public string Find(string id)
    {
        try
        {
            if (!File.Exists(file)) return null;
            byte[] raw = File.ReadAllBytes(file);
            string all;
            // Excel saves CSV files in the Windows code page
            try { all = new System.Text.UTF8Encoding(false, true).GetString(raw); }
            catch (ArgumentException) { all = System.Text.Encoding.Default.GetString(raw); }
            foreach (var line in all.TrimStart('\uFEFF').Split('\n'))
            {
                int k = line.IndexOf(';');
                if (k < 0 || line.Substring(0, k).Trim() != id) continue;
                string name = line.Substring(k + 1).Trim().TrimEnd(';').Trim();
                if (name.Length > 1 && name[0] == '"' && name[name.Length - 1] == '"') name = name.Substring(1, name.Length - 2).Replace("\"\"", "\"");
                if (name.Length > 0) return name;
            }
        }
        catch (Exception ex) { Log("car names: " + ex.Message); }
        return null;
    }
}

/// <summary>Gear field: one tap changes the page, two quick taps switch the guest mode.</summary>
public class GearTap
{
    public const double Bounce = 0.08, Double = 0.8;       // seconds
    double first = double.NegativeInfinity, last = double.NegativeInfinity;
    bool pending;
    readonly object gate = new object();        // taps arrive on another thread

    /// <summary>Returns true for the second tap.</summary>
    public bool Tap(double now)
    {
        lock (gate)
        {
            if (now - last < Bounce) return false;          // one touch must not count twice
            last = now;
            if (pending && now - first <= Double) { pending = false; return true; }
            pending = true; first = now;
            return false;
        }
    }

    /// <summary>Returns true once when it stayed at one tap.</summary>
    public bool Single(double now)
    {
        lock (gate)
        {
            if (!pending || now - first <= Double) return false;
            pending = false;
            return true;
        }
    }
}

/// <summary>Wheels that lock or spin, from wheel speed against car speed. Also holds the TCS and ASM lamps.</summary>
public class SlipLights
{
    public const int Spin = 1, Lock = 2;
    const double Hold = 0.4;                    // seconds, otherwise short slips are gone before they are seen
    const double SpinFrom = 0.08, LockFrom = 0.15, Least = 3;      // part of the speed, km/h
    readonly int[] state = new int[4], seen = new int[4];
    readonly double[] until = { -1, -1, -1, -1 }, roll = { 1, 1, 1, 1 };       // roll: wheel speed / car speed without slip
    double tcs = -1, asm = -1;
    string car;

    /// <summary>speed and wheel in km/h, pedals in percent, yaw in rad/s.</summary>
    public void Update(double now, double speed, float[] wheel, bool tcsOn, bool asmOn, double throttle = 100, double brake = 100, double yaw = 0, string carId = null)
    {
        if (carId != car) { car = carId; for (int i = 0; i < 4; i++) roll[i] = 1; }
        if (tcsOn) tcs = now + Hold;
        if (asmOn) asm = now + Hold;
        // In a corner the outer wheels run a longer way than the inner ones (half the track width is about 0.85 m)
        double turn = Math.Abs(yaw) * 0.85 * 3.6;
        for (int i = 0; i < 4; i++)
        {
            double w = wheel == null || wheel.Length < 4 ? speed : wheel[i];
            int n = Judge(speed, w / roll[i], turn, throttle, brake);
            // Two readings in a row (1/60 s apart), a single one can be a bump
            if (n != 0 && n == seen[i]) { state[i] = n; until[i] = now + Hold; }
            seen[i] = n;
            // The rolling size of a tyre differs a little from the size GT7 sends: learned while rolling freely
            if (speed > 60 && brake < 1 && throttle < 30 && turn < speed * 0.01 && Math.Abs(w / speed - 1) < 0.05) roll[i] += (w / speed - roll[i]) * 0.02;
        }
    }

    static int Judge(double speed, double wheel, double turn, double throttle, double brake)
    {
        double more = wheel - speed - turn, less = speed - wheel - turn;
        // Without the matching pedal only strong slip counts: in a slide the car moves sideways and all wheels seem slow
        if (more > Least && more > speed * (throttle > 10 ? SpinFrom : 0.2)) return Spin;
        if (speed > 15 && less > Least && less > speed * (brake > 5 ? LockFrom : 0.25)) return Lock;
        return 0;
    }
    public int State(int i, double now) { return now <= until[i] ? state[i] : 0; }
    public bool Tcs(double now) { return now <= tcs; }
    public bool Asm(double now) { return now <= asm; }
}

/// <summary>
/// Writes wheel speeds to a file, to find good limits for SlipLights. Only when the file exists already:
/// create an empty WheelLog.csv in the data folder to switch it on.
/// </summary>
public class SlipLog
{
    const long Most = 12000000;
    readonly string file; readonly StringBuilder buffer = new StringBuilder(); readonly object gate = new object();
    bool on; long size; int count;

    public SlipLog(string file)
    {
        this.file = file;
        try { on = File.Exists(file); if (on) size = new FileInfo(file).Length; } catch { on = false; }
    }

    public void Add(double now, string car, double speed, double throttle, double brake, double yaw, float[] wheel, int flags, SlipLights lights, int packet = 0, int gear = 0, double rpm = 0, double height = 0, double fuel = 0)
    {
        if (!on || wheel == null || wheel.Length < 4 || speed < 1 && wheel.Max() < 1) return;
        bool slip = wheel.Any(w => Math.Abs(w - speed) > Math.Max(2, speed * 0.03));
        if (!slip && ++count % (throttle > 98 ? 3 : 15) != 0) return;     // steady driving: a few lines per second are enough
        var c = CultureInfo.InvariantCulture; string text = null;
        lock (gate)
        {
            buffer.Append(string.Format(c, "{0:0.000};{1};{2:0.0};{3:0};{4:0};{5:0.00};{6:0.0};{7:0.0};{8:0.0};{9:0.0};{10};", now, car, speed, throttle, brake, yaw, wheel[0], wheel[1], wheel[2], wheel[3], flags));
            for (int i = 0; i < 4; i++) buffer.Append(lights.State(i, now));
            buffer.Append(string.Format(c, ";{0};{1};{2:0};{3:0.000};{4:0.0}", packet, gear, rpm, height, fuel));
            buffer.Append("\r\n");
            if (buffer.Length < 30000) return;
            text = buffer.ToString(); buffer.Clear(); size += text.Length; if (size > Most) on = false;
        }
        System.Threading.ThreadPool.QueueUserWorkItem(x => Write(text));
    }

    public void Close() { string t; lock (gate) { t = buffer.ToString(); buffer.Clear(); } if (t.Length > 0) Write(t); }
    void Write(string text) { try { lock (file) File.AppendAllText(file, text); } catch { on = false; } }
}
