// Lap memory of the GT7 Pro Dashboard: keeps laps, track and the personal best lap across
// telemetry dropouts and restarts. No SimHub dependency, so it can be tested on its own.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public struct Frame
{
    public double Wall;                     // seconds, monotonic
    public int Laps, CurrentLap, TotalLaps; // completed laps, displayed lap, race distance
    public double Now, Last, Best;          // lap times in seconds
    public double X, Y, Z, Rpm;
    public string Car;
    public string Class;                    // GR3 ... as sent by GT7, empty = unknown
    public double Speed, Fuel, Day;         // km/h (0 = unknown), percent, seconds since midnight on the track
}

/// <summary>Driven line of one lap: distance, time and position per sample.</summary>
public class Trace
{
    public double Time;
    public bool HasPos = true;
    public List<double> D = new List<double>(), T = new List<double>();
    public List<double> X = new List<double>(), Y = new List<double>(), Z = new List<double>();
    [JsonIgnore] public double Len { get { return D.Count == 0 ? 0 : D[D.Count - 1]; } }

    public void Add(double d, double t, double x, double y, double z) { D.Add(d); T.Add(t); X.Add(x); Y.Add(y); Z.Add(z); }

    /// <summary>Interpolates one column at the given distance.</summary>
    public double At(List<double> col, double d)
    {
        int lo = 0, hi = D.Count - 1;
        if (d <= D[0]) return col[0];
        if (d >= D[hi]) return col[hi];
        while (hi - lo > 1) { int m = (lo + hi) / 2; if (D[m] <= d) lo = m; else hi = m; }
        double span = D[hi] - D[lo];
        return span > 0 ? col[lo] + (d - D[lo]) / span * (col[hi] - col[lo]) : col[lo];
    }
}

/// <summary>Personal best and its driven line for one track/car combination.</summary>
public class Combo
{
    public string Track, Car;
    public double PB;
    public string Date;
    public Trace Trace;
    public string Class;
    public double Day;                      // time of day on the track of the personal best, seconds
    [JsonIgnore] public string TopCar;    // fastest car of the same class on this track
    [JsonIgnore] public double TopTime;
    [JsonIgnore] public Trace OtherLine;     // same track, other car: good enough for the map
}

/// <summary>Files below PluginsData.</summary>
public class LapStore
{
    readonly string dir, telemetryDir;
    readonly object gate = new object();
    public Action<string> Log = delegate { };
    public Func<string, string> ClassOf = car => null;

    public LapStore(string pluginsData)
    {
        dir = Path.Combine(pluginsData, "GT7_ProDashboard", "Laps");
        telemetryDir = Path.Combine(pluginsData, "GranTurismo7", "PersistantTracker");
        Directory.CreateDirectory(dir);
    }

