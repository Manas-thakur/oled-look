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

        public static bool Enabled => File.Exists(FilePath) && File.ReadAllText(FilePath) == Content();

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

        static EventHandler keepAlive;

        public static void Start(Action<int> pressed)
        {
            if (OperatingSystem.IsMacOS()) StartMac(pressed); else StartX11(pressed);
        }

        static void StartMac(Action<int> pressed)
        {
            keepAlive = (next, ev, data) =>
            {
                if (GetEventParameter(ev, 0x2D2D2D2D, 0x686B6964, IntPtr.Zero, 8, IntPtr.Zero, out HotKeyId id) == 0) pressed((int)id.Id);
                return 0;
            };
            IntPtr target = GetApplicationEventTarget();
            InstallEventHandler(target, keepAlive, 1, new[] { new EventType { Class = 0x6B657962, Kind = 5 } }, IntPtr.Zero, out _);
            uint[] keys = { 29, 18, 19, 20, 21, 23, 22, 26, 28, 25 };   // positions of 0..9 on a Mac keyboard
            for (uint i = 0; i < 10; i++)
                RegisterEventHotKey(keys[i], 0x200 | 0x800 | 0x1000, new HotKeyId { Signature = 0x4F4C4544, Id = i }, target, 0, out _);
        }

        static void StartX11(Action<int> pressed)
        {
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
                while (true)
                {
                    XNextEvent(d, ev);
                    int type = (int)ev[0], code = (int)(ev[10] >> 32);   // XKeyEvent.keycode is at byte 84
                    if (type == 2 && digit.TryGetValue(code, out int n)) pressed(n);
                }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
