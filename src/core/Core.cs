// Shared by the Windows app (C# 5 compiler that ships with Windows) and the macOS/Linux app (.NET 10).
// Keep this file to C# 5 syntax.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace OledLook
{
    public class Profile
    {
        public string Name { get; set; }
        public int Contrast { get; set; }      // 0..100
        public int Depth { get; set; }         // -50..100, negative lifts shadows
        public int Saturation { get; set; }    // -100..100
        public int Warmth { get; set; }        // 0..100
        public bool SetBrightness { get; set; }
        public int Brightness { get; set; }    // 5..100
        public bool Locked { get; set; }       // the untouched display

        public Profile() { Name = ""; Brightness = 50; }

        public Profile Clone() { return (Profile)MemberwiseClone(); }

        public void CopyLookFrom(Profile p)
        {
            Contrast = p.Contrast; Depth = p.Depth; Saturation = p.Saturation; Warmth = p.Warmth;
            SetBrightness = p.SetBrightness; Brightness = p.Brightness;
        }

        public bool SameLook(Profile p)
        {
            return Contrast == p.Contrast && Depth == p.Depth && Saturation == p.Saturation && Warmth == p.Warmth
                && SetBrightness == p.SetBrightness && Brightness == p.Brightness;
        }

        public void Clamp()
        {
            Contrast = Limit(Contrast, 0, 100); Depth = Limit(Depth, -50, 100);
            Saturation = Limit(Saturation, -100, 100); Warmth = Limit(Warmth, 0, 100);
            Brightness = Limit(Brightness, 5, 100);
        }

        static int Limit(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }
    }

    public class Settings
    {
        public List<Profile> Profiles { get; set; }
        public string Active { get; set; }
        public bool TrayTipShown { get; set; }

        public Settings() { Profiles = new List<Profile>(); }

        public Profile Find(string name)
        {
            return Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public string UniqueName(string wanted)
        {
            string n = wanted;
            for (int i = 2; Find(n) != null; i++) n = wanted + " " + i;
            return n;
        }

        public static Settings Defaults()
        {
            Settings s = new Settings();
            s.Profiles.Add(new Profile { Name = "Original", Locked = true });
            s.Profiles.Add(new Profile { Name = "OLED look", Contrast = 44, Saturation = 15 });
            s.Profiles.Add(new Profile { Name = "OLED deep", Contrast = 65, Depth = 15, Saturation = 28 });
            s.Profiles.Add(new Profile { Name = "Movie night", Contrast = 44, Depth = 8, Saturation = 10, Warmth = 18, SetBrightness = true, Brightness = 35 });
            s.Profiles.Add(new Profile { Name = "Reading", Saturation = -15, Warmth = 45, SetBrightness = true, Brightness = 35 });
            s.Profiles.Add(new Profile { Name = "Dark games", Depth = -35, Saturation = 10 });
            s.Active = "OLED look";
            return s;
        }

        // Hand-edited or older files must never leave the app without a way back to the untouched display.
        public void Repair()
        {
            List<Profile> clean = new List<Profile>();
            clean.Add(new Profile { Name = "Original", Locked = true });
            foreach (Profile p in Profiles ?? new List<Profile>())
            {
                if (p == null || p.Locked || string.IsNullOrWhiteSpace(p.Name)) continue;
                p.Name = p.Name.Trim();
                if (clean.Any(c => string.Equals(c.Name, p.Name, StringComparison.OrdinalIgnoreCase))) continue;
                p.Clamp();
                clean.Add(p);
            }
            Profiles = clean;
            if (Active == null || Find(Active) == null) Active = "Original";
        }
    }

    public static class Json
    {
#if NETFRAMEWORK
        public static string Write(object o) { return new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(o); }
        public static T Read<T>(string s) { return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<T>(s); }
#else
        public static string Write(object o) { return System.Text.Json.JsonSerializer.Serialize(o); }
        public static T Read<T>(string s) { return System.Text.Json.JsonSerializer.Deserialize<T>(s); }
#endif
    }

    public class Store
    {
        readonly string file;
        public Store(string dir) { Directory.CreateDirectory(dir); file = Path.Combine(dir, "profiles.json"); }

        public Settings Load()
        {
            if (!File.Exists(file)) return Settings.Defaults();
            string text = File.ReadAllText(file);
            Settings s = null;
            try { s = Json.Read<Settings>(text); }
            catch (Exception) { }   // each serializer throws its own types; all mean the file is damaged
            if (s == null)
            {
                File.Copy(file, file + ".damaged", true);
                return Settings.Defaults();
            }
            s.Repair();
            return s;
        }

        public void Save(Settings s)
        {
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, Json.Write(s));
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }
    }

    public static class Look
    {
        // Tone curve for one channel (0 red, 1 green, 2 blue), input and output 0..1.
        public static double Curve(Profile p, int channel, double v)
        {
            double strength = p.Contrast / 100.0 * 0.8;
            double w = p.Warmth / 100.0;
            double gain = channel == 0 ? 1 : channel == 1 ? 1 - 0.18 * w : 1 - 0.45 * w;
            double x = Math.Pow(v, 1 + p.Depth / 200.0);
            return ((1 - strength) * x + strength * x * x * (3 - 2 * x)) * gain;
        }

        // Runs the look through the display's own curve. Both arrays hold red, green, then blue.
        public static ushort[] Ramp(Profile p, ushort[] original)
        {
            int n = original.Length / 3, last = n - 1;
            ushort[] r = new ushort[n * 3];
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < n; i++)
                {
                    double pos = Curve(p, c, i / (double)last) * last;
                    int lo = Math.Max(0, Math.Min(last, (int)Math.Floor(pos))), hi = Math.Min(last, lo + 1);
                    double f = pos - lo;
                    r[c * n + i] = (ushort)Math.Round(original[c * n + lo] * (1 - f) + original[c * n + hi] * f);
                }
            return r;
        }

        // 3x3, output channel is the row, input channel is the column.
        public static double[] Saturation(int saturation)
        {
            double s = 1 + saturation / 100.0;
            double[] lum = { 0.2126, 0.7152, 0.0722 };
            double[] m = new double[9];
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++)
                    m[row * 3 + col] = lum[col] * (1 - s) + (row == col ? s : 0);
            return m;
        }
    }

    // Brightness calls can be slow, so they run on their own thread and only the latest request counts.
    public class BrightnessControl
    {
        readonly Func<int?> read;
        readonly Action<int> write;
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent idle = new ManualResetEvent(true);
        int? target;
        int? before;   // the user's own level, put back when a profile stops controlling brightness

        // Both functions must handle their own errors.
        public BrightnessControl(Func<int?> read, Action<int> write)
        {
            this.read = read;
            this.write = write;
            Thread t = new Thread(Run);
            t.IsBackground = true;
            t.Start();
        }

        public void Request(int? level)
        {
            lock (gate) { target = level; idle.Reset(); wake.Set(); }
        }

        public bool WaitIdle(int ms) { return idle.WaitOne(ms); }

        void Run()
        {
            while (true)
            {
                wake.WaitOne();
                int? t;
                lock (gate) t = target;
                if (t.HasValue)
                {
                    if (!before.HasValue) before = read();
                    write(t.Value);
                }
                else if (before.HasValue) { write(before.Value); before = null; }
                lock (gate) if (Nullable.Equals(t, target)) idle.Set(); else wake.Set();
            }
        }
    }
}
