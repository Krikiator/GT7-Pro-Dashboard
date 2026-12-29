// Generates the SimHub dashboard "GT7 Pro Dashboard" (2560x720, page A and page B).
// BuildDashboard.exe <output folder> [demo A|B|I <picture> [flash]]   demo = sample values, no formulas
// Environment: DASH_LANG=en for English texts (otherwise German), DASH_UNITS=imperial only for the sample values.
// In the real dashboard the units come from the plugin (Settings.json).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

class BuildDashboard
{
    const string NS = "SimHub.Plugins.OutputPlugins.GraphicalDash.Models.";
    // SimHub only finds plain family names, "Bahnschrift Condensed" etc. silently becomes Segoe UI. So Font1/Font2 differ in weight.
    const string Font1 = "SemiBold", Font2 = "Normal";
    const string Clear = "#00FFFFFF";
    static readonly bool en = Environment.GetEnvironmentVariable("DASH_LANG") == "en", imp = Environment.GetEnvironmentVariable("DASH_UNITS") == "imperial";
    static string L(string german, string english) { return en ? english : german; }
    static string U(string metric, string imperial) { return imp ? imperial : metric; }
    static bool demo, demoFlash;
    static string font;
    static JArray list;

    // --- Building blocks ---
    static JObject Item(string type, string name, double x, double y, double w, double h, string back, int ms)
    {
        var o = new JObject();
        o["$type"] = NS + type + ", SimHub.Plugins";
        o["BackgroundColor"] = back;
        o["Height"] = h; o["Left"] = x; o["Top"] = y; o["Visible"] = true; o["Width"] = w;
        o["Name"] = name; o["RenderingSkip"] = 0; o["MinimumRefreshIntervalMS"] = (double)ms;
        list.Add(o);
        return o;
    }

    static JObject Bind(JObject o, string prop, string js)
    {
        if (demo || js == null) return o;
        if (o["Bindings"] == null) o["Bindings"] = new JObject();
        o["Bindings"][prop] = new JObject(
            new JProperty("Formula", new JObject(new JProperty("JSExt", 0), new JProperty("Interpreter", 1), new JProperty("Expression", js))),
            new JProperty("Mode", 2));
        return o;
    }

    static JObject Rect(string name, double x, double y, double w, double h, string color, int radius = 0, string js = null, int ms = 100)
    {
        var o = Item("RectangleItem", name, x, y, w, h, color, js == null ? 1000 : ms);
        o["IsRectangleItem"] = true;
        if (radius > 0) o["BorderStyle"] = new JObject(new JProperty("RadiusTopLeft", radius), new JProperty("RadiusTopRight", radius),
            new JProperty("RadiusBottomLeft", radius), new JProperty("RadiusBottomRight", radius));
        return Bind(o, "BackgroundColor", js);
    }

    // cy = vertical centre, align 0 left, 1 centre, 2 right, mono = equal digit widths so running numbers do not shake
    static JObject Text(string name, double x, double cy, double w, double size, string color, int align, string sample, string js = null, int ms = 100, bool mono = false)
    {
        double h = Math.Round(size * 1.26);
        var o = Item("TextItem", name, x, Math.Round(cy - h / 2), w, h, Clear, js == null ? 1000 : ms);
        o["IsTextItem"] = true; o["Font"] = "Bahnschrift"; o["FontWeight"] = font; o["FontSize"] = size; o["Text"] = sample; o["TextColor"] = color;
        o["HorizontalAlignment"] = align; o["VerticalAlignment"] = 1;
        if (mono)
        {
            o["UseMonospacedText"] = true;
            o["CharWidth"] = Math.Round(size * 0.565, 1);
            o["SpecialCharsWidth"] = Math.Round(size * 0.28, 1);
            o["SpecialChars"] = ".:,";
        }
        return Bind(o, "Text", js);
    }

    static JObject Gauge(string name, double x, double y, double w, double h, string color, string back, double min, double max, double sample, string js, int radius = 0)
    {
        var o = Item("LinearGaugeItem", name, x, y, w, h, back, 0);
        o["IsLinearGauge"] = true; o["GaugeOrientation"] = 0; o["GaugeAlignment"] = 0; o["AutoSize"] = false;
        o["GaugeColor"] = color; o["AlternateGaugeColor"] = color; o["UseAlternateStyle"] = false;
        o["Minimum"] = min; o["Maximum"] = max; o["Value"] = sample; o["Steps"] = 0.0; o["PAW"] = 1023.0;
        if (radius > 0) o["BorderStyle"] = new JObject(new JProperty("RadiusTopLeft", radius), new JProperty("RadiusTopRight", radius),
            new JProperty("RadiusBottomLeft", radius), new JProperty("RadiusBottomRight", radius));
        return Bind(o, "Value", js);
    }

    static JObject Dot(string name, double cx, double cy, double r, string fill, string stroke, double thick)
    {
        var o = Item("EllipseItem", name, cx - r, cy - r, 2 * r, 2 * r, Clear, 0);
        o["FillColor"] = fill; o["EllipseColor"] = stroke; o["EllipseThickness"] = thick;
        o["BorderStyle"] = new JObject(new JProperty("BorderColor", Clear));
        return o;
    }

    static string P(string name) { return "$prop('" + name + "')"; }
    static string M(string name) { return "$prop('GT7_ProDashboard." + name + "')"; }
    static string Show(string name) { return "return " + M(name) + " || '–';"; }

    // 0..85 up to GT7's own shift light, 85..100 up to the limiter, so the red part always starts where the game says "shift"
    static readonly string Rev = "return Number(" + M("RevPercent") + ") || 0;";
    const string FlashColor = "#FF2F7BFF";

