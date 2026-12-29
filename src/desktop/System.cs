using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;

namespace OledLook
{
    static class ScreenBrightness
    {
        const string DS = "/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices";
        [DllImport(DS)] static extern int DisplayServicesGetBrightness(uint display, out float level);
        [DllImport(DS)] static extern int DisplayServicesSetBrightness(uint display, float level);

        static string Backlight()
        {
            const string root = "/sys/class/backlight";
            return Directory.Exists(root) ? Directory.GetDirectories(root).OrderBy(d => d).FirstOrDefault() : null;
        }

        static int Number(string file) => int.Parse(File.ReadAllText(file).Trim());

        // Null when this computer has no built-in screen whose brightness can be set.
        public static int? Read()
        {
            try
            {
                if (OperatingSystem.IsMacOS())
                {
                    uint? d = MacDisplay.BuiltIn();
                    return d.HasValue && DisplayServicesGetBrightness(d.Value, out float v) == 0 ? (int)Math.Round(v * 100) : null;
                }
                string b = Backlight();
                return b == null ? null : (int)Math.Round(100.0 * Number(b + "/brightness") / Number(b + "/max_brightness"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or DllNotFoundException or EntryPointNotFoundException) { return null; }
        }

        public static void Write(int percent)
        {
            try
            {
                if (OperatingSystem.IsMacOS())
                {
                    uint? d = MacDisplay.BuiltIn();
                    if (d.HasValue) DisplayServicesSetBrightness(d.Value, percent / 100f);
                    return;
                }
                string b = Backlight();
                if (b == null) return;
                // logind lets the signed-in user do this without root.
                int raw = (int)Math.Round(Number(b + "/max_brightness") * percent / 100.0);
                Shell.Run("busctl", new[] { "call", "org.freedesktop.login1", "/org/freedesktop/login1/session/auto",
                    "org.freedesktop.login1.Session", "SetBrightness", "ssu", "backlight", Path.GetFileName(b), raw.ToString() });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or DllNotFoundException or EntryPointNotFoundException) { }
        }
    }

    static class LoginItem
    {
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static string LinuxConfig => Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } x ? x : Path.Combine(Home, ".config");
        static string FilePath => OperatingSystem.IsMacOS()
            ? Path.Combine(Home, "Library/LaunchAgents/io.github.manas-thakur.oled-look.plist")
            : Path.Combine(LinuxConfig, "autostart/oled-look.desktop");

        static string Content()
        {
            string exe = Environment.ProcessPath;
            if (OperatingSystem.IsMacOS())
                return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n"
                    + "<plist version=\"1.0\"><dict>\n<key>Label</key><string>io.github.manas-thakur.oled-look</string>\n<key>ProgramArguments</key><array><string>"
                    + SecurityElement.Escape(exe) + "</string><string>--tray</string></array>\n<key>RunAtLoad</key><true/>\n</dict></plist>\n";
            string quoted = exe.Replace("\\", "\\\\\\\\").Replace("\"", "\\\\\"").Replace("`", "\\\\`").Replace("$", "\\\\$").Replace("%", "%%");
            return "[Desktop Entry]\nType=Application\nName=OLED Look\nExec=\"" + quoted + "\" --tray\nIcon=oled-look\n";
        }

        public static bool Enabled
        {
            get
            {
                try { return File.Exists(FilePath) && File.ReadAllText(FilePath) == Content(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            }
        }

        // Returns null on success, otherwise a message for the user.
        public static string Set(bool on)
        {
            string exe = Environment.ProcessPath ?? "";
            if (on && OperatingSystem.IsMacOS() && (exe.StartsWith("/Volumes/") || exe.Contains("/AppTranslocation/")))
                return "Move OLED Look to your Applications folder first, then turn this on.";
            try
            {
                if (!on) { File.Delete(FilePath); return null; }
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, Content());
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "Couldn't change this: " + e.Message; }
        }
    }

    // Ctrl + Alt + Shift + 0..9 (Control + Option + Shift on a Mac).
    static class HotKeys
    {
        const string CB = "/System/Library/Frameworks/Carbon.framework/Carbon", X = "libX11.so.6";

        [StructLayout(LayoutKind.Sequential)] struct EventType { public uint Class, Kind; }
        [StructLayout(LayoutKind.Sequential)] struct HotKeyId { public uint Signature, Id; }
        delegate int EventHandler(IntPtr next, IntPtr ev, IntPtr data);
        [DllImport(CB)] static extern IntPtr GetApplicationEventTarget();
        [DllImport(CB)] static extern int InstallEventHandler(IntPtr target, EventHandler h, nuint count, [In] EventType[] types, IntPtr data, out IntPtr handler);
        [DllImport(CB)] static extern int RegisterEventHotKey(uint key, uint modifiers, HotKeyId id, IntPtr target, uint options, out IntPtr hotKey);
        [DllImport(CB)] static extern int GetEventParameter(IntPtr ev, uint name, uint type, IntPtr actualType, nuint size, IntPtr actualSize, out HotKeyId id);

        [DllImport(X)] static extern IntPtr XOpenDisplay(string name);
        [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d);
        [DllImport(X)] static extern byte XKeysymToKeycode(IntPtr d, IntPtr keysym);
        [DllImport(X)] static extern int XGrabKey(IntPtr d, int keycode, uint modifiers, IntPtr window, int ownerEvents, int pointerMode, int keyboardMode);
        [DllImport(X)] static extern int XNextEvent(IntPtr d, [Out] long[] ev);

        [DllImport(CB)] static extern int UnregisterEventHotKey(IntPtr hotKey);
        [DllImport(X)] static extern int XPending(IntPtr d);
        [DllImport(X)] static extern int XConnectionNumber(IntPtr d);
        [DllImport(X)] static extern int XCloseDisplay(IntPtr d);
        [StructLayout(LayoutKind.Sequential)] struct PollFd { public int Fd; public short Events, Got; }
        [DllImport("libc")] static extern int poll(ref PollFd fds, nuint count, int timeout);

        static EventHandler keepAlive;
        static Action<int> pressed;
        static readonly List<IntPtr> macKeys = new();
        static CancellationTokenSource x11;

        public static void Start(Action<int> onPressed)
        {
            pressed = onPressed;
            if (OperatingSystem.IsMacOS()) StartMac(); else StartX11();
        }

        // Gives the keys back to other apps.
        public static void Stop()
        {
            foreach (IntPtr k in macKeys) UnregisterEventHotKey(k);
            macKeys.Clear();
            x11?.Cancel();
            x11 = null;
        }

        static void StartMac()
        {
            IntPtr target = GetApplicationEventTarget();
            if (keepAlive == null)
            {
                keepAlive = (next, ev, data) =>
                {
                    if (GetEventParameter(ev, 0x2D2D2D2D, 0x686B6964, IntPtr.Zero, 8, IntPtr.Zero, out HotKeyId id) == 0) pressed((int)id.Id);
                    return 0;
                };
                InstallEventHandler(target, keepAlive, 1, new[] { new EventType { Class = 0x6B657962, Kind = 5 } }, IntPtr.Zero, out _);
            }
            uint[] keys = { 29, 18, 19, 20, 21, 23, 22, 26, 28, 25 };   // positions of 0..9 on a Mac keyboard
            for (uint i = 0; i < 10; i++)
                if (RegisterEventHotKey(keys[i], 0x200 | 0x800 | 0x1000, new HotKeyId { Signature = 0x4F4C4544, Id = i }, target, 0, out IntPtr k) == 0) macKeys.Add(k);
        }

        static void StartX11()
        {
            x11 = new CancellationTokenSource();
            CancellationToken stop = x11.Token;
            Thread t = new(() =>
            {
                IntPtr d = XOpenDisplay(null);
                if (d == IntPtr.Zero) return;
                Dictionary<int, int> digit = new();
                for (int i = 0; i < 10; i++)
                {
                    int code = XKeysymToKeycode(d, new IntPtr('0' + i));
                    if (code == 0) continue;
                    digit[code] = i;
                    foreach (uint locks in new uint[] { 0, 2, 16, 18 })   // Caps Lock and Num Lock count as modifiers
                        XGrabKey(d, code, 1 | 4 | 8 | locks, XDefaultRootWindow(d), 0, 1, 1);
                }
                long[] ev = new long[24];
                PollFd fd = new() { Fd = XConnectionNumber(d), Events = 1 };
                while (!stop.IsCancellationRequested)
                {
                    if (XPending(d) == 0) { poll(ref fd, 1, 500); continue; }
                    XNextEvent(d, ev);
                    int type = (int)ev[0], code = (int)(ev[10] >> 32);   // XKeyEvent.keycode is at byte 84
                    if (type == 2 && digit.TryGetValue(code, out int n)) pressed(n);
                }
                XCloseDisplay(d);   // also releases the keys
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    // The app in front, and the apps with a window open. Works on macOS and X11.
    static class FrontApp
    {
        const string ObjC = "/usr/lib/libobjc.A.dylib", X = "libX11.so.6";
        [DllImport(ObjC)] static extern IntPtr objc_getClass(string name);
        [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr o, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr SendIndex(IntPtr o, IntPtr selector, nuint index);

        [DllImport(X)] static extern IntPtr XOpenDisplay(string name);
        [DllImport(X)] static extern IntPtr XDefaultRootWindow(IntPtr d);
        [DllImport(X)] static extern IntPtr XInternAtom(IntPtr d, string name, int onlyIfExists);
        [DllImport(X)] static extern int XFree(IntPtr p);
        [DllImport(X)] static extern int XGetWindowProperty(IntPtr d, IntPtr window, IntPtr property, nint offset, nint length, int delete, IntPtr type,
            out IntPtr actualType, out int format, out nuint count, out nuint left, out IntPtr data);

        static IntPtr display;

        // Null when nothing is known or this app is in front. Empty when no window is.
        public static string Name()
        {
            if (OperatingSystem.IsMacOS()) return MacName(Call(Workspace(), "frontmostApplication"));
            if (!Connect()) return null;
            IntPtr w = Longs(XDefaultRootWindow(display), "_NET_ACTIVE_WINDOW").FirstOrDefault();
            return w == IntPtr.Zero ? "" : X11Name(w);
        }

        public static List<string> Open()
        {
            IEnumerable<string> names;
            if (OperatingSystem.IsMacOS())
            {
                IntPtr all = Call(Workspace(), "runningApplications");
                names = Enumerable.Range(0, (int)Call(all, "count")).Select(i => SendIndex(all, sel_registerName("objectAtIndex:"), (nuint)i))
                    .Where(a => Call(a, "activationPolicy") == IntPtr.Zero).Select(MacName).ToList();   // 0 is an ordinary app with a Dock icon
            }
            else names = Connect() ? Longs(XDefaultRootWindow(display), "_NET_CLIENT_LIST").Select(X11Name).ToList() : new List<string>();
            return names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static IntPtr Call(IntPtr o, string method) => o == IntPtr.Zero ? IntPtr.Zero : Send(o, sel_registerName(method));
        static IntPtr Workspace() => Call(objc_getClass("NSWorkspace"), "sharedWorkspace");

        static string MacName(IntPtr a) =>
            a == IntPtr.Zero || (int)Call(a, "processIdentifier") == Environment.ProcessId ? null : Marshal.PtrToStringUTF8(Call(Call(a, "localizedName"), "UTF8String"));

        static bool Connect()
        {
            if (display == IntPtr.Zero) display = XOpenDisplay(null);
            return display != IntPtr.Zero;
        }

        static string X11Name(IntPtr window)
        {
            if (Longs(window, "_NET_WM_PID").FirstOrDefault() == Environment.ProcessId) return null;
            byte[] both = Property(window, "WM_CLASS", 8);   // instance, zero, class, zero
            return System.Text.Encoding.UTF8.GetString(both).Split('\0').Skip(1).FirstOrDefault() ?? "";
        }

        static IntPtr[] Longs(IntPtr window, string property)
        {
            byte[] raw = Property(window, property, 32);
            return Enumerable.Range(0, raw.Length / 8).Select(i => (IntPtr)BitConverter.ToInt64(raw, i * 8)).ToArray();
        }

        // X hands back 32-bit values as 64-bit ones.
        static byte[] Property(IntPtr window, string property, int wanted)
        {
            if (XGetWindowProperty(display, window, XInternAtom(display, property, 0), 0, 1024, 0, IntPtr.Zero, out _, out int format, out nuint count, out _, out IntPtr data) != 0 || data == IntPtr.Zero)
                return Array.Empty<byte>();
            byte[] raw = new byte[format == wanted ? (int)count * (format == 32 ? 8 : 1) : 0];
            Marshal.Copy(data, raw, 0, raw.Length);
            XFree(data);
            return raw;
        }
    }
}
