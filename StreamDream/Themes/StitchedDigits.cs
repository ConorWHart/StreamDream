using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace StreamDream.Themes
{
    /// <summary>
    /// Patchwork's numbers: each digit is one piece of cloth with a line of stitching along it
    /// and quilting lines around it. Colons are sewing buttons.
    /// </summary>
    public sealed class StitchedDigits : FrameworkElement
    {
        // Centre lines of the digits 0-9, each in a 60x100 box
        private static readonly Geometry[] Digits = new[]
        {
            "M30,8 C52,8 54,30 54,50 C54,70 52,92 30,92 C8,92 6,70 6,50 C6,30 8,8 30,8 Z",
            "M14,26 L34,8 V92",
            "M8,30 C8,2 52,2 52,32 C52,54 20,68 8,92 H54",
            "M10,18 C22,2 52,6 50,28 C49,44 36,47 26,47 C40,47 54,53 54,70 C54,96 18,98 7,80",
            "M42,92 V8 L6,66 H56",
            "M50,8 H16 L12,45 C26,35 54,38 54,66 C54,96 18,98 7,82",
            "M46,10 C24,18 6,42 6,66 C6,100 54,100 54,67 C54,38 14,38 7,62",
            "M8,8 H54 C40,34 28,62 24,92",
            "M30,48 C10,44 8,8 30,8 C52,8 50,44 30,48 C2,52 0,92 30,92 C60,92 58,52 30,48 Z",
            "M14,90 C36,82 54,58 54,34 C54,0 6,0 6,33 C6,62 46,62 53,38",
        }.Select(Geometry.Parse).ToArray();

        private const double DigitStep = 84, ColonStep = 36, Gap = 24, Edge = 38;

        private static readonly Brush QuiltLine = Frozen(Color.FromArgb(0x33, 0xE9, 0xDC, 0xC4));
        private static readonly Brush Shadow = Frozen(Color.FromRgb(0x17, 0x13, 0x1F));

        public static readonly DependencyProperty TextProperty = Register(nameof(Text), typeof(string), "");
        public static readonly DependencyProperty ZoomProperty = Register(nameof(Zoom), typeof(double), 1.0);
        public static readonly DependencyProperty PatchBrushProperty = Register(nameof(PatchBrush), typeof(Brush), Brushes.Black);
        public static readonly DependencyProperty ClothBrushProperty = Register(nameof(ClothBrush), typeof(Brush), Brushes.White);
        public static readonly DependencyProperty ThreadBrushProperty = Register(nameof(ThreadBrush), typeof(Brush), Brushes.Gray);

        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

        /// <summary>Size of the digits (1 = 100 high). Reduced when the text wouldn't fit.</summary>
        public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }

        /// <summary>Colour of the cloth behind the numbers.</summary>
        public Brush PatchBrush { get => (Brush)GetValue(PatchBrushProperty); set => SetValue(PatchBrushProperty, value); }
        public Brush ClothBrush { get => (Brush)GetValue(ClothBrushProperty); set => SetValue(ClothBrushProperty, value); }
        public Brush ThreadBrush { get => (Brush)GetValue(ThreadBrushProperty); set => SetValue(ThreadBrushProperty, value); }

        protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

        protected override void OnRender(DrawingContext dc)
        {
            string text = (Text ?? "").Trim();
            if (text.Length == 0)
                return;

            double width = text.Sum(c => c == ':' ? ColonStep : DigitStep) - Gap;
            double zoom = Math.Min(Zoom, ActualWidth / (width + Edge));

            var shapes = new GeometryGroup();
            var buttons = new GeometryGroup();
            var holes = new GeometryGroup { FillRule = FillRule.Nonzero };
            double x = 0;
            foreach (char c in text)
            {
                if (c == ':')
                {
                    foreach (double y in new[] { 32.0, 72.0 })
                    {
                        buttons.Children.Add(new EllipseGeometry(new Point(x + 6, y), 0.05, 0.05));
                        foreach (double dx in new[] { -3.4, 3.4 })
                            foreach (double dy in new[] { -3.4, 3.4 })
                                holes.Children.Add(new EllipseGeometry(new Point(x + 6 + dx, y + dy), 1.7, 1.7));
                    }
                    x += ColonStep;
                    continue;
                }

                // Anything else can only be typed by mistake; show it so it can be corrected
                Geometry shape = c is >= '0' and <= '9' ? Digits[c - '0'] : Letter(c);
                var placed = new GeometryGroup { Transform = new TranslateTransform(x, 0) };
                placed.Children.Add(shape);
                shapes.Children.Add(placed);
                x += DigitStep;
            }

            var everything = new GeometryGroup { Children = { shapes, buttons } };

            dc.PushTransform(new TranslateTransform((ActualWidth - width * zoom) / 2, (ActualHeight - 100 * zoom) / 2));
            dc.PushTransform(new ScaleTransform(zoom, zoom));
            dc.DrawGeometry(null, RoundPen(QuiltLine, Edge), everything);
            dc.DrawGeometry(null, RoundPen(PatchBrush, 34), everything);
            dc.DrawGeometry(null, RoundPen(Shadow, 26), everything);
            dc.DrawGeometry(null, RoundPen(ClothBrush, 21), everything);
            dc.DrawGeometry(null, new Pen(ThreadBrush, 2.6) { DashStyle = new DashStyle(new[] { 2.7, 2.3 }, 0), DashCap = PenLineCap.Flat }, shapes);
            dc.DrawGeometry(Shadow, null, holes);
            dc.Pop();
            dc.Pop();
        }

        private static Geometry Letter(char c)
        {
            var text = new FormattedText(c.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 90, Brushes.Black, 1);
            return text.BuildGeometry(new Point((60 - text.Width) / 2, (100 - text.Height) / 2));
        }

        private static Pen RoundPen(Brush brush, double thickness) => new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static DependencyProperty Register(string name, Type type, object value) => DependencyProperty.Register(
            name, type, typeof(StitchedDigits), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
    }
}