    /// <summary>Only visible while the shift light is on. The plugin does the blinking.</summary>
    static void Flash(string name, double x, double y, double w, double h, int radius = 0)
    {
        var o = Rect(name, x, y, w, h, FlashColor, radius);
        o["MinimumRefreshIntervalMS"] = 0.0;
        Bind(o, "Visible", "return !!" + M("ShiftFlash") + ";");
        if (demo && !demoFlash) list.Remove(o);
    }

    /// <summary>Frame around the screen, noticeable from the corner of the eye.</summary>
    static void FlashFrame(string page)
    {
        Flash("Schaltblitz oben " + page, 0, 0, 2560, 16);
        Flash("Schaltblitz unten " + page, 0, 704, 2560, 16);
        Flash("Schaltblitz links " + page, 0, 16, 16, 688);
        Flash("Schaltblitz rechts " + page, 2544, 16, 16, 688);
    }

    /// <summary>Learned shift point of the current gear. Before that: how much of the power curve is measured.</summary>
    static string ShiftText(string known, string learning)
    {
        return "var r = Number(" + M("BestShiftRpm") + ") || 0;\r\nif (!" + M("HasNextGear") + ") return '–';\r\n" +
            "if (r > 0) return '" + known + "' + (r >= 1000 ? Math.floor(r / 1000) + ' ' + ('00' + r % 1000).slice(-3) : r);\r\n" +
            "return '" + learning + "' + (Number(" + M("BestShiftPercent") + ") || 0) + ' %';";
    }

    static void BopButton(string page, double x, double y, double w, double h, string on, string off, string grey)
    {
        Rect("BoP Feld " + page, x, y, w, h, off, 8, "return " + M("Bop") + " ? '" + on + "' : '" + off + "';", 100);
        Bind(Text("BoP " + page, x, y + h / 2 + 1, w, 26, grey, 1, L("BoP aus", "BoP off"), "return " + M("Bop") + " ? '" + L("BoP an", "BoP on") + "' : '" + L("BoP aus", "BoP off") + "';", 100),
            "TextColor", "return " + M("Bop") + " ? '#FF000000' : '" + grey + "';");
    }

    static string BySession(string session, string personal) { return "return " + M("DeltaBySession") + " ? '" + session + "' : '" + personal + "';"; }
    static readonly string RpmText = "var r = Math.round((Number(" + P("Rpms") + ") || 0) / 10) * 10;\r\nreturn r >= 1000 ? Math.floor(r / 1000) + ' ' + ('00' + r % 1000).slice(-3) : '' + r;";
    static readonly string LapText = "var l = " + M("CurrentLap") + " || 0, t = " + M("TotalLaps") + " || 0;\r\nreturn l <= 0 ? '–' : t > 0 ? l + ' / ' + t : '' + l;";
    static readonly string Speed = "return '' + Math.round(Math.abs(Number(" + P("SpeedKmh") + ") || 0) * (" + M("Imperial") + " ? 0.621371 : 1));";
    static readonly string SpeedUnit = "return " + M("Imperial") + " ? 'mph' : 'km/h';";
    static readonly string FuelText = "var f = Number(" + M("Fuel") + ") || 0;\r\nreturn f > 0 ? Math.round(f) + ' %' : '–';";
    static readonly string FuelLaps = "return " + M("FuelKnown") + " ? Number(" + M("FuelLaps") + ").toFixed(1) + '" + L(" Runden", " laps") + "' : '–';";

    // SimHub sends the temperature in the unit chosen there, so it is turned into °C first
    static string Celsius(string pos) { return "var t = Number(" + P("TyreTemperature" + pos) + ") || 0;\r\nif (t > 0 && " + P("TemperatureUnit") + " == 'Fahrenheit') t = (t - 32) / 1.8;\r\n"; }
    static string Tyre(string pos) { return Celsius(pos) + "return t > 0 ? '' + Math.round(" + M("Imperial") + " ? t * 1.8 + 32 : t) : '–';"; }
    static string TyreColor(string pos, string none, string cold, string ok, string warm, string hot)
    {
        return Celsius(pos) +
            "return t <= 0 ? '" + none + "' : t < 59.5 ? '" + cold + "' : t < 89.5 ? '" + ok + "' : t < 99.5 ? '" + warm + "' : '" + hot + "';";
    }
    static string ByDelta(string none, string ahead, string behind)
    {
        return "return !" + M("HasDelta") + " ? '" + none + "' : Number(" + M("Delta") + ") <= 0 ? '" + ahead + "' : '" + behind + "';";
    }

    const string SpinColor = "#FF8E3BFF", LockColor = "#FFE6237F";
    static string BySlip(string pos, string otherwise) { return "var s = Number(" + M("Slip" + pos) + ") || 0;\r\nif (s == 1) return '" + SpinColor + "';\r\nif (s == 2) return '" + LockColor + "';\r\n" + otherwise; }

    /// <summary>Speed against the lap the delta refers to, at the same place on the track.</summary>
    static readonly string DiffText = "if (!" + M("HasSpeedDiff") + ") return '';\r\nvar mph = !!" + M("Imperial") + ";\r\nvar d = Math.round(Number(" + M("SpeedDiff") + ") * (mph ? 0.6214 : 1));\r\nreturn (d > 0 ? '+' : d < 0 ? '-' : '±') + Math.abs(d) + (mph ? ' mph' : ' km/h');";
    static string DiffColor(string none, string faster, string slower) { return "var d = Number(" + M("SpeedDiff") + ") || 0;\r\nreturn Math.abs(d) < 1.5 ? '" + none + "' : d > 0 ? '" + faster + "' : '" + slower + "';"; }

    static void Lamp(string name, double x, double y, string prop)
    {
        Bind(Rect("Lampe " + name, x, y, 82, 38, "#FFFFC24D", 8), "Visible", "return !!" + M(prop) + ";")["MinimumRefreshIntervalMS"] = 50.0;
        Bind(Text("Lampentext " + name, x, y + 20, 82, 28, "#FF000000", 1, prop.ToUpperInvariant()), "Visible", "return !!" + M(prop) + ";")["MinimumRefreshIntervalMS"] = 50.0;
    }

