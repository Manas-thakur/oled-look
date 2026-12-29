using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OledLook
{
    // One way of reaching the screens. Curves are red, green, then blue, 0..65535.
    abstract class DisplayBackend
    {
        readonly Dictionary<string, ushort[]> original = new(), written = new();
        readonly string crashFile;

        // Set crashFile when the system keeps our curve after a crash, so the next start still knows the original.
        protected DisplayBackend(string crashFile)
        {
            this.crashFile = crashFile;
            if (crashFile == null || !File.Exists(crashFile)) return;
            try
            {
                foreach (var kv in Json.Read<Dictionary<string, ushort[]>>(File.ReadAllText(crashFile)) ?? new())
                    if (Look.Usable(kv.Value)) original[kv.Key] = kv.Value;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Trouble.Log(e); }
        }

        public abstract string Name { get; }
        public virtual string Unsupported => null;
        public virtual bool CanSaturate => false;
        public abstract string NoSaturationReason { get; }
        public virtual bool CanFade => Unsupported == null;

        protected abstract List<string> Screens();
        protected abstract ushort[] Read(string screen);
        protected abstract bool Write(string screen, ushort[] ramp);
        protected virtual bool Saturate(int saturation) => true;

        // Returns null on success, otherwise a message for the user.
        public string Apply(Profile p)
        {
            if (Unsupported != null) return Unsupported;
            List<string> screens = Screens();
            if (screens.Count == 0) return "No screen that accepts color changes was found.";
            string problem = null;
            bool learned = false;
            foreach (string s in screens)
            {
                ushort[] now = Read(s);
                if (now == null) { problem = "Couldn't read a screen's color curve."; continue; }
                if (!original.TryGetValue(s, out ushort[] o) || o.Length != now.Length)
                {
                    original[s] = Look.Usable(now) ? now : Look.Straight(now.Length);
                    learned = true;
                }
            }
            if (learned && crashFile != null)
            {
                try { File.WriteAllText(crashFile, Json.Write(original)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log(e); }
            }
            foreach (string s in screens)
            {
                if (!original.ContainsKey(s)) continue;
                ushort[] ramp = Look.Ramp(p, original[s]);
                if (Write(s, ramp)) written[s] = ramp; else problem = "The system rejected this curve on one of your screens.";
            }
            if (CanSaturate && !Saturate(p.Saturation)) problem ??= "The system didn't accept the saturation change.";
            return problem;
        }

        // True when sleep, a display change or the system put back a plain curve. Other apps' curves are left alone.
        public bool WasReset()
        {
            if (Unsupported != null || written.Count == 0) return false;
            foreach (string s in Screens())
            {
                if (!written.TryGetValue(s, out ushort[] want)) return true;
                ushort[] now = Read(s);
                if (now == null || now.Length != want.Length || Look.Far(now, want) < 700) continue;
                if (Look.Far(now, original[s]) < 700 || Look.Far(now, Look.Straight(now.Length)) < 700) return true;
            }
            return false;
        }

        // Largest gap between what was asked for and what the screens report, or -1 if nothing can be read.
        public int Error()
        {
            int worst = -1;
            foreach (string s in Screens())
            {
                ushort[] now = Read(s);
                if (now != null && written.TryGetValue(s, out ushort[] want) && want.Length == now.Length) worst = Math.Max(worst, Look.Far(now, want));
            }
            return worst;
        }

        // Red output at about 10% input on the first screen, as the screen reports it.
        public int DarkTone()
        {
            ushort[] now = Screens().Select(Read).FirstOrDefault(r => r != null);
            return now == null ? -1 : now[(int)Math.Round((now.Length / 3 - 1) * 0.102)];
        }

        public void Restore()
        {
            if (Unsupported != null) return;
            foreach (string s in Screens()) if (original.TryGetValue(s, out ushort[] o)) Write(s, o);
            if (CanSaturate) Saturate(0);
            try { if (crashFile != null) File.Delete(crashFile); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        public static DisplayBackend Create(string dir)
        {
            string crash = Path.Combine(dir, "original-curves.json");
            if (OperatingSystem.IsMacOS()) return new MacDisplay();
            if (!OperatingSystem.IsLinux()) return new NoDisplay("This version is for macOS and Linux. Windows has its own app.");
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
            {
                if (MutterDisplay.Available()) return new MutterDisplay(crash);
                return new NoDisplay("Your desktop doesn't let apps change screen color on Wayland. Sign out, choose an X11 (Xorg) session, and OLED Look will work.");
            }
            X11Display x = X11Display.Open(crash);
            return x ?? (DisplayBackend)new NoDisplay("Couldn't connect to your screen.");
        }
    }

    class NoDisplay : DisplayBackend
    {
        readonly string why;
        public NoDisplay(string why) : base(null) { this.why = why; }
        public override string Name => "none";
        public override string Unsupported => why;
        public override string NoSaturationReason => "Not available here";
        protected override List<string> Screens() => new();
        protected override ushort[] Read(string screen) => null;
        protected override bool Write(string screen, ushort[] ramp) => false;
    }

    // macOS puts the original curve back by itself when the app ends, so no crash file is needed.
    class MacDisplay : DisplayBackend
    {
        const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        [DllImport(CG)] static extern int CGGetActiveDisplayList(uint max, [Out] uint[] displays, out uint count);
        [DllImport(CG)] static extern uint CGDisplayGammaTableCapacity(uint display);
        [DllImport(CG)] static extern int CGGetDisplayTransferByTable(uint d, uint capacity, [Out] float[] r, [Out] float[] g, [Out] float[] b, out uint count);
        [DllImport(CG)] static extern int CGSetDisplayTransferByTable(uint d, uint size, [In] float[] r, [In] float[] g, [In] float[] b);
        [DllImport(CG)] static extern int CGDisplayIsBuiltin(uint d);

        public MacDisplay() : base(null) { }
        public override string Name => "macOS CoreGraphics";
        public override string NoSaturationReason => "macOS doesn't let apps change saturation";

        static uint[] Active()
        {
            uint[] ids = new uint[16];
            return CGGetActiveDisplayList(16, ids, out uint n) == 0 ? ids.Take((int)n).ToArray() : Array.Empty<uint>();
        }

        public static uint? BuiltIn() => Active().Where(d => CGDisplayIsBuiltin(d) != 0).Select(d => (uint?)d).FirstOrDefault();

        protected override List<string> Screens() => Active().Where(d => CGDisplayGammaTableCapacity(d) > 1).Select(d => d.ToString()).ToList();

        protected override ushort[] Read(string screen)
        {
            uint d = uint.Parse(screen), cap = CGDisplayGammaTableCapacity(d);
            float[] r = new float[cap], g = new float[cap], b = new float[cap];
            if (CGGetDisplayTransferByTable(d, cap, r, g, b, out uint n) != 0 || n < 2) return null;
            return r.Take((int)n).Concat(g.Take((int)n)).Concat(b.Take((int)n)).Select(v => (ushort)Math.Round(Math.Clamp(v, 0f, 1f) * 65535)).ToArray();
        }

        protected override bool Write(string screen, ushort[] ramp)
        {
            int n = ramp.Length / 3;
            float[] Part(int c) => ramp.Skip(c * n).Take(n).Select(v => v / 65535f).ToArray();
            return CGSetDisplayTransferByTable(uint.Parse(screen), (uint)n, Part(0), Part(1), Part(2)) == 0;
        }
    }

    class X11Display : DisplayBackend
    {
        const string X = "libX11.so.6", RR = "libXrandr.so.2";
        [DllImport(X)] static extern IntPtr XOpenDisplay(string name);
        [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d);
        [DllImport(X)] static extern int XSync(IntPtr d, int discard);
        [DllImport(X)] static extern IntPtr XInternAtom(IntPtr d, string name, int onlyIfExists);
        [DllImport(X)] static extern int XFree(IntPtr p);
        [DllImport(RR)] static extern IntPtr XRRGetScreenResourcesCurrent(IntPtr d, IntPtr window);
        [DllImport(RR)] static extern void XRRFreeScreenResources(IntPtr r);
        [DllImport(RR)] static extern IntPtr XRRGetCrtcInfo(IntPtr d, IntPtr resources, IntPtr crtc);
        [DllImport(RR)] static extern void XRRFreeCrtcInfo(IntPtr i);
        [DllImport(RR)] static extern int XRRGetCrtcGammaSize(IntPtr d, IntPtr crtc);
        [DllImport(RR)] static extern IntPtr XRRGetCrtcGamma(IntPtr d, IntPtr crtc);
        [DllImport(RR)] static extern IntPtr XRRAllocGamma(int size);
        [DllImport(RR)] static extern void XRRSetCrtcGamma(IntPtr d, IntPtr crtc, IntPtr gamma);
        [DllImport(RR)] static extern void XRRFreeGamma(IntPtr gamma);
        [DllImport(RR)] static extern IntPtr XRRListOutputProperties(IntPtr d, IntPtr output, out int count);
        [DllImport(RR)] static extern void XRRChangeOutputProperty(IntPtr d, IntPtr output, IntPtr property, IntPtr type, int format, int mode, [In] IntPtr[] data, int count);

        readonly IntPtr display, root, ctm;
        bool ctmOn;

        X11Display(IntPtr display, string crashFile) : base(crashFile)
        {
            this.display = display;
            root = XDefaultRootWindow(display);
            ctm = XInternAtom(display, "CTM", 1);
        }

        public static X11Display Open(string crashFile)
        {
            try
            {
                IntPtr d = XOpenDisplay(null);
                return d == IntPtr.Zero ? null : new X11Display(d, crashFile);
            }
            catch (DllNotFoundException) { return null; }
        }

        public override string Name => "X11";
        public override bool CanSaturate => ctm != IntPtr.Zero && CtmOutputs().Count > 0;
        public override string NoSaturationReason => "Your graphics driver doesn't offer this";

        // Lists sit in XRRScreenResources as a count followed by a pointer to 64-bit ids.
        List<IntPtr> Ids(int countOffset)
        {
            List<IntPtr> ids = new();
            IntPtr r = XRRGetScreenResourcesCurrent(display, root);
            if (r == IntPtr.Zero) return ids;
            int n = Marshal.ReadInt32(r, countOffset);
            IntPtr list = Marshal.ReadIntPtr(r, countOffset + 8);
            for (int i = 0; i < n; i++) ids.Add(Marshal.ReadIntPtr(list, i * 8));
            XRRFreeScreenResources(r);
            return ids;
        }

        protected override List<string> Screens()
        {
            List<string> on = new();
            IntPtr r = XRRGetScreenResourcesCurrent(display, root);
            if (r == IntPtr.Zero) return on;
            int n = Marshal.ReadInt32(r, 16);
            IntPtr list = Marshal.ReadIntPtr(r, 24);
            for (int i = 0; i < n; i++)
            {
                IntPtr crtc = Marshal.ReadIntPtr(list, i * 8), info = XRRGetCrtcInfo(display, r, crtc);
                if (info == IntPtr.Zero) continue;
                bool active = Marshal.ReadIntPtr(info, 24) != IntPtr.Zero;   // mode
                XRRFreeCrtcInfo(info);
                if (active && XRRGetCrtcGammaSize(display, crtc) > 1) on.Add(crtc.ToString());
            }
            XRRFreeScreenResources(r);
            return on;
        }

        // XRRCrtcGamma: int size, then three pointers.
        protected override ushort[] Read(string screen)
        {
            IntPtr g = XRRGetCrtcGamma(display, new IntPtr(long.Parse(screen)));
            if (g == IntPtr.Zero) return null;
            int n = Marshal.ReadInt32(g);
            short[] raw = new short[n * 3];
            for (int c = 0; c < 3; c++) Marshal.Copy(Marshal.ReadIntPtr(g, 8 + c * 8), raw, c * n, n);
            XRRFreeGamma(g);
            return n < 2 ? null : raw.Select(v => (ushort)v).ToArray();
        }

        protected override bool Write(string screen, ushort[] ramp)
        {
            int n = ramp.Length / 3;
            IntPtr crtc = new(long.Parse(screen));
            if (XRRGetCrtcGammaSize(display, crtc) != n) return false;
            IntPtr g = XRRAllocGamma(n);
            if (g == IntPtr.Zero) return false;
            short[] raw = ramp.Select(v => (short)v).ToArray();
            for (int c = 0; c < 3; c++) Marshal.Copy(raw, c * n, Marshal.ReadIntPtr(g, 8 + c * 8), n);
            XRRSetCrtcGamma(display, crtc, g);
            XRRFreeGamma(g);
            XSync(display, 0);
            return true;
        }

        List<IntPtr> CtmOutputs() => Ids(32).Where(o =>
        {
            IntPtr p = XRRListOutputProperties(display, o, out int n);
            bool has = false;
            for (int i = 0; i < n; i++) has |= Marshal.ReadIntPtr(p, i * 8) == ctm;
            if (p != IntPtr.Zero) XFree(p);
            return has;
        }).ToList();

        protected override bool Saturate(int saturation)
        {
            if (saturation == 0 && !ctmOn) return true;
            IntPtr[] data = Ctm(Look.Saturation(saturation));
            foreach (IntPtr o in CtmOutputs()) XRRChangeOutputProperty(display, o, ctm, new IntPtr(19), 32, 0, data, data.Length);   // 19 = INTEGER, 0 = replace
            XSync(display, 0);
            ctmOn = saturation != 0;
            return true;
        }

        // The kernel's color matrix: sign bit plus 31.32 fixed point, sent as low then high 32-bit words.
        public static IntPtr[] Ctm(double[] m)
        {
            IntPtr[] words = new IntPtr[m.Length * 2];
            for (int i = 0; i < m.Length; i++)
            {
                ulong v = (ulong)Math.Round(Math.Abs(m[i]) * 4294967296.0) | (m[i] < 0 ? 1UL << 63 : 0);
                words[i * 2] = new IntPtr((long)(v & 0xFFFFFFFF));
                words[i * 2 + 1] = new IntPtr((long)(v >> 32));
            }
            return words;
        }
    }

    // GNOME on Wayland, through its display settings service.
    class MutterDisplay : DisplayBackend
    {
        const string Service = "org.gnome.Mutter.DisplayConfig", ObjectPath = "/org/gnome/Mutter/DisplayConfig";

        public MutterDisplay(string crashFile) : base(crashFile) { }
        public override string Name => "GNOME Wayland";
        public override bool CanFade => false;   // each change starts a program, which is too slow to do 60 times a second
        public override string NoSaturationReason => "GNOME doesn't let apps change saturation";

        static JsonElement? Call(params string[] args)
        {
            string text = Shell.Run("busctl", new[] { "--user", "--json=short", "call", Service, ObjectPath, Service }.Concat(args));
            if (text == null) return null;
            if (text.Trim().Length == 0) return default(JsonElement);
            try
            {
                using JsonDocument doc = JsonDocument.Parse(text);
                return doc.RootElement.TryGetProperty("data", out JsonElement d) ? d.Clone() : default(JsonElement);
            }
            catch (JsonException) { return null; }
        }

        // The serial changes whenever screens do, so it is read fresh for each call.
        static (string serial, List<string> screens) Resources()
        {
            JsonElement? r = Call("GetResources");
            if (r == null || r.Value.ValueKind != JsonValueKind.Array) return (null, new());
            List<string> on = r.Value[1].EnumerateArray().Where(c => c[6].GetInt32() >= 0).Select(c => c[0].GetUInt32().ToString()).ToList();
            return (r.Value[0].GetUInt32().ToString(), on);
        }

        static ushort[] ReadCurve(string serial, string screen)
        {
            JsonElement? r = Call("GetCrtcGamma", "uu", serial, screen);
            if (r == null || r.Value.ValueKind != JsonValueKind.Array) return null;
            ushort[] all = r.Value.EnumerateArray().SelectMany(c => c.EnumerateArray()).Select(v => v.GetUInt16()).ToArray();
            return all.Length < 6 ? null : all;
        }

        public static bool Available()
        {
            var (serial, screens) = Resources();
            return serial != null && screens.Any(s => ReadCurve(serial, s) != null);
        }

        protected override List<string> Screens() => Resources().screens;
        protected override ushort[] Read(string screen) => ReadCurve(Resources().serial, screen);

        protected override bool Write(string screen, ushort[] ramp)
        {
            string serial = Resources().serial;
            if (serial == null) return false;
            int n = ramp.Length / 3;
            List<string> args = new() { "SetCrtcGamma", "uuaqaqaq", serial, screen };
            for (int c = 0; c < 3; c++) { args.Add(n.ToString()); args.AddRange(ramp.Skip(c * n).Take(n).Select(v => v.ToString())); }
            return Call(args.ToArray()) != null;
        }
    }

    static class Shell
    {
        // Returns what the program printed, or null if it failed or isn't installed.
        public static string Run(string program, IEnumerable<string> args, int timeout = 3000)
        {
            ProcessStartInfo info = new(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string a in args) info.ArgumentList.Add(a);
            try
            {
                using Process p = Process.Start(info);
                var output = p.StandardOutput.ReadToEndAsync();
                var errors = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeout)) { p.Kill(); return null; }
                p.WaitForExit();
                return p.ExitCode == 0 ? output.Result : null;
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (InvalidOperationException) { return null; }   // it ended while being stopped
        }
    }
}
