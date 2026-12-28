using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Glyph = Avalonia.Controls.Shapes.Path;

namespace OledLook
{
    static class Pictures
    {
        public static T Find<T>(string key) => (T)Application.Current.FindResource(key);

        public static IBrush Brush(byte[] px, int w, int h)
        {
            WriteableBitmap b = new(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (ILockedFramebuffer l = b.Lock())
                for (int y = 0; y < h; y++) Marshal.Copy(px, y * w * 4, l.Address + y * l.RowBytes, w * 4);
            return new ImageBrush(b) { Stretch = Stretch.UniformToFill };
        }

        public static Button IconButton(string icon, string name, bool small)
        {
            Button b = new() { Content = new Glyph { Data = Find<Geometry>(icon), Classes = { "glyph" } }, Classes = { "icon" } };
            if (small)
            {
                b.Classes.Add("small");
                ((Glyph)b.Content).RenderTransform = new ScaleTransform(0.85, 0.85);
            }
            ToolTip.SetTip(b, name);
            AutomationProperties.SetName(b, name);
            return b;
        }
    }

    // Output against input for each channel. One line when red, green and blue agree, three when they don't.
    class CurveView : Control
    {
        static readonly Color[] Channel = { Color.FromRgb(0xFF, 0x7A, 0x7A), Color.FromRgb(0x7F, 0xE0, 0xA0), Color.FromRgb(0x86, 0xAC, 0xFF) };
        readonly IBrush muted = Pictures.Find<IBrush>("Muted"), line = Pictures.Find<IBrush>("Line"), text = Pictures.Find<IBrush>("Text");
        Profile look = new();

        public void Show(Profile p) { look = p.Clone(); InvalidateVisual(); }

        FormattedText Label(string s, IBrush b, double size, FontWeight w) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty), FontStyle.Normal, w), size, b);

        public override void Render(DrawingContext d)
        {
            double w = Bounds.Width, top = 32, h = Bounds.Height - top - 24;
            if (w <= 0 || h <= 0) return;
            d.DrawText(Label("Tone curve", text, 14, FontWeight.SemiBold), new Point(0, 0));
            FormattedText bright = Label("Bright", muted, 13, FontWeight.Normal);
            d.DrawText(Label("Dark", muted, 13, FontWeight.Normal), new Point(0, top + h + 6));
            d.DrawText(bright, new Point(w - bright.Width, top + h + 6));
            Pen grid = new(line, 1);
            for (int i = 0; i <= 4; i++)
            {
                double gx = Math.Min(Math.Round(w * i / 4) + 0.5, w - 0.5), gy = Math.Round(top + h * i / 4) + 0.5;
                d.DrawLine(grid, new Point(gx, top), new Point(gx, top + h));
                d.DrawLine(grid, new Point(0, gy), new Point(w, gy));
            }
            d.DrawLine(new Pen(muted, 1, new DashStyle(new double[] { 3, 4 }, 0)), new Point(0, top + h), new Point(w, top));
            bool split = look.Warmth > 0;
            for (int c = split ? 2 : 0; c >= 0; c--)
            {
                StreamGeometry g = new();
                using (StreamGeometryContext s = g.Open())
                {
                    s.BeginFigure(new Point(0, top + h - Look.Curve(look, c, 0) * h), false);
                    for (int i = 1; i <= 64; i++) s.LineTo(new Point(w * i / 64, top + h - Look.Curve(look, c, i / 64.0) * h));
                    s.EndFigure(false);
                }
                d.DrawGeometry(null, new Pen(split ? new SolidColorBrush(Channel[c]) : text, 2), g);
            }
        }
    }

    // One adjustment: name, value, a reset button that shows when it has been moved, and words for each end.
    class TuneRow
    {
        public readonly Slider Slider;
        public readonly StackPanel Root = new() { Margin = new Thickness(0, 0, 0, 12) };
        public readonly CheckBox Switch;
        readonly TextBlock value = new() { VerticalAlignment = VerticalAlignment.Center, Classes = { "value" } };
        readonly Button reset;
        readonly bool signed, fill, available;
        public event Action Changed;

        // With a reason in unavailable, the row stays visible and says why it can't be used.
        public TuneRow(string name, string low, string high, int min, int max, string rail, bool hasSwitch, string unavailable)
        {
            signed = min < 0;
            fill = rail == null;
            available = unavailable == null;
            Slider = new Slider { Minimum = min, Maximum = max };
            DockPanel head = new() { Height = 24 };
            DockPanel.SetDock(value, Dock.Right);
            head.Children.Add(value);
            if (hasSwitch)
            {
                Switch = new CheckBox { Classes = { "switch" }, Content = name, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = available };
                Switch.IsCheckedChanged += (_, _) => Changed?.Invoke();
                head.Children.Add(Switch);
            }
            else
            {
                reset = Pictures.IconButton("IconReset", "Reset " + name, true);
                DockPanel.SetDock(reset, Dock.Right);
                reset.Click += (_, _) => { Slider.Value = 0; Slider.Focus(); };
                head.Children.Add(reset);
                head.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            }
            if (rail != null) Slider.Background = Pictures.Find<IBrush>(rail);
            AutomationProperties.SetName(Slider, name);
            Slider.ValueChanged += (_, _) => { PlaceFill(); Changed?.Invoke(); };
            Slider.SizeChanged += (_, _) => PlaceFill();
            DockPanel ends = new() { Margin = new Thickness(0, -2, 0, 0) };
            if (available)
            {
                TextBlock right = new() { Text = high, Classes = { "caption" } };
                DockPanel.SetDock(right, Dock.Right);
                ends.Children.Add(right);
            }
            ends.Children.Add(new TextBlock { Text = unavailable ?? low, Classes = { "caption" } });
            Root.Children.Add(head);
            Root.Children.Add(Slider);
            Root.Children.Add(ends);
        }

        public void Refresh(bool on)
        {
            int v = (int)Math.Round(Slider.Value);
            value.Text = !available ? "" : Switch != null ? (on ? v + "%" : "Not set") : signed && v > 0 ? "+" + v : v < 0 ? "\u2212" + -v : v.ToString();
            if (reset != null) { reset.Opacity = v == 0 || !available ? 0 : 1; reset.IsHitTestVisible = reset.Focusable = v != 0 && available; }
            Slider.IsEnabled = on && available;
            PlaceFill();
        }

        // The colored part runs from zero to the handle, in either direction.
        void PlaceFill()
        {
            Border bar = Slider.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "fill");
            if (bar == null) return;
            double span = Slider.Maximum - Slider.Minimum, usable = Math.Max(0, Slider.Bounds.Width - 18);
            double zero = Math.Max(0, -Slider.Minimum / span), at = (Slider.Value - Slider.Minimum) / span;
            bar.Margin = new Thickness(9 + Math.Min(zero, at) * usable, 0, 0, 0);
            bar.Width = fill ? Math.Abs(at - zero) * usable : 0;
        }
    }
}