    // --- Page A: everything at a glance ---
    static void PageA()
    {
        const string Tile = "#FF151A1F", White = "#FFF2F5F7", Grey = "#FFA3AFB8", Off = "#FF1D242A", Bg = "#FF0A0D10";
        const string Green = "#FF35C98A", Yellow = "#FFFFC24D", Red = "#FFFF5B4D", Orange = "#FFFFA24D", Mint = "#FF6FF2B4";
        font = Font1;
        Rect("Hintergrund A", 0, 0, 2560, 720, Bg);

        Gauge("Drehzahl gruen", 28, 28, 1752.8, 52, Green, Off, 0, 70, 78, Rev);
        Gauge("Drehzahl gelb", 1780.8, 28, 375.6, 52, Yellow, Off, 70, 85, 78, Rev);
        Gauge("Drehzahl rot", 2156.4, 28, 375.6, 52, Red, Off, 85, 100, 78, Rev);
        for (int i = 1; i < 40; i++) Rect("Luecke " + i, Math.Round(28 + i * 62.6) - 3, 28, 6, 52, Bg);
        Flash("Schaltblitz Band A", 28, 28, 2504, 52);
        FlashFrame("A");

        Rect("Kachel Runde", 28, 100, 370, 150, Tile, 14);
        Text("Titel Runde", 52, 134, 320, 28, Grey, 0, L("Runde", "Lap"));
        Text("Runde", 52, 198, 330, 84, White, 0, "4 / 8", LapText);
        Rect("Kachel Startplatz", 418, 100, 370, 150, Tile, 14);
        Text("Titel Startplatz", 442, 134, 320, 28, Grey, 0, L("Startplatz", "Grid position"));
        Text("Startplatz", 442, 198, 330, 84, White, 0, "6 / 16",
            "var p = " + M("GridPosition") + " || 0, n = " + M("GridCars") + " || 0;\r\nreturn p <= 0 ? '–' : n > 0 ? p + ' / ' + n : '' + p;", 500);

        Rect("Kachel Runden", 28, 270, 760, 422, Tile, 14);
        Text("Kopf Runde", 52, 302, 220, 28, Grey, 0, L("Runde", "Lap"));
        Text("Kopf Zeit", 300, 302, 200, 28, Grey, 0, L("Zeit", "Time"));
        Text("Kopf Delta", 520, 302, 244, 28, Grey, 2, L("Zur pers. Bestzeit", "To personal best"));
        Rect("Zeile Bestzeit", 40, 326, 736, 70, "#FF3A2458", 8);
        Text("Titel Bestzeit", 52, 361, 244, 30, "#FFE2CCFF", 0, L("Persönl. Bestzeit", "Personal best"));
        Text("Bestzeit", 300, 361, 260, 56, "#FFE2CCFF", 0, "8:01.150", Show("PBText"));
        Rect("Zeile Session", 40, 404, 736, 70, "#FF17404F", 8);
        Text("Titel Session", 52, 439, 244, 30, "#FFB9EBFA", 0, L("Session-Bestzeit", "Session best"));
        Text("Session-Bestzeit", 300, 439, 260, 56, "#FFB9EBFA", 0, "8:01.902", Show("SessionBestText"));
        Text("Session-Delta", 560, 439, 204, 56, "#FFB9EBFA", 2, "+0.752", "return " + M("SessionBestDelta") + " || '';");
        string[] no = { "3", "2", "1" }, time = { "8:01.902", "8:03.015", "8:09.420" }, delta = { "+0.752", "+1.865", "+8.270" };
        for (int i = 0; i < 3; i++)
        {
            string row = "Row" + (i + 1);
            double cy = 512 + i * 66;
            Text("Runde Nr " + (i + 1), 52, cy, 200, 52, Grey, 0, no[i], "return " + M(row + "Lap") + " || '';");
            Text("Rundenzeit " + (i + 1), 300, cy, 260, 52, White, 0, time[i], "return " + M(row + "Time") + " || '';");
            var d = Text("Rundendelta " + (i + 1), 560, cy, 204, 50, Orange, 2, delta[i], "return " + M(row + "Delta") + " || '';");
            Bind(d, "TextColor", "var d = '' + (" + M(row + "Delta") + " || '');\r\nreturn d == 'PB' ? '#FFE2CCFF' : d == 'Box' || d == 'Pit' ? '" + Grey + "' : d.charAt(0) == '+' ? '" + Orange + "' : '" + Mint + "';");
        }

        Rect("Kachel Delta", 808, 100, 904, 128, "#FF0F4A33", 14, ByDelta(Tile, "#FF0F4A33", "#FF54290B"));
        Text("Titel Delta 1", 828, 146, 216, 27, White, 0, L("Delta zur", "Delta to"));
        Bind(Text("Titel Delta 2", 828, 184, 216, 27, "#FFE2CCFF", 0, L("pers. Bestzeit", "personal best"), BySession(L("Session-Bestzeit", "session best"), L("pers. Bestzeit", "personal best"))), "TextColor", BySession("#FFB9EBFA", "#FFE2CCFF"));
        Bind(Text("Delta", 1040, 164, 440, 116, Mint, 1, "-0.342", Show("DeltaText"), 0, true), "TextColor", ByDelta(Grey, Mint, Orange));
        Text("Titel Prognose", 1480, 142, 204, 30, White, 2, L("Prognose", "Estimate"));
        Text("Prognose", 1440, 186, 244, 50, White, 2, "8:00.808", Show("EstimateText"), 50, true);

        Flash("Schaltblitz Gang A", 818, 244, 270, 312, 24);
        Text("Gang", 808, 410, 290, 370, White, 1, "4", "return '' + (" + P("Gear") + " || 'N');", 0);
        Text("Tempo", 1098, 396, 384, 210, White, 1, U("214", "133"), Speed, 50, true);
        Bind(Text("Tempo gegen Bestrunde", 1098, 274, 384, 50, Mint, 1, U("+6 km/h", "+4 mph"), DiffText, 100), "TextColor", DiffColor(Grey, Mint, Orange));
        Text("km/h", 1098, 512, 384, 34, Grey, 1, U("km/h", "mph"), SpeedUnit, 1000);
        Text("Titel Aktuell", 1490, 272, 222, 28, Grey, 0, L("Aktuelle Runde", "Current lap"));
        Text("Aktuelle Runde", 1486, 318, 236, 50, White, 0, "4:12.380", Show("CurrentText"), 0, true);
        Text("Titel Drehzahl", 1490, 384, 222, 28, Grey, 0, L("Drehzahl", "Engine rpm"));
        Text("Drehzahl", 1490, 430, 222, 50, White, 0, "6 700", RpmText, 50);
        Text("Titel Schaltpunkt", 1580, 496, 136, 28, Grey, 0, L("Schalten", "Shift at"), "return Number(" + M("BestShiftRpm") + ") > 0 || !" + M("HasNextGear") + " ? '" + L("Schalten", "Shift at") + "' : '" + L("Lernt", "Learning") + "';", 200);
        Bind(Text("Schaltpunkt", 1580, 542, 136, 42, White, 0, "7 300", ShiftText("", ""), 100), "TextColor", "return Number(" + M("BestShiftRpm") + ") > 0 ? '" + White + "' : '" + Grey + "';");
        Text("Titel Empfohlen", 1490, 496, 90, 28, Grey, 0, L("Empf.", "Best"));
        Text("Empfohlener Gang", 1490, 542, 80, 50, White, 0, "3", "var g = Number(" + M("GearAdvice") + ");\r\nreturn g > 0 ? '' + g : '–';", 50);

        BopButton("A", 1582, 562, 130, 34, Yellow, Off, Grey);
        Text("Autoname", 808, 579, 764, 28, White, 1, "Mercedes-AMG GT3 '20", CarText(60), 500);

        Text("Titel Gas", 808, 618, 110, 28, Grey, 0, L("Gas", "Throttle"));
        Gauge("Gas", 918, 600, 794, 36, Green, Off, 0, 100, 86, "return Number(" + P("Throttle") + ") || 0;", 6);
        Text("Titel Bremse", 808, 674, 110, 28, Grey, 0, L("Bremse", "Brake"));
        Gauge("Bremse", 918, 656, 794, 36, Red, Off, 0, 100, 12, "return Number(" + P("Brake") + ") || 0;", 6);

        Rect("Kachel Reifen", 1732, 100, 470, 330, Tile, 14);
        Text("Titel Reifen", 1756, 132, 300, 28, Grey, 0, L("Reifen ", "Tyres ") + U("°C", "°F"), "return " + M("Imperial") + " ? '" + L("Reifen", "Tyres") + " °F' : '" + L("Reifen", "Tyres") + " °C';", 1000);
        string[] pos = { "FrontLeft", "FrontRight", "RearLeft", "RearRight" }, temp = imp ? new[] { "180", "185", "174", "205" } : new[] { "82", "85", "79", "96" };
        for (int i = 0; i < 4; i++)
        {
            double x = 1756 + (i % 2) * 217, y = 156 + (i / 2) * 130;
            Rect("Reifen " + pos[i], x, y, 205, 120, i == 3 ? SpinColor : i == 0 ? LockColor : "#FF14513A", 10, BySlip(pos[i], TyreColor(pos[i], Off, "#FF1F4E80", "#FF14513A", "#FF8A4410", "#FFA3261B")), 0);
            Text("Schlupf " + pos[i], x, y + 101, 205, 24, White, 1, i == 3 ? L("dreht durch", "spinning") : i == 0 ? L("blockiert", "locked") : "", "var s = Number(" + M("Slip" + pos[i]) + ") || 0;\r\nreturn s == 1 ? '" + L("dreht durch", "spinning") + "' : s == 2 ? '" + L("blockiert", "locked") + "' : '';", 0);
            Text("Temperatur " + pos[i], x, y + 53, 205, 76, White, 1, temp[i], Tyre(pos[i]));
        }

        Lamp("ASM A", 2004, 111, "Asm");
        Lamp("TCS A", 2096, 111, "Tcs");

        const double gx = 2377, gy = 292, gr = 110;     // outer ring = 2 g
        Rect("Kachel G", 2222, 100, 310, 330, Tile, 14);
        Text("Titel G", 2246, 132, 130, 28, Grey, 0, L("G-Kraft", "G-force"));
        Text("G-Wert", 2376, 132, 132, 30, White, 2, "1.3 g",
            "var x = Number(" + P("AccelerationSway") + ") || 0, y = Number(" + P("AccelerationSurge") + ") || 0;\r\nreturn (Math.sqrt(x * x + y * y) / 9.81).toFixed(1) + ' g';");
        Dot("Ring 2 g", gx, gy, gr, Clear, "#FF45525C", 3);
        Dot("Ring 1 g", gx, gy, gr / 2, Clear, "#FF2C363D", 3);
        Rect("Achse quer", gx - gr, gy - 1.5, 2 * gr, 3, "#FF2C363D");
        Rect("Achse laengs", gx - 1.5, gy - gr, 3, 2 * gr, "#FF2C363D");
        var g1 = Dot("G-Punkt", gx - 62, gy - 34, 15, White, Clear, 0);
        string lim = "var x = (Number(" + P("AccelerationSway") + ") || 0) / 19.62, y = (Number(" + P("AccelerationSurge") + ") || 0) / 19.62, n = Math.sqrt(x * x + y * y);\r\nif (n > 1) { x /= n; y /= n; }\r\n";
        Bind(g1, "Left", lim + "return " + N(gx - 15) + " + x * " + N(gr) + ";");
        Bind(g1, "Top", lim + "return " + N(gy - 15) + " + y * " + N(gr) + ";");

        Rect("Kachel Sprit", 1732, 450, 470, 242, Tile, 14);
        Text("Titel Sprit", 1756, 482, 120, 28, Grey, 0, L("Sprit", "Fuel"));
        Text("Verbrauch", 1876, 482, 302, 28, Grey, 2, L("12.4 % pro Runde", "12.4 % per lap"), "return " + M("FuelKnown") + " ? Number(" + M("FuelPerLap") + ").toFixed(1) + '" + L(" % pro Runde", " % per lap") + "' : '';", 500);
        Text("Sprit", 1756, 546, 220, 84, White, 0, "61 %", FuelText);
        Text("Tankreichweite", 1960, 556, 218, 38, White, 2, L("4.9 Runden", "4.9 laps"), FuelLaps, 500);
        Gauge("Sprit Balken", 1756, 600, 422, 22, White, "#FF2A333A", 0, 100, 61, "return Number(" + M("Fuel") + ") || 0;", 6);
        Bind(Text("Sprit Hinweis", 1756, 658, 422, 32, Mint, 0, L("Reicht ins Ziel, 5 % Reserve", "Enough to finish, 5 % spare"),
            "if (!" + M("FuelKnown") + ") return '" + L("Verbrauch noch unbekannt", "Fuel use not known yet") + "';\r\nif (!" + M("FuelRaceKnown") + ") return '" + L("Rennlänge unbekannt", "Race length unknown") + "';\r\n" +
            "var m = Number(" + M("FuelMargin") + ");\r\nreturn m >= 0 ? '" + L("Reicht ins Ziel, ", "Enough to finish, ") + "' + Math.floor(m) + '" + L(" % Reserve", " % spare") + "' : '" + L("Es fehlen ", "Short by ") + "' + Math.ceil(-m) + '" + L(" % bis ins Ziel", " % to the finish") + "';", 500),
            "TextColor", "return !" + M("FuelRaceKnown") + " ? '" + Grey + "' : Number(" + M("FuelMargin") + ") >= 0 ? '" + Mint + "' : '" + Orange + "';");

        Rect("Kachel Extras", 2222, 450, 310, 242, Tile, 14);
        Text("Titel Turbo", 2246, 484, 120, 26, Grey, 0, L("Turbo", "Boost"));
        Text("Turbo", 2346, 484, 162, 38, White, 2, U("0.8 bar", "11.6 psi"), "var b = (Number(" + P("GameRawData.TurboBoost") + ") || 0) - 1;\r\nif (b <= -0.99) return '–';\r\nreturn " + M("Imperial") + " ? (Math.max(0, b) * 14.504).toFixed(1) + ' psi' : Math.max(0, b).toFixed(1) + ' bar';", 50);
        Text("Titel Box", 2246, 542, 160, 26, Grey, 0, L("Box in Runde", "Pit on lap"));
        Text("Boxenrunde", 2408, 542, 100, 38, White, 2, "–", "var p = " + M("PitLap") + " || 0;\r\nreturn p > 0 ? '' + p : '–';", 500);
        Text("Titel Verbrauch", 2246, 600, 150, 24, Grey, 0, L("Verbr. zuletzt", "Last lap used"));
        Text("Verbrauch letzte Runde", 2392, 600, 116, 38, White, 2, "12.1 %", "var f = Number(" + M("FuelLastLap") + ") || 0;\r\nreturn f > 0.05 ? f.toFixed(1) + ' %' : '–';", 500);
        Text("Titel Streckenzeit", 2246, 658, 170, 26, Grey, 0, L("Streckenzeit", "Track clock"));
        Text("Streckenzeit", 2408, 658, 100, 38, White, 2, "18:45", Show("TrackClock"), 500);
    }

