// Draws the idle picture (2560x720): race track at night with light trails and the lettering.
// Everything is computed here, no photos and no fonts are used. The letters are own shapes, see Glyph.
// BuildIdle.exe <output.jpg>      compile with /platform:x64
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

class BuildIdle
{
    const int W = 2560, H = 720;
    // Perspective: horizon, vanishing point of the track direction, camera height in metres
    const double Horizon = 358, VX = 5470, Focal = 2600, Cam = 1.1;
    static readonly double Theta = Math.Atan((VX - W / 2) / Focal), V2 = W / 2 - Focal * Focal / (VX - W / 2);

    // --- helpers ---
    static double Clamp(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    static double Step(double a, double b, double x) { double t = Clamp((x - a) / (b - a)); return t * t * (3 - 2 * t); }
    static double Hash(int x, int y) { unchecked { uint h = (uint)(x * 374761393 + y * 668265263); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xffffff) / 16777215.0; } }
    static double Noise(double x, double y)
    {
        int i = (int)Math.Floor(x), j = (int)Math.Floor(y); double u = x - i, v = y - j; u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v);
        return (Hash(i, j) * (1 - u) + Hash(i + 1, j) * u) * (1 - v) + (Hash(i, j + 1) * (1 - u) + Hash(i + 1, j + 1) * u) * v;
    }
    static double Fbm(double x, double y) { return Noise(x, y) * 0.5 + Noise(x * 2.1, y * 2.1) * 0.25 + Noise(x * 4.3, y * 4.3) * 0.15 + Noise(x * 8.7, y * 8.7) * 0.1; }

    static byte[] Bytes(Bitmap b, PixelFormat f)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, f);
        var p = new byte[b.Width * b.Height * 4]; Marshal.Copy(d.Scan0, p, 0, p.Length); b.UnlockBits(d); return p;
    }
    static Bitmap ToBitmap(byte[] p, int w, int h, PixelFormat f)
    {
        var b = new Bitmap(w, h, f); var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, f);
        Marshal.Copy(p, 0, d.Scan0, p.Length); b.UnlockBits(d); return b;
    }

    static void Glow(float[] o, double cx, double cy, double r, double power, double red, double green, double blue)
    {
        for (int y = Math.Max(0, (int)(cy - 4 * r)); y < Math.Min(H, cy + 4 * r); y++) for (int x = Math.Max(0, (int)(cx - 4 * r)); x < Math.Min(W, cx + 4 * r); x++)
        {
            double d = ((x - cx) * (x - cx) + (y - cy) * (y - cy)) / (r * r), a = power * Math.Exp(-d); int i = (y * W + x) * 3;
            o[i] += (float)(a * blue); o[i + 1] += (float)(a * green); o[i + 2] += (float)(a * red);
        }
    }
    static void Streak(float[] o, double cx, double cy, double r, double power)
    {
        for (int y = (int)(cy - 5); y <= cy + 5; y++) for (int x = Math.Max(0, (int)(cx - r)); x < Math.Min(W, cx + r); x++)
        {
            if (y < 0 || y >= H) continue;
            double a = power * Math.Pow(1 - Math.Abs(x - cx) / r, 2) * Math.Exp(-(y - cy) * (y - cy) / 3); int i = (y * W + x) * 3;
            o[i] += (float)a; o[i + 1] += (float)(a * 0.95); o[i + 2] += (float)(a * 0.85);
        }
    }

    static void Set(float[] o, int i, double r, double g, double b) { o[i] = (float)b; o[i + 1] = (float)g; o[i + 2] = (float)r; }

    // Motion blur along the track direction
    static void Smear(float[] o, int length)
    {
        var s = (float[])o.Clone();
        Parallel.For(0, H, y =>
        {
            for (int x = 0; x < W; x++)
            {
                double slope = (Horizon - y) / (VX - x), b = 0, g = 0, r = 0, n = 0;
                for (int d = -length; d <= length; d += 3)
                {
                    int xx = x + d, yy = (int)Math.Round(y + d * slope); if (xx < 0 || xx >= W || yy < 0 || yy >= H) continue;
                    double w = 1 - Math.Abs(d) / (length + 1.0); int i = (yy * W + xx) * 3; b += w * s[i]; g += w * s[i + 1]; r += w * s[i + 2]; n += w;
                }
                Set(o, (y * W + x) * 3, r / n, g / n, b / n);
            }
        });
    }

    static float[] Scene()
    {
        var o = new float[W * H * 3];
        double cos = Math.Cos(Theta), sin = Math.Sin(Theta);
        const double Rail = 23;             // metres from the camera to the guard rail
        double[][] boards = { new[] { 0.62, 0.06, 0.05 }, new[] { 0.75, 0.75, 0.78 }, new[] { 0.05, 0.16, 0.5 }, new[] { 0.7, 0.5, 0.05 }, new[] { 0.08, 0.08, 0.09 }, new[] { 0.7, 0.72, 0.74 } };
        Parallel.For(0, H, y =>
        {
            for (int x = 0; x < W; x++)
            {
                int i = (y * W + x) * 3; double dy = y - Horizon;
                double railBase = Horizon + Cam * cos * (VX - x) / Rail, perM = (railBase - Horizon) / Cam, up = (railBase - y) / perM;    // height above ground at the rail
                double z = sin * (x - V2) / (railBase - Horizon) * Cam;     // metres along the rail
                if (up < 0)
                {
                    double lat = Cam * cos * (VX - x) / dy, zg = Cam * sin * (x - V2) / dy;
                    double pool = 0.55 + 0.45 * Math.Pow(0.5 + 0.5 * Math.Cos((zg - 4) * 2 * Math.PI / 26), 2);
                    if (lat > 17.4) { double g = 0.5 + 0.5 * Fbm(zg * 1.5, lat * 6); Set(o, i, 0.055 * g * pool, 0.085 * g * pool, 0.035 * g * pool); }
                    else if (lat > 16.3) { double k = Step(-0.25, 0.25, Math.Sin(zg * Math.PI / 1.1)); Set(o, i, (0.52 + 0.12 * k) * pool, (0.05 + 0.56 * k) * pool, (0.04 + 0.56 * k) * pool); }
                    else
                    {
                        double a = 0.17 + 0.05 * (Fbm(lat * 9, zg * 0.12) - 0.5) * 2 + 0.03 * (Hash(x, y) - 0.5);
                        a *= 1 - 0.28 * (Math.Exp(-Math.Pow((lat - 9.2) / 0.5, 2)) + Math.Exp(-Math.Pow((lat - 11) / 0.5, 2)));     // rubbered line
                        a *= pool * 1.25; Set(o, i, a * 1.0, a * 1.0, a * 1.06);
                        double line = Step(15.85, 15.95, lat) * (1 - Step(16.12, 16.22, lat)); if (line > 0) Set(o, i, a + line * 0.55 * pool, a + line * 0.55 * pool, a + line * 0.55 * pool);
                    }
                }
                else
                {
                    // Sky, hills, forest
                    double h = (Horizon - y) / Horizon, dusk = Math.Exp(-h * 3.4);
                    double r = 0.018 + 0.95 * dusk, g = 0.028 + 0.42 * dusk, b = 0.07 + 0.26 * dusk;
                    double cloud = Step(0.5, 0.75, Fbm(x * 0.0022, y * 0.011 + 7)) * 0.35; r *= 1 - cloud; g *= 1 - cloud; b *= 1 - cloud;
                    double hill = Horizon - 104 - 62 * Fbm(x * 0.0016 + 3, 1.5) - 10 * Noise(x * 0.03, 9);
                    if (y > hill) { r = 0.05; g = 0.04; b = 0.062; }
                    double trees = Horizon - 52 - 95 * Fbm(x * 0.0042 + 11, 4) - 26 * Math.Abs(Noise(x * 0.055, 2) - 0.5) * 2 - 9 * Noise(x * 0.2, 5);
                    if (y > trees) { double t = 0.6 + 0.6 * Noise(x * 0.08, y * 0.06); r = 0.012 * t; g = 0.02 * t; b = 0.018 * t; }
                    // Catch fence with posts, advertising boards, guard rail
                    if (up < 3.6 && up > 1)
                    {
                        double post = Math.Abs(z / 4 - Math.Round(z / 4)) * 4; double mesh = 0.022 * (1 - Step(1.8, 3.6, up));
                        r += mesh; g += mesh; b += mesh * 1.1; if (post < 0.06) { double e = 0.16 * (1 - Step(2.2, 3.6, up)); r += e; g += e; b += e * 1.1; }
                    }
                    if (up <= 1.5 && up > 0.86) { var c = boards[((int)Math.Floor(z / 6) % boards.Length + boards.Length) % boards.Length]; double q = z / 6 - Math.Floor(z / 6), e = 0.34 + 0.14 * Math.Cos(z * 0.24); bool mark = Math.Abs(up - 1.18) < 0.13 && q > 0.2 && q < 0.8; if (mark) c = c[0] + c[1] + c[2] > 1.6 ? boards[2] : boards[1]; if (up > 1.45) e *= 1.5; r = c[0] * e; g = c[1] * e; b = c[2] * e; }
                    if (up <= 0.86)
                    {
                        double s = up > 0.42 ? (up - 0.42) / 0.44 : up / 0.42, m = 0.12 + 0.36 * Math.Pow(Math.Sin(s * Math.PI), 2);
                        if (up > 0.39 && up < 0.45) m = 0.03; r = m * 0.95; g = m; b = m * 1.06;
                    }
                    Set(o, i, r, g, b);
                }
            }
        });
        // Distant lights in the forest line and grandstand
        for (int k = 0; k < 90; k++)
        {
            double x = 1500 + 1060 * Hash(k, 1), y = Horizon - 72 - 50 * Hash(k, 2), a = 0.12 + 0.3 * Hash(k, 3);
            Glow(o, x, y, 2.2 + 2.5 * Hash(k, 4), a, 1, 0.75 + 0.2 * Hash(k, 5), 0.45 + 0.5 * Hash(k, 6));
        }
        Smear(o, 26);
        // Floodlights stay crisp, they are far away
        foreach (var m in new[] { new[] { 250.0, 92, 1.0 }, new[] { 760.0, 118, 0.85 }, new[] { 1790.0, 104, 0.95 }, new[] { 2200.0, 128, 0.8 }, new[] { 2480.0, 146, 0.66 } })
        {
            for (int y = (int)m[1]; y < Horizon - 92; y++) for (int x = (int)(m[0] - 2 * m[2]); x <= m[0] + 2 * m[2]; x++) { int i = (y * W + x) * 3; Set(o, i, 0.035, 0.035, 0.04); }
            for (int n = -2; n <= 2; n++) { Glow(o, m[0] + n * 15 * m[2], m[1], 5.5 * m[2], 1.1, 1, 0.97, 0.9); }
            Glow(o, m[0], m[1], 46 * m[2], 0.36, 0.95, 0.93, 1); Glow(o, m[0], m[1], 150 * m[2], 0.1, 0.8, 0.85, 1);
        }
        return o;
    }

    // --- light trails: lamps of passing cars, seen with a long exposure ---
    /// <summary>One lamp at a height, lat = distance across the track (metres) depending on the place along it.</summary>
    static void Trail(float[] o, Func<double, double> lat, double height, double power, double width, double r, double g, double b, double from, double to)
    {
        double cos = Math.Cos(Theta), sin = Math.Sin(Theta);
        var py = new double[W]; var pw = new double[W]; for (int i = 0; i < W; i++) py[i] = double.NaN;
        double lx = double.NaN, ly = 0, lk = 0;
        for (double z = 0; z < 140; z += 0.02)
        {
            double l = lat(z), k = (VX - V2) / (l / cos + z / sin), x = VX - l * k / cos, y = Horizon + (Cam - height) * k;
            if (!double.IsNaN(lx) && x > lx) for (int c = Math.Max(0, (int)Math.Ceiling(lx)); c <= Math.Min(W - 1, x); c++) { double t = (c - lx) / (x - lx); py[c] = ly + t * (y - ly); pw[c] = lk + t * (k - lk); }
            lx = x; ly = y; lk = k; if (x > W) break;
        }
        Parallel.For(0, W, x =>
        {
            if (double.IsNaN(py[x])) return;
            double fade = Step(from - 260, from + 260, x) * (1 - Step(to - 420, to + 60, x)); if (fade <= 0) return;
            double s = width * pw[x] / 130, p = power * fade * (0.86 + 0.14 * Noise(x * 0.011, height * 50 + from));
            for (int y = Math.Max(0, (int)(py[x] - 60)); y < Math.Min(H, py[x] + 60); y++)
            {
                double d = (y - py[x]) * (y - py[x]), core = p * Math.Exp(-d / (s * s)), halo = p * 0.14 * Math.Exp(-d / (s * s * 14)), glow = p * 0.045 * Math.Exp(-d / (s * s * 150));
                int i = (y * W + x) * 3; double a = core + halo + glow, w = core * 0.55;
                o[i] += (float)(a * b + w); o[i + 1] += (float)(a * g + w); o[i + 2] += (float)(a * r + w);
            }
        });
    }

    static void Trails(float[] o)
    {
        // lat, sway, phase, lamp height, brightness, kind (0 tail lamp, 1 headlight, 2 amber), from, to
        double[][] cars = {
            new[] { 4.3, 0.5, 0.4, 0.80, 0.62, 0, 300, 3200 }, new[] { 6.0, 1.3, 1.9, 0.82, 0.62, 0, -400, 3200 }, new[] { 8.6, 1.5, 3.6, 0.78, 0.55, 0, -400, 2500 },
            new[] { 7.2, 1.2, 5.2, 0.64, 0.42, 1, -400, 2050 }, new[] { 11.2, 1.4, 0.9, 0.64, 0.5, 1, 200, 3200 }, new[] { 5.2, 0.9, 3.0, 0.92, 0.34, 2, 1000, 3200 } };
        foreach (var c in cars)
        {
            Func<double, double> way = z => c[0] + c[1] * Math.Sin(z * 0.16 + c[2]);
            double r = 1, g = c[5] == 0 ? 0.07 : c[5] == 1 ? 0.9 : 0.5, b = c[5] == 0 ? 0.05 : c[5] == 1 ? 0.78 : 0.06;
            for (int side = 0; side < 2; side++)
            {
                double off = side * 1.55; Func<double, double> l = z => way(z) + off;
                Trail(o, l, c[3], c[4], 1.15, r, g, b, c[6], c[7]);
                Trail(o, l, -c[3], c[4] * 0.16, 5, r, g, b, c[6], c[7]);       // mirrored in the damp track
            }
        }
    }

    // --- lettering ---
    /// <summary>Centre lines of a letter in a box of height 1, corners cut like on a start number.</summary>
    static double[][] Glyph(char ch, out double w)
    {
        const double c = 0.24; w = 1.02; double m = 0.52;
        switch (ch)
        {
            case 'P': return new[] { new[] { 0, 1, 0, 0, w - c, 0, w, c, w, 0.62 - 0.12, w - 0.12, 0.62, 0.3, 0.62 } };
            case 'R': return new[] { new[] { 0, 1, 0, 0, w - c, 0, w, c, w, 0.6 - 0.12, w - 0.12, 0.6, 0.3, 0.6 }, new[] { 0.62, 0.7, w - 0.04, 1.06 } };
            case 'O': return new[] { new[] { c, 0, w, 0, w, 1 - c, w - c, 1, 0, 1, 0, c, c, 0, w, 0 } };
            case 'D': return new[] { new[] { 0.3, 0, w - c, 0, w, c, w, 1 - c, w - c, 1, 0, 1, 0, 0, 0.4, 0 } };
            case 'A': return new[] { new[] { 0, 1, 0, c * 1.3, c * 1.3, 0, w, 0, w, 1 }, new[] { 0, 0.64, w, 0.64 } };
            case 'S': return new[] { new[] { w, 0, c, 0, 0, c * 0.8, 0, m - 0.1, 0.1, m, w - 0.1, m, w, m + 0.1, w, 1 - c * 0.8, w - c, 1, 0, 1 } };
            case 'H': return new[] { new[] { 0, 0, 0, 1.0 }, new[] { w, 0, w, 1 }, new[] { 0, m, w, m } };
            case 'B': return new[] { new[] { 0.3, 0, w - c, 0, w - 0.03, 0.2, w - 0.03, 0.36, w - 0.16, 0.5, w, 0.64, w, 1 - c * 0.8, w - c, 1, 0, 1, 0, 0, 0.4, 0 }, new[] { 0, 0.5, w - 0.16, 0.5 } };
            case 'F': return new[] { new[] { 0, 1, 0, 0, w, 0 }, new[] { 0, m, w * 0.82, m } };
            case 'G': return new[] { new[] { w, 0, c, 0, 0, c, 0, 1 - c, c, 1, w, 1, w, m, w * 0.5, m } };
            case 'N': return new[] { new[] { 0, 1, 0, 0, 0.12, 0, w - 0.12, 1, w, 1, w, 0 } };
            case 'T': return new[] { new[] { 0, 0, w, 0 }, new[] { w / 2, 0, w / 2, 1 } };
            case 'U': return new[] { new[] { 0, 0, 0, 1 - c, c, 1, w, 1, w, 0 } };
            case 'I': w = 0; return new[] { new[] { 0, 0, 0, 1.0 } };
            case 'M': w = 1.3; return new[] { new[] { 0, 1, 0, 0, 0.12, 0, w / 2, 0.6, w - 0.12, 0, w, 0, w, 1 } };
            case '7': return new[] { new[] { 0, 0, w, 0, w, 0.2, 0.36, 1 } };
            default: w = 0.3; return new double[0][];
        }
    }
    /// <summary>Outline of a text: centred on cx, lower edge at base, leaning to the right.</summary>
    static GraphicsPath Lettering(string text, double cx, double low, double height, double stroke, double gap)
    {
        const double Lean = 0.3;
        var all = new GraphicsPath(FillMode.Winding); double x = 0, w, k = height / (1 + stroke);
        foreach (char ch in text)
        {
            foreach (var p in Glyph(ch, out w))
                using (var path = new GraphicsPath(FillMode.Winding)) using (var pen = new Pen(Color.White, (float)(stroke * k)))
                {
                    path.AddLines(Enumerable.Range(0, p.Length / 2).Select(i => new PointF((float)((x + p[2 * i]) * k), (float)(p[2 * i + 1] * k))).ToArray());
                    pen.LineJoin = LineJoin.MiterClipped; pen.MiterLimit = 3; pen.StartCap = pen.EndCap = LineCap.Square;
                    path.Widen(pen, null, 0.05f); all.AddPath(path, false);
                }
            Glyph(ch, out w); x += w + stroke + gap;
        }
        double total = (x - stroke - gap) * k;
        using (var m = new Matrix(1, 0, (float)-Lean, 1, (float)(cx - total / 2 + Lean * k / 2), (float)(low - k - stroke * k / 2))) all.Transform(m);
        return all;
    }
    static float[] Mask(GraphicsPath p, double top, double low, double cutAt, double cutSize)
    {
        using (var b = new Bitmap(W, H, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.SetClip(new RectangleF(0, (float)top, W, (float)(low - top))); g.FillPath(Brushes.White, p);
                if (cutSize > 0) { g.FillRectangle(Brushes.Black, 0, (float)cutAt, W, (float)cutSize); g.FillRectangle(Brushes.Black, 0, (float)(cutAt + 3 * cutSize), W, (float)(cutSize * 0.6)); }
            }
            var q = Bytes(b, PixelFormat.Format32bppRgb); var r = new float[W * H]; for (int i = 0; i < r.Length; i++) r[i] = q[i * 4] / 255f; return r;
        }
    }
    static float[] Blur(float[] s, int n)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            var t = new float[W * H]; var q = s;
            Parallel.For(0, H, y => { double a = 0; for (int x = -n; x < W; x++) { if (x + n < W) a += q[y * W + x + n]; if (x - n - 1 >= 0) a -= q[y * W + x - n - 1]; if (x >= 0) t[y * W + x] = (float)(a / (2 * n + 1)); } });
            var v = new float[W * H];
            Parallel.For(0, W, x => { double a = 0; for (int y = -n; y < H; y++) { if (y + n < H) a += t[(y + n) * W + x]; if (y - n - 1 >= 0) a -= t[(y - n - 1) * W + x]; if (y >= 0) v[y * W + x] = (float)(a / (2 * n + 1)); } });
            s = v;
        }
        return s;
    }
    static void Text(float[] o, GraphicsPath p, double top, double low, double cutAt, double cutSize, double r, double g, double b, double glow)
    {
        var m = Mask(p, top, low, cutAt, cutSize); var near = Blur(m, 7); var far = Blur(m, 26);
        Parallel.For(0, H, y =>
        {
            for (int x = 0; x < W; x++)
            {
                int i = y * W + x, k = i * 3; double dark = 1 - 0.75 * Clamp(near[i] * 1.6 + far[i] * 1.2);      // the trails step back behind the letters
                double light = 1.02 - 0.3 * Clamp((y - top) / (low - top)), a = m[i];
                double[] c = { b, g, r }; for (int j = 0; j < 3; j++) o[k + j] = (float)((o[k + j] * dark + far[i] * glow * (j == 2 ? 1 : 0.12)) * (1 - a) + c[j] * light * a);
            }
        });
    }

    static void Main(string[] a)
    {
        var o = Scene();
        Trails(o);
        using (var l = Lettering("PRO DASHBOARD", 1280, 590, 128, 0.27, 0.16)) Text(o, l, 462, 590, 549, 5, 0.97, 0.97, 0.98, 0.35);
        using (var l = Lettering("FOR GT7", 1280, 668, 44, 0.24, 0.3)) Text(o, l, 624, 668, 0, 0, 1.0, 0.24, 0.12, 0.12);
        var p = new byte[W * H * 4];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
        {
            double v = (0.72 + 0.28 * Step(0, 260, x) * Step(0, 260, W - 1 - x)) * (0.75 + 0.25 * Step(H, H - 160, y)); int i = (y * W + x) * 3, k = (y * W + x) * 4;
            for (int j = 0; j < 3; j++)
            {
                double q = o[i + j] * v; q = q > 0.8 ? 0.8 + 0.2 * (1 - Math.Exp(-(q - 0.8) / 0.2)) : q;      // soft highlights
                p[k + j] = (byte)Math.Max(0, Math.Min(255, q * 255 + Hash(x * 3 + j, y) - 0.5));
            }
        }
        using (var b = ToBitmap(p, W, H, PixelFormat.Format32bppRgb))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(a[0])));
            var e = new EncoderParameters(1); e.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 94L);
            b.Save(a[0], ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg"), e);
        }
    }
}