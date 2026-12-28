using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;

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

    public class Store
    {
        readonly string file;
        public Store(string dir) { Directory.CreateDirectory(dir); file = Path.Combine(dir, "profiles.json"); }

        public Settings Load()
        {
            if (!File.Exists(file)) return Settings.Defaults();
            try
            {
                Settings s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(file));
                if (s == null) throw new InvalidDataException();
                s.Repair();
                return s;
            }
            catch (Exception e)
            {
                if (e is IOException && !(e is InvalidDataException)) throw;
                File.Copy(file, file + ".damaged", true);
                return Settings.Defaults();
            }
        }

        public void Save(Settings s)
        {
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(s));
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }
    }

    public class DisplayEngine
    {
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string drv, string dev, string o, IntPtr dm);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr h);
        [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr h, [Out] ushort[] r);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr h, [In] ushort[] r);
        [DllImport("Magnification.dll")] static extern bool MagInitialize();
        [DllImport("Magnification.dll")] static extern bool MagUninitialize();
        [DllImport("Magnification.dll")] static extern bool MagSetFullscreenColorEffect([In] float[] m);
        [DllImport("Magnification.dll")] static extern bool MagGetFullscreenColorEffect([Out] float[] m);

        readonly ushort[] baseline;
        bool magReady;

        public DisplayEngine(string dir)
        {
            string file = Path.Combine(dir, "original-ramp.txt");
            if (File.Exists(file))
            {
                try { baseline = File.ReadAllText(file).Trim().Split(',').Select(ushort.Parse).ToArray(); }
                catch (FormatException) { }
                catch (OverflowException) { }
            }
            if (baseline == null || baseline.Length != 768)
            {
                baseline = ReadRamp();
                File.WriteAllText(file, string.Join(",", baseline));
            }
        }

        public static ushort[] ReadRamp()
        {
            ushort[] r = new ushort[768];
            IntPtr dc = CreateDC("DISPLAY", null, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) throw new InvalidOperationException("Could not open the display.");
            try { if (!GetDeviceGammaRamp(dc, r)) throw new InvalidOperationException("Could not read the display curve."); }
            finally { DeleteDC(dc); }
            return r;
        }

        static bool WriteRamp(ushort[] r)
        {
            IntPtr dc = CreateDC("DISPLAY", null, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return false;
            try { return SetDeviceGammaRamp(dc, r); } finally { DeleteDC(dc); }
        }

        public ushort[] BuildRamp(Profile p)
        {
            double strength = p.Contrast / 100.0 * 0.8;
            double gamma = 1 + p.Depth / 200.0;
            double w = p.Warmth / 100.0;
            double[] gain = { 1, 1 - 0.18 * w, 1 - 0.45 * w };
            ushort[] r = new ushort[768];
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < 256; i++)
                {
                    double x = Math.Pow(i / 255.0, gamma);
                    double y = (1 - strength) * x + strength * x * x * (3 - 2 * x);
                    double pos = y * gain[c] * 255;
                    int lo = Math.Min(255, (int)Math.Floor(pos)), hi = Math.Min(255, lo + 1);
                    double f = pos - lo;
                    r[c * 256 + i] = (ushort)Math.Round(baseline[c * 256 + lo] * (1 - f) + baseline[c * 256 + hi] * f);
                }
            return r;
        }

        // Row-vector layout: input channel is the row, output channel is the column.
        public static float[] SaturationMatrix(int saturation)
        {
            float s = 1 + saturation / 100f;
            float[] lum = { 0.2126f, 0.7152f, 0.0722f };
            float[] m = new float[25];
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++)
                    m[row * 5 + col] = lum[row] * (1 - s) + (row == col ? s : 0);
            m[18] = 1; m[24] = 1;
            return m;
        }

        // Returns null on success, otherwise a message for the user.
        public string Apply(Profile p)
        {
            string problem = null;
            if (!WriteRamp(BuildRamp(p))) problem = "Windows rejected this curve. Try less contrast, shadow depth or warmth.";
            if (p.Saturation != 0 && !magReady) magReady = MagInitialize();
            if (magReady)
            {
                if (!MagSetFullscreenColorEffect(SaturationMatrix(p.Saturation))) problem = problem ?? "Windows didn't accept the saturation change.";
            }
            else if (p.Saturation != 0) problem = problem ?? "Saturation isn't available on this system.";
            return problem;
        }

        public float[] ReadColorEffect()
        {
            float[] m = new float[25];
            return magReady && MagGetFullscreenColorEffect(m) ? m : null;
        }

        public void Restore()
        {
            WriteRamp(baseline);
            if (magReady) { MagSetFullscreenColorEffect(SaturationMatrix(0)); MagUninitialize(); magReady = false; }
        }
    }

    // WMI brightness calls are slow, so they run on their own thread and only the latest request counts.
    public class BrightnessControl
    {
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent idle = new ManualResetEvent(true);
        int? target;
        int? before;   // the user's own level, put back when a profile stops controlling brightness

        public BrightnessControl()
        {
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
                try
                {
                    if (t.HasValue)
                    {
                        if (!before.HasValue) before = Read();
                        Write(t.Value);
                    }
                    else if (before.HasValue) { Write(before.Value); before = null; }
                }
                catch (ManagementException) { }
                catch (COMException) { }
                catch (UnauthorizedAccessException) { }
                lock (gate) if (Nullable.Equals(t, target)) idle.Set(); else wake.Set();
            }
        }

        public static int? Read()
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
            return null;
        }

        static void Write(int level)
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                foreach (ManagementObject o in s.Get()) { o.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, (byte)level }); return; }
        }
    }
}
