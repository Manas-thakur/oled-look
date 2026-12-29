using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("OLED Look")]
[assembly: AssemblyProduct("OLED Look")]
[assembly: AssemblyDescription("Display profiles with deeper blacks and richer color")]
[assembly: AssemblyCompany("Manas-thakur")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Manas-thakur. MIT License.")]

namespace OledLook
{
    public static class Program
    {
        // Tests point this somewhere else so they never touch the user's own profiles.
        static readonly string TestDir = Environment.GetEnvironmentVariable("OLEDLOOK_DIR");
        public static string Dir
        {
            get { return string.IsNullOrEmpty(TestDir) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "oled-look") : TestDir; }
        }

        static readonly DateTime Started = DateTime.UtcNow;
#if CRASHTEST
        const int SettledSeconds = 5;
#else
        const int SettledSeconds = 60;
#endif
        static Controller controller;

        [STAThread]
        public static void Main(string[] args)
        {
            Trouble.Dir = Dir;
            AppDomain.CurrentDomain.UnhandledException += delegate(object o, UnhandledExceptionEventArgs e) { Stop(e.ExceptionObject as Exception); };
            try { Run(args); }
            catch (Exception e) { Stop(e); }
        }

        static void Run(string[] args)
        {
            bool first;
            string id = string.IsNullOrEmpty(TestDir) ? "" : ".Test";
            using (Mutex mutex = new Mutex(true, "Local\\OledLook.Running" + id, out first))
            using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\OledLook.Show" + id))
            using (EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\OledLook.Quit" + id))
            {
                // For the uninstaller and scripts: closes the running copy, and returns once the screen is restored.
                if (args.Contains("--quit"))
                {
                    if (first) return;
                    quit.Set();
                    try { mutex.WaitOne(15000); }
                    catch (AbandonedMutexException) { }
                    return;
                }
                // After an update or a crash, the copy being replaced needs a moment to put the display back and close.
                if (!first)
                {
                    try { first = mutex.WaitOne(args.Contains("--after-update") ? 20000 : 0); }
                    catch (AbandonedMutexException) { first = true; }
                }
                if (!first) { show.Set(); return; }
                Directory.CreateDirectory(Dir);
                if (!StorePackage.Is) WindowsUpdate.CleanUp();
                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                // One failed click or timer shouldn't close the app. Errors that keep coming should.
                app.DispatcherUnhandledException += delegate(object o, DispatcherUnhandledExceptionEventArgs e)
                {
                    if (controller == null || !Trouble.Log(e.Exception)) return;
                    e.Handled = true;
                    controller.Hiccup();
                };
                controller = new Controller(app);
                ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(controller.ShowWindow)); }, null, -1, false);
                ThreadPool.RegisterWaitForSingleObject(quit, delegate { app.Dispatcher.BeginInvoke(new Action(controller.Quit)); }, null, -1, true);
                if (!args.Contains("--tray") && !(StorePackage.Is && StorePackage.StartedAtSignIn())) controller.ShowWindow();
                app.Run();
            }
        }

        // Something went wrong that can't be worked around: put the screen back, then start again, or say so if it only just started.
        static void Stop(Exception e)
        {
            if (e != null) Trouble.Log(e);
            if (controller != null) controller.PutBack();
            bool again = DateTime.UtcNow - Started > TimeSpan.FromSeconds(SettledSeconds);
            if (again)
            {
                try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--after-update --tray") { UseShellExecute = false }); }
                catch (System.ComponentModel.Win32Exception) { again = false; }
            }
            if (!again) MessageBox.Show("OLED Look had to stop, and your screen is back to its original colors.\n\n" + (e == null ? "" : e.Message + "\n\n") + "Details are in " + Path.Combine(Dir, "errors.log"), "OLED Look", MessageBoxButton.OK, MessageBoxImage.Error);
            Environment.Exit(1);
        }
    }

    class Controller
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "OledLook";
        const double FadeMs = 280;

        readonly Application app;
        readonly Window win;
        readonly DisplayEngine engine;
        readonly BrightnessControl brightness = new BrightnessControl(WmiBrightness.Read, WmiBrightness.Write);
        readonly Store store;
        readonly Settings settings;
        readonly AutoPilot pilot = new AutoPilot();
        readonly WF.NotifyIcon tray;
        readonly Updater updater = new Updater(Assembly.GetExecutingAssembly().GetName().Version, WindowsUpdate.FileFor, WindowsUpdate.Install);
        readonly DispatcherTimer applyTimer, saveTimer, reapplyTimer, noticeTimer, fadeTimer, pilotTimer, watchTimer, updateTimer;
        readonly Stopwatch fadeClock = new Stopwatch();
        readonly IntPtr handle;
        readonly CurveView curve = new CurveView();
        readonly byte[] thumbBase = Scene.Render(ThumbW, ThumbH);
        const int ThumbW = 112, ThumbH = 72;

        readonly ListBox list;
        readonly TextBox nameBox;
        readonly TextBlock notice;
        readonly Button undo, compare;
        readonly CheckBox onSwitch;
        readonly TuneRow contrast, depth, dim, saturation, warmth, level;

        Profile current, snapshot, shown, fadeFrom, fadeTo;
        Action undoAction;
        string frontApp, message, problem;
        bool loading, comparing, quitting;

        T Get<T>(string name) { return (T)win.FindName(name); }

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        static DispatcherTimer Timer(int ms, Action act)
        {
            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(ms);
            t.Tick += delegate { t.Stop(); act(); };
            return t;
        }

        public Controller(Application app)
        {
            this.app = app;
            store = new Store(Program.Dir);
            settings = store.Load();
            settings.Repair();
            engine = new DisplayEngine(Program.Dir);

            using (Stream s = Resource("MainWindow.xaml")) win = (Window)XamlReader.Load(s);
            using (Stream s = Resource("app.ico")) win.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            // Popups and menus live outside the window, so they find their styles here.
            app.Resources.MergedDictionaries.Add(win.Resources);

            list = Get<ListBox>("ProfileList"); nameBox = Get<TextBox>("NameBox"); notice = Get<TextBlock>("NoticeText");
            undo = Get<Button>("UndoButton"); compare = Get<Button>("CompareButton"); onSwitch = Get<CheckBox>("OnSwitch");

            contrast = new TuneRow(win, "Contrast", "Flat", "Punchy", 0, 100, null, false);
            depth = new TuneRow(win, "Shadows", "More detail", "Deeper", -50, 100, null, false);
            dim = new TuneRow(win, "Extra dim", "Off", "Very dark", 0, 100, null, false);
            saturation = new TuneRow(win, "Saturation", "Grey", "Vivid", -100, 100, "VividRail", false);
            warmth = new TuneRow(win, "Warmth", "Neutral", "Candlelight", 0, 100, "WarmRail", false);
            level = new TuneRow(win, "Set brightness", "Low", "Full", 5, 100, null, true);
            foreach (TuneRow r in new[] { contrast, depth, dim }) Get<Panel>("ToneHost").Children.Add(r.Root);
            foreach (TuneRow r in new[] { saturation, warmth, level }) Get<Panel>("ColorHost").Children.Add(r.Root);
            Get<Border>("CurveBox").Child = curve;
            foreach (int g in new[] { 0, 4, 8, 12, 16, 22, 30, 40, 54, 72 })
                Get<Panel>("Steps").Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb((byte)g, (byte)g, (byte)g)) });
            ThreadPool.QueueUserWorkItem(delegate
            {
                BitmapSource picture = Bitmap(Scene.Render(960, 330), 960, 330);
                win.Dispatcher.BeginInvoke(new Action(delegate { Get<Border>("SceneBox").Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill }; }));
            });

            applyTimer = Timer(25, delegate { fadeTimer.Stop(); Show(Target()); });
            saveTimer = Timer(500, delegate { Save(); RefreshLists(); });
            reapplyTimer = Timer(2500, delegate { engine.FindScreens(); fadeTimer.Stop(); Show(Target()); });
            noticeTimer = Timer(8000, delegate { Notify(null); });
            fadeTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            fadeTimer.Tick += delegate { FadeStep(); };
            pilotTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            pilotTimer.Tick += delegate { RunPilot(); };

            // Full-screen games and some drivers put the plain curve back.
            watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            watchTimer.Tick += delegate { if (!comparing && !fadeTimer.IsEnabled && engine.WasReset()) Show(Target()); };

            updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };   // soon after starting, then daily
            updateTimer.Tick += delegate { updateTimer.Interval = TimeSpan.FromDays(1); if (settings.AutoUpdate) CheckForUpdate(false); };

            handle = new WindowInteropHelper(win).EnsureHandle();
            int dark = 1, caption = 0x130D0C, line = 0x130D0C;   // the Side color, as BGR
            DwmSetWindowAttribute(handle, 20, ref dark, 4);
            DwmSetWindowAttribute(handle, 35, ref caption, 4);
            DwmSetWindowAttribute(handle, 34, ref line, 4);
            HwndSource.FromHwnd(handle).AddHook(Hook);

            tray = new WF.NotifyIcon();
            using (Stream s = Resource("app.ico")) tray.Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize);
            tray.ContextMenuStrip = new WF.ContextMenuStrip();
            tray.MouseClick += delegate(object o, WF.MouseEventArgs e) { if (e.Button == WF.MouseButtons.Left) ShowWindow(); };
            tray.Visible = true;

            Get<CheckBox>("StartupSwitch").IsChecked = StartupEnabled();
            Get<CheckBox>("FadeSwitch").IsChecked = settings.Fade;
            Get<CheckBox>("KeysSwitch").IsChecked = settings.Shortcuts;
            Get<CheckBox>("UpdateSwitch").IsChecked = settings.AutoUpdate;
            Get<TextBlock>("VersionText").Text = "OLED Look " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + ". Free and open source under the MIT license.";
            WireEvents();
            SetKeys(settings.Shortcuts);
            RefreshAutomation();
            Open(settings.Current, false);
            RunPilot();
            pilotTimer.Start();
            watchTimer.Start();
            if (!StorePackage.Is) updateTimer.Start();
            else Get<UIElement>("UpdateRow").Visibility = Get<UIElement>("UpdateButton").Visibility = Visibility.Collapsed;   // the Store does this
            if (store.Problem != null) Notify(store.Problem);
            // Graphics drivers can reset the curve shortly after sign-in.
            reapplyTimer.Start();
        }

        void WireEvents()
        {
            list.SelectionChanged += delegate
            {
                ListBoxItem item = list.SelectedItem as ListBoxItem;
                if (!loading && item != null) Pick((Profile)item.Tag);
            };
            // Choosing the profile that is already selected still leaves the other pages.
            list.PreviewMouseLeftButtonUp += delegate { if (list.SelectedItem != null) GoTo("ProfilePage"); };
            list.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter || e.Key == Key.Space) GoTo("ProfilePage"); };
            foreach (TuneRow r in new[] { contrast, depth, dim, saturation, warmth, level }) r.Changed += Edited;
            // Checked rather than Click, so screen readers can use these too.
            Get<RadioButton>("NavAutomation").Checked += delegate { GoTo("AutomationPage"); };
            Get<RadioButton>("NavSettings").Checked += delegate { GoTo("SettingsPage"); };
            Get<Button>("NewButton").Click += delegate { AddProfile(Fresh(), true); };
            Get<Button>("MoreButton").Click += delegate { MoreMenu(); };
            Toggled(onSwitch, delegate(bool on) { SetOff(!on); });
            undo.Click += delegate { if (undoAction != null) undoAction(); else UndoEdits(); };

            Toggled(Get<CheckBox>("StartupSwitch"), SetStartup);
            Toggled(Get<CheckBox>("FadeSwitch"), delegate(bool on) { settings.Fade = on; Save(); });
            Toggled(Get<CheckBox>("KeysSwitch"), delegate(bool on) { settings.Shortcuts = on; SetKeys(on); Save(); });
            Get<Button>("ExportButton").Click += delegate { Export(settings.Profiles, "OLED Look profiles"); };
            Get<Button>("ImportButton").Click += delegate { Import(); };
            Toggled(Get<CheckBox>("UpdateSwitch"), delegate(bool on) { settings.AutoUpdate = on; Save(); if (on) CheckForUpdate(false); });
            Get<Button>("UpdateButton").Click += delegate { if (updater.Installed != null) Restart(true); else CheckForUpdate(true); };
            Get<Button>("ReleasesButton").Click += delegate { OpenPage(Updater.Page); };
            Get<Button>("QuitButton").Click += delegate { Quit(); };

            Toggled(Get<CheckBox>("ScheduleSwitch"), delegate(bool on)
            {
                settings.ScheduleOn = on;
                if (settings.ScheduleOn && settings.Schedule.Count == 0)
                {
                    settings.Schedule.Add(new ScheduleEntry { Time = "07:00", Profile = settings.Active });
                    settings.Schedule.Add(new ScheduleEntry { Time = "21:00", Profile = (settings.Find("Reading") ?? current).Name });
                }
                AutomationChanged();
            });
            Get<Button>("AddTimeButton").Click += delegate { settings.Schedule.Add(new ScheduleEntry { Time = "12:00", Profile = settings.Active }); AutomationChanged(); };
            Toggled(Get<CheckBox>("AppsSwitch"), delegate(bool on) { settings.AppsOn = on; AutomationChanged(); });
            Get<Button>("AddAppButton").Click += delegate { AppMenu(); };

            nameBox.LostKeyboardFocus += delegate { Rename(); };
            nameBox.PreviewKeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; Rename(); FocusSelected(); }
                else if (e.Key == Key.Escape) { e.Handled = true; nameBox.Text = current.Name; FocusSelected(); }
            };

            compare.PreviewMouseLeftButtonDown += delegate { Compare(true); };
            compare.PreviewMouseLeftButtonUp += delegate { Compare(false); };
            compare.LostMouseCapture += delegate { Compare(false); };
            compare.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Space) Compare(true); };
            compare.PreviewKeyUp += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Space) Compare(false); };
            compare.LostKeyboardFocus += delegate { Compare(false); };

            win.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e)
            {
                if (quitting) return;
                e.Cancel = true;
                Rename();
                win.Hide();
                if (settings.TrayTipShown) return;
                settings.TrayTipShown = true;
                Save();
                tray.ShowBalloonTip(5000, "OLED Look is still running", "It keeps your profile on. Right-click this icon to switch profiles or quit.", WF.ToolTipIcon.None);
            };

            // Sleep, unlock and display changes can wipe the curve.
            SystemEvents.PowerModeChanged += delegate(object o, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) ReapplySoon(); };
            SystemEvents.DisplaySettingsChanged += delegate { ReapplySoon(); };
            SystemEvents.SessionSwitch += delegate(object o, SessionSwitchEventArgs e)
            {
                if (e.Reason == SessionSwitchReason.SessionUnlock) ReapplySoon();
                // Nobody is looking at a locked screen, so it's a good time to move to a new version.
                if (e.Reason == SessionSwitchReason.SessionLock) app.Dispatcher.BeginInvoke(new Action(delegate { if (updater.Installed != null && settings.AutoUpdate) Restart(win.IsVisible); }));
            };
            app.SessionEnding += delegate { CleanUp(); };
        }

        void Toggled(CheckBox box, Action<bool> act)
        {
            box.Checked += delegate { if (!loading) act(true); };
            box.Unchecked += delegate { if (!loading) act(false); };
        }

        void ReapplySoon() { app.Dispatcher.BeginInvoke(new Action(delegate { reapplyTimer.Stop(); reapplyTimer.Start(); })); }

        public void ShowWindow()
        {
            win.Show();
            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
            win.Activate();
        }

        void GoTo(string page)
        {
            foreach (string p in new[] { "ProfilePage", "AutomationPage", "SettingsPage" })
                Get<UIElement>(p).Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
            list.Tag = page == "ProfilePage" ? null : "away";
            Get<RadioButton>("NavAutomation").IsChecked = page == "AutomationPage";
            Get<RadioButton>("NavSettings").IsChecked = page == "SettingsPage";
            UpdateUndo();
        }

        // ---- what the screen shows

        Profile Target() { return settings.Off || comparing ? settings.Original : current; }

        void Show(Profile p)
        {
            if (quitting) return;
            problem = engine.Apply(p);
            shown = p.Clone();
            ShowNotice();
        }

        // Moves the screen to the current target, fading if the user wants that.
        void Update()
        {
            Profile to = Target();
            if (!comparing) brightness.Request(!settings.Off && current.SetBrightness ? current.Brightness : (int?)null);
            tray.Text = Settings.Cut(settings.Off ? "OLED Look: off" : "OLED Look: " + current.Name, 63);   // Windows allows no more
            fadeTimer.Stop();
            if (shown == null || comparing || !settings.Fade || !SystemParameters.ClientAreaAnimation) { Show(to); return; }
            fadeFrom = shown;
            fadeTo = to.Clone();
            fadeClock.Restart();
            fadeTimer.Start();
        }

        void FadeStep()
        {
            double t = Math.Min(1, fadeClock.Elapsed.TotalMilliseconds / FadeMs), eased = 1 - Math.Pow(1 - t, 3);
            if (t >= 1) fadeTimer.Stop();
            Show(Look.Blend(fadeFrom, fadeTo, eased));
        }

        void Compare(bool on)
        {
            if (comparing == on || settings.Off) return;
            comparing = on;
            fadeTimer.Stop();
            Show(Target());
        }

        void SetOff(bool off)
        {
            settings.Off = off;
            if (!off) pilot.Reset();
            Notify(null);
            ShowProfile();
            RefreshLists();
            Update();
            Save();
        }

        // ---- profiles

        // Chosen by the user, so it also turns the app on, and automation waits for its next change.
        void Pick(Profile p, bool goToPage = true)
        {
            if (settings.Off) pilot.Step(settings, DateTime.Now, frontApp);
            settings.Off = false;
            Open(p, goToPage);
        }

        void Open(Profile p, bool goToPage)
        {
            if (current != null && settings.Profiles.Contains(current)) Rename();
            current = p;
            snapshot = p.Clone();
            settings.Active = p.Name;
            Notify(null);
            ShowProfile();
            RefreshLists();
            if (goToPage) GoTo("ProfilePage");
            Update();
            Save();
        }

        void ShowProfile()
        {
            loading = true;
            contrast.Slider.Value = current.Contrast; depth.Slider.Value = current.Depth; dim.Slider.Value = current.Dim;
            saturation.Slider.Value = current.Saturation; warmth.Slider.Value = current.Warmth;
            level.Slider.Value = current.Brightness; level.Switch.IsChecked = current.SetBrightness;
            nameBox.Text = current.Name;
            onSwitch.IsChecked = !settings.Off;
            onSwitch.Content = settings.Off ? "Off" : "On";
            Get<UIElement>("Tuning").IsEnabled = !settings.Off;
            compare.IsEnabled = !settings.Off;
            loading = false;
            UpdateLabels();
            ShowNotice();
        }

        void UpdateLabels()
        {
            foreach (TuneRow r in new[] { contrast, depth, dim, saturation, warmth }) r.Refresh(true);
            level.Refresh(current.SetBrightness);
            curve.Show(settings.Off ? settings.Original : current);
            UpdateUndo();
        }

        void UpdateUndo()
        {
            undo.Content = undoAction != null ? "Undo delete" : "Undo changes";
            bool edits = Get<UIElement>("ProfilePage").Visibility == Visibility.Visible && current != null && !current.SameLook(snapshot);
            undo.Visibility = undoAction != null || edits ? Visibility.Visible : Visibility.Collapsed;
        }

        void Notify(string text, Action undoIt = null)
        {
            noticeTimer.Stop();
            message = text;
            undoAction = undoIt;
            ShowNotice();
            UpdateUndo();
            if (text != null) noticeTimer.Start();
        }

        // News comes first and passes; what is true for as long as it lasts shows otherwise.
        void ShowNotice()
        {
            string text = message ?? (settings.Off ? "OLED Look is off. Your screen is showing its original colors." : problem) ?? "";
            if (notice.Text != text) notice.Text = text;
        }

        void Edited()
        {
            if (loading) return;
            current.Contrast = (int)contrast.Slider.Value; current.Depth = (int)depth.Slider.Value; current.Dim = (int)dim.Slider.Value;
            current.Saturation = (int)saturation.Slider.Value; current.Warmth = (int)warmth.Slider.Value;
            current.Brightness = (int)level.Slider.Value; current.SetBrightness = level.Switch.IsChecked == true;
            UpdateLabels();
            brightness.Request(current.SetBrightness ? current.Brightness : (int?)null);
            if (!applyTimer.IsEnabled) applyTimer.Start();
            saveTimer.Stop(); saveTimer.Start();
        }

        void UndoEdits()
        {
            current.CopyLookFrom(snapshot);
            ShowProfile();
            RefreshLists();
            Update();
            Save();
        }

        Profile Fresh() { return new Profile { Name = settings.UniqueName("New profile") }; }

        void AddProfile(Profile p, bool rename)
        {
            Rename();
            settings.Profiles.Insert(Math.Min(settings.Profiles.Count, rename ? settings.Profiles.Count : settings.Profiles.IndexOf(current) + 1), p);
            Pick(p);
            nameBox.Focus();
            nameBox.SelectAll();
        }

        void Rename()
        {
            string wanted = nameBox.Text.Trim();
            if (wanted == current.Name) { nameBox.Text = current.Name; return; }
            Profile clash = settings.Find(wanted);
            if (wanted == "" || (clash != null && clash != current))
            {
                Notify(wanted == "" ? "A profile needs a name, so it's still called " + current.Name + "." : "The name " + clash.Name + " is already taken.");
                nameBox.Text = current.Name;
                return;
            }
            settings.Rename(current, wanted);
            nameBox.Text = wanted;
            RefreshLists();
            RefreshAutomation();
            Save();
        }

        void Delete()
        {
            Profile gone = current;
            int at = settings.Profiles.IndexOf(gone);
            List<ScheduleEntry> times = settings.Schedule.ToList();
            List<AppRule> rules = settings.Apps.ToList();
            settings.Profiles.Remove(gone);
            settings.Schedule.RemoveAll(e => settings.Find(e.Profile) == null);
            settings.Apps.RemoveAll(r => settings.Find(r.Profile) == null);
            Open(settings.Profiles[Math.Min(at, settings.Profiles.Count - 1)], true);
            RefreshAutomation();
            Notify(gone.Name + " is deleted.", delegate
            {
                gone.Name = settings.UniqueName(gone.Name);
                settings.Profiles.Insert(Math.Min(at, settings.Profiles.Count), gone);
                settings.Schedule = times.Where(e => settings.Find(e.Profile) != null).ToList();
                settings.Apps = rules.Where(r => settings.Find(r.Profile) != null).ToList();
                RefreshAutomation();
                Open(gone, true);
            });
            FocusSelected();
        }

        void MoreMenu()
        {
            ContextMenu m = new ContextMenu { PlacementTarget = Get<Button>("MoreButton"), Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            int at = settings.Profiles.IndexOf(current);
            AddItem(m, "Duplicate", true, delegate { Profile p = current.Clone(); p.Name = settings.UniqueName(current.Name + " copy"); AddProfile(p, false); });
            AddItem(m, "Move up", at > 1, delegate { settings.Move(current, -1); RefreshLists(); Save(); });
            AddItem(m, "Move down", at < settings.Profiles.Count - 1, delegate { settings.Move(current, 1); RefreshLists(); Save(); });
            AddItem(m, "Export this profile", true, delegate { Export(new[] { current }, current.Name); });
            AddItem(m, "Delete", settings.Profiles.Count > 2, Delete);
            m.IsOpen = true;
        }

        static void AddItem(ContextMenu m, string text, bool enabled, Action act)
        {
            MenuItem i = new MenuItem { Header = text.Replace("_", "__"), IsEnabled = enabled };
            i.Click += delegate { act(); };
            m.Items.Add(i);
        }

        void FocusSelected()
        {
            ListBoxItem item = list.SelectedItem as ListBoxItem;
            if (item != null) item.Focus();
        }

        static BitmapSource Bitmap(byte[] px, int w, int h)
        {
            BitmapSource b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            b.Freeze();
            return b;
        }

        void RefreshLists()
        {
            loading = true;
            bool hadFocus = list.IsKeyboardFocusWithin;
            list.Items.Clear();
            WF.ContextMenuStrip menu = tray.ContextMenuStrip;
            menu.Items.Clear();
            WF.ToolStripMenuItem on = new WF.ToolStripMenuItem("On") { Checked = !settings.Off };
            on.Click += delegate { SetOff(!settings.Off); };
            menu.Items.Add(on);
            menu.Items.Add(new WF.ToolStripSeparator());
            for (int i = 1; i < settings.Profiles.Count; i++)
            {
                Profile p = settings.Profiles[i];
                DockPanel row = new DockPanel();
                Border thumb = new Border
                {
                    Width = 56, Height = 36, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 12, 0),
                    Background = new ImageBrush(Bitmap(Scene.Apply(thumbBase, p), ThumbW, ThumbH)) { Stretch = Stretch.UniformToFill }
                };
                row.Children.Add(thumb);
                if (i < 10)
                {
                    TextBlock key = new TextBlock { Text = i.ToString(), Style = (Style)win.FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
                    DockPanel.SetDock(key, Dock.Right);
                    row.Children.Add(key);
                }
                StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                words.Children.Add(new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = p == current ? FontWeights.SemiBold : FontWeights.Normal });
                words.Children.Add(new TextBlock { Text = p.Summary(), TextTrimming = TextTrimming.CharacterEllipsis, Style = (Style)win.FindResource("Caption"), TextWrapping = TextWrapping.NoWrap });
                row.Children.Add(words);
                ListBoxItem item = new ListBoxItem { Content = row, Tag = p, IsSelected = p == current };
                AutomationProperties.SetName(item, p.Name);
                list.Items.Add(item);
                if (p == current) { list.SelectedItem = item; list.ScrollIntoView(item); }

                WF.ToolStripMenuItem m = new WF.ToolStripMenuItem(p.Name.Replace("&", "&&"));
                m.Checked = p == current && !settings.Off;
                m.Click += delegate { Pick(p); };
                menu.Items.Add(m);
            }
            menu.Items.Add(new WF.ToolStripSeparator());
            if (updater.Installed != null) menu.Items.Add("Restart to finish updating", null, delegate { Restart(false); });
            menu.Items.Add("Open OLED Look", null, delegate { ShowWindow(); });
            menu.Items.Add("Quit and restore display", null, delegate { Quit(); });
            loading = false;
            if (hadFocus) { list.UpdateLayout(); FocusSelected(); }
        }

        void Save()
        {
            saveTimer.Stop();
            try { store.Save(settings); }
            catch (IOException e) { Notify("Couldn't save your profiles: " + e.Message); }
            catch (UnauthorizedAccessException e) { Notify("Couldn't save your profiles: " + e.Message); }
        }

        void Export(IEnumerable<Profile> which, string name)
        {
            SaveFileDialog d = new SaveFileDialog { Title = "Export profiles", Filter = "OLED Look profiles (*.json)|*.json", FileName = string.Concat(name.Split(Path.GetInvalidFileNameChars())) + ".json" };
            if (d.ShowDialog(win) != true) return;
            try { File.WriteAllText(d.FileName, ProfileFile.Write(which)); Notify("Saved to " + d.FileName); }
            catch (IOException e) { Notify("Couldn't save the file: " + e.Message); }
            catch (UnauthorizedAccessException e) { Notify("Couldn't save the file: " + e.Message); }
        }

        void Import()
        {
            OpenFileDialog d = new OpenFileDialog { Title = "Import profiles", Filter = "OLED Look profiles (*.json)|*.json" };
            if (d.ShowDialog(win) != true) return;
            try
            {
                List<Profile> added = ProfileFile.AddTo(settings, File.ReadAllText(d.FileName));
                RefreshLists();
                RefreshAutomation();
                Save();
                Notify(added.Count == 0 ? "That file has no OLED Look profiles in it." : "Added " + string.Join(", ", added.Select(p => p.Name)) + ".");
            }
            catch (IOException e) { Notify("Couldn't open the file: " + e.Message); }
            catch (UnauthorizedAccessException e) { Notify("Couldn't open the file: " + e.Message); }
        }

        // Asked for by the user, it always answers. Otherwise it only speaks up when there is a new version.
        void CheckForUpdate(bool asked)
        {
            Button b = Get<Button>("UpdateButton");
            b.IsEnabled = false;
            if (asked) Notify("Checking for a new version.");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string before = updater.Installed, result = updater.Check();
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (quitting) return;
                    b.IsEnabled = true;
                    if (updater.Failed) updateTimer.Interval = TimeSpan.FromHours(1);   // it may just be offline
                    b.Content = updater.Installed != null ? "Restart to update" : "Check for updates";
                    if (asked || updater.Installed != before) Notify(result);
                    if (updater.Installed != before) RefreshLists();
                }));
            });
        }

        void Restart(bool show)
        {
            try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--after-update" + (show ? "" : " --tray")) { UseShellExecute = false }); }
            catch (System.ComponentModel.Win32Exception e) { Notify("Quit OLED Look and open it again to finish updating. " + e.Message); return; }
            Quit();
        }

        void OpenPage(string address)
        {
            try { Process.Start(address); }
            catch (System.ComponentModel.Win32Exception) { Notify("Your browser didn't open. The page is " + address); }
        }

        public void Hiccup() { loading = false; Notify("Something went wrong just now, but OLED Look is still running."); }

        // From any thread, and only when the app can't go on.
        public void PutBack()
        {
            try { engine.RestoreCurves(); tray.Visible = false; }
            catch (Exception e) { Trouble.Log(e); }
        }

        public void Quit()
        {
            CleanUp();
            app.Shutdown();
        }

        // Runs once, whether the user quits or Windows is signing out.
        void CleanUp()
        {
            if (quitting) return;
            Rename();
            Save();
            quitting = true;
            foreach (DispatcherTimer t in new[] { applyTimer, saveTimer, reapplyTimer, noticeTimer, fadeTimer, pilotTimer, watchTimer, updateTimer }) t.Stop();
            SetKeys(false);
            engine.Restore();
            brightness.Request(null);
            brightness.WaitIdle(3000);
            tray.Visible = false;
            tray.Dispose();
        }

        // ---- automation

        void RunPilot()
        {
            if (settings.Off || comparing) return;
            if (settings.AppsOn && settings.Apps.Count > 0) frontApp = FrontApp.Name() ?? frontApp;   // opening this window doesn't count as leaving a game
            Profile p = pilot.Step(settings, DateTime.Now, frontApp);
            if (p != null) Open(p, false);
        }

        void AutomationChanged()
        {
            RefreshAutomation();
            Save();
            RunPilot();
        }

        void RefreshAutomation()
        {
            loading = true;
            Get<CheckBox>("ScheduleSwitch").IsChecked = settings.ScheduleOn;
            Get<CheckBox>("AppsSwitch").IsChecked = settings.AppsOn;
            loading = false;
            Panel times = Get<Panel>("ScheduleRows"), apps = Get<Panel>("AppRows");
            times.IsEnabled = settings.ScheduleOn; times.Opacity = settings.ScheduleOn ? 1 : 0.5;
            apps.IsEnabled = settings.AppsOn; apps.Opacity = settings.AppsOn ? 1 : 0.5;
            Get<Button>("AddTimeButton").IsEnabled = settings.ScheduleOn;
            Get<Button>("AddAppButton").IsEnabled = settings.AppsOn;
            times.Children.Clear();
            apps.Children.Clear();
            foreach (ScheduleEntry entry in settings.Schedule.OrderBy(e => e.At()))
            {
                ScheduleEntry e = entry;
                TextBox time = new TextBox { Text = Clock(e), Width = 110, Margin = new Thickness(0, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(time, "Start time");
                Action commit = delegate
                {
                    if (time.Text == Clock(e)) return;
                    DateTime t;
                    if (DateTime.TryParse(time.Text, out t))
                    {
                        e.Time = t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                        time.Text = Clock(e);   // it loses focus again when the rows are rebuilt
                        AutomationChanged();
                    }
                    else { time.Text = Clock(e); Notify("Type a time like " + DateTime.Today.AddHours(21.5).ToString("t") + "."); }
                };
                time.LostKeyboardFocus += delegate { commit(); };
                time.PreviewKeyDown += delegate(object o, KeyEventArgs k) { if (k.Key == Key.Enter) { k.Handled = true; commit(); } };
                times.Children.Add(RuleRow(time, e.Profile, "Remove this time", delegate(string p) { e.Profile = p; }, delegate { settings.Schedule.Remove(e); }));
            }
            foreach (AppRule rule in settings.Apps)
            {
                AppRule r = rule;
                TextBlock name = new TextBlock { Text = r.App, Width = 200, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                apps.Children.Add(RuleRow(name, r.Profile, "Remove " + r.App, delegate(string p) { r.Profile = p; }, delegate { settings.Apps.Remove(r); }));
            }
        }

        static string Clock(ScheduleEntry e) { return DateTime.Today.Add(e.At().Value).ToString("t"); }

        UIElement RuleRow(FrameworkElement first, string profile, string removeText, Action<string> choose, Action remove)
        {
            DockPanel row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(first);
            Button x = new Button { Style = (Style)win.FindResource("Icon"), ToolTip = removeText, Margin = new Thickness(8, 0, 0, 0), Content = new System.Windows.Shapes.Path { Style = (Style)win.FindResource("Glyph"), Data = (Geometry)win.FindResource("IconClose") } };
            AutomationProperties.SetName(x, removeText);
            x.Click += delegate { remove(); AutomationChanged(); };
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
            ComboBox box = new ComboBox();
            AutomationProperties.SetName(box, "Profile");
            foreach (Profile p in settings.Profiles.Skip(1)) box.Items.Add(p.Name);
            box.SelectedItem = settings.Find(profile).Name;
            box.SelectionChanged += delegate { choose((string)box.SelectedItem); Save(); RunPilot(); };
            row.Children.Add(box);
            return row;
        }

        void AppMenu()
        {
            ContextMenu m = new ContextMenu { PlacementTarget = Get<Button>("AddAppButton"), Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (string name in FrontApp.Open().Where(n => !settings.Apps.Any(r => string.Equals(r.App, n, StringComparison.OrdinalIgnoreCase))))
            {
                string app = name;
                AddItem(m, app, true, delegate { settings.Apps.Add(new AppRule { App = app, Profile = settings.Active }); AutomationChanged(); });
            }
            if (m.Items.Count == 0) AddItem(m, "Open the app first, then come back here", false, delegate { });
            m.IsOpen = true;
        }

        // ---- shortcuts and startup

        void SetKeys(bool on)
        {
            for (int i = 0; i < 10; i++) UnregisterHotKey(handle, i + 1);
            if (!on) return;
            // Ctrl+Alt alone is AltGr on many keyboards, so Shift is added to keep symbols such as the rupee sign working.
            List<string> taken = new List<string>();
            for (int i = 0; i < 10; i++)
                if (!RegisterHotKey(handle, i + 1, 0x4000 | 1 | 2 | 4, (uint)('0' + i))) taken.Add(i.ToString());
            if (taken.Count > 0) Notify("Another app already uses the shortcut for " + string.Join(", ", taken) + ".");
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
#if CRASHTEST
            // Only in the build that tests/crash.ps1 makes: fail in the window, or in the background.
            if (msg == 0x8001) throw new InvalidOperationException("crash test, window");
            if (msg == 0x8002) new Thread(delegate() { throw new InvalidOperationException("crash test, background"); }).Start();
#endif
            if (msg == 0x0312)
            {
                int i = w.ToInt32() - 1;
                if (i == 0) SetOff(!settings.Off);
                else if (i > 0 && i < settings.Profiles.Count) Pick(settings.Profiles[i], false);
                handled = true;
            }
            return IntPtr.Zero;
        }

        static string StartupCommand() { return "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray"; }

        static bool StartupEnabled()
        {
            if (StorePackage.Is) return StorePackage.StartupEnabled();
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue(RunName) as string, StartupCommand(), StringComparison.OrdinalIgnoreCase);
        }

        void SetStartup(bool on)
        {
            if (StorePackage.Is)
            {
                string why = StorePackage.SetStartup(on);
                if (why != null) Notify(why);
            }
            else try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (on) k.SetValue(RunName, StartupCommand()); else k.DeleteValue(RunName, false);
            }
            catch (Exception e)
            {
                if (!(e is UnauthorizedAccessException) && !(e is System.Security.SecurityException) && !(e is IOException)) throw;
                Notify("Windows didn't allow that change: " + e.Message);
            }
            loading = true;
            Get<CheckBox>("StartupSwitch").IsChecked = StartupEnabled();
            loading = false;
        }
    }
}