    static string CarText(int max, string source = "CarName") { return "var n = '" + "' + (" + M(source) + " || '" + "');\r\nreturn n.length > " + max + " ? n.slice(0, " + (max - 1) + ") + '…' : n;"; }

    static string N(double v) { return v.ToString(CultureInfo.InvariantCulture); }

    // --- Page B: map and delta ---
    static void PageB(string picture)
    {
        const string White = "#FFF4F1EA", Grey = "#FFB8B2A5", Amber = "#FFFFB000", Blue = "#FF7CE3FF", Warm = "#FFFF9A6B", Dark = "#FF1C1B18", Line = "#FF3A3832";
        font = Font2;
        Rect("Hintergrund B", 0, 0, 2560, 720, "#FF000000");

        const double mx = 40, my = 28, k = 550.0 / TrackW, mh = TrackH * k;
        var img = Item("ImageFromFileItem", "Streckenkarte", mx, my, 550, Math.Round(mh), Clear, 100);
        img["ImagePath"] = picture ?? "";
        Bind(img, "ImagePath", "return " + M("MapImage") + " || '';");
        var car = Dot("Auto auf der Karte", mx + 222 * k, my + 52 * k, 14, Amber, "#FF000000", 4);
        Bind(car, "Left", "return " + N(mx - 14) + " + (Number(" + M("MapX") + ") || 0) * " + N(Math.Round(k, 5)) + ";");
        Bind(car, "Top", "return " + N(my - 14) + " + (Number(" + M("MapY") + ") || 0) * " + N(Math.Round(k, 5)) + ";");
        Bind(car, "Visible", "return !!" + M("MapHasCar") + " && !!" + M("MapImage") + ";");
        if (!demo) Bind(Text("Karte fehlt", mx, 290, 550, 32, Grey, 1, "", "return " + M("MapImage") + " ? '' : '" + L("Karte nach der ersten Runde", "Map appears after the first lap") + "';", 500), "Visible", "return !" + M("MapImage") + ";");
        Text("Autoname B", mx - 20, 604, 590, 26, White, 1, "Mercedes-AMG GT3 '20", CarText(44), 500);
        Text("Strecke", mx - 20, 570, 590, 28, Grey, 1, "Nürburgring Endurance, 52 %",
            "var t = '' + (" + M("TrackName") + " || ''), p = Number(" + M("TrackProgress") + ") || 0;\r\nif (!t) return '" + L("Strecke wird erkannt", "Detecting track") + "';\r\nreturn (t.length > 34 ? t.slice(0, 14).trim() + '…' + t.slice(-20) : t) + ', ' + Math.floor(p * 100) + ' %';", 200);

        FlashFrame("B");
        Flash("Schaltblitz Gang B", 670, 16, 320, 356, 24);
        Bind(Text("Gang B", 640, 190, 380, 410, Amber, 1, "4", "return '' + (" + P("Gear") + " || 'N');", 0), "TextColor", "return " + M("ShiftFlash") + " ? '" + White + "' : '" + Amber + "';");
        Text("Tempo B", 640, 454, 380, 170, White, 1, U("214", "133"), Speed, 50, true);
        Text("km/h B", 640, 562, 380, 32, Grey, 1, U("km/h", "mph"), SpeedUnit, 1000);

        Bind(Text("Tempo gegen Bestrunde B", 640, 603, 380, 40, Blue, 1, U("+6 km/h", "+4 mph"), DiffText, 100), "TextColor", DiffColor(Grey, Blue, Warm));

        const double dx = 1070, dw = 790, dc = dx + dw / 2;
        BopButton("B", 1720, 28, 140, 42, Amber, Dark, Grey);
        Text("Titel Delta B", dx, 50, 640, 32, Grey, 0, L("Delta zur persönlichen Bestzeit", "Delta to personal best"), BySession(L("Delta zur Session-Bestzeit", "Delta to session best"), L("Delta zur persönlichen Bestzeit", "Delta to personal best")));
        Bind(Text("Delta B", dx, 172, dw, 210, Blue, 1, "-0.342", Show("DeltaText"), 0, true), "TextColor", ByDelta(Grey, Blue, Warm));
        Rect("Deltabalken Grund", dx, 294, dw, 36, Dark);
        var bar = Rect("Deltabalken", dc - 68, 294, 68, 36, Blue, 0, ByDelta(Clear, Blue, Warm), 0);     // full width = 2 s
        string w = "var w = " + M("HasDelta") + " ? Math.min(1, Math.abs(Number(" + M("Delta") + ")) / 2) * " + N(dw / 2) + " : 0;\r\n";
        Bind(bar, "Width", w + "return Math.max(1, w);");
        Bind(bar, "Left", w + "return Number(" + M("Delta") + ") <= 0 ? " + N(dc) + " - Math.max(1, w) : " + N(dc) + ";");
        Rect("Deltabalken Mitte", dc - 2, 288, 4, 48, White);

        string[] cap = { L("Aktuell", "Current"), L("Prognose", "Estimate"), L("Runde 3", "Lap 3"), L("Persönl. Bestzeit", "Personal best"), L("Session-Bestzeit", "Session best"), L("Runde 2", "Lap 2") };
        string[] val = { "4:12.380", "8:00.808", "8:01.902", "8:01.150", "8:01.902", "8:03.015" };
        string[] src = { "CurrentText", "EstimateText", "Row1Time", "PBText", "SessionBestText", "Row2Time" };
        string[] col = { White, Blue, White, "#FFD3A6FF", "#FFB9EBFA", White };
        for (int i = 0; i < 6; i++)
        {
            double x = dx + (i % 3) * 270, cy = 366 + (i / 3) * 112;
            string row = i == 2 ? "Row1Lap" : i == 5 ? "Row2Lap" : null;
            Text("Titel " + src[i], x, cy, 262, 30, Grey, 0, cap[i], row == null ? null : "var n = " + M(row) + ";\r\nreturn n ? '" + L("Runde ", "Lap ") + "' + n : '" + (i == 2 ? L("Letzte Runde", "Last lap") : L("Vorletzte Runde", "Previous lap")) + "';", 500);
            Text(src[i], x, cy + 48, 262, 56, col[i], 0, val[i], Show(src[i]), i < 2 ? 0 : 200, i < 2);
        }

        // Fastest stored lap of all own cars of this class on this track
        Text("Titel Klasse", dx, 598, 235, 30, Grey, 0, L("Schnellste Gr.3", "Fastest Gr.3"), "var c = " + M("ClassName") + ";\r\nreturn c ? '" + L("Schnellste ", "Fastest ") + "' + c : '" + L("Klassenbestzeit", "Class best") + "';", 500);
        Text("Klassenbestzeit", dx + 236, 596, 190, 44, Amber, 0, "7:58.500", Show("ClassBestText"), 500);
        Text("Klassenbestes Auto", dx + 430, 598, 420, 26, White, 0, "McLaren 650S GT3 '15", CarText(30, "ClassBestCar"), 500);

        const double rx = 1930, rw = 590;
        string[] rc = { "Runde", "Sprit", "Reicht für" }, rt = { L("Runde", "Lap"), L("Sprit", "Fuel"), L("Reicht für", "Range") }, rv = { "4 / 8", "61 %", L("4.9 Runden", "4.9 laps") }, rj = { LapText, FuelText, FuelLaps };
        for (int i = 0; i < 3; i++)
        {
            Text("Titel " + rc[i] + " B", rx, 74 + i * 108, 250, 32, Grey, 0, rt[i]);
            Text(rc[i] + " B", rx + 200, 70 + i * 108, rw - 200, i == 2 ? 60 : 80, White, 2, rv[i], rj[i], 200);
            Rect("Linie " + (i + 1), rx, 122 + i * 108, rw, 2, Line);
        }
        string[] pos = { "FrontLeft", "FrontRight", "RearLeft", "RearRight" }, temp = imp ? new[] { "180", "185", "174", "205" } : new[] { "82", "85", "79", "96" };
        for (int i = 0; i < 4; i++)
        {
            double cy = 402 + (i / 2) * 92;
            if (i % 2 == 0) Text(i == 0 ? "Titel Reifen vorn" : "Titel Reifen hinten", rx, cy + 4, 270, 32, Grey, 0, i == 0 ? L("Reifen vorn", "Front tyres") : L("Reifen hinten", "Rear tyres"));
            Rect("Schlupf B " + pos[i], rx + 270 + (i % 2) * 165, cy - 43, 155, 86, i == 3 ? SpinColor : i == 0 ? LockColor : Clear, 10, BySlip(pos[i], "return '" + Clear + "';"), 0);
            Bind(Text("Reifen B " + pos[i], rx + 270 + (i % 2) * 165, cy, 155, 80, White, 1, temp[i], Tyre(pos[i])),
                "TextColor", "if (Number(" + M("Slip" + pos[i]) + ") > 0) return '" + White + "';\r\n" + TyreColor(pos[i], Grey, "#FF7CB8FF", White, Warm, "#FFFF6B57"));
        }
        Lamp("ASM B", rx, 433, "Asm");
        Lamp("TCS B", rx + 92, 433, "Tcs");
        Text("Titel Streckenzeit B", rx, 600, 300, 32, Grey, 0, L("Uhrzeit Strecke", "Track clock"));
        Text("Streckenzeit B", rx + 300, 598, rw - 300, 44, White, 2, "18:45", Show("TrackClock"), 500);

        Rect("Drehzahl Grund", 40, 628, 2480, 64, Dark);
        Rect("Roter Bereich", 40 + 2480 * 0.85, 628, 2480 * 0.15, 64, "#FF6E1B10");
        Gauge("Drehzahl B", 40, 628, 2480, 64, Amber, Clear, 0, 100, 78, Rev);
        Flash("Schaltblitz Band B", 40, 628, 2480, 64);
        Bind(Text("Drehzahl Text B", 60, 660, 320, 38, "#FF000000", 0, L("6 700 U/min", "6 700 rpm"), RpmText.Replace("return ", "var s = ") + "\r\nreturn s + '" + L(" U/min", " rpm") + "';", 50),
            "TextColor", "return (Number(" + M("RevPercent") + ") || 0) < 17 ? '" + White + "' : '#FF000000';");
        Bind(Text("Schaltpunkt B", 2160, 660, 344, 36, White, 2, L("Schalten 7 300", "Shift at 7 300"), ShiftText(L("Schalten ", "Shift at "), L("Schaltpunkt lernt ", "Learning shift ")), 100),
            "TextColor", "return (Number(" + M("RevPercent") + ") || 0) > 93 ? '#FF000000' : '" + White + "';");
    }
    const double TrackW = 604, TrackH = 572;      // same as TrackMap

