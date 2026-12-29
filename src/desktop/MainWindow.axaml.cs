using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace OledLook
{
    public partial class MainWindow : Window
    {
        const int ThumbW = 112, ThumbH = 72;
        const double FadeMs = 280;
        static readonly FilePickerFileType[] FileTypes = { new("OLED Look profiles") { Patterns = new[] { "*.json" }, AppleUniformTypeIdentifiers = new[] { "public.json" }, MimeTypes = new[] { "application/json" } } };

        readonly IClassicDesktopStyleApplicationLifetime app;
        readonly Store store;
        readonly Settings settings;
        readonly AutoPilot pilot = new();
        readonly DisplayBackend display;
        readonly BrightnessControl brightness = new(ScreenBrightness.Read, ScreenBrightness.Write);
        readonly bool hasBrightness = ScreenBrightness.Read().HasValue, hasKeys, hasApps;
        readonly DispatcherTimer applyTimer, saveTimer, noticeTimer, fadeTimer, pilotTimer, watchTimer, updateTimer;
        readonly Stopwatch fadeClock = new();
        readonly TrayIcon tray;
        readonly NativeMenu menu = new();
        readonly CurveView curve = new();
        readonly Updater updater = Program.NewUpdater();
        readonly byte[] thumbBase = Scene.Render(ThumbW, ThumbH);
        readonly TuneRow contrast, depth, dim, saturation, warmth, level;

        Profile current, snapshot, shown, fadeFrom, fadeTo;
        Action undoAction;
        string frontApp, message, problem;
        bool loading, comparing, cleaned;

        public MainWindow() { InitializeComponent(); }   // for the designer

        public MainWindow(IClassicDesktopStyleApplicationLifetime app) : this()
        {
            this.app = app;
            store = new Store(Program.Dir);
            settings = store.Load();
            settings.Repair();
            display = DisplayBackend.Create(Program.Dir);
            hasKeys = hasApps = OperatingSystem.IsMacOS() || display is X11Display;

            contrast = new TuneRow("Contrast", "Flat", "Punchy", 0, 100, null, false, null);
            depth = new TuneRow("Shadows", "More detail", "Deeper", -50, 100, null, false, null);
            dim = new TuneRow("Extra dim", "Off", "Very dark", 0, 100, null, false, null);
            saturation = new TuneRow("Saturation", "Grey", "Vivid", -100, 100, "VividRail", false, display.CanSaturate ? null : display.NoSaturationReason + ".");
            warmth = new TuneRow("Warmth", "Neutral", "Candlelight", 0, 100, "WarmRail", false, null);
            level = new TuneRow("Set brightness", "Low", "Full", 5, 100, null, true, hasBrightness ? null : "This screen's brightness can't be set from here.");
            foreach (TuneRow r in new[] { contrast, depth, dim }) ToneHost.Children.Add(r.Root);
            foreach (TuneRow r in new[] { saturation, warmth, level }) ColorHost.Children.Add(r.Root);
            CurveBox.Child = curve;
            foreach (byte g in new byte[] { 0, 4, 8, 12, 16, 22, 30, 40, 54, 72 })
                Steps.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(g, g, g)) });
            Task.Run(() =>
            {
                byte[] picture = Scene.Render(960, 330);
                Dispatcher.UIThread.Post(() => SceneBox.Background = Pictures.Brush(picture, 960, 330));
            });

            applyTimer = Timer(25, () => { fadeTimer.Stop(); Show(Target()); });
            saveTimer = Timer(500, () => { Save(); RefreshLists(); });
            noticeTimer = Timer(8000, () => Notify(null));
            fadeTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => FadeStep());
            fadeTimer.Stop();
            pilotTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            pilotTimer.Tick += (_, _) => RunPilot();
            watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            watchTimer.Tick += (_, _) => { if (!comparing && !fadeTimer.IsEnabled && display.WasReset()) Show(Target()); };

            updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };   // soon after starting, then daily
            updateTimer.Tick += (_, _) => { updateTimer.Interval = TimeSpan.FromDays(1); if (settings.AutoUpdate) CheckForUpdate(false); };

            KeysText.Text = OperatingSystem.IsMacOS() ? "Control + Option + Shift + 1 to 9 picks a profile from any app. 0 turns OLED Look off and on."
                : hasKeys ? "Ctrl + Alt + Shift + 1 to 9 picks a profile from any app. 0 turns OLED Look off and on."
                : "On Wayland, add a shortcut in your desktop's keyboard settings that runs: oled-look --profile 1";
            if (!hasApps) AppsText.Text = "Not available on Wayland, which doesn't tell apps what is in front.";
            if (!display.CanFade) FadeText.Text = "Not available here. This desktop applies changes too slowly to fade.";
            VersionText.Text = "OLED Look " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + ". Free and open source under the MIT license.";

            tray = new TrayIcon { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://OledLook/icon.png"))), Menu = menu, ToolTipText = "OLED Look" };
            tray.Clicked += (_, _) => Open();
            TrayIcon.SetIcons(Application.Current, new TrayIcons { tray });

            StartupSwitch.IsChecked = LoginItem.Enabled;
            FadeSwitch.IsChecked = settings.Fade && display.CanFade;
            FadeSwitch.IsEnabled = display.CanFade;
            KeysSwitch.IsChecked = settings.Shortcuts && hasKeys;
            KeysSwitch.IsEnabled = hasKeys;
            UpdateSwitch.IsChecked = settings.AutoUpdate;
            if (OperatingSystem.IsLinux() && DesktopUpdate.FileFor("0.0.0") == null) UpdateText.Text = "Tells you when there is a new version on GitHub. Your package manager installs it.";
            WireEvents();
            SetKeys(settings.Shortcuts);
            RefreshAutomation();

            Profile asked = Program.StartProfile == null ? null : Program.FindProfile(settings, Program.StartProfile);
            if (asked != null || Program.StartOn)
            {
                pilot.Step(settings, DateTime.Now, null);   // what was asked for wins until the next scheduled change
                settings.Off = asked != null && asked.Locked;
            }
            OpenProfile(asked == null || asked.Locked ? settings.Current : asked, false);
            RunPilot();
            pilotTimer.Start();
            watchTimer.Start();
            updateTimer.Start();
            if (store.Problem != null) Notify(store.Problem);
        }

        static DispatcherTimer Timer(int ms, Action act)
        {
            DispatcherTimer t = new() { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, _) => { t.Stop(); act(); };
            return t;
        }

        void Toggled(CheckBox box, Action<bool> act) => box.IsCheckedChanged += (_, _) => { if (!loading) act(box.IsChecked == true); };

        void WireEvents()
        {
            ProfileList.SelectionChanged += (_, _) => { if (!loading && ProfileList.SelectedItem is ListBoxItem i) Pick((Profile)i.Tag); };
            // Clicking the profile that is already selected still leaves the other pages.
            ProfileList.AddHandler(PointerReleasedEvent, (_, _) => { if (ProfileList.SelectedItem != null) GoTo(ProfilePage); }, RoutingStrategies.Tunnel);
            ProfileList.AddHandler(KeyDownEvent, (_, e) => { if (e.Key is Key.Enter or Key.Space) GoTo(ProfilePage); }, RoutingStrategies.Tunnel);
            foreach (TuneRow r in new[] { contrast, depth, dim, saturation, warmth, level }) r.Changed += Edited;
            NavAutomation.IsCheckedChanged += (_, _) => { if (NavAutomation.IsChecked == true) GoTo(AutomationPage); };
            NavSettings.IsCheckedChanged += (_, _) => { if (NavSettings.IsChecked == true) GoTo(SettingsPage); };
            NewButton.Click += (_, _) => AddProfile(new Profile { Name = settings.UniqueName("New profile") }, settings.Profiles.Count);
            MoreButton.Click += (_, _) => MoreMenu();
            Toggled(OnSwitch, on => SetOff(!on));
            UndoButton.Click += (_, _) => { if (undoAction != null) undoAction(); else UndoEdits(); };

            Toggled(StartupSwitch, on =>
            {
                string why = LoginItem.Set(on);
                if (why != null) Notify(why);
                loading = true;
                StartupSwitch.IsChecked = LoginItem.Enabled;
                loading = false;
            });
            Toggled(FadeSwitch, on => { settings.Fade = on; Save(); });
            Toggled(KeysSwitch, on => { settings.Shortcuts = on; SetKeys(on); Save(); });
            ExportButton.Click += (_, _) => Export(settings.Profiles, "OLED Look profiles");
            ImportButton.Click += (_, _) => Import();
            Toggled(UpdateSwitch, on => { settings.AutoUpdate = on; Save(); if (on) CheckForUpdate(false); });
            UpdateButton.Click += (_, _) =>
            {
                if (updater.Installed != null) Restart(true);
                else if (updater.Available != null) _ = Launcher.LaunchUriAsync(new Uri(Updater.Page));
                else CheckForUpdate(true);
            };
            ReleasesButton.Click += (_, _) => _ = Launcher.LaunchUriAsync(new Uri(Updater.Page));
            QuitButton.Click += (_, _) => Quit();

            Toggled(ScheduleSwitch, on =>
            {
                settings.ScheduleOn = on;
                if (on && settings.Schedule.Count == 0)
                {
                    settings.Schedule.Add(new ScheduleEntry { Time = "07:00", Profile = settings.Active });
                    settings.Schedule.Add(new ScheduleEntry { Time = "21:00", Profile = (settings.Find("Reading") ?? current).Name });
                }
                AutomationChanged();
            });
            AddTimeButton.Click += (_, _) => { settings.Schedule.Add(new ScheduleEntry { Time = "12:00", Profile = settings.Active }); AutomationChanged(); };
            Toggled(AppsSwitch, on => { settings.AppsOn = on; AutomationChanged(); });
            AddAppButton.Click += (_, _) => AppMenu();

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
            switch (line)
            {
                case "ping": return "ok";
                case "show": Open(); return "ok";
                case "on": if (settings.Off) SetOff(false); return display.Unsupported ?? "ok";
                case "restart": Dispatcher.UIThread.Post(() => Restart(IsVisible)); return "ok";
                case "off": if (!settings.Off) SetOff(true); return "ok";
                case "toggle": SetOff(!settings.Off); return display.Unsupported ?? "ok";
            }
            if (!line.StartsWith("profile ")) return "Unknown request.";
            Profile p = Program.FindProfile(settings, line.Substring(8));
            if (p == null) return "There's no profile called " + line.Substring(8) + ".";
            if (p.Locked) SetOff(true); else Pick(p, false);
            return display.Unsupported ?? "ok";
        }

        void GoTo(Control page)
        {
            foreach (Control p in new Control[] { ProfilePage, AutomationPage, SettingsPage }) p.IsVisible = p == page;
            ProfileList.Classes.Set("away", page != ProfilePage);
            NavAutomation.IsChecked = page == AutomationPage;
            NavSettings.IsChecked = page == SettingsPage;
            UpdateUndo();
        }

        // ---- what the screen shows

        Profile Target() => settings.Off || comparing ? settings.Original : current;

        void Show(Profile p)
        {
            if (cleaned) return;
            problem = display.Apply(p);
            shown = p.Clone();
            ShowNotice();
        }

        // Moves the screen to the current target, fading if the user wants that.
        void Update()
        {
            Profile to = Target();
            if (!comparing) RequestBrightness();
            tray.ToolTipText = settings.Off ? "OLED Look: off" : "OLED Look: " + current.Name;
            fadeTimer.Stop();
            if (shown == null || comparing || !settings.Fade || !display.CanFade) { Show(to); return; }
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

        void RequestBrightness()
        {
            if (hasBrightness) brightness.Request(!settings.Off && current.SetBrightness ? current.Brightness : null);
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
            OpenProfile(p, goToPage);
        }

        void OpenProfile(Profile p, bool goToPage)
        {
            if (current != null && settings.Profiles.Contains(current)) Rename();
            current = p;
            snapshot = p.Clone();
            settings.Active = p.Name;
            Notify(null);
            ShowProfile();
            RefreshLists();
            if (goToPage) GoTo(ProfilePage);
            Update();
            Save();
        }

        void ShowProfile()
        {
            loading = true;
            contrast.Slider.Value = current.Contrast; depth.Slider.Value = current.Depth; dim.Slider.Value = current.Dim;
            saturation.Slider.Value = current.Saturation; warmth.Slider.Value = current.Warmth;
            level.Slider.Value = current.Brightness; level.Switch.IsChecked = current.SetBrightness;
            NameBox.Text = current.Name;
            OnSwitch.IsChecked = !settings.Off;
            OnSwitch.Content = settings.Off ? "Off" : "On";
            Tuning.IsEnabled = !settings.Off;
            CompareButton.IsEnabled = !settings.Off;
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
            UndoButton.Content = undoAction != null ? "Undo delete" : "Undo changes";
            UndoButton.IsVisible = undoAction != null || (ProfilePage.IsVisible && current != null && !current.SameLook(snapshot));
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
            if (NoticeText.Text != text) NoticeText.Text = text;
        }

        void Edited()
        {
            if (loading || current == null) return;
            static int V(TuneRow r) => (int)Math.Round(r.Slider.Value);
            current.Contrast = V(contrast); current.Depth = V(depth); current.Dim = V(dim);
            current.Saturation = V(saturation); current.Warmth = V(warmth);
            current.Brightness = V(level); current.SetBrightness = level.Switch.IsChecked == true;
            UpdateLabels();
            RequestBrightness();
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

        void AddProfile(Profile p, int at)
        {
            Rename();
            settings.Profiles.Insert(at, p);
            Pick(p);
            NameBox.Focus();
            NameBox.SelectAll();
        }

        void Rename()
        {
            string wanted = (NameBox.Text ?? "").Trim();
            if (wanted == current.Name) { NameBox.Text = current.Name; return; }
            Profile clash = settings.Find(wanted);
            if (wanted == "" || (clash != null && clash != current))
            {
                Notify(wanted == "" ? "A profile needs a name, so it's still called " + current.Name + "." : "The name " + clash.Name + " is already taken.");
                NameBox.Text = current.Name;
                return;
            }
            settings.Rename(current, wanted);
            NameBox.Text = wanted;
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
            OpenProfile(settings.Profiles[Math.Min(at, settings.Profiles.Count - 1)], true);
            RefreshAutomation();
            Notify(gone.Name + " is deleted.", () =>
            {
                gone.Name = settings.UniqueName(gone.Name);
                settings.Profiles.Insert(Math.Min(at, settings.Profiles.Count), gone);
                settings.Schedule = times.Where(e => settings.Find(e.Profile) != null).ToList();
                settings.Apps = rules.Where(r => settings.Find(r.Profile) != null).ToList();
                RefreshAutomation();
                OpenProfile(gone, true);
            });
            FocusSelected();
        }

        void MoreMenu()
        {
            MenuFlyout m = new() { Placement = PlacementMode.BottomEdgeAlignedRight };
            int at = settings.Profiles.IndexOf(current);
            AddItem(m, "Duplicate", true, () => { Profile p = current.Clone(); p.Name = settings.UniqueName(current.Name + " copy"); AddProfile(p, at + 1); });
            AddItem(m, "Move up", at > 1, () => { settings.Move(current, -1); RefreshLists(); Save(); });
            AddItem(m, "Move down", at < settings.Profiles.Count - 1, () => { settings.Move(current, 1); RefreshLists(); Save(); });
            AddItem(m, "Export this profile", true, () => Export(new[] { current }, current.Name));
            AddItem(m, "Delete", settings.Profiles.Count > 2, Delete);
            m.ShowAt(MoreButton);
        }

        static void AddItem(MenuFlyout m, string text, bool enabled, Action act)
        {
            MenuItem i = new() { Header = text.Replace("_", "__"), IsEnabled = enabled };
            i.Click += (_, _) => act();
            m.Items.Add(i);
        }

        void FocusSelected() => (ProfileList.SelectedItem as ListBoxItem)?.Focus();

        void RefreshLists()
        {
            loading = true;
            bool hadFocus = ProfileList.IsKeyboardFocusWithin;
            ProfileList.Items.Clear();
            menu.Items.Clear();
            NativeMenuItem on = new("On") { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = !settings.Off };
            on.Click += (_, _) => SetOff(!settings.Off);
            menu.Items.Add(on);
            menu.Items.Add(new NativeMenuItemSeparator());
            for (int i = 1; i < settings.Profiles.Count; i++)
            {
                Profile p = settings.Profiles[i];
                DockPanel row = new();
                row.Children.Add(new Border
                {
                    Width = 56, Height = 36, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 12, 0),
                    Background = Pictures.Brush(Scene.Apply(thumbBase, p), ThumbW, ThumbH)
                });
                if (i < 10)
                {
                    TextBlock key = new() { Text = i.ToString(), Classes = { "caption" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
                    DockPanel.SetDock(key, Dock.Right);
                    row.Children.Add(key);
                }
                StackPanel words = new() { VerticalAlignment = VerticalAlignment.Center };
                words.Children.Add(new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = p == current ? FontWeight.SemiBold : FontWeight.Normal });
                words.Children.Add(new TextBlock { Text = p.Summary(), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Classes = { "caption" } });
                row.Children.Add(words);
                ListBoxItem item = new() { Content = row, Tag = p };
                AutomationProperties.SetName(item, p.Name);
                ProfileList.Items.Add(item);
                if (p == current) ProfileList.SelectedItem = item;

                NativeMenuItem m = new(p.Name) { ToggleType = NativeMenuItemToggleType.Radio, IsChecked = p == current && !settings.Off };
                m.Click += (_, _) => Pick(p);
                menu.Items.Add(m);
            }
            menu.Items.Add(new NativeMenuItemSeparator());
            NativeMenuItem open = new("Open OLED Look"), quit = new("Quit and restore display");
            open.Click += (_, _) => Open();
            quit.Click += (_, _) => Quit();
            if (updater.Installed != null)
            {
                NativeMenuItem restart = new("Restart to finish updating");
                restart.Click += (_, _) => Restart(false);
                menu.Items.Add(restart);
            }
            menu.Items.Add(open);
            menu.Items.Add(quit);
            loading = false;
            if (hadFocus) Dispatcher.UIThread.Post(FocusSelected);
        }

        void Save()
        {
            saveTimer.Stop();
            try { store.Save(settings); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Notify("Couldn't save your profiles: " + e.Message); }
        }

        async void Export(IEnumerable<Profile> which, string name)
        {
            string text = ProfileFile.Write(which);
            IStorageFile f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export profiles", SuggestedFileName = string.Concat(name.Split(System.IO.Path.GetInvalidFileNameChars())) + ".json",
                DefaultExtension = "json", FileTypeChoices = FileTypes
            });
            string path = f?.TryGetLocalPath();
            if (f == null) return;
            if (path == null) { Notify("Choose a folder on this computer."); return; }
            try { File.WriteAllText(path, text); Notify("Saved to " + path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Notify("Couldn't save the file: " + e.Message); }
        }

        async void Import()
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import profiles", FileTypeFilter = FileTypes });
            if (files.Count == 0) return;
            string path = files[0].TryGetLocalPath();
            if (path == null) { Notify("Choose a file on this computer."); return; }
            try
            {
                List<Profile> added = ProfileFile.AddTo(settings, File.ReadAllText(path));
                RefreshLists();
                RefreshAutomation();
                Save();
                Notify(added.Count == 0 ? "That file has no OLED Look profiles in it." : "Added " + string.Join(", ", added.Select(p => p.Name)) + ".");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Notify("Couldn't open the file: " + e.Message); }
        }

        // Asked for by the user, it always answers. Otherwise it only speaks up when there is a new version.
        async void CheckForUpdate(bool asked)
        {
            UpdateButton.IsEnabled = false;
            if (asked) Notify("Checking for a new version.");
            string installed = updater.Installed, available = updater.Available;
            string result = await Task.Run(updater.Check);
            if (cleaned) return;
            UpdateButton.IsEnabled = true;
            if (updater.Failed) updateTimer.Interval = TimeSpan.FromHours(1);   // it may just be offline
            UpdateButton.Content = updater.Installed != null ? "Restart to update" : updater.Available != null ? "Get the new version" : "Check for updates";
            bool news = updater.Installed != installed || updater.Available != available;
            if (asked || news) Notify(result);
            if (news) RefreshLists();
        }

        public void Hiccup() { loading = false; Notify("Something went wrong just now, but OLED Look is still running."); }

        // Only when the app can't go on.
        public void PutBack()
        {
            try { display.Restore(); }
            catch (Exception e) { Trouble.Log(e); }
        }

        async void Restart(bool show)
        {
            string why = await Task.Run(() => DesktopUpdate.Start(show));
            if (cleaned) return;
            if (why == null) Quit(); else Notify("Quit OLED Look and open it again to finish updating. " + why);
        }

        public void Quit()
        {
            if (cleaned) return;   // already on its way out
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
            foreach (DispatcherTimer t in new[] { applyTimer, saveTimer, noticeTimer, fadeTimer, pilotTimer, watchTimer, updateTimer }) t.Stop();
            SetKeys(false);
            display.Restore();
            brightness.Request(null);
            brightness.WaitIdle(3000);
            tray.IsVisible = false;
            Program.StopListening();
        }

        // ---- automation

        void RunPilot()
        {
            if (settings.Off || comparing) return;
            if (hasApps && settings.AppsOn && settings.Apps.Count > 0) frontApp = FrontApp.Name() ?? frontApp;   // opening this window doesn't count as leaving a game
            Profile p = pilot.Step(settings, DateTime.Now, frontApp);
            if (p != null) OpenProfile(p, false);
        }

        void AutomationChanged()
        {
            RefreshAutomation();
            Save();
            RunPilot();
        }

        void RefreshAutomation()
        {
            bool apps = settings.AppsOn && hasApps;
            loading = true;
            ScheduleSwitch.IsChecked = settings.ScheduleOn;
            AppsSwitch.IsChecked = apps;
            AppsSwitch.IsEnabled = hasApps;
            loading = false;
            ScheduleRows.IsEnabled = AddTimeButton.IsEnabled = settings.ScheduleOn;
            ScheduleRows.Opacity = settings.ScheduleOn ? 1 : 0.5;
            AppRows.IsEnabled = AddAppButton.IsEnabled = apps;
            AppRows.Opacity = apps ? 1 : 0.5;
            ScheduleRows.Children.Clear();
            AppRows.Children.Clear();
            foreach (ScheduleEntry e in settings.Schedule.OrderBy(e => e.At()))
            {
                TextBox time = new() { Text = e.Time, Width = 110, Margin = new Thickness(0, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(time, "Start time");
                void Commit()
                {
                    if (time.Text == e.Time) return;
                    if (DateTime.TryParse(time.Text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t)) { e.Time = time.Text = t.ToString("HH:mm", CultureInfo.InvariantCulture); AutomationChanged(); }
                    else { time.Text = e.Time; Notify("Type a time like 21:30 or 9:30 PM."); }
                }
                time.LostFocus += (_, _) => Commit();
                time.KeyDown += (_, k) => { if (k.Key == Key.Enter) { k.Handled = true; Commit(); } };
                ScheduleRows.Children.Add(RuleRow(time, e.Profile, "Remove this time", p => e.Profile = p, () => settings.Schedule.Remove(e)));
            }
            foreach (AppRule r in settings.Apps)
            {
                TextBlock name = new() { Text = r.App, Width = 200, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                AppRows.Children.Add(RuleRow(name, r.Profile, "Remove " + r.App, p => r.Profile = p, () => settings.Apps.Remove(r)));
            }
        }

        Control RuleRow(Control first, string profile, string removeText, Action<string> choose, Action remove)
        {
            DockPanel row = new() { Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(first);
            Button x = Pictures.IconButton("IconClose", removeText, false);
            x.Margin = new Thickness(8, 0, 0, 0);
            x.Click += (_, _) => { remove(); AutomationChanged(); };
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
            ComboBox box = new() { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = settings.Profiles.Skip(1).Select(p => p.Name).ToList(), SelectedItem = settings.Find(profile).Name };
            AutomationProperties.SetName(box, "Profile");
            box.SelectionChanged += (_, _) => { if (box.SelectedItem is string s) { choose(s); Save(); RunPilot(); } };
            row.Children.Add(box);
            return row;
        }

        void AppMenu()
        {
            MenuFlyout m = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (string name in FrontApp.Open().Where(n => !settings.Apps.Any(r => string.Equals(r.App, n, StringComparison.OrdinalIgnoreCase))))
                AddItem(m, name, true, () => { settings.Apps.Add(new AppRule { App = name, Profile = settings.Active }); AutomationChanged(); });
            if (m.Items.Count == 0) AddItem(m, "Open the app first, then come back here", false, () => { });
            m.ShowAt(AddAppButton);
        }

        void SetKeys(bool on)
        {
            if (!hasKeys) return;
            HotKeys.Stop();
            if (on) HotKeys.Start(i => Dispatcher.UIThread.Post(() =>
            {
                if (i == 0) SetOff(!settings.Off); else if (i < settings.Profiles.Count) Pick(settings.Profiles[i], false);
            }));
        }
    }
}
