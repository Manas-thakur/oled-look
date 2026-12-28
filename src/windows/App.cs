using System;
using System.Collections.Generic;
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
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("OLED Look")]
[assembly: AssemblyProduct("OLED Look")]


namespace OledLook
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            bool first;
            using (Mutex mutex = new Mutex(true, "Local\\OledLook.Running", out first))
            using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\OledLook.Show"))
            {
                if (!first) { show.Set(); return; }
                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    Controller c = new Controller(app);
                    ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(c.ShowWindow)); }, null, -1, false);
                    if (!args.Contains("--tray")) c.ShowWindow();
                    app.Run();
                }
                catch (Exception e)
                {
                    MessageBox.Show("OLED Look had to stop.\n\n" + e.Message, "OLED Look", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }

    class Controller
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "OledLook";

        readonly Application app;
        readonly Window win;
        readonly DisplayEngine engine;
        readonly BrightnessControl brightness = new BrightnessControl(WmiBrightness.Read, WmiBrightness.Write);
        readonly Store store;
        readonly Settings settings;
        readonly WF.NotifyIcon tray;
        readonly DispatcherTimer applyTimer, saveTimer, reapplyTimer, deleteTimer;
        readonly IntPtr handle;

        readonly ListBox list;
        readonly TextBox nameBox;
        readonly TextBlock status;
        readonly Button undo, delete, compare;
        readonly CheckBox brightnessBox, startupBox;
        readonly Slider contrast, depth, saturation, warmth, level;

        Profile current, snapshot;
        bool loading, comparing, quitting, deleteArmed;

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
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "oled-look");
            store = new Store(dir);
            settings = store.Load();
            engine = new DisplayEngine(dir);

            using (Stream s = Resource("MainWindow.xaml")) win = (Window)XamlReader.Load(s);
            using (Stream s = Resource("app.ico")) win.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(s,
                System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);

            list = Get<ListBox>("ProfileList"); nameBox = Get<TextBox>("NameBox"); status = Get<TextBlock>("StatusText");
            undo = Get<Button>("UndoButton"); delete = Get<Button>("DeleteButton"); compare = Get<Button>("CompareButton");
            brightnessBox = Get<CheckBox>("BrightnessBox"); startupBox = Get<CheckBox>("StartupBox");
            contrast = Get<Slider>("ContrastSlider"); depth = Get<Slider>("DepthSlider"); saturation = Get<Slider>("SaturationSlider");
            warmth = Get<Slider>("WarmthSlider"); level = Get<Slider>("BrightnessSlider");

            applyTimer = Timer(25, ApplyCurrent);
            saveTimer = Timer(500, Save);
            reapplyTimer = Timer(2500, ApplyCurrent);
            deleteTimer = Timer(4000, DisarmDelete);

            foreach (int g in new[] { 0, 4, 8, 12, 16, 22, 30, 40, 54, 72 })
                Get<Panel>("Steps").Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb((byte)g, (byte)g, (byte)g)) });

            handle = new WindowInteropHelper(win).EnsureHandle();
            int dark = 1;
            DwmSetWindowAttribute(handle, 20, ref dark, 4);
            HwndSource.FromHwnd(handle).AddHook(Hook);
            RegisterKeys();

            tray = new WF.NotifyIcon();
            using (Stream s = Resource("app.ico")) tray.Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize);
            tray.ContextMenuStrip = new WF.ContextMenuStrip();
            tray.MouseClick += delegate(object o, WF.MouseEventArgs e) { if (e.Button == WF.MouseButtons.Left) ShowWindow(); };
            tray.Visible = true;

            WireEvents();
            startupBox.IsChecked = StartupEnabled();
            Select(settings.Find(settings.Active));
            // Graphics drivers can reset the curve shortly after sign-in.
            reapplyTimer.Start();
        }

        void WireEvents()
        {
            list.SelectionChanged += delegate
            {
                ListBoxItem item = list.SelectedItem as ListBoxItem;
                if (!loading && item != null) Select((Profile)item.Tag);
            };
            foreach (Slider s in new[] { contrast, depth, saturation, warmth, level }) s.ValueChanged += delegate { Edited(); };
            brightnessBox.Click += delegate { Edited(); };
            Get<Button>("NewButton").Click += delegate { NewProfile(); };
            undo.Click += delegate { current.CopyLookFrom(snapshot); ShowProfile(); ApplyCurrent(); Save(); };
            delete.Click += delegate { DeleteClicked(); };
            startupBox.Click += delegate { SetStartup(startupBox.IsChecked == true); };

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
            SystemEvents.SessionSwitch += delegate(object o, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) ReapplySoon(); };
            app.SessionEnding += delegate { Save(); quitting = true; };
        }

        void ReapplySoon() { app.Dispatcher.BeginInvoke(new Action(delegate { reapplyTimer.Stop(); reapplyTimer.Start(); })); }

        public void ShowWindow()
        {
            win.Show();
            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
            win.Activate();
        }

        // ---- profiles

        void Select(Profile p)
        {
            if (current != null) Rename();
            current = p;
            snapshot = p.Clone();
            settings.Active = p.Name;
            status.Text = "";
            DisarmDelete();
            ShowProfile();
            RefreshLists();
            ApplyCurrent();
            Save();
        }

        void ShowProfile()
        {
            loading = true;
            contrast.Value = current.Contrast; depth.Value = current.Depth; saturation.Value = current.Saturation;
            warmth.Value = current.Warmth; level.Value = current.Brightness; brightnessBox.IsChecked = current.SetBrightness;
            nameBox.Text = current.Name;
            loading = false;
            bool open = !current.Locked;
            foreach (Control c in new Control[] { contrast, depth, saturation, warmth, brightnessBox, delete, compare }) c.IsEnabled = open;
            nameBox.IsReadOnly = !open;
            nameBox.Focusable = open;
            if (!open) status.Text = "Your display with nothing applied. Choose New profile to make your own version.";
            UpdateLabels();
        }

        void UpdateLabels()
        {
            Get<TextBlock>("ContrastValue").Text = current.Contrast.ToString();
            Get<TextBlock>("DepthValue").Text = Signed(current.Depth);
            Get<TextBlock>("SaturationValue").Text = Signed(current.Saturation);
            Get<TextBlock>("WarmthValue").Text = current.Warmth.ToString();
            Get<TextBlock>("BrightnessValue").Text = current.SetBrightness ? current.Brightness + "%" : "Not changed";
            level.IsEnabled = current.SetBrightness && !current.Locked;
            undo.IsEnabled = !current.SameLook(snapshot);
        }

        static string Signed(int v) { return v > 0 ? "+" + v : v < 0 ? "\u2212" + -v : "0"; }

        void Edited()
        {
            if (loading || current.Locked) return;
            current.Contrast = (int)contrast.Value; current.Depth = (int)depth.Value; current.Saturation = (int)saturation.Value;
            current.Warmth = (int)warmth.Value; current.Brightness = (int)level.Value; current.SetBrightness = brightnessBox.IsChecked == true;
            UpdateLabels();
            if (!applyTimer.IsEnabled) applyTimer.Start();
            saveTimer.Stop(); saveTimer.Start();
        }

        void ApplyCurrent()
        {
            if (comparing) return;
            string problem = engine.Apply(current);
            brightness.Request(current.SetBrightness ? current.Brightness : (int?)null);
            if (problem != null) status.Text = problem;
            else if (!current.Locked) status.Text = "On now. Changes save automatically.";
            tray.Text = "OLED Look: " + current.Name;
        }

        void Compare(bool on)
        {
            if (comparing == on) return;
            comparing = on;
            if (on) engine.Apply(settings.Profiles[0]); else ApplyCurrent();
        }

        void NewProfile()
        {
            Rename();
            Profile p = current.Clone();
            p.Locked = false;
            p.Name = settings.UniqueName("New profile");
            settings.Profiles.Add(p);
            Select(p);
            nameBox.Focus();
            nameBox.SelectAll();
        }

        void Rename()
        {
            string wanted = nameBox.Text.Trim();
            if (current.Locked || wanted == current.Name) { nameBox.Text = current.Name; return; }
            Profile clash = settings.Find(wanted);
            if (wanted == "" || (clash != null && clash != current))
            {
                status.Text = wanted == "" ? "A profile needs a name, so it's still called " + current.Name + "." : "You already have a profile called " + clash.Name + ".";
                nameBox.Text = current.Name;
                return;
            }
            current.Name = wanted;
            settings.Active = wanted;
            nameBox.Text = wanted;
            tray.Text = "OLED Look: " + wanted;
            RefreshLists();
            Save();
        }

        void DeleteClicked()
        {
            if (!deleteArmed)
            {
                deleteArmed = true;
                delete.Content = "Click again to delete";
                deleteTimer.Start();
                return;
            }
            int i = settings.Profiles.IndexOf(current);
            settings.Profiles.Remove(current);
            nameBox.Text = current.Name;
            Select(settings.Profiles[Math.Min(i, settings.Profiles.Count - 1)]);
            FocusSelected();
        }

        void DisarmDelete() { deleteTimer.Stop(); deleteArmed = false; delete.Content = "Delete profile"; }

        void FocusSelected()
        {
            ListBoxItem item = list.SelectedItem as ListBoxItem;
            if (item != null) item.Focus();
        }

        void RefreshLists()
        {
            loading = true;
            bool hadFocus = list.IsKeyboardFocusWithin;
            list.Items.Clear();
            WF.ContextMenuStrip menu = tray.ContextMenuStrip;
            menu.Items.Clear();
            for (int i = 0; i < settings.Profiles.Count; i++)
            {
                Profile p = settings.Profiles[i];
                Grid g = new Grid();
                g.Children.Add(new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 22, 0) });
                if (i < 10) g.Children.Add(new TextBlock { Text = i.ToString(), HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0.65 });
                ListBoxItem item = new ListBoxItem { Content = g, Tag = p, IsSelected = p == current };
                AutomationProperties.SetName(item, p.Name);
                list.Items.Add(item);
                if (p == current) { list.SelectedItem = item; list.ScrollIntoView(item); }

                WF.ToolStripMenuItem m = new WF.ToolStripMenuItem(p.Name.Replace("&", "&&"));
                m.Checked = p == current;
                m.Click += delegate { Select(p); };
                menu.Items.Add(m);
            }
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Open OLED Look", null, delegate { ShowWindow(); });
            menu.Items.Add("Quit and restore display", null, delegate { Quit(); });
            loading = false;
            if (hadFocus) { list.UpdateLayout(); FocusSelected(); }
        }

        void Save()
        {
            saveTimer.Stop();
            try { store.Save(settings); }
            catch (IOException e) { status.Text = "Couldn't save your profiles: " + e.Message; }
            catch (UnauthorizedAccessException e) { status.Text = "Couldn't save your profiles: " + e.Message; }
        }

        void Quit()
        {
            Rename();
            Save();
            quitting = true;
            foreach (DispatcherTimer t in new[] { applyTimer, saveTimer, reapplyTimer, deleteTimer }) t.Stop();
            for (int i = 0; i < 10; i++) UnregisterHotKey(handle, i + 1);
            engine.Restore();
            brightness.Request(null);
            brightness.WaitIdle(3000);
            tray.Visible = false;
            tray.Dispose();
            app.Shutdown();
        }

        // ---- shortcuts and startup

        void RegisterKeys()
        {
            // Ctrl+Alt alone is AltGr on many keyboards, so Shift is added to keep symbols such as the rupee sign working.
            List<string> taken = new List<string>();
            for (int i = 0; i < 10; i++)
                if (!RegisterHotKey(handle, i + 1, 0x4000 | 1 | 2 | 4, (uint)('0' + i))) taken.Add(i.ToString());
            if (taken.Count > 0)
                Get<TextBlock>("KeysText").Text += " Another app is already using: " + string.Join(", ", taken) + ".";
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312)
            {
                int i = w.ToInt32() - 1;
                if (i >= 0 && i < settings.Profiles.Count) Select(settings.Profiles[i]);
                handled = true;
            }
            return IntPtr.Zero;
        }

        static string StartupCommand() { return "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray"; }

        static bool StartupEnabled()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue(RunName) as string, StartupCommand(), StringComparison.OrdinalIgnoreCase);
        }

        void SetStartup(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (on) k.SetValue(RunName, StartupCommand()); else k.DeleteValue(RunName, false);
            }
            catch (Exception e)
            {
                if (!(e is UnauthorizedAccessException) && !(e is System.Security.SecurityException) && !(e is IOException)) throw;
                status.Text = "Windows didn't allow that change: " + e.Message;
            }
            startupBox.IsChecked = StartupEnabled();
        }
    }
}