    // --- Idle screen: own picture, clock and date ---
    static void PageIdle(string picture)
    {
        const string White = "#FFF2F5F7", Grey = "#FFA3AFB8";
        font = Font1;
        Rect("Hintergrund Idle", 0, 0, 2560, 720, "#FF000000");
        var img = Item("ImageFromFileItem", "Nachtstrecke", 0, 0, 2560, 720, Clear, 1000);
        img["ImagePath"] = picture ?? "";
        Bind(img, "ImagePath", "return " + M("IdleImage") + " || '';");
        if (Environment.GetEnvironmentVariable("IDLE_CLOCK") == "road")
        {
            // For pictures with free asphalt at the lower right: painted look, dark halo below
            const string Paint = "#E6F4F6F8"; string Time = "return " + M("IdleClock") + " || '';", Date = "return " + M("IdleDate") + " || '';";
            string day = L("Donnerstag, 24. Dezember 2026", "Thursday, 24 December 2026");
            foreach (bool halo in new[] { true, false })
            {
                var t = Text(halo ? "Uhrzeit Schatten" : "Uhrzeit", 1940, 636, 580, 92, halo ? "#FF000000" : Paint, 1, "20:45", Time, 500);
                var d = Text(halo ? "Datum Schatten" : "Datum", 1940, 696, 580, 30, halo ? "#FF000000" : Paint, 1, day, Date, 1000);
                t["FontStyle"] = d["FontStyle"] = "Italic";
                if (halo) t["BlurRadius"] = d["BlurRadius"] = 14.0;
            }
            return;
        }
        Text("Uhrzeit", 880, 84, 800, 124, White, 1, en && imp ? "8:45 PM" : "20:45", "return " + M("IdleClock") + " || '';", 500);
        Text("Datum", 880, 172, 800, 36, Grey, 1, imp ? L("Donnerstag, 24. Dezember 2026", "Thursday, December 24, 2026") : L("Donnerstag, 24. Dezember 2026", "Thursday, 24 December 2026"), "return " + M("IdleDate") + " || '';", 1000);
    }

