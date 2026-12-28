using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace StreamDream.Themes
{
    /// <summary>
    /// Selects a text box's contents when it gets focus, so typing replaces the number.
    /// Needed by the big time fields, which hold two digits at most.
    /// </summary>
    public static class SelectAllOnFocus
    {
        public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
            "IsEnabled", typeof(bool), typeof(SelectAllOnFocus), new PropertyMetadata(false, OnChanged));

        public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
        public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not TextBox box || e.NewValue is not true)
                return;

            box.GotKeyboardFocus += (_, _) => box.SelectAll();
            box.PreviewMouseLeftButtonDown += (_, args) =>
            {
                // The first click would otherwise place the caret and clear the selection
                if (!box.IsKeyboardFocusWithin)
                {
                    box.Focus();
                    args.Handled = true;
                }
            };
        }
    }

    /// <summary>
    /// Gives its child all the space there is, but never lays it out smaller than the minimum
    /// size. When the space is smaller than that, the child is scaled down to fit instead.
    /// </summary>
    public sealed class ShrinkToFit : Decorator
    {
        private readonly ScaleTransform _scale = new ScaleTransform();

        public double MinContentWidth { get; set; }
        public double MinContentHeight { get; set; }

        protected override Size MeasureOverride(Size available)
        {
            double scale = ScaleFor(available);
            Child?.Measure(new Size(available.Width / scale, available.Height / scale));
            Size wanted = Child?.DesiredSize ?? default;
            return new Size(Math.Min(wanted.Width * scale, available.Width), Math.Min(wanted.Height * scale, available.Height));
        }

        protected override Size ArrangeOverride(Size final)
        {
            if (Child != null)
            {
                double scale = ScaleFor(final);
                _scale.ScaleX = _scale.ScaleY = scale;
                Child.RenderTransform = _scale;
                Child.Arrange(new Rect(0, 0, final.Width / scale, final.Height / scale));
            }

            return final;
        }

        private double ScaleFor(Size size) =>
            Math.Clamp(Math.Min(size.Width / MinContentWidth, size.Height / MinContentHeight), 0.05, 1);
    }

    /// <summary>
    /// Turns the remaining fraction into a dash pattern that draws that share of a circle.
    /// The parameter is the circle's circumference divided by its stroke thickness.
    /// </summary>
    public sealed class RingDashConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            double whole = double.Parse((string)parameter, CultureInfo.InvariantCulture);
            return new DoubleCollection { Math.Max(0.001, (double)value * whole), whole * 2 };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Sundown's sunset: darkens the "sky" and "sun" colours and lowers the sun ("top") as the
    /// remaining fraction falls from 1 to 0.
    /// </summary>
    public sealed class SunsetConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            double left = (double)value;
            return (string)parameter switch
            {
                "sky" => Mix(Color.FromRgb(150, 48, 92), Color.FromRgb(34, 14, 48), left),
                "sun" => Mix(Color.FromRgb(214, 84, 92), Color.FromRgb(92, 30, 72), left),
                _ => 28 + (1 - left) * 370,
            };
        }

        private static SolidColorBrush Mix(Color start, Color end, double left)
        {
            byte Channel(byte a, byte b) => (byte)Math.Round(b + (a - b) * left);
            var brush = new SolidColorBrush(Color.FromRgb(Channel(start.R, end.R), Channel(start.G, end.G), Channel(start.B, end.B)));
            brush.Freeze();
            return brush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Last Show's nightfall: the "sky" goes from sunset to night, more "stars" come out and the
    /// "lobby" dims as the remaining fraction falls from 1 to 0.
    /// </summary>
    public sealed class TwilightConverter : IValueConverter
    {
        private int _skyStep = -1;
        private Brush? _sky;

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // Moves in small steps, so the window-sized sky isn't redrawn every second
            int step = (int)Math.Round((double)value * 200);
            double left = step / 200.0;
            return (string)parameter switch
            {
                "stars" => 0.95 * (1 - left),
                "lobby" => 0.35 + 0.6 * left,
                _ => Sky(step, left),
            };
        }

        private Brush Sky(int step, double left)
        {
            if (_sky != null && step == _skyStep)
                return _sky;

            // The sky rectangle starts 4000 above the canvas; the horizon is at 474
            var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 4000), EndPoint = new Point(0, 4474) };
            brush.GradientStops.Add(new GradientStop(Mix(Color.FromRgb(33, 26, 92), Color.FromRgb(10, 7, 32), left), 0));
            brush.GradientStops.Add(new GradientStop(Mix(Color.FromRgb(91, 50, 140), Color.FromRgb(22, 14, 58), left), 0.32));
            brush.GradientStops.Add(new GradientStop(Mix(Color.FromRgb(176, 78, 140), Color.FromRgb(42, 24, 84), left), 0.58));
            brush.GradientStops.Add(new GradientStop(Mix(Color.FromRgb(244, 150, 122), Color.FromRgb(74, 42, 110), left), 0.78));
            brush.Freeze();
            _skyStep = step;
            return _sky = brush;
        }

        private static Color Mix(Color start, Color end, double left)
        {
            byte Channel(byte a, byte b) => (byte)Math.Round(b + (a - b) * left);
            return Color.FromRgb(Channel(start.R, end.R), Channel(start.G, end.G), Channel(start.B, end.B));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// The bulbs around Last Show's marquee, clockwise from the top left. They go out one by one:
    /// "lit" and "halo" are the bulbs still on, "out" the rest.
    /// </summary>
    public sealed class MarqueeBulbsConverter : IValueConverter
    {
        private static readonly Point[] Bulbs = Place();
        private readonly Dictionary<string, (int Lit, Geometry Shape)> _last = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string kind = (string)parameter;
            int lit = (int)Math.Ceiling((double)value * Bulbs.Length);
            if (_last.TryGetValue(kind, out var last) && last.Lit == lit)
                return last.Shape;

            double radius = kind == "halo" ? 10 : 5.5;
            var shape = new GeometryGroup();
            foreach (Point bulb in kind == "out" ? Bulbs.Take(Bulbs.Length - lit) : Bulbs.Skip(Bulbs.Length - lit))
                shape.Children.Add(new EllipseGeometry(bulb, radius, radius));
            shape.Freeze();
            _last[kind] = (lit, shape);
            return shape;
        }

        private static Point[] Place()
        {
            const double left = 16, top = 16, width = 624, height = 240;
            const int across = 30, down = 11;
            var points = new List<Point>();
            for (int i = 0; i < across; i++) points.Add(new Point(left + i * width / across, top));
            for (int i = 0; i < down; i++) points.Add(new Point(left + width, top + i * height / down));
            for (int i = 0; i < across; i++) points.Add(new Point(left + width - i * width / across, top + height));
            for (int i = 0; i < down; i++) points.Add(new Point(left, top + height - i * height / down));
            return points.ToArray();
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Patchwork's progress row, 968 wide and 50 high: the triangles the needle has passed turn
    /// "gold" and "rose", the others are "empty". "needle" is where the needle is.
    /// </summary>
    public sealed class QuiltProgressConverter : IValueConverter
    {
        private const int Count = 22;
        private const double Width = 968, NeedleLength = 104, Step = Width / Count;
        private readonly Dictionary<string, (int Sewn, Geometry Shape)> _last = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string kind = (string)parameter;
            double done = 1 - (double)value;
            if (kind == "needle")
                return Math.Round(Math.Min(done * Width, Width - NeedleLength));

            int sewn = (int)Math.Round(done * Count);
            if (_last.TryGetValue(kind, out var last) && last.Sewn == sewn)
                return last.Shape;

            var shape = new StreamGeometry();
            using (StreamGeometryContext context = shape.Open())
            {
                for (int i = 0; i < Count; i++)
                {
                    if (kind != (i >= sewn ? "empty" : i % 2 == 0 ? "gold" : "rose"))
                        continue;

                    context.BeginFigure(new Point(i * Step, 4), true, true);
                    context.LineTo(new Point((i + 1) * Step - 3, 25), true, false);
                    context.LineTo(new Point(i * Step, 46), true, false);
                }
            }
            shape.Freeze();
            _last[kind] = (sewn, shape);
            return shape;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Campfire's evening: the "flame" size, "glow" and "ground" light shrink and the "stars"
    /// brighten as the remaining fraction falls from 1 to 0. Embers are left at the end.
    /// </summary>
    public sealed class CampfireConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // Moves in small steps, so the scene isn't redrawn every second
            double left = Math.Round((double)value * 200) / 200;
            return (string)parameter switch
            {
                "flame" => 0.22 + 0.78 * Math.Pow(left, 0.8),
                "glow" => 0.25 + 0.75 * left,
                "ground" => 0.05 + 0.17 * left,
                _ => 0.95 - 0.5 * left,
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
