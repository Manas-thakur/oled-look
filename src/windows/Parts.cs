using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace OledLook
{
    // The app in front, and the apps with a window open.
    static class FrontApp
    {
        delegate bool WindowProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, WindowProc p, IntPtr l);

        static readonly int Self = Process.GetCurrentProcess().Id;
        const string StoreHost = "ApplicationFrameHost";   // draws the window for Store apps; the app itself is a child window

        // Null when nothing is in front, or this app is.
        public static string Name()
        {
            IntPtr h = GetForegroundWindow();
            uint pid;
            if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out pid) == 0) return null;
            string name = NameOf(pid);
            if (name == StoreHost)
            {
                string inner = null;
                EnumChildWindows(h, delegate(IntPtr c, IntPtr l)
                {
                    uint childPid;
                    GetWindowThreadProcessId(c, out childPid);
                    if (childPid != pid) inner = NameOf(childPid);
                    return inner == null;
                }, IntPtr.Zero);
                name = inner;
            }
            return pid == (uint)Self ? null : name;
        }

        static string NameOf(uint pid)
        {
            try { using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
        }

        public static List<string> Open()
        {
            SortedSet<string> names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
                using (p)
                {
                    try { if (p.Id != Self && p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle != "" && p.ProcessName != StoreHost && p.ProcessName != "explorer") names.Add(p.ProcessName); }
                    catch (InvalidOperationException) { }   // it closed while we were looking
                    catch (System.ComponentModel.Win32Exception) { }
                }
            return names.ToList();
        }
    }

    // Output against input for each channel. One line when red, green and blue agree, three when they don't.
    class CurveView : FrameworkElement
    {
        static readonly Brush Muted = Solid(0xA5, 0xA8, 0xBA), Line = Solid(0x2E, 0x31, 0x41), Text = Solid(0xEE, 0xEE, 0xF4);
        static readonly Brush[] Channel = { Solid(0xFF, 0x7A, 0x7A), Solid(0x7F, 0xE0, 0xA0), Solid(0x86, 0xAC, 0xFF) };
        Profile look = new Profile();

        static Brush Solid(byte r, byte g, byte b) { Brush s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }

        public void Show(Profile p) { look = p.Clone(); InvalidateVisual(); }

        FormattedText Label(string s, Brush b, double size, FontWeight w)
        {
            return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, w, FontStretches.Normal), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, top = 32, h = ActualHeight - top - 24;
            if (w <= 0 || h <= 0) return;
            d.DrawText(Label("Tone curve", Text, 14, FontWeights.SemiBold), new Point(0, 0));
            FormattedText bright = Label("Bright", Muted, 13, FontWeights.Normal);
            d.DrawText(Label("Dark", Muted, 13, FontWeights.Normal), new Point(0, top + h + 6));
            d.DrawText(bright, new Point(w - bright.Width, top + h + 6));
            Pen grid = new Pen(Line, 1);
            for (int i = 0; i <= 4; i++)
            {
                double gx = Math.Round(w * i / 4) + 0.5, gy = Math.Round(top + h * i / 4) + 0.5;
                d.DrawLine(grid, new Point(Math.Min(gx, w - 0.5), top), new Point(Math.Min(gx, w - 0.5), top + h));
                d.DrawLine(grid, new Point(0, gy), new Point(w, gy));
            }
            Pen reference = new Pen(Muted, 1);
            reference.DashStyle = new DashStyle(new double[] { 3, 4 }, 0);
            d.DrawLine(reference, new Point(0, top + h), new Point(w, top));
            bool split = look.Warmth > 0;
            for (int c = split ? 2 : 0; c >= 0; c--)
            {
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext s = g.Open())
                {
                    s.BeginFigure(new Point(0, top + h - Look.Curve(look, c, 0) * h), false, false);
                    for (int i = 1; i <= 64; i++) s.LineTo(new Point(w * i / 64, top + h - Look.Curve(look, c, i / 64.0) * h), true, true);
                }
                d.DrawGeometry(null, new Pen(split ? Channel[c] : Text, 2), g);
            }
        }
    }

    // One adjustment: name, value, a reset button that shows when it has been moved, and words for each end.
    class TuneRow
    {
        public readonly Slider Slider;
        public readonly StackPanel Root = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        public readonly CheckBox Switch;
        readonly TextBlock value;
        readonly Button reset;
        readonly bool signed, fill;
        public event Action Changed;

        public TuneRow(Window w, string name, string low, string high, int min, int max, string rail, bool hasSwitch)
        {
            signed = min < 0;
            fill = rail == null;
            DockPanel head = new DockPanel { Height = 24 };
            value = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 34, TextAlignment = TextAlignment.Right };
            System.Windows.Documents.Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            DockPanel.SetDock(value, Dock.Right);
            head.Children.Add(value);
            if (hasSwitch)
            {
                Switch = new CheckBox { Style = (Style)w.FindResource("Switch"), Content = name, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
                Switch.Checked += delegate { Raise(); };
                Switch.Unchecked += delegate { Raise(); };
                head.Children.Add(Switch);
            }
            else
            {
                reset = new Button { Style = (Style)w.FindResource("SmallIcon"), ToolTip = "Reset", Content = new Path { Style = (Style)w.FindResource("Glyph"), Data = (Geometry)w.FindResource("IconReset"), RenderTransform = new ScaleTransform(0.85, 0.85, 8, 8) } };
                AutomationProperties.SetName(reset, "Reset " + name);
                DockPanel.SetDock(reset, Dock.Right);
                reset.Click += delegate { Slider.Value = 0; Slider.Focus(); };
                head.Children.Add(reset);
                head.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            }
            Slider = new Slider { Minimum = min, Maximum = max };
            if (rail != null) Slider.Background = (Brush)w.FindResource(rail);
            AutomationProperties.SetName(Slider, name);
            Slider.ValueChanged += delegate { PlaceFill(); Raise(); };
            Slider.SizeChanged += delegate { PlaceFill(); };
            DockPanel ends = new DockPanel { Margin = new Thickness(0, -2, 0, 0) };
            Style caption = (Style)w.FindResource("Caption");
            TextBlock right = new TextBlock { Text = high, Style = caption };
            DockPanel.SetDock(right, Dock.Right);
            ends.Children.Add(right);
            ends.Children.Add(new TextBlock { Text = low, Style = caption });
            Root.Children.Add(head);
            Root.Children.Add(Slider);
            Root.Children.Add(ends);
        }

        void Raise() { if (Changed != null) Changed(); }

        public void Refresh(bool on)
        {
            int v = (int)Slider.Value;
            value.Text = Switch != null ? (on ? v + "%" : "Not set") : signed && v > 0 ? "+" + v : v < 0 ? "\u2212" + -v : v.ToString();
            if (reset != null) reset.Visibility = v == 0 ? Visibility.Hidden : Visibility.Visible;
            Slider.IsEnabled = on;
            PlaceFill();
        }

        // The colored part runs from zero to the handle, in either direction.
        void PlaceFill()
        {
            Border bar = Slider.Template == null ? null : Slider.Template.FindName("Fill", Slider) as Border;
            if (bar == null) return;
            double span = Slider.Maximum - Slider.Minimum, usable = Math.Max(0, Slider.ActualWidth - 18);
            double zero = Math.Max(0, -Slider.Minimum / span), at = (Slider.Value - Slider.Minimum) / span;
            bar.Margin = new Thickness(9 + Math.Min(zero, at) * usable, 0, 0, 0);
            bar.Width = fill ? Math.Abs(at - zero) * usable : 0;
        }
    }
}