    /// <summary>Red G in the bottom left corner while laps do not count for the personal best.</summary>
    static void Guest()
    {
        font = Font1;
        Rect("Gast Grund", 0, 668, 52, 52, "#FF000000");
        Text("Gast", 0, 695, 52, 46, "#FFFF3B30", 1, "G");
    }

    static JObject Page(string name, string visible, Action fill)
    {
        list = new JArray();
        fill();
        var o = new JObject();
        o["$type"] = NS + "Layer, SimHub.Plugins";
        o["Group"] = false; o["Repetitions"] = 0; o["Visible"] = true; o["Name"] = name;
        o["RenderingSkip"] = 0; o["MinimumRefreshIntervalMS"] = 0.0;
        o["Childrens"] = list;
        return Bind(o, "Visible", visible);
    }

    static string OnPage(int n) { return "return !" + M("Idle") + " && (Number(" + M("Page") + ") || 0) == " + n + ";"; }

    static JObject Button(string name, double x, double y, double w, double h, string action)
    {
        var b = Item("ButtonItem", name, x, y, w, h, Clear, action == "TogglePage" ? 1000 : 100);
        b["AutoSize"] = false; b["SimulatedKey"] = 0; b["SimulateKey"] = false;
        b["SimulatedKeyV2"] = new JObject(new JProperty("Win", false), new JProperty("Ctrl", false), new JProperty("Alt", false), new JProperty("Shift", false));
        b["TriggerAction"] = "GT7_ProDashboard." + action; b["TriggerSimHubInputName"] = ""; b["TriggerControlMapperRoleName"] = "";
        b["ButtonStyle"] = 0; b["IsEnabled"] = true; b["DisabledOpacity"] = 50; b["PressedOpacity"] = 100;
        b["ChildsPositioning"] = 0; b["ChildsPositioningAlignment"] = 0; b["GroupPadding"] = new JObject(); b["ChildsMargin"] = new JObject();
        b["ChildAlignmentHorizontal"] = 0; b["ChildAlignmentVertical"] = 0;
        return b;
    }

