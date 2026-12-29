using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace OledLook
{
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

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint index, ref Device d, uint flags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Device
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
            public int State;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }

        class Screen { public string Name, Id; public bool Main; }

        // Each screen's own curve, by monitor. Kept on disk while it is changed, so the app still knows it after a crash.
        readonly Dictionary<string, ushort[]> original = new Dictionary<string, ushort[]>(), written = new Dictionary<string, ushort[]>();
        readonly HashSet<string> seen = new HashSet<string>();
        readonly string file;
        List<Screen> screens = new List<Screen>();
        bool magReady;

        public DisplayEngine(string dir)
        {
            file = Path.Combine(dir, "original-curves.json");
            string older = Path.Combine(dir, "original-ramp.txt");   // before 1.4, main screen only
            FindScreens();
            try
            {
                if (File.Exists(file))
                {
                    foreach (KeyValuePair<string, ushort[]> kv in Json.Read<Dictionary<string, ushort[]>>(File.ReadAllText(file)) ?? new Dictionary<string, ushort[]>())
                        if (Look.Usable(kv.Value) && kv.Value.Length == 768) original[kv.Key] = kv.Value;
                }
                else if (File.Exists(older))
                {
                    ushort[] r = File.ReadAllText(older).Trim().Split(',').Select(ushort.Parse).ToArray();
                    Screen main = screens.FirstOrDefault(s => s.Main);
                    if (main != null && Look.Usable(r) && r.Length == 768) { original[main.Id] = r; Remember(); }
                }
                if (File.Exists(file)) File.Delete(older);
            }
            catch (Exception e) { Trouble.Log(e); }   // locked or damaged: the curves are read from the screens instead
        }

        void Remember()
        {
            try { File.WriteAllText(file, Json.Write(original)); }
            catch (IOException e) { Trouble.Log(e); }
            catch (UnauthorizedAccessException e) { Trouble.Log(e); }
        }

        // Call after screens may have come or gone.
        public void FindScreens()
        {
            List<Screen> found = new List<Screen>();
            Device d = new Device();
            d.Size = Marshal.SizeOf(typeof(Device));
            for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
            {
                if ((d.State & 1) == 0) continue;   // not part of the desktop
                Device m = new Device();
                m.Size = d.Size;
                bool named = EnumDisplayDevices(d.Name, 0, ref m, 1) && !string.IsNullOrEmpty(m.Id);
                found.Add(new Screen { Name = d.Name, Id = named ? m.Id : d.Name, Main = (d.State & 4) != 0 });
            }
            screens = found;
        }

        // The main screen's curve, or null if it has none that can be read.
        public static ushort[] ReadRamp() { return Read("DISPLAY"); }

        static ushort[] Read(string screen)
        {
            ushort[] r = new ushort[768];
            IntPtr dc = CreateDC(screen, null, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return null;
            try { return GetDeviceGammaRamp(dc, r) ? r : null; } finally { DeleteDC(dc); }
        }

        static bool Write(string screen, ushort[] r)
        {
            IntPtr dc = CreateDC(screen, null, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return false;
            try { return SetDeviceGammaRamp(dc, r); } finally { DeleteDC(dc); }
        }

        // Windows refuses curves that go below half brightness, so dimming is done in the color matrix instead.
        public static ushort[] BuildRamp(Profile p, ushort[] from)
        {
            Profile undimmed = p.Clone();
            undimmed.Dim = 0;
            return Look.Ramp(undimmed, from);
        }

        string ApplyCurves(Profile p)
        {
            string problem = null;
            bool learned = false;
            int reached = 0;
            foreach (Screen s in screens)
            {
                seen.Add(s.Id);
                ushort[] from;
                if (!original.TryGetValue(s.Id, out from))
                {
                    ushort[] now = Read(s.Name);
                    if (now == null) continue;
                    from = original[s.Id] = Look.Usable(now) ? now : Look.Straight(768);
                    learned = true;
                }
                if (learned) { Remember(); learned = false; }   // before anything is changed
                ushort[] ramp = BuildRamp(p, from);
                reached++;
                if (Write(s.Name, ramp)) written[s.Id] = ramp;
                else { written.Remove(s.Id); problem = "Windows rejected this curve. Try less contrast, shadow depth or warmth."; }
            }
            return reached == 0 ? "This screen doesn't let apps change its contrast, shadows or warmth." : problem;
        }

        // True when a game, sleep or a driver put back a plain curve, or a new screen appeared. Other apps' curves are left alone.
        public bool WasReset()
        {
            FindScreens();
            foreach (Screen s in screens)
            {
                if (!seen.Contains(s.Id)) return true;
                ushort[] want, now = Read(s.Name);
                if (now == null || !written.TryGetValue(s.Id, out want) || Look.Far(now, want) < 700) continue;
                if (Look.Far(now, original[s.Id]) < 700 || Look.Far(now, Look.Straight(768)) < 700) return true;
            }
            return false;
        }

        // The Magnification API wants 5x5 with the input channel as the row, so the shared matrix is transposed.
        public static float[] ColorMatrix(int saturation, int dim)
        {
            double[] s = Look.Saturation(saturation);
            float[] m = new float[25];
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++) m[row * 5 + col] = (float)(s[col * 3 + row] * Look.DimGain(dim));
            m[18] = 1; m[24] = 1;
            return m;
        }

        // Returns null on success, otherwise a message for the user.
        public string Apply(Profile p)
        {
            string problem = ApplyCurves(p);
            bool matrix = p.Saturation != 0 || p.Dim != 0;
            if (matrix && !magReady) magReady = MagInitialize();
            if (magReady)
            {
                if (!MagSetFullscreenColorEffect(ColorMatrix(p.Saturation, p.Dim)) && matrix) problem = problem ?? "Saturation and dimming are off because another app, such as Magnifier, is controlling screen color.";
            }
            else if (matrix) problem = problem ?? "Saturation and dimming aren't available on this system.";
            return problem;
        }

        public float[] ReadColorEffect()
        {
            float[] m = new float[25];
            return magReady && MagGetFullscreenColorEffect(m) ? m : null;
        }

        // Safe from any thread, for when the app is going down. Windows drops the color matrix by itself.
        public bool RestoreCurves()
        {
            bool all = true;
            foreach (Screen s in screens)
            {
                ushort[] r;
                if (original.TryGetValue(s.Id, out r)) all &= Write(s.Name, r);
            }
            written.Clear();
            return all;
        }

        public void Restore()
        {
            bool all = RestoreCurves();
            // The next start reads the screens afresh, so a new calibration in between is respected.
            try { if (all) File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (magReady) { MagSetFullscreenColorEffect(ColorMatrix(0, 0)); MagUninitialize(); magReady = false; }
        }
    }

    public static class WmiBrightness
    {
        public static int? Read()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                    foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch (ManagementException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        public static void Write(int level)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                    foreach (ManagementObject o in s.Get()) { o.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, (byte)level }); return; }
            }
            catch (ManagementException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
