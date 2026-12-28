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
}