    string FileOf(string track, string car)
    {
        string name = track + "_" + car;
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '-');
        return Path.Combine(dir, name + ".json");
    }

    public Combo Load(string track, string car, string cls = null)
    {
        lock (gate)
        {
            var c = LoadOwn(track, car);
            if (!string.IsNullOrEmpty(cls)) c.Class = cls;
            if (string.IsNullOrEmpty(c.Class)) c.Class = ClassOf(car);
            Top(c);
            return c;
        }
    }

    /// <summary>Fastest stored lap of any car of the same class on this track.</summary>
    void Top(Combo c)
    {
        c.TopCar = null; c.TopTime = 0;
        if (string.IsNullOrEmpty(c.Class)) return;
        var all = new Dictionary<string, Combo>();
        foreach (var o in Directory.GetFiles(dir, c.Track + "_*.json").Select(Read)) if (o != null && o.Track == c.Track) all[o.Car] = o;
        all[c.Car] = c;
        foreach (var o in all.Values)
        {
            if (o.PB <= 0 || c.TopTime > 0 && o.PB >= c.TopTime) continue;
            if ((string.IsNullOrEmpty(o.Class) ? ClassOf(o.Car) : o.Class) != c.Class) continue;
            c.TopCar = o.Car; c.TopTime = o.PB;
        }
    }

    Combo LoadOwn(string track, string car)
    {
        {
            var c = Read(FileOf(track, car)) ?? new Combo { Track = track, Car = car };
            if (c.PB > 0 && (c.Trace == null || !c.Trace.HasPos || Math.Abs(c.Trace.Time - c.PB) > 0.002))
            {
                // The line of the best lap is missing: take it from SimHub's own recording of that lap
                var t = Guard(() => FromTelemetry(car, c.PB)) ?? c.Trace;
                if (t != null && !t.HasPos)
                {
                    var other = Directory.GetFiles(dir, track + "_*.json").Select(Read)
                        .FirstOrDefault(o => o != null && o.Track == track && o.Trace != null && o.Trace.HasPos);
                    if (other != null) t = WithLine(t, other.Trace);
                }
                if (t != null && t != c.Trace) { c.Trace = t; Write(c); }
            }
            if (c.Trace == null || !c.Trace.HasPos)
                c.OtherLine = Directory.GetFiles(dir, track + "_*.json").Select(Read)
                    .Where(o => o != null && o.Track == track && o.Trace != null && o.Trace.HasPos).Select(o => o.Trace).FirstOrDefault();
            return c;
        }
    }

    public void Save(Combo c) { lock (gate) Write(c); }

    static Combo Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var c = JsonConvert.DeserializeObject<Combo>(File.ReadAllText(file));
            if (c != null && c.Trace != null && c.Trace.D.Count < 10) c.Trace = null;
            return c;
        }
        catch { return null; }
    }

    // Written to a temporary file first, so a power cut cannot destroy the saved lap
    void Write(Combo c)
    {
        try
        {
            string file = FileOf(c.Track, c.Car), tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(c));
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }
        catch (Exception ex) { Log("saving failed: " + ex.Message); }
    }

    Trace Guard(Func<Trace> f)
    {
        try { return f(); } catch (Exception ex) { Log("import failed: " + ex.Message); return null; }
    }

    /// <summary>SimHub's own recording of exactly this lap (same car, same time to the millisecond).</summary>
    Trace FromTelemetry(string car, double time)
    {
        if (!Directory.Exists(telemetryDir)) return null;
        string name = TimeSpan.FromMilliseconds(Math.Round(time * 1000)).ToString(@"hh\.mm\.ss\.fff") + "0_*.tm.gz";
        foreach (var session in Directory.GetDirectories(telemetryDir))
        {
            string carDir = Path.Combine(session, car);
            if (!Directory.Exists(carDir)) continue;
            foreach (var file in Directory.GetFiles(carDir, name)) { var t = ReadTelemetry(file); if (t != null) return t; }
        }
        return null;
    }

    public static Trace ReadTelemetry(string file)
    {
        JObject j;
        using (var gz = new GZipStream(File.OpenRead(file), CompressionMode.Decompress))
        using (var rd = new StreamReader(gz, Encoding.UTF8))
        using (var js = new JsonTextReader(rd) { DateParseHandling = DateParseHandling.None })
            j = JObject.Load(js);
        double lap = TimeSpan.Parse((string)j["LapTime"], CultureInfo.InvariantCulture).TotalSeconds;
        var p = j["CarCoordinates"].Select(k => new[] {
            TimeSpan.Parse((string)k["Key"], CultureInfo.InvariantCulture).TotalSeconds,
            (double)k["Value"][0], (double)k["Value"][1], (double)k["Value"][2] }).ToList();
        // The first samples can still be from before the line
        for (int i = Math.Min(5, p.Count - 2); i >= 0; i--)
            if (Dist(p[i], p[i + 1]) > 130 * Math.Max(0.02, p[i + 1][0] - p[i][0])) { p.RemoveRange(0, i + 1); break; }
        var t = new Trace { Time = lap };
        double d = 0;
        for (int i = 0; i < p.Count; i++)
        {
            if (i > 0)
            {
                if (p[i][0] <= p[i - 1][0]) { p[i] = p[i - 1]; continue; }
                d += Dist(p[i - 1], p[i]);
            }
            t.Add(d, p[i][0], p[i][1], p[i][2], p[i][3]);
        }
        return t.D.Count > 50 && Math.Abs(t.T[t.T.Count - 1] - lap) < 2 ? t : null;
    }

    static double Dist(double[] a, double[] b)
    {
        return Math.Sqrt((a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]) + (a[3] - b[3]) * (a[3] - b[3]));
    }

    /// <summary>Puts the times of a lap without positions onto the line of another lap on the same track.</summary>
    public static Trace WithLine(Trace times, Trace line)
    {
        var r = new Trace { Time = times.Time };
        double k = times.Len / line.Len;
        for (int i = 0; i < line.D.Count; i++)
            r.Add(line.D[i], times.At(times.T, line.D[i] * k), line.X[i], line.Y[i], line.Z[i]);
        return r;
    }
}

