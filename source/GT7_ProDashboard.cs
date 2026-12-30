using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using GameReaderCommon;
using SimHub.Plugins;

[assembly: AssemblyTitle("GT7 Pro Dashboard")]
[assembly: AssemblyVersion("1.0.4.0")]

/// <summary>Feeds LapEngine from SimHub and publishes the result as GT7_ProDashboard.* properties.</summary>
[PluginName("GT7 Pro Dashboard")]
[PluginDescription("Track, laps, personal bests and more for the GT7 Pro Dashboard")]
[PluginAuthor("Krikiator")]
public class GT7_ProDashboard : IPlugin, IDataPlugin
{
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly FuelCalc fuel = new FuelCalc();
    readonly DashText text = new DashText();
    readonly IdleState idle = new IdleState();
    readonly RevLights rev = new RevLights();
    readonly GearAdvice advice = new GearAdvice();
    bool bySession;                     // delta against the session best instead of the personal best
    Type rawType; FieldInfo rawMin, rawMax, rawFlags, rawRatios, rawClass, rawDay, rawWheels, rawSpeed, rawGas, rawBrake, rawTurn, rawPacket, rawPosition, rawTank;
    readonly SlipLights slip = new SlipLights();
    readonly GearTap gearTap = new GearTap();
    SlipLog slipLog;
    ShiftPoint shift;
    Settings settings;
    LapEngine e;
    TrackMap map;
    CarNames names, topName, classes;
    int page, grid, cars;
    double lastTap = -1;
    bool failed;

    public PluginManager PluginManager { get; set; }