    static void Main(string[] a)
    {
        demo = a.Length > 1; demoFlash = a.Length > 4;
        string name = demo ? Path.GetFileName(a[0].TrimEnd('\\')) : "GT7 Pro Dashboard";
        var items = new JArray();
        if (!demo || a[2] == "A") items.Add(Page("Seite A", OnPage(0), PageA));
        if (!demo || a[2] == "B") items.Add(Page("Seite B", OnPage(1), () => PageB(demo ? a[3] : null)));
        if (!demo || a[2] == "I") items.Add(Page("Idle", "return !!" + M("Idle") + ";", () => PageIdle(demo ? a[3] : null)));

        if (!demo || demoFlash) items.Add(Page("Gastmodus", "return !!" + M("Guest") + ";", Guest));

        // Invisible button over the whole screen: every tap changes the page. Delta field (page A) and gear lie above it.
        list = items;
        Button("Tippen wechselt die Seite", 0, 0, 2560, 720, "TogglePage");
        Bind(Button("Tippen wechselt das Delta", 808, 92, 904, 144, "ToggleDelta"), "Visible", OnPage(0));
        Bind(Button("Doppelt tippen Gast A", 808, 240, 290, 320, "GearTap"), "Visible", OnPage(0));
        Bind(Button("Doppelt tippen Gast B", 640, 0, 380, 380, "GearTap"), "Visible", OnPage(1));
        Bind(Button("BoP an oder aus A", 1550, 556, 172, 46, "ToggleBop"), "Visible", OnPage(0));
        Bind(Button("BoP an oder aus B", 1690, 10, 190, 76, "ToggleBop"), "Visible", OnPage(1));
        var meta = JObject.FromObject(new
        {
            ScreenCount = 1.0, InGameScreensIndexs = new[] { 0 }, IdleScreensIndexs = new[] { 0 }, MainPreviewIndex = 0, IsOverlay = false,
            OverlaySizeWarning = true, MetadataVersion = 2.0, EnableOnDashboardMessaging = true, PitScreensIndexs = new[] { 0 }, PreferredTouchMode = 0,
            SimHubVersion = "9.13.11", Title = name, Description = L("Pro Dashboard for GT7, 2560x720, zwei Seiten und Idle-Screen, Tippen wechselt", "Pro Dashboard for GT7, 2560x720, two pages and an idle screen, tap to switch"), Author = "", Width = 2560.0, Height = 720.0, DashboardVersion = "1.0"
        });
        var empty = new JObject(new JProperty("Expression", ""));
        var screen = JObject.FromObject(new
        {
            RenderingSkip = 0, Name = "GT7 Pro Dashboard", InGameScreen = true, IdleScreen = true, PitScreen = true,
            ScreenId = demo ? Guid.NewGuid().ToString() : "7da10d44-bcbf-40e6-9c83-ab7595246e0d", AllowOverlays = false, IsForegroundLayer = false, IsOverlayLayer = false,
            OverlayTriggerExpression = empty, ScreenEnabledExpression = empty, OverlayMaxDuration = 0, OverlayMinDuration = 0, IsBackgroundLayer = false,
            BackgroundColor = "#FF000000"
        });
        screen["Items"] = items;
        screen["MinimumRefreshIntervalMS"] = 0.0;
        var root = JObject.FromObject(new
        {
            Variables = new { DashboardVariables = new object[0] },
            DashboardDebugManager = new { WindowPositionSettings = new { IsFullScreen = false, Position = "100,100,1280,400", TopMost = false, AllowTransparency = false, CloseOnMonitorLoss = false, NoWindowActivate = false } },
            Version = 2, Id = demo ? Guid.NewGuid().ToString() : "27715f5f-d0a2-4e7e-b6f4-4602c1220f3b", BaseHeight = 720, BaseWidth = 2560, BackgroundColor = "#FF000000",
            Screens = new object[0], SnapToGrid = false, HideLabels = true, ShowForeground = true, ForegroundOpacity = 100.0, ShowBackground = true, BackgroundOpacity = 100.0,
            ShowBoundingRectangles = false, GridSize = 20, Images = new object[0], Metadata = meta, ShowOnScreenControls = false, IsOverlay = false,
            EnableClickThroughOverlay = true, EnableOnDashboardMessaging = true, UseStrictJSIsolation = false, UseStrictJSIsolationWarning = true
        });
        root["Screens"] = new JArray(screen);
        Directory.CreateDirectory(a[0]);
        var utf8 = new UTF8Encoding(false);
        File.WriteAllText(Path.Combine(a[0], name + ".djson"), root.ToString(Formatting.Indented), utf8);
        File.WriteAllText(Path.Combine(a[0], name + ".djson.metadata"), meta.ToString(Formatting.Indented), utf8);
    }
}