public class LapEngine
{
    class LapInfo { public double Time, Delta; public int Status; public bool Pit, Guest; }     // 4 = PB, 3 = session best, 1 = faster than last, 2 = slower

    /// <summary>Position on one reference lap and the smoothed estimate against it.</summary>
    class Tracker
    {
        public Trace Line;
        public double Pos, Smooth, SmoothT, LostFor;
        public double Diff, DiffWall = -1;  // speed against the reference lap at this place, smoothed
        public bool Locked;
    }

    class Lap
    {
        public Trace Trace = new Trace();
        public bool Armed, Bad;             // Bad: not recorded from the line, never used as reference
        public double StartWall, LastT, Offset, Dist;
        public bool Guest, Pit, SlowEnd, Refuel;    // driven by a guest / in or out lap / crossed the line at pit speed
        public double Day, Fuel = -1;
        public readonly Tracker Pb = new Tracker(), Best = new Tracker();
    }

    class Session
    {
        public string Car, Track, Class;
        public bool Guessed;                // track not yet confirmed: taken over from the previous session or only likely
        public bool Likely;                 // guessed by the track finder, taken back when it changes its mind
        public int Laps;
        public Lap Cur;
        public SortedDictionary<int, LapInfo> List = new SortedDictionary<int, LapInfo>();
        public Trace PbTrace; public int PbLap; public double PbTime; public double PbDay;  // best lap that may become the personal best
        public bool Undo; public double UndoPB, UndoDay; public Trace UndoTrace; public string UndoDate; public int UndoLap;
        public Trace BestTrace; public int BestLap; public double BestTime;   // best official lap of the session
        public double LastDelta;
        public int LastLap, LastStatus;
    }

    class Closing { public Lap Lap; public int Number; public double Wall, PrevLast, Gap; }

    readonly LapStore store;
    readonly bool sync;
    Session s;
    Closing closing;
    Combo combo;
    string comboKey = "";
    int loadId;
    Frame p;                                // previous accepted frame
    Frame seen; bool hasSeen;               // previous frame, accepted or not
    double doubtSince = -1; int doubtCount;
    Lap lastLap;                            // the lap finished before the current one

    // --- Output ---
    public TrackFinder Finder;              // null: the track is given with every update
    public volatile string TrackName = "", LapTimes = "", LapStatus = "", PBText = "00:00.000";
    public int CurrentLap, CompletedLaps, TotalLaps, LastLap, LastLapStatus, EstStatus;
    public double PB, EstTime, LastLapDelta, Progress = -1;
    public double LapNow;
    public double? SpeedDiff, SessionSpeedDiff;    // km/h against the reference lap at the same place, null = unknown
    public double SessionBest, SessionEst;  // best lap of this session and the estimate against it
    public int SessionId;                   // changes with every new session
    public Trace MapLine;                   // line for the track map, null while unknown
    public string MapKey = "";
    public TimeSpan LastLapTime, BestLapTime;
    public bool Guest;                      // set from outside: laps count for the session only
    public string Class = "", TopCar = "", LapMarks = "";
    public double TopTime;

    public LapEngine(LapStore store, bool synchronous) { this.store = store; sync = synchronous; }