    public void Init(PluginManager pluginManager)
    {
        string data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PluginsData"), own = Path.Combine(data, "GT7_ProDashboard");
        var store = new LapStore(data);
        store.Log = m => SimHub.Logging.Current.Warn("GT7 Pro Dashboard: " + m);
        settings = Settings.Load(Path.Combine(own, "Settings.json"), store.Log);
        text.PitWord = settings.German ? "Box" : "Pit";
        this.AttachDelegate("Imperial", () => settings.Imperial);
        this.AttachDelegate("Language", () => settings.Language);
        e = new LapEngine(store, false);
        try { e.Finder = new TrackFinder(Path.Combine(own, "Tracks.json")); }
        catch (Exception ex) { store.Log("track list: " + ex.Message); }
        map = new TrackMap(Path.Combine(own, "Maps"), false);
        map.Log = store.Log;
        names = new CarNames(Path.Combine(own, "CarNames.csv"));
        names.Log = store.Log;
        topName = new CarNames(Path.Combine(own, "CarNames.csv"));
        names.Unknown = topName.Unknown = settings.German ? "Auto " : "Car ";
        // GT7 only sends the class of the car being driven, the others come from this list
        classes = new CarNames(Path.Combine(own, "CarClasses.csv"));
        store.ClassOf = classes.Find;
        shift = new ShiftPoint(Path.Combine(own, "ShiftPoints"), true);
        shift.Log = store.Log;
        slipLog = new SlipLog(Path.Combine(own, "WheelLog.csv"));

        this.AttachDelegate("CurrentLap", () => e.CurrentLap);
        this.AttachDelegate("CompletedLaps", () => e.CompletedLaps);
        this.AttachDelegate("TotalLaps", () => e.TotalLaps);
        this.AttachDelegate("LastLap", () => e.LastLap);
        this.AttachDelegate("LastLapStatus", () => e.LastLapStatus);
        this.AttachDelegate("LastLapDelta", () => e.LastLapDelta);
        this.AttachDelegate("LastLapTime", () => e.LastLapTime);
        this.AttachDelegate("BestLapTime", () => e.BestLapTime);
        this.AttachDelegate("LapTimes", () => e.LapTimes);
        this.AttachDelegate("LapStatus", () => e.LapStatus);
        this.AttachDelegate("TrackName", () => e.TrackName);
        this.AttachDelegate("PersonalBest", () => e.PBText);
        this.AttachDelegate("PersonalBestSeconds", () => e.PB);
        this.AttachDelegate("EstTime", () => e.EstTime);
        this.AttachDelegate("EstStatus", () => e.EstStatus);
        this.AttachDelegate("TrackProgress", () => Progress());

        // Dashboard
        this.AttachDelegate("Page", () => page);
        string picture = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DashTemplates", "GT7 Pro Dashboard", "Idle.jpg");
        this.AttachDelegate("Idle", () => idle.IsIdle(clock.Elapsed.TotalSeconds));
        this.AttachDelegate("IdleImage", () => picture);
        this.AttachDelegate("IdleClock", () => settings.Clock(DateTime.Now));
        this.AttachDelegate("IdleDate", () => settings.Date(DateTime.Now));
        this.AttachDelegate("PBText", () => text.PB);
        this.AttachDelegate("SessionBestText", () => text.SessionBest);
        this.AttachDelegate("SessionBestDelta", () => text.SessionBestDelta);
        this.AttachDelegate("CurrentText", () => text.Current);
        this.AttachDelegate("DeltaText", () => text.Delta);
        this.AttachDelegate("Delta", () => text.DeltaValue);
        this.AttachDelegate("HasDelta", () => text.HasDelta);
        this.AttachDelegate("EstimateText", () => text.Estimate);
        for (int i = 0; i < DashText.Rows; i++)
        {
            int k = i;
            this.AttachDelegate("Row" + (k + 1) + "Lap", () => text.LapNo[k]);
            this.AttachDelegate("Row" + (k + 1) + "Time", () => text.LapTime[k]);
            this.AttachDelegate("Row" + (k + 1) + "Delta", () => text.LapDelta[k]);
        }
        this.AttachDelegate("Fuel", () => fuel.Fuel);
        this.AttachDelegate("FuelKnown", () => fuel.Known);
        this.AttachDelegate("FuelRaceKnown", () => fuel.RaceKnown);
        this.AttachDelegate("FuelPerLap", () => fuel.PerLap);
        this.AttachDelegate("FuelLastLap", () => fuel.LastUse);
        this.AttachDelegate("FuelLaps", () => fuel.TankLaps);
        this.AttachDelegate("FuelMargin", () => fuel.Margin);
        this.AttachDelegate("PitLap", () => fuel.PitLap);
        this.AttachDelegate("GridPosition", () => grid);
        this.AttachDelegate("GridCars", () => cars);
        this.AttachDelegate("MapImage", () => map.Image);
        this.AttachDelegate("MapX", () => map.CarX);
        this.AttachDelegate("MapY", () => map.CarY);
        this.AttachDelegate("MapHasCar", () => map.HasCar);

        this.AttachDelegate("RevPercent", () => rev.Percent);
        this.AttachDelegate("ShiftRpm", () => rev.Shift);
        this.AttachDelegate("LimitRpm", () => rev.Limit);
        this.AttachDelegate("ShiftFlash", () => rev.Flash(clock.Elapsed.TotalSeconds));
        this.AttachDelegate("BestShiftRpm", () => Math.Round(shift.Target / 50) * 50);     // 0 = not known yet
        this.AttachDelegate("BestShiftPercent", () => shift.Percent);
        this.AttachDelegate("HasNextGear", () => shift.HasNext);
        this.AttachDelegate("Bop", () => shift.Bop);
        this.AttachDelegate("GearAdvice", () => advice.Gear);
        this.AttachDelegate("DeltaBySession", () => bySession);

        this.AttachDelegate("CarName", () => names.Name);

        this.AttachDelegate("ClassName", () => text.ClassName);
        this.AttachDelegate("ClassBestText", () => text.TopTime);
        this.AttachDelegate("ClassBestCar", () => topName.Name);
        this.AttachDelegate("LapMarks", () => e.LapMarks);
        this.AttachDelegate("Guest", () => e.Guest);
        this.AttachDelegate("HasSpeedDiff", () => text.HasSpeedDiff);
        this.AttachDelegate("SpeedDiff", () => text.SpeedDiff);
        this.AttachDelegate("TrackClock", () => text.TrackClock);
        string[] wheels = { "FrontLeft", "FrontRight", "RearLeft", "RearRight" };
        for (int i = 0; i < 4; i++) { int k = i; this.AttachDelegate("Slip" + wheels[k], () => slip.State(k, clock.Elapsed.TotalSeconds)); }   // 1 = spins, 2 = locked
        this.AttachDelegate("Tcs", () => slip.Tcs(clock.Elapsed.TotalSeconds));
        this.AttachDelegate("Asm", () => slip.Asm(clock.Elapsed.TotalSeconds));

        // Tap on the touchscreen, can also be bound to a wheel button. One tap must not count twice.
        this.AddAction("TogglePage", (a, b) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            if (!NewTap(now)) return;
            if (!idle.Tap(now)) page = 1 - page;      // on the idle screen a tap only brings the dashboard back
        });
        // Tap on the delta field: personal best <-> best lap of the session
        this.AddAction("ToggleDelta", (a, b) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            if (!NewTap(now)) return;
            idle.Tap(now);
            bySession = !bySession;
            text.Update(e, e.LapNow, bySession);
        });
        // Gear field: two quick taps switch the guest mode, a single one changes the page like everywhere else
        this.AddAction("GearTap", (a, b) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            if (!gearTap.Tap(now)) return;
            idle.Tap(now);
            e.Guest = !e.Guest;
        });
        // Car runs with BoP: its own power curve for the shift lamp
        this.AddAction("ToggleBop", (a, b) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            if (!NewTap(now)) return;
            idle.Tap(now);
            shift.ToggleBop();
        });
        // For a wheel button
        this.AddAction("ToggleGuest", (a, b) => { if (NewTap(clock.Elapsed.TotalSeconds)) e.Guest = !e.Guest; });
    }

    bool NewTap(double now)
    {
        if (lastTap >= 0 && now - lastTap < 0.3) return false;
        lastTap = now;
        return true;
    }

    /// <summary>Limits, shift light and gear ratios straight from the GT7 packet.</summary>
    void Engine(GameData data, double now)
    {
        var d = data.NewData;
        object raw = d.GetRawDataObject();
        if (raw == null) return;
        if (raw.GetType() != rawType)
        {
            rawType = raw.GetType();
            rawMin = rawType.GetField("MinAlertRPM"); rawMax = rawType.GetField("MaxAlertRPM");
            rawFlags = rawType.GetField("Flags"); rawRatios = rawType.GetField("GearRatios");
            rawClass = rawType.GetField("carCategory"); rawDay = rawType.GetField("TimeOfDayProgression");
            rawWheels = rawType.GetField("Wheel_Speed"); rawSpeed = rawType.GetField("SpeedMPS");
            rawGas = rawType.GetField("Throttle"); rawBrake = rawType.GetField("Brake"); rawTurn = rawType.GetField("AngularVelocity");
            rawPacket = rawType.GetField("PacketId"); rawPosition = rawType.GetField("Position"); rawTank = rawType.GetField("FuelRemaining");
        }
        double min = rawMin == null ? 0 : Convert.ToDouble(rawMin.GetValue(raw)), max = rawMax == null ? 0 : Convert.ToDouble(rawMax.GetValue(raw));
        int flags = rawFlags == null ? 0 : Convert.ToInt32(rawFlags.GetValue(raw));
        bool alert = (flags & 32) != 0;     // RevLimiterBlinkAlertActive
        int gear; int.TryParse(d.Gear, out gear);
        var ratios = rawRatios == null ? null : rawRatios.GetValue(raw) as float[];
        if ((flags & 1) != 0 && !data.GamePaused)
        {
            // Everything from the same packet, so car speed and wheel speed belong together
            var wheel = rawWheels == null ? null : rawWheels.GetValue(raw) as float[];
            double speed = rawSpeed == null ? d.SpeedKmh : Convert.ToDouble(rawSpeed.GetValue(raw)) * 3.6;
            double gas = rawGas == null ? 100 : Convert.ToDouble(rawGas.GetValue(raw)) / 2.55, brake = rawBrake == null ? 100 : Convert.ToDouble(rawBrake.GetValue(raw)) / 2.55;
            double yaw = Up(rawTurn, raw);
            slip.Update(now, speed, wheel, (flags & 2048) != 0, (flags & 1024) != 0, gas, brake, yaw, d.CarId);
            int packet = rawPacket == null ? 0 : Convert.ToInt32(rawPacket.GetValue(raw));
            double height = Up(rawPosition, raw), tank = rawTank == null ? 0 : Convert.ToDouble(rawTank.GetValue(raw));
            slipLog.Add(now, d.CarId, speed, gas, brake, yaw, wheel, flags, slip, packet, gear, d.Rpms, height, tank);
            shift.Update(new DriveSample
            {
                Car = d.CarId, Packet = packet, Gear = gear, Speed = speed / 3.6, Height = height, Rpm = d.Rpms, Gas = gas, Brake = brake, Yaw = yaw, Fuel = tank,
                Limit = max > 1000 ? max : d.MaxRpm, Assist = (flags & 3072) != 0, Ratios = ratios
            });
        }
        double real = shift.RealLimit; if (real > 0) max = real;     // GT7 can report more than the engine does
        rev.Update(now, d.Rpms, min, max, alert && !data.GamePaused, d.MaxRpm, shift.Target, shift.Due(d.Rpms) && !data.GamePaused);
        text.TrackClock = DashText.Clock(rawDay == null ? 0 : Convert.ToDouble(rawDay.GetValue(raw)) / 1000);
        advice.Update(now, d.CarId, gear, d.SpeedKmh, d.Rpms, ratios, min > 1000 && min < max ? min : rev.Limit * 0.93, shift.TargetOf);
    }

    /// <summary>Vertical part of a vector: height, or how fast the car turns in rad/s.</summary>
    FieldInfo upField;
    double Up(FieldInfo vector, object raw)
    {
        object v = vector == null ? null : vector.GetValue(raw);
        if (v == null) return 0;
        if (upField == null || upField.DeclaringType != v.GetType()) upField = v.GetType().GetField("Y") ?? v.GetType().GetField("y");
        return upField == null ? 0 : Convert.ToDouble(upField.GetValue(v));
    }

    /// <summary>Class as GT7 sends it, for example GR3. Empty when the packet does not contain it.</summary>
    string CarClass(object raw)
    {
        var c = raw == null || rawClass == null ? null : rawClass.GetValue(raw) as char[];
        if (c == null) return "";
        string s = new string(c);
        int end = s.IndexOf('\0');
        if (end >= 0) s = s.Substring(0, end);
        foreach (char ch in s) if (ch < '0' || ch > 'z' || !char.IsLetterOrDigit(ch)) return "";
        return s.ToUpperInvariant();
    }

    static int Raw(PluginManager pm, string name)
    {
        try { return Convert.ToInt32(pm.GetPropertyValue("DataCorePlugin.GameRawData." + name) ?? 0); } catch { return 0; }
    }

    /// <summary>GT7 flag CarOnTrack. Unknown counts as on track, so the dashboard is never hidden by mistake.</summary>
    static bool OnTrack(PluginManager pm)
    {
        try
        {
            object v = pm.GetPropertyValue("DataCorePlugin.GameRawData.Flags");
            return v == null || (Convert.ToInt32(v) & 1) != 0;
        }
        catch { return true; }
    }

    /// <summary>Part of the lap that is done: from the own best lap, otherwise from the line of the track.</summary>
    double Progress()
    {
        return e.Progress >= 0 ? e.Progress : e.Finder != null && e.Finder.Progress >= 0 ? e.Finder.Progress : 0;
    }

    public void DataUpdate(PluginManager pluginManager, ref GameData data)
    {
        double tapTime = clock.Elapsed.TotalSeconds;
        if (gearTap.Single(tapTime) && !idle.Tap(tapTime)) page = 1 - page;
        var d = data.NewData;
        if (d != null && data.GameRunning && OnTrack(pluginManager)) idle.Driving(clock.Elapsed.TotalSeconds);
        if (d == null || !(data.GameName ?? "").StartsWith("GranTurismo") || data.GameReplay) return;
        try
        {
            if (data.GameRunning) Engine(data, clock.Elapsed.TotalSeconds);
            if (data.GameRunning) names.Update(d.CarId);
            var pos = d.CarCoordinates;
            if (pos == null || pos.Length < 3) return;
            object raw = d.GetRawDataObject();
            var f = new Frame
            {
                Wall = clock.Elapsed.TotalSeconds,
                Laps = d.CompletedLaps, CurrentLap = d.CurrentLap, TotalLaps = d.TotalLaps,
                Now = d.CurrentLapTime.TotalSeconds, Last = d.LastLapTime.TotalSeconds, Best = d.BestLapTime.TotalSeconds,
                X = pos[0], Y = pos[1], Z = pos[2], Rpm = d.Rpms, Car = d.CarId, Class = CarClass(raw),
                Speed = d.SpeedKmh, Fuel = d.FuelPercent, Day = raw == null || rawDay == null ? 0 : Convert.ToDouble(rawDay.GetValue(raw)) / 1000
            };
            e.Update(f);

            double progress = Progress();
            if (d.FuelPercent > 0) fuel.Update(e.SessionId, e.CompletedLaps, e.TotalLaps, progress, d.FuelPercent);
            map.Update(e.MapLine, e.MapKey, pos[0], pos[2], e.Progress);
            topName.Update(e.TopCar);
            text.Update(e, d.CurrentLapTime.TotalSeconds, bySession);
            // Only sent before the start, so keep the last valid value
            int g = Raw(pluginManager, "PreRaceStartPositionOrQualiPos"), n = Raw(pluginManager, "NumCarsAtPreRace");
            if (g > 0) grid = g;
            if (n > 0) cars = n;
        }
        catch (Exception ex)
        {
            if (!failed) SimHub.Logging.Current.Error("GT7 Pro Dashboard", ex);    // once, not 60 times a second
            failed = true;
        }
    }

    public void End(PluginManager pluginManager) { if (slipLog != null) slipLog.Close(); if (shift != null) shift.Close(); }
}
