using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace OledLook
{
    public partial class MainWindow : Window
    {
        readonly IClassicDesktopStyleApplicationLifetime app;
        readonly Store store;
        readonly Settings settings;
        readonly DisplayBackend display;
        readonly BrightnessControl brightness = new(ScreenBrightness.Read, ScreenBrightness.Write);
        readonly bool hasBrightness = ScreenBrightness.Read().HasValue;
        readonly DispatcherTimer applyTimer, saveTimer, deleteTimer, watchTimer;
        readonly TrayIcon tray;
        readonly NativeMenu menu = new();

        Profile current, snapshot;
        bool loading, comparing, cleaned, deleteArmed;

        public MainWindow() { InitializeComponent(); }   // for the designer

        public MainWindow(IClassicDesktopStyleApplicationLifetime app) : this()
        {
            this.app = app;
            store = new Store(Program.Dir);
            settings = store.Load();
            display = DisplayBackend.Create(Program.Dir);

            applyTimer = Timer(25, ApplyCurrent);
            saveTimer = Timer(500, Save);
            deleteTimer = Timer(4000, DisarmDelete);
            watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            watchTimer.Tick += (_, _) => { if (!comparing && display.WasReset()) ApplyCurrent(); };

            foreach (byte g in new byte[] { 0, 4, 8, 12, 16, 22, 30, 40, 54, 72 })
                Steps.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(g, g, g)) });

            if (!display.CanSaturate) SaturationHint.Text = "Not available here. " + display.NoSaturationReason + ".";
            KeysText.Text = OperatingSystem.IsMacOS() ? "Switch from any app with Control + Option + Shift and the number shown."
                : display is X11Display ? "Switch from any app with Ctrl + Alt + Shift and the number shown."
                : "To switch with a shortcut, add one in your desktop's keyboard settings that runs: oled-look --profile 1";

            tray = new TrayIcon { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://OledLook/icon.png"))), Menu = menu, ToolTipText = "OLED Look" };
            tray.Clicked += (_, _) => Open();
            TrayIcon.SetIcons(Application.Current, new TrayIcons { tray });

            WireEvents();
            StartupBox.IsChecked = LoginItem.Enabled;
            Select((Program.StartProfile != null ? Program.FindProfile(settings, Program.StartProfile) : null) ?? settings.Find(settings.Active));
            watchTimer.Start();
            if (OperatingSystem.IsMacOS() || display is X11Display)
                HotKeys.Start(i => Dispatcher.UIThread.Post(() => { if (i < settings.Profiles.Count) Select(settings.Profiles[i]); }));
        }

        static DispatcherTimer Timer(int ms, Action act)
        {
            DispatcherTimer t = new() { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, _) => { t.Stop(); act(); };
            return t;
        }

        void WireEvents()
        {
            ProfileList.SelectionChanged += (_, _) => { if (!loading && ProfileList.SelectedItem is ListBoxItem i) Select((Profile)i.Tag); };
            foreach (Slider s in new[] { ContrastSlider, DepthSlider, SaturationSlider, WarmthSlider, BrightnessSlider }) s.ValueChanged += (_, _) => Edited();
            BrightnessBox.IsCheckedChanged += (_, _) => Edited();
            NewButton.Click += (_, _) => NewProfile();
            QuitButton.Click += (_, _) => Quit();
            UndoButton.Click += (_, _) => { current.CopyLookFrom(snapshot); ShowProfile(); ApplyCurrent(); Save(); };
            DeleteButton.Click += (_, _) => DeleteClicked();
            StartupBox.IsCheckedChanged += (_, _) =>
            {
                if (loading) return;
                string problem = LoginItem.Set(StartupBox.IsChecked == true);
                if (problem != null) StatusText.Text = problem;
                loading = true;
                StartupBox.IsChecked = LoginItem.Enabled;
                loading = false;
            };

            NameBox.LostFocus += (_, _) => Rename();
            NameBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; Rename(); FocusSelected(); }
                else if (e.Key == Key.Escape) { e.Handled = true; NameBox.Text = current.Name; FocusSelected(); }
            };

            CompareButton.AddHandler(PointerPressedEvent, (_, _) => Compare(true), RoutingStrategies.Tunnel);
            CompareButton.AddHandler(PointerReleasedEvent, (_, _) => Compare(false), RoutingStrategies.Tunnel);
            CompareButton.PointerCaptureLost += (_, _) => Compare(false);
            CompareButton.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Space) Compare(true); }, RoutingStrategies.Tunnel);
            CompareButton.AddHandler(KeyUpEvent, (_, e) => { if (e.Key == Key.Space) Compare(false); }, RoutingStrategies.Tunnel);
            CompareButton.LostFocus += (_, _) => Compare(false);

            Closing += (_, e) =>
            {
                if (cleaned || e.CloseReason != WindowCloseReason.WindowClosing) return;
                e.Cancel = true;
                Rename();
                Hide();
            };
        }

        public void Open()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        // A line sent by "oled-look --profile" and friends. The answer goes back to that command.
        public string Command(string line)
        {
            if (line == "ping") return "ok";
            if (line == "show") { Open(); return "ok"; }
            if (line == "quit") { Dispatcher.UIThread.Post(Quit); return "ok"; }
            if (!line.StartsWith("profile ")) return "Unknown request.";
            Profile p = Program.FindProfile(settings, line.Substring(8));
            if (p == null) return "There's no profile called " + line.Substring(8) + ".";
            Select(p);
            return display.Unsupported ?? "ok";
        }

        void Select(Profile p)
        {
            if (current != null) Rename();
            current = p;
            snapshot = p.Clone();
            settings.Active = p.Name;
            StatusText.Text = "";
            DisarmDelete();
            ShowProfile();
            RefreshLists();
            ApplyCurrent();
            Save();
        }

        void ShowProfile()
        {
            loading = true;
            ContrastSlider.Value = current.Contrast; DepthSlider.Value = current.Depth; SaturationSlider.Value = current.Saturation;
            WarmthSlider.Value = current.Warmth; BrightnessSlider.Value = current.Brightness; BrightnessBox.IsChecked = current.SetBrightness;
            NameBox.Text = current.Name;
            loading = false;
            bool open = !current.Locked;
            foreach (Control c in new Control[] { ContrastSlider, DepthSlider, WarmthSlider, DeleteButton, CompareButton }) c.IsEnabled = open;
            SaturationSlider.IsEnabled = open && display.CanSaturate;
            BrightnessBox.IsEnabled = open && hasBrightness;
            NameBox.IsReadOnly = !open;
            NameBox.Focusable = open;
            if (!open) StatusText.Text = "Your display with nothing applied. Choose New profile to make your own version.";
            UpdateLabels();
        }

        void UpdateLabels()
        {
            ContrastValue.Text = current.Contrast.ToString();
            DepthValue.Text = Signed(current.Depth);
            SaturationValue.Text = display.CanSaturate ? Signed(current.Saturation) : "";
            WarmthValue.Text = current.Warmth.ToString();
            BrightnessValue.Text = !hasBrightness ? "Not available here" : current.SetBrightness ? current.Brightness + "%" : "Not changed";
            BrightnessSlider.IsEnabled = hasBrightness && current.SetBrightness && !current.Locked;
            UndoButton.IsEnabled = !current.SameLook(snapshot);
        }

        static string Signed(int v) => v > 0 ? "+" + v : v < 0 ? "\u2212" + -v : "0";

        void Edited()
        {
            if (loading || current == null || current.Locked) return;
            current.Contrast = (int)Math.Round(ContrastSlider.Value); current.Depth = (int)Math.Round(DepthSlider.Value);
            current.Saturation = (int)Math.Round(SaturationSlider.Value); current.Warmth = (int)Math.Round(WarmthSlider.Value);
            current.Brightness = (int)Math.Round(BrightnessSlider.Value); current.SetBrightness = BrightnessBox.IsChecked == true;
            UpdateLabels();
            if (!applyTimer.IsEnabled) applyTimer.Start();
            saveTimer.Stop(); saveTimer.Start();
        }

        void ApplyCurrent()
        {
            if (comparing || cleaned) return;
            string problem = display.Apply(current);
            if (hasBrightness) brightness.Request(current.SetBrightness ? current.Brightness : null);
            if (problem != null) StatusText.Text = problem;
            else if (!current.Locked) StatusText.Text = "On now. Changes save automatically.";
            tray.ToolTipText = "OLED Look: " + current.Name;
        }

        void Compare(bool on)
        {
            if (comparing == on) return;
            comparing = on;
            if (on) display.Apply(settings.Profiles[0]); else ApplyCurrent();
        }

        void NewProfile()
        {
            Rename();
            Profile p = current.Clone();
            p.Locked = false;
            p.Name = settings.UniqueName("New profile");
            settings.Profiles.Add(p);
            Select(p);
            NameBox.Focus();
            NameBox.SelectAll();
        }

        void Rename()
        {
            string wanted = (NameBox.Text ?? "").Trim();
            if (current.Locked || wanted == current.Name) { NameBox.Text = current.Name; return; }
            Profile clash = settings.Find(wanted);
            if (wanted == "" || (clash != null && clash != current))
            {
                StatusText.Text = wanted == "" ? "A profile needs a name, so it's still called " + current.Name + "." : "You already have a profile called " + clash.Name + ".";
                NameBox.Text = current.Name;
                return;
            }
            current.Name = wanted;
            settings.Active = wanted;
            NameBox.Text = wanted;
            tray.ToolTipText = "OLED Look: " + wanted;
            RefreshLists();
            Save();
        }

        void DeleteClicked()
        {
            if (!deleteArmed)
            {
                deleteArmed = true;
                DeleteButton.Content = "Click again to delete";
                deleteTimer.Start();
                return;
            }
            int i = settings.Profiles.IndexOf(current);
            settings.Profiles.Remove(current);
            NameBox.Text = current.Name;
            Select(settings.Profiles[Math.Min(i, settings.Profiles.Count - 1)]);
            FocusSelected();
        }

        void DisarmDelete() { deleteTimer.Stop(); deleteArmed = false; DeleteButton.Content = "Delete profile"; }

        void FocusSelected() => (ProfileList.SelectedItem as ListBoxItem)?.Focus();

        void RefreshLists()
        {
            loading = true;
            bool hadFocus = ProfileList.IsKeyboardFocusWithin;
            ProfileList.Items.Clear();
            menu.Items.Clear();
            for (int i = 0; i < settings.Profiles.Count; i++)
            {
                Profile p = settings.Profiles[i];
                Panel row = new();
                row.Children.Add(new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 22, 0) });
                if (i < 10) row.Children.Add(new TextBlock { Text = i.ToString(), HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0.65 });
                ListBoxItem item = new() { Content = row, Tag = p };
                AutomationProperties.SetName(item, p.Name);
                ProfileList.Items.Add(item);
                if (p == current) ProfileList.SelectedItem = item;

                NativeMenuItem m = new(p.Name) { ToggleType = NativeMenuItemToggleType.Radio, IsChecked = p == current };
                m.Click += (_, _) => Select(p);
                menu.Items.Add(m);
            }
            menu.Items.Add(new NativeMenuItemSeparator());
            NativeMenuItem open = new("Open OLED Look"), quit = new("Quit and restore display");
            open.Click += (_, _) => Open();
            quit.Click += (_, _) => Quit();
            menu.Items.Add(open);
            menu.Items.Add(quit);
            loading = false;
            if (hadFocus) Dispatcher.UIThread.Post(FocusSelected);
        }

        void Save()
        {
            saveTimer.Stop();
            try { store.Save(settings); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { StatusText.Text = "Couldn't save your profiles: " + e.Message; }
        }

        public void Quit()
        {
            CleanUp();
            app.Shutdown();
        }

        // Runs once, whether the user quits, signs out or the system stops the app.
        public void CleanUp()
        {
            if (cleaned) return;
            Rename();
            Save();
            cleaned = true;
            foreach (DispatcherTimer t in new[] { applyTimer, saveTimer, deleteTimer, watchTimer }) t.Stop();
            display.Restore();
            brightness.Request(null);
            brightness.WaitIdle(3000);
            tray.IsVisible = false;
            Program.StopListening();
        }
    }
}