    /// <summary>Only called with real data. During a dropout nothing is called and everything keeps its value.</summary>
    public void Update(Frame f, string track = null, string trackName = null)
    {
        // Frozen data (dropout or pause) can carry a wrong lap time
        bool frozen = hasSeen && f.X == seen.X && f.Y == seen.Y && f.Z == seen.Z && f.Rpm == seen.Rpm;
        seen = f; hasSeen = true;
        if (frozen || f.Laps < 0 || string.IsNullOrEmpty(f.Car) || (f.X == 0 && f.Z == 0)) return;

        if (s == null || f.Car != s.Car) { Start(f); }
        else
        {
            double gap = f.Wall - p.Wall;
            double jump = Dist(f, p);
            bool teleported = jump > 300 + 120 * gap;
            double now = f.Now + s.Cur.Offset;
            bool lapsBack = f.Laps < s.Laps;
            bool timeBack = f.Laps == s.Laps && s.Cur.Armed && now < s.Cur.LastT - 0.3;
            if (lapsBack || timeBack || (teleported && f.Laps == s.Laps))
            {
                // Real restart, or only a few wrong values after a dropout? Wait before throwing laps away.
                if (doubtSince < 0) { doubtSince = f.Wall; doubtCount = 0; }
                doubtCount++;
                if (f.Wall - doubtSince < 1 || doubtCount < 30) return;
                if (lapsBack || s.Laps == 0 && (teleported || f.Now < 3)) Start(f);
                else if (timeBack && !teleported && gap < 10)
                {
                    s.Cur.Offset += s.Cur.LastT + gap - now;    // the lap timer lost time, the lap goes on
                    s.Cur.Bad = true;
                }
                else { s.Cur = NewLap(f); s.Cur.Bad = true; s.Cur.Armed = true; }
            }
            doubtSince = -1;
        }

        if (f.Laps > s.Laps)
        {
            // Nobody finishes a flying lap at pit lane speed
            // Only the same car is comparable: slow cars can cross some lines at pit lane speed on every lap
            var line = combo == null ? null : combo.Trace;
            double refSpeed = LineSpeed(line);
            if (refSpeed > 0 && s.Cur.LastT > line.Time) refSpeed *= line.Time / s.Cur.LastT;    // slower car, slower over the line
            s.Cur.SlowEnd = f.Speed > 0 && f.Speed < PitSpeed && (refSpeed <= 0 || f.Speed < refSpeed * 0.6);
            bool fromPit = s.Cur.SlowEnd && (refSpeed > 0 || s.Cur.Refuel);
            if (fromPit) s.Cur.Pit = true;
            if (Finder != null && f.Wall - p.Wall < 0.5) Finder.AtLine();
            closing = new Closing { Lap = s.Cur, Number = f.Laps, Wall = f.Wall, PrevLast = p.Last, Gap = f.Wall - p.Wall };
            if (f.Laps - s.Laps > 1) closing.Lap.Bad = true;
            lastLap = closing.Lap;
            s.Laps = f.Laps;
            s.Cur = NewLap(f);
            s.Cur.Pit = fromPit;            // the lap out of the pits
        }

        if (Finder != null) { Finder.Update(f.X, f.Z, s.Cur.Bad ? -1 : f.Now); track = Finder.Id; trackName = Finder.Name; }
        UpdateTrack(track, trackName);
        if (closing != null) CloseLap(f);
        Record(f);
        Estimate(f);

        CurrentLap = f.CurrentLap; CompletedLaps = f.Laps; TotalLaps = f.TotalLaps;
        LastLap = s.LastLap; LastLapStatus = s.LastStatus; LastLapDelta = s.LastDelta;
        LapInfo last;
        LastLapTime = Span(s.List.TryGetValue(s.LastLap, out last) ? last.Time : 0);
        bool anyPit = s.List.Values.Any(l => l.Pit);
        double best = s.List.Values.Where(l => !l.Pit).Select(l => l.Time).DefaultIfEmpty(0).Min();
        if (best > 0 && !anyPit && f.Best > 0 && f.Best < best) best = f.Best;
        BestLapTime = Span(best);
        p = f;
    }

