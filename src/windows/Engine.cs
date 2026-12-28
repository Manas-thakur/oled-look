using System;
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

        // Windows refuses curves that go below half brightness, so dimming is done in the color matrix instead.
        public ushort[] BuildRamp(Profile p)
        {
            Profile undimmed = p.Clone();
            undimmed.Dim = 0;
            return Look.Ramp(undimmed, baseline);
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
            string problem = null;
            if (!WriteRamp(BuildRamp(p))) problem = "Windows rejected this curve. Try less contrast, shadow depth or warmth.";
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

        public void Restore()
        {
            WriteRamp(baseline);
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
