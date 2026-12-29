using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace OledLook
{
    static class Program
    {
        const string Help = "OLED Look\n"
            + "  oled-look                    open the window\n"
            + "  oled-look --tray             start in the background\n"
            + "  oled-look --profile NAME     switch to a profile (name or number)\n"
            + "  oled-look --on | --off | --toggle\n"
            + "  oled-look --list             list your profiles\n"
            + "  oled-look --update           install the latest version\n"
            + "  oled-look --quit             restore the display and quit\n"
            + "  oled-look --start-at-login on|off\n"
            + "  oled-look --self-test        check what works on this computer\n"
            + "  oled-look --version";

        public static string Dir, StartProfile;
        public static bool StartHidden, StartOn;
        public static Socket Listener;
        static Thread listening;
        static volatile bool stopping;

        public static Updater NewUpdater() => new(Assembly.GetExecutingAssembly().GetName().Version, DesktopUpdate.FileFor, DesktopUpdate.Install);

        [STAThread]
        public static int Main(string[] args)
        {
            Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
                OperatingSystem.IsMacOS() ? "OLED Look" : "oled-look");
            Directory.CreateDirectory(Dir);
            Trouble.Dir = Dir;
            string first = args.FirstOrDefault() ?? "";
            string request = "show";
            switch (first)
            {
                case "": break;
                case "--tray": StartHidden = true; request = "ping"; break;
                case "--quit": request = "quit"; break;
                case "--after-update":
                    // The version being replaced needs a moment to put the display back and close.
                    for (int i = 0; i < 200 && Ask("ping") != null; i++) Thread.Sleep(100);
                    StartHidden = args.Contains("--tray");
                    request = StartHidden ? "ping" : "show";
                    break;
                case "--update":
                    Updater u = NewUpdater();
                    string result = u.Check();
                    Console.WriteLine(result);
                    if (u.Available != null) Console.WriteLine("Get it from " + Updater.Page);
                    if (u.Installed != null && Ask("restart") == "ok") Console.WriteLine("Restarted OLED Look with it.");
                    return result.StartsWith("Couldn't") ? 1 : 0;
                case "--on": case "--off": case "--toggle": StartHidden = StartOn = true; request = first.Substring(2); break;
                case "--profile":
                    if (args.Length != 2) { Console.Error.WriteLine("Say which profile, for example: oled-look --profile \"Movie night\""); return 2; }
                    StartHidden = true;
                    StartProfile = args[1];
                    request = "profile " + args[1].Replace('\n', ' ');
                    break;
                case "--list":
                    var s = new Store(Dir).Load();
                    s.Repair();
                    for (int i = 0; i < s.Profiles.Count; i++) Console.WriteLine((i == (s.Off ? 0 : s.Profiles.IndexOf(s.Current)) ? "* " : "  ") + i + "  " + s.Profiles[i].Name);
                    return 0;
                case "--version": Console.WriteLine(Assembly.GetExecutingAssembly().GetName().Version.ToString(3)); return 0;
                case "--start-at-login":
                    if (args.Length != 2 || args[1] is not ("on" or "off")) { Console.Error.WriteLine("Use on or off."); return 2; }
                    string problem = LoginItem.Set(args[1] == "on");
                    if (problem != null) Console.Error.WriteLine(problem);
                    return problem == null ? 0 : 1;
                case "--self-test":
                    if (Ask("ping") != null) { Console.Error.WriteLine("Quit OLED Look first, so the test starts from your original display."); return 2; }
                    return SelfTest.Run();
                default: Console.WriteLine(Help); return first is "--help" or "-h" ? 0 : 2;
            }

            string answer = Ask(request);
            if (answer != null)
            {
                // Wait for the display to be restored, so installers and scripts can carry on safely.
                for (int i = 0; request == "quit" && i < 60 && File.Exists(SocketPath); i++) Thread.Sleep(100);
                if (answer != "ok") Console.Error.WriteLine(answer);
                return answer == "ok" ? 0 : 1;
            }
            if (first is "--quit" or "--off") return 0;   // not running already means the display is untouched
            if (StartProfile != null && FindProfile(new Store(Dir).Load(), StartProfile) == null)
            {
                Console.Error.WriteLine("There's no profile called " + StartProfile + ".");
                return 1;
            }
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Stop(e.ExceptionObject as Exception);
            // Before the screen is changed, so that a stop signal always puts it back.
            using PosixSignalRegistration term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, App.QuitOnSignal),
                interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, App.QuitOnSignal);
            DesktopUpdate.CleanUp();
            File.Delete(SocketPath);
            Listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            Listener.Bind(new UnixDomainSocketEndPoint(SocketPath));
            Listener.Listen(4);
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(Array.Empty<string>(), ShutdownMode.OnExplicitShutdown);
        }

        // Something went wrong that can't be worked around: put the screen back, then start again unless it only just started.
        static void Stop(Exception e)
        {
            if (e != null) Trouble.Log(e);
            Console.Error.WriteLine("OLED Look had to stop. Details are in " + Path.Combine(Dir, "errors.log"));
            App.Window?.PutBack();
            if (Environment.TickCount64 - Started > 60000) DesktopUpdate.Start(false);
            Environment.Exit(1);
        }

        static readonly long Started = Environment.TickCount64;

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .WithInterFont();

        static string SocketPath => Path.Combine(Dir, "run.sock");

        // A profile can be given by name or by the number shown next to it.
        public static Profile FindProfile(Settings s, string wanted) =>
            s.Find(wanted) ?? (int.TryParse(wanted, out int i) && i >= 0 && i < s.Profiles.Count ? s.Profiles[i] : null);

        // Sends one line to the running app. Null means it isn't running.
        static string Ask(string line)
        {
            if (!File.Exists(SocketPath)) return null;
            try
            {
                using Socket c = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                c.ReceiveTimeout = 5000;
                c.Connect(new UnixDomainSocketEndPoint(SocketPath));
                using NetworkStream n = new(c);
                using StreamWriter w = new(n) { AutoFlush = true };
                using StreamReader r = new(n);
                w.WriteLine(line);
                return r.ReadLine() ?? "OLED Look didn't answer.";
            }
            catch (SocketException) { return null; }
            catch (IOException) { return "OLED Look didn't answer."; }
        }

        public static void Listen(Func<string, string> handle, Action quit)
        {
            listening = new(() =>
            {
                while (true)
                {
                    try
                    {
                        using Socket c = Listener.Accept();
                        if (stopping) return;
                        c.ReceiveTimeout = 2000;
                        using NetworkStream n = new(c);
                        using StreamReader r = new(n);
                        using StreamWriter w = new(n) { AutoFlush = true };
                        string line = r.ReadLine();
                        if (line == null) continue;
                        // Reply before quitting, or the app can be gone before the answer is sent.
                        w.WriteLine(line == "quit" ? "ok" : Answer(handle, line));
                        if (line == "quit") quit();
                    }
                    catch (IOException) { }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { return; }
                }
            });
            listening.IsBackground = true;
            listening.Start();
        }

        static string Answer(Func<string, string> handle, string line)
        {
            try { return handle(line); }
            catch (Exception e)
            {
                Trouble.Log(e);
                return "Something went wrong: " + e.Message;
            }
        }

        // On macOS, closing the socket hangs while the other thread waits for a connection, so give it one first.
        public static void StopListening()
        {
            stopping = true;
            try
            {
                using Socket c = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                c.Connect(new UnixDomainSocketEndPoint(SocketPath));
            }
            catch (SocketException) { }
            listening?.Join(2000);
            Listener.Dispose();
            File.Delete(SocketPath);
        }
    }

    public class App : Application
    {
        public static MainWindow Window { get; private set; }
        static volatile bool ready, stopAsked;

        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                MainWindow window = Window = new MainWindow(desktop);
                desktop.ShutdownRequested += (_, _) => window.CleanUp();
                desktop.Exit += (_, _) => window.CleanUp();
                // One failed click or timer shouldn't close the app. Errors that keep coming should.
                Dispatcher.UIThread.UnhandledException += (_, e) =>
                {
                    if (!Trouble.Log(e.Exception)) return;
                    e.Handled = true;
                    window.Hiccup();
                };
                Program.Listen(line => Dispatcher.UIThread.Invoke(() => window.Command(line)), () => Dispatcher.UIThread.Post(window.Quit));
                if (!Program.StartHidden) window.Open();
                ready = true;
                if (stopAsked) Dispatcher.UIThread.Post(window.Quit);
            }
            base.OnFrameworkInitializationCompleted();
        }

        // While the app is still starting, this only leaves a note, and the app quits once it can put the screen back.
        public static void QuitOnSignal(PosixSignalContext c)
        {
            c.Cancel = true;
            stopAsked = true;
            if (ready) Dispatcher.UIThread.Post(() => Window.Quit());
        }
    }

    // Applies every starter profile to the real screens, checks what the screens report, and puts everything back.
    static class SelfTest
    {
        public static int Run()
        {
            int failed = 0;
            void Check(string what, bool ok) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) failed++; }
            DisplayBackend d = DisplayBackend.Create(Program.Dir);
            Console.WriteLine("Display method: " + d.Name);
            if (d.Unsupported != null) { Console.WriteLine(d.Unsupported); return 3; }
            Console.WriteLine("Saturation:     " + (d.CanSaturate ? "yes" : "no. " + d.NoSaturationReason));
            int? level = ScreenBrightness.Read();
            Console.WriteLine("Brightness:     " + (level.HasValue ? level + "%" : "not available"));
            int plain = 0, deep = 0;
            try
            {
                foreach (Profile p in Settings.Defaults().Profiles)
                {
                    string problem = d.Apply(p);
                    int off = d.Error();
                    Check(p.Name + ", largest difference " + off + " of 65535 " + problem, problem == null && off >= 0 && off <= 700);
                    if (p.Locked) plain = d.DarkTone(); else if (p.Name == "OLED deep") deep = d.DarkTone();
                }
                Check("dark tones really get darker, " + plain + " to " + deep, deep >= 0 && deep < plain * 0.8);
            }
            finally { d.Restore(); }
            Profile untouched = new();
            Check("display put back", d.Apply(untouched) == null && d.Error() <= 700);
            d.Restore();

            IntPtr[] m = X11Display.Ctm(new[] { 1.0, -0.5 });
            Check("color matrix encoding", m[0] == 0 && m[1] == 1 && m[2] == unchecked((IntPtr)0x80000000L) && m[3] == unchecked((IntPtr)0x80000000L));
            Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
            return failed == 0 ? 0 : 1;
        }
    }
}