    static TimeSpan Span(double sec) { return TimeSpan.FromMilliseconds(Math.Round(sec * 1000)); }
    static double Dist(Frame a, Frame b) { return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z)); }
    static Lap NewLap(Frame f) { return new Lap { StartWall = f.Wall }; }

    void Start(Frame f)
    {
        var old = s;
        s = new Session { Car = f.Car, Class = f.Class, Laps = f.Laps, Cur = NewLap(f) };
        SessionId++;
        if (Finder != null) Finder.Reset();
        closing = null; doubtSince = -1;
        // Same place as before (for example a race restart): the track is still the same
        if (old != null && old.Track != null && combo != null && combo.Trace != null && combo.Trace.HasPos && combo.Track == old.Track && Near(combo.Trace, f))
        { s.Track = old.Track; s.Guessed = true; }
        else TrackName = "";
        s.Cur.Armed = true;
        s.Cur.Bad = f.Now > 3 || f.Laps > 0;     // joined in the middle of a lap
        if (f.Laps > 0 && f.Last > 0)
        {
            s.List[f.Laps] = new LapInfo { Time = f.Last };
            s.LastLap = f.Laps;
        }
        p = f;
        PublishLaps();
        LoadCombo();
    }

    static bool Near(Trace t, Frame f)
    {
        for (int i = 0; i < t.D.Count; i++)
        {
            double dx = t.X[i] - f.X, dy = t.Y[i] - f.Y, dz = t.Z[i] - f.Z;
            if (dx * dx + dy * dy + dz * dz < 40 * 40) return true;
        }
        return false;
    }

    // The first certain result of a session counts
    void UpdateTrack(string id, string name)
    {
        bool likely = false;
        if (string.IsNullOrEmpty(id) && Finder != null && Finder.LikelyId != null) { id = Finder.LikelyId; name = Finder.LikelyName; likely = true; }
        if (string.IsNullOrEmpty(id))
        {
            if (!s.Likely) return;
            s.Track = null; s.Guessed = s.Likely = false; TrackName = ""; s.Cur.Pb.Line = null;     // it was another layout
            LoadCombo();
            return;
        }
        if (s.Track != null && (!s.Guessed || likely && id == s.Track)) return;
        if (likely && s.Track != null && !s.Likely) return;                 // the track of the previous session is as good a guess
        TrackName = name ?? "";
        s.Guessed = s.Likely = likely;
        if (id == s.Track) return;
        s.Track = id;
        s.Cur.Pb.Line = null;
        LoadCombo();
    }
    void LoadCombo()
    {
        string key = s.Track == null ? "" : s.Track + "|" + s.Car;
        if (key == comboKey && combo != null) { Publish(); return; }
        comboKey = key; combo = null; int id = ++loadId;
        Publish();
        if (key == "") return;
        string track = s.Track, car = s.Car, cls = s.Class;
        if (sync) { combo = store.Load(track, car, cls); Publish(); return; }
        ThreadPool.QueueUserWorkItem(delegate
        {
            Combo c;
            try { c = store.Load(track, car, cls); } catch { c = new Combo { Track = track, Car = car }; }
            if (id == loadId) loaded = c;
        });
    }
    volatile Combo loaded;

    void Publish()
    {
        PB = combo == null ? 0 : combo.PB;
        bool own = combo != null && combo.Trace != null && combo.Trace.HasPos;
        MapLine = combo == null ? null : own ? combo.Trace : combo.OtherLine;
        Class = combo == null ? s.Class ?? "" : combo.Class ?? "";
        TopCar = combo == null ? "" : combo.TopCar ?? ""; TopTime = combo == null ? 0 : combo.TopTime;
        MapKey = combo == null ? "" : combo.Track + "_" + combo.Car;
        var t = Span(PB);
        PBText = string.Format("{0:D2}:{1:D2}.{2:D3}", (int)t.TotalMinutes, t.Seconds, t.Milliseconds);
    }

    // --- Finished laps ---
    void CloseLap(Frame f)
    {
        var c = closing;
        double own = c.Lap.LastT, waited = f.Wall - c.Wall;
        bool fits = f.Last > 0 && Math.Abs(f.Last - own) < 1.5 + c.Gap;
        bool changed = f.Last > 0 && Math.Abs(f.Last - c.PrevLast) > 0.0005;
        // LastLapTime can arrive after the lap counter: an unchanged value is only believed after a second
        if (changed && (fits || c.Lap.Bad) || fits && waited > 1) Finish(c, f.Last, true);
        else if (waited > 3)
        {
            if (changed) { c.Lap.Bad = true; Finish(c, f.Last, true); }
            else if (own > 10 && !c.Lap.Bad) { c.Lap.Bad = true; Finish(c, own, false); }
            else closing = null;
        }
    }

    void Finish(Closing c, double time, bool official)
    {
        closing = null;
        double prev = 0, best = 0;
        foreach (var l in s.List) { prev = l.Value.Time; if (l.Value.Pit) continue; if (best == 0 || l.Value.Time < best) best = l.Value.Time; }
        double pb = combo == null ? 0 : combo.PB;
        var info = new LapInfo { Time = time, Delta = pb > 0 ? time - pb : 0 };
        info.Pit = c.Lap.Pit; info.Guest = c.Lap.Guest;
        info.Status = info.Pit ? 2 : best == 0 || time <= best ? 3 : time < prev ? 1 : 2;
        s.List[c.Number] = info;
        s.LastLap = c.Number;
        s.LastDelta = info.Delta;

        var t = c.Lap.Trace;
        bool usable = official && !c.Lap.Bad && t.D.Count > 30 && c.Lap.Dist > 500;
        for (int i = 1; usable && i < t.T.Count; i++) if (t.T[i] - t.T[i - 1] > 5 && t.D[i] - t.D[i - 1] > 50) usable = false;
        if (usable && combo != null && combo.Trace != null && Math.Abs(c.Lap.Dist - combo.Trace.Len) > combo.Trace.Len * 0.1) usable = false;
        if (usable) { t.Time = time; if (time > t.T[t.T.Count - 1]) t.Add(c.Lap.Dist + 0.1, time, p.X, p.Y, p.Z); }

        if (official && !info.Pit && !info.Guest && (s.PbTime == 0 || time < s.PbTime))
        {
            s.PbTime = time; s.PbLap = c.Number; s.PbTrace = usable ? t : null; s.PbDay = c.Lap.Day;
        }
        if (official && !info.Pit && (s.BestTime == 0 || time < s.BestTime))
        {
            s.BestTime = time; s.BestLap = c.Number; s.BestTrace = usable ? t : null;
        }
        else if (usable && !info.Pit && s.BestTrace == null) s.BestTrace = t;    // at least the shape of the lap
        StoreBest();
        s.LastStatus = info.Status;
        PublishLaps();
    }

    /// <summary>Also runs when the track is recognised later than the first finished lap.</summary>
    void StoreBest()
    {
        if (combo == null || s.Guessed) return;     // nothing is stored under a track that is only likely
        bool changed = false;
        if (s.PbTime > 0 && (combo.PB <= 0 || s.PbTime < combo.PB - 0.0005))
        {
            s.Undo = true; s.UndoPB = combo.PB; s.UndoDate = combo.Date; s.UndoTrace = combo.Trace; s.UndoDay = combo.Day; s.UndoLap = s.PbLap;
            combo.PB = s.PbTime; combo.Day = s.PbDay;
            combo.Date = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            s.List[s.PbLap].Status = 4;
            if (s.LastLap == s.PbLap) s.LastStatus = 4;
            changed = true;
        }
        var t = s.PbTrace;
        if (t != null && t != combo.Trace)
        {
            if (combo.Trace == null || t.Time < combo.Trace.Time - 0.0005) { combo.Trace = t; changed = true; }
            else if (!combo.Trace.HasPos) { combo.Trace = LapStore.WithLine(combo.Trace, t); changed = true; }
            if (changed) s.Cur.Pb.Line = null;
        }
        if (!changed) return;
        SaveCombo();
    }

    void SaveCombo()
    {
        if (combo.PB > 0 && !string.IsNullOrEmpty(combo.Class) && (combo.TopTime <= 0 || combo.PB < combo.TopTime || combo.TopCar == combo.Car && combo.PB <= combo.TopTime))
        { combo.TopTime = combo.PB; combo.TopCar = combo.Car; }
        Publish(); PublishLaps();
        var copy = Copy();
        if (sync) store.Save(copy); else ThreadPool.QueueUserWorkItem(delegate { store.Save(copy); });
    }

    Combo Copy() { return new Combo { Class = combo.Class, Day = combo.Day, Track = combo.Track, Car = combo.Car, PB = combo.PB, Date = combo.Date, Trace = combo.Trace }; }

    void PublishLaps()
    {
        // Entry n belongs to lap n+1, empty when the lap was not seen
        int n = s.List.Count == 0 ? 0 : s.List.Keys.Max();
        var a = new string[n]; var b = new string[n]; var m = new string[n];
        for (int i = 0; i < n; i++)
        {
            LapInfo l;
            bool ok = s.List.TryGetValue(i + 1, out l);
            a[i] = ok ? l.Time.ToString("0.000", CultureInfo.InvariantCulture) : "";
            b[i] = ok ? l.Status.ToString() : "0";
            m[i] = ok && l.Pit ? "BOX" : ok && l.Guest ? "G" : "";
        }
        LapMarks = string.Join("|", m);
        LapTimes = string.Join("|", a); LapStatus = string.Join("|", b);
    }

    /// <summary>Refuelling happens in the pits only. Right after the line it also proves that the lap before ended in the pit lane.</summary>
    void Refuelled(Lap c)
    {
        c.Pit = c.Refuel = true;
        LapInfo l;
        if (c.Dist > 1500 || lastLap == null || !lastLap.SlowEnd || lastLap.Pit) return;
        lastLap.Pit = true;
        if (closing != null) return;        // not booked yet, Finish sees the mark
        if (!s.List.TryGetValue(s.Laps, out l)) return;
        l.Pit = true; l.Status = 2; s.LastStatus = s.LastLap == s.Laps ? 2 : s.LastStatus;
        if (s.BestLap == s.Laps) { s.BestTime = 0; s.BestTrace = null; s.BestLap = 0; }
        if (s.PbLap != s.Laps) return;
        s.PbTime = 0; s.PbTrace = null; s.PbLap = 0;
        if (combo == null || !s.Undo || s.UndoLap != s.Laps) return;
        combo.PB = s.UndoPB; combo.Date = s.UndoDate; combo.Trace = s.UndoTrace; combo.Day = s.UndoDay; s.Undo = false; s.Cur.Pb.Line = null;
        if (combo.TopCar == combo.Car) combo.TopTime = 0;
        // Save first, then read again for the best of the class
        string track = s.Track, car = s.Car, cls = s.Class; int id = ++loadId; var copy = Copy();
        Publish(); PublishLaps();
        if (sync) { store.Save(copy); combo = store.Load(track, car, cls); Publish(); return; }
        ThreadPool.QueueUserWorkItem(delegate { store.Save(copy); try { var n = store.Load(track, car, cls); if (id == loadId) loaded = n; } catch { } });
    }

    const double PitSpeed = 130;            // km/h, clearly above the pit lane limit

    static double LineSpeed(Trace t)
    {
        if (t == null || !t.HasPos || t.Len < 500) return 0;
        double a = t.At(t.T, t.Len - 80), b = t.At(t.T, t.Len - 20);
        return b > a ? 60 / (b - a) * 3.6 : 0;
    }

    // --- Current lap ---
    void Record(Frame f)
    {
        var l = loaded;
        if (l != null) { loaded = null; if (l.Track + "|" + l.Car == comboKey) { combo = l; Publish(); } }
        if (combo != null) StoreBest();

        var c = s.Cur;
        if (Guest) c.Guest = true;
        c.Day = f.Day;
        if (f.Fuel > 0)
        {
            // Compared with the last moving moment: slow refuelling adds very little per frame
            bool stands = f.Speed < 5;
            if (c.Fuel > 0 && f.Fuel > c.Fuel + (stands ? 0.3 : 1)) { Refuelled(c); c.Fuel = f.Fuel; }
            if (!stands || c.Fuel < 0 || f.Fuel < c.Fuel) c.Fuel = f.Fuel;
        }
        if (!c.Armed)
        {
            // The lap timer can still show the previous lap for a few frames
            if (f.Now > f.Wall - c.StartWall + 5) return;
            c.Armed = true;
        }
        double now = f.Now + c.Offset;
        if (now > f.Wall - c.StartWall + 5) c.Bad = true;     // more lap time than really passed
        c.Dist += Dist(f, p);
        c.LastT = now;
        var t = c.Trace;
        int n = t.D.Count;
        if (n == 1 && now <= 0) { t.D.Clear(); t.T.Clear(); t.X.Clear(); t.Y.Clear(); t.Z.Clear(); c.Dist = 0; n = 0; }  // still waiting for the start
        if (n == 0 || c.Dist - t.D[n - 1] >= 8 && now > t.T[n - 1]) t.Add(c.Dist, now, f.X, f.Y, f.Z);
    }

    void Estimate(Frame f)
    {
        var c = s.Cur;
        var r = combo == null ? null : combo.Trace;
        double est = r == null || combo.PB <= 0 || !c.Armed ? 0 : Against(f, r, combo.PB, c.Pb);
        // The session best only counts with its own line, a new race starts without one
        var b = s.BestTrace;
        SessionEst = b == null || !b.HasPos || s.BestTime <= 0 || !c.Armed ? 0 : Against(f, b, s.BestTime, c.Best);
        SpeedDiff = est <= 0 ? null : Speed(f, r, c.Pb);
        SessionSpeedDiff = SessionEst <= 0 ? null : Speed(f, b, c.Best);
        SessionBest = s.BestTime;
        LapNow = f.Now;
        if (est <= 0) { EstTime = 0; EstStatus = 0; Progress = -1; return; }

        EstTime = est;
        Progress = Math.Min(0.999, c.Pb.Pos / r.Len);
        double best = BestLapTime.TotalSeconds, last = LastLapTime.TotalSeconds;
        EstStatus = EstTime < combo.PB - 0.005 ? 4 : best > 0 && EstTime < best - 0.005 ? 3 : last > 0 && EstTime < last - 0.005 ? 1 : 2;
    }

    /// <summary>Own speed minus the speed of the reference lap at the same place.</summary>
    static double? Speed(Frame f, Trace r, Tracker q)
    {
        if (!r.HasPos || q.LostFor > 0 || f.Speed <= 5) { q.DiffWall = -1; return null; }
        double from = Math.Max(0, q.Pos - 15), to = Math.Min(r.Len, q.Pos + 15), dt = r.At(r.T, to) - r.At(r.T, from);
        if (to - from < 10 || dt <= 0) { q.DiffWall = -1; return null; }
        double diff = f.Speed - (to - from) / dt * 3.6, gap = f.Wall - q.DiffWall;
        q.Diff = q.DiffWall < 0 || gap > 1 ? diff : q.Diff + (diff - q.Diff) * (1 - Math.Exp(-gap / 0.25));
        q.DiffWall = f.Wall;
        return q.Diff;
    }

    /// <summary>Expected lap time when the rest of the lap is driven like the reference lap. 0 while the position is unknown.</summary>
    double Against(Frame f, Trace r, double target, Tracker q)
    {
        var c = s.Cur;
        if (q.Line != r) { q.Line = r; q.Pos = 0; q.Locked = false; q.Smooth = 0; q.LostFor = 0; }
        double moved = Dist(f, p), gap = f.Wall - p.Wall;
        double expected = Math.Min(r.Len, q.Pos + moved);
        if (!r.HasPos)
        {
            // Distance only: the first lap starts somewhere on the grid, so begin with the second one
            if (s.Laps == 0 || c.Bad) return 0;
            q.Pos = expected; q.Locked = true;
        }
        else
        {
            double from, to;
            if (!q.Locked) { from = c.Bad ? 0 : c.Dist - 600; to = c.Bad ? r.Len : c.Dist + (s.Laps == 0 ? 800 : 300); }
            else if (q.LostFor > 3) { from = 0; to = r.Len; }
            else { from = expected - 40; to = expected + 40 + 100 * Math.Max(0, gap - 0.1); }
            double pos, miss = Match(r, f, moved, from, to, expected, out pos);
            if (miss < (q.Locked && q.LostFor <= 3 ? 40 : 20)) { q.Pos = pos; q.Locked = true; q.LostFor = 0; }
            else if (q.Locked) { q.Pos = expected; q.LostFor += Math.Min(gap, 1); }
        }
        if (!q.Locked) return 0;

        // Time still needed on the reference lap from this position
        double est = c.LastT + Math.Max(0, target - r.At(r.T, q.Pos) * target / r.Time);
        if (q.Smooth <= 0) q.Smooth = est;
        else q.Smooth += (est - q.Smooth) * (1 - Math.Exp(-Math.Max(0, c.LastT - q.SmoothT) / 0.4));
        q.SmoothT = c.LastT;
        return Math.Max(q.Smooth, c.LastT);
    }
    /// <summary>Closest point on the reference line between two distances, driving in the same direction.</summary>
    double Match(Trace r, Frame f, double moved, double from, double to, double expected, out double pos)
    {
        int lo = 0, hi = r.D.Count - 1, n = r.D.Count;
        while (lo < hi) { int m = (lo + hi) / 2; if (r.D[m] < from) lo = m + 1; else hi = m; }
        double best = double.MaxValue; pos = expected;
        for (int k = Math.Max(0, lo - 1); k < n - 1 && r.D[k] <= to; k++)
        {
            double dx = r.X[k + 1] - r.X[k], dy = r.Y[k + 1] - r.Y[k], dz = r.Z[k + 1] - r.Z[k];
            if (moved > 0.2 && moved < 50 && dx * (f.X - p.X) + dz * (f.Z - p.Z) < 0) continue;
            double len2 = dx * dx + dy * dy + dz * dz;
            double q = len2 > 0 ? ((f.X - r.X[k]) * dx + (f.Y - r.Y[k]) * dy + (f.Z - r.Z[k]) * dz) / len2 : 0;
            q = Math.Max(0, Math.Min(1, q));
            double gx = f.X - r.X[k] - q * dx, gy = f.Y - r.Y[k] - q * dy, gz = f.Z - r.Z[k] - q * dz;
            double g = gx * gx + gy * gy + gz * gz;
            if (g < best) { best = g; pos = r.D[k] + q * (r.D[k + 1] - r.D[k]); }
        }
        return Math.Sqrt(best);
    }
}
