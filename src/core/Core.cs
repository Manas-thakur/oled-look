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
        public int Dim { get; set; }           // 0..100, darker than the lowest brightness
        public bool SetBrightness { get; set; }
        public int Brightness { get; set; }    // 5..100
        public bool Locked { get; set; }       // the untouched display

        public Profile() { Name = ""; Brightness = 50; }

        public Profile Clone() { return (Profile)MemberwiseClone(); }

        public void CopyLookFrom(Profile p)
        {
            Contrast = p.Contrast; Depth = p.Depth; Saturation = p.Saturation; Warmth = p.Warmth; Dim = p.Dim;
            SetBrightness = p.SetBrightness; Brightness = p.Brightness;
        }

        public bool SameLook(Profile p)
        {
            return Contrast == p.Contrast && Depth == p.Depth && Saturation == p.Saturation && Warmth == p.Warmth && Dim == p.Dim
                && SetBrightness == p.SetBrightness && Brightness == p.Brightness;
        }

        // The two or so things that most define this look, for lists.
        public string Summary()
        {
            List<string> s = new List<string>();
            if (Contrast >= 10) s.Add(Contrast >= 60 ? "Strong contrast" : "More contrast");
            if (Depth <= -10) s.Add("Lifted shadows"); else if (Depth >= 25) s.Add("Deep shadows");
            if (Warmth >= 10) s.Add("Warm");
            if (Dim >= 10) s.Add("Dimmed");
            if (Saturation >= 10) s.Add("Vivid"); else if (Saturation <= -10) s.Add(Saturation <= -90 ? "Black and white" : "Soft color");
            if (s.Count == 0) return "Close to original";
            string text = s[0];
            if (s.Count > 1) text += ", " + char.ToLowerInvariant(s[1][0]) + s[1].Substring(1);
            return text;
        }

        public void Clamp()
        {
            Contrast = Limit(Contrast, 0, 100); Depth = Limit(Depth, -50, 100);
            Saturation = Limit(Saturation, -100, 100); Warmth = Limit(Warmth, 0, 100); Dim = Limit(Dim, 0, 100);
            Brightness = Limit(Brightness, 5, 100);
        }

        static int Limit(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }
    }

    public class ScheduleEntry
    {
        public string Time { get; set; }       // HH:mm
        public string Profile { get; set; }

        public TimeSpan? At()
        {
            TimeSpan t;
            return TimeSpan.TryParseExact(Time ?? "", "hh\\:mm", System.Globalization.CultureInfo.InvariantCulture, out t) ? t : (TimeSpan?)null;
        }
    }

    public class AppRule
    {
        public string App { get; set; }
        public string Profile { get; set; }
    }

    // Profiles[0] is always the untouched display. It is never listed; turning the app off shows it.
    public class Settings
    {
        public List<Profile> Profiles { get; set; }
        public string Active { get; set; }
        public bool TrayTipShown { get; set; }
        public bool Off { get; set; }
        public bool Fade { get; set; }
        public bool Shortcuts { get; set; }
        public bool AutoUpdate { get; set; }
        public bool ScheduleOn { get; set; }
        public List<ScheduleEntry> Schedule { get; set; }
        public bool AppsOn { get; set; }
        public List<AppRule> Apps { get; set; }

        public Settings()
        {
            Profiles = new List<Profile>();
            Schedule = new List<ScheduleEntry>();
            Apps = new List<AppRule>();
            Fade = true;
            Shortcuts = true;
            AutoUpdate = true;
        }

        public Profile Original { get { return Profiles[0]; } }
        public Profile Current { get { return Find(Active); } }

        public void Rename(Profile p, string name)
        {
            foreach (ScheduleEntry e in Schedule) if (Same(e.Profile, p.Name)) e.Profile = name;
            foreach (AppRule r in Apps) if (Same(r.Profile, p.Name)) r.Profile = name;
            if (Same(Active, p.Name)) Active = name;
            p.Name = name;
        }

        // Up is -1, down is 1. The untouched display stays first.
        public bool Move(Profile p, int by)
        {
            int from = Profiles.IndexOf(p), to = from + by;
            if (from < 1 || to < 1 || to >= Profiles.Count) return false;
            Profiles.RemoveAt(from);
            Profiles.Insert(to, p);
            return true;
        }

        public ScheduleEntry CurrentSlot(DateTime now)
        {
            if (!ScheduleOn) return null;
            List<ScheduleEntry> day = Schedule.Where(e => e.At().HasValue && Find(e.Profile) != null).OrderBy(e => e.At().Value).ToList();
            return day.LastOrDefault(e => e.At().Value <= now.TimeOfDay) ?? day.LastOrDefault();   // before the first time, last night's still counts
        }

        public AppRule RuleFor(string app)
        {
            return AppsOn ? Apps.FirstOrDefault(r => Same(r.App, app) && Find(r.Profile) != null) : null;
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        public Profile Find(string name)
        {
            return Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public const int NameLength = 40;   // the name box has the same limit

        public string UniqueName(string wanted)
        {
            string n = Cut(wanted, NameLength);
            for (int i = 2; Find(n) != null; i++) n = Cut(wanted, NameLength - 1 - i.ToString().Length) + " " + i;
            return n;
        }

        public static string Cut(string s, int length)
        {
            if (s.Length <= length) return s;
            if (char.IsHighSurrogate(s[length - 1])) length--;   // never half an emoji
            return s.Substring(0, length).Trim();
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
            Schedule = (Schedule ?? new List<ScheduleEntry>()).Where(e => e != null).ToList();
            Apps = (Apps ?? new List<AppRule>()).Where(a => a != null).ToList();
            Profiles = (Profiles ?? new List<Profile>()).Where(p => p != null && !p.Locked && !string.IsNullOrWhiteSpace(p.Name)).ToList();
            foreach (Profile p in Profiles)
            {
                p.Name = p.Name.Trim();
                if (p.Name.Length > NameLength) Rename(p, UniqueName(p.Name));
                if (clean.Any(c => string.Equals(c.Name, p.Name, StringComparison.OrdinalIgnoreCase))) continue;
                p.Clamp();
                clean.Add(p);
            }
            if (clean.Count == 1) clean.Add(Defaults().Profiles[1]);
            Profiles = clean;
            Profile active = Active == null ? null : Find(Active);
            if (active == null || active.Locked) { Active = Profiles[1].Name; Off = true; }
            Schedule = Schedule.Where(e => e.At().HasValue && Find(e.Profile ?? "") != null).ToList();
            Apps = Apps.Where(a => !string.IsNullOrWhiteSpace(a.App) && Find(a.Profile ?? "") != null).ToList();
        }
    }

    // Decides when the schedule or the app in front should switch profiles.
    // A profile the user picks stays until the next change, and leaving an app goes back to what was on before it.
    public class AutoPilot
    {
        string lastSlot, lastRule, home;

        // For turning the app off and on. The way back from an app is kept, because that app may still be in front.
        public void Reset() { lastSlot = lastRule = null; }

        // Returns the profile to switch to, or null to leave things alone.
        public Profile Step(Settings s, DateTime now, string app)
        {
            ScheduleEntry slot = s.CurrentSlot(now);
            string slotKey = slot == null ? null : slot.Time + "|" + slot.Profile;
            bool slotChanged = slotKey != lastSlot && slot != null;
            lastSlot = slotKey;
            AppRule rule = s.RuleFor(app);
            string ruleKey = rule == null ? null : rule.App + "|" + rule.Profile, result = null;
            if (ruleKey != lastRule || (rule == null && home != null))
            {
                if (rule != null && home == null) home = s.Active;
                result = rule != null ? rule.Profile : home;
                if (rule == null) home = null;
                lastRule = ruleKey;
            }
            if (slotChanged) { if (rule != null) home = slot.Profile; else result = slot.Profile; }
            Profile p = result == null ? null : s.Find(result);
            return p == null || p == s.Current ? null : p;
        }
    }

    // Profiles as a file people can back up or send to each other.
    public class ProfileFile
    {
        public string App { get; set; }
        public List<Profile> Profiles { get; set; }

        public static string Write(IEnumerable<Profile> profiles)
        {
            return Json.Write(new ProfileFile { App = "OLED Look", Profiles = profiles.Where(p => !p.Locked).ToList() });
        }

        // Adds the file's profiles under free names. Returns what was added; empty if the file has none.
        public static List<Profile> AddTo(Settings s, string text)
        {
            List<Profile> added = new List<Profile>();
            ProfileFile f = null;
            try { f = Json.Read<ProfileFile>(text); }
            catch (Exception) { }   // each serializer throws its own types; all mean this isn't a profile file
            if (f == null || f.Profiles == null) return added;
            foreach (Profile p in f.Profiles)
            {
                if (p == null || p.Locked || string.IsNullOrWhiteSpace(p.Name)) continue;
                p.Name = s.UniqueName(p.Name.Trim());
                p.Clamp();
                s.Profiles.Add(p);
                added.Add(p);
            }
            return added;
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

    // Keeps a short record of unexpected errors next to the profiles. It never leaves the computer.
    public static class Trouble
    {
        static readonly object gate = new object();
        static readonly Queue<DateTime> recent = new Queue<DateTime>();
        public static string Dir;

        // True while the app can sensibly carry on, false when errors come so fast that it can't.
        public static bool Log(Exception e)
        {
            lock (gate)
            {
                DateTime now = DateTime.UtcNow;
                recent.Enqueue(now);
                while (now - recent.Peek() > TimeSpan.FromSeconds(10)) recent.Dequeue();
                bool calm = recent.Count <= 5;
                if (Dir == null || !calm) return calm;
                try
                {
                    string file = Path.Combine(Dir, "errors.log");
                    if (File.Exists(file) && new FileInfo(file).Length > 200000) File.Delete(file);
                    File.AppendAllText(file, now.ToString("u") + " " + typeof(Trouble).Assembly.GetName().Version + "\r\n" + e + "\r\n\r\n");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return calm;
            }
        }
    }

    public class Store
    {
        readonly string file, spare;
        bool unread;

        public string Problem { get; private set; }   // something the user should know about loading

        public Store(string dir) { Directory.CreateDirectory(dir); file = Path.Combine(dir, "profiles.json"); spare = file + ".bak"; }

        public Settings Load()
        {
            string text = null;
            try { Patiently(delegate { text = File.Exists(file) ? File.ReadAllText(file) : null; }); }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                unread = true;   // saving now would replace profiles that are fine
                Problem = "Your profiles couldn't be opened, so nothing will be saved this time. Restart OLED Look to try again.";
                return Settings.Defaults();
            }
            if (text == null) return Settings.Defaults();
            Settings s = Parse(text);
            if (s != null) return s;
            try
            {
                File.Copy(file, file + ".damaged", true);
                if (File.Exists(spare)) s = Parse(File.ReadAllText(spare));
                if (s != null) File.Copy(spare, file, true);   // so the next save doesn't push the damaged file into the spare
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Problem = s != null ? "Your profiles file was damaged, so OLED Look went back to the last good copy." : "Your profiles file was damaged, so these are the starting profiles. The damaged file is kept next to it.";
            return s ?? Settings.Defaults();
        }

        static Settings Parse(string text)
        {
            Settings s = null;
            try { s = Json.Read<Settings>(text); }
            catch (Exception) { }   // each serializer throws its own types; all mean the file is damaged
            if (s != null) s.Repair();
            return s;
        }

        public void Save(Settings s)
        {
            if (unread) return;
            string text = Json.Write(s), tmp = file + ".tmp";
            Patiently(delegate
            {
                // Written through to the disk first, so a power cut leaves either the old file or the new one.
                using (FileStream f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                {
                    byte[] b = new System.Text.UTF8Encoding(false).GetBytes(text);
                    f.Write(b, 0, b.Length);
                    f.Flush(true);
                }
                if (File.Exists(file)) File.Replace(tmp, file, spare); else File.Move(tmp, file);
            });
        }

        // Backup and antivirus programs can hold a file for a moment.
        static void Patiently(Action act)
        {
            for (int left = 5; ; left--)
            {
                try { act(); return; }
                catch (IOException) { if (left == 0) throw; }
                catch (UnauthorizedAccessException) { if (left == 0) throw; }
                Thread.Sleep(60);
            }
        }
    }

    public static class Look
    {
        // Tone curve for one channel (0 red, 1 green, 2 blue), input and output 0..1.
        public static double Curve(Profile p, int channel, double v)
        {
            double strength = p.Contrast / 100.0 * 0.8;
            double w = p.Warmth / 100.0;
            double gain = (channel == 0 ? 1 : channel == 1 ? 1 - 0.18 * w : 1 - 0.45 * w) * DimGain(p.Dim);
            double x = Math.Pow(v, 1 + p.Depth / 200.0);
            return ((1 - strength) * x + strength * x * x * (3 - 2 * x)) * gain;
        }

        // A plain, unadjusted curve, and the largest gap between two curves.
        public static ushort[] Straight(int length)
        {
            int n = length / 3;
            return Enumerable.Range(0, length).Select(i => (ushort)((long)(i % n) * 65535 / (n - 1))).ToArray();
        }

        public static int Far(ushort[] a, ushort[] b)
        {
            if (a.Length != b.Length) return int.MaxValue;
            int m = 0;
            for (int i = 0; i < a.Length; i++) m = Math.Max(m, Math.Abs(a[i] - b[i]));
            return m;
        }

        // Some drivers report an empty curve. Building on that would turn the screen black.
        public static bool Usable(ushort[] r)
        {
            return r != null && r.Length >= 6 && r.Length % 3 == 0 && r.Max() >= 1000;
        }

        public static double DimGain(int dim) { return 1 - dim / 100.0 * 0.7; }

        // A look part of the way from one to another, for fades. Brightness follows the target straight away.
        public static Profile Blend(Profile a, Profile b, double t)
        {
            Profile p = b.Clone();
            p.Contrast = Mix(a.Contrast, b.Contrast, t); p.Depth = Mix(a.Depth, b.Depth, t); p.Saturation = Mix(a.Saturation, b.Saturation, t);
            p.Warmth = Mix(a.Warmth, b.Warmth, t); p.Dim = Mix(a.Dim, b.Dim, t);
            return p;
        }

        static int Mix(int a, int b, double t) { return (int)Math.Round(a + (b - a) * t); }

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
                // Screens and drivers fail in their own ways. Brightness is a nicety, so it never takes the app down.
                try
                {
                    if (t.HasValue)
                    {
                        if (!before.HasValue) before = read();
                        write(t.Value);
                    }
                    else if (before.HasValue) { write(before.Value); before = null; }
                }
                catch (Exception e) { Trouble.Log(e); }
                lock (gate) if (Nullable.Equals(t, target)) idle.Set(); else wake.Set();
            }
        }
    }
}
