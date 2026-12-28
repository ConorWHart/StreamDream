using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StreamDream.Themes
{
    /// <summary>
    /// Bedtime Quest's world. On the Setup screen it is a still picture. During the countdown the
    /// hero walks on the spot while the world scrolls past, and the distance to his house is worked
    /// out from the time left, so he always reaches the door as the timer ends.
    /// </summary>
    /// <remarks>
    /// This runs for the whole timer, often behind a video on a slow PC, so it is kept light: the
    /// picture moves six times a second in whole art pixels, each move only shifts layers that are
    /// already drawn, and nothing runs while paused, minimised or on the Setup screen.
    /// </remarks>
    public sealed class QuestScene : FrameworkElement
    {
        // One art pixel is 4 units. The hero covers 6 art pixels (24 units) a second.
        private const double Pixel = 4, StepsPerSecond = 6, UnitsPerSecond = Pixel * StepsPerSecond;

        // How far the scenery reaches past the 1000-wide canvas, for very wide windows
        private const double Left = -3000, Right = 4000;

        private const double Ground = 440, HeroX = 300, HeroWidth = 15 * Pixel, HeroHeight = 20 * Pixel;

        // Setup screen: the hero waits on the left and the house stands on the right
        private const double SetupHeroX = 80, SetupDistance = 588;

        // The path repeats every 4320 units (3 minutes) and the background layers, which scroll at a
        // half and a quarter of its speed, every 2160. All divide into 30 minutes of walking, so
        // "+ 30 min" adds distance without the scenery jumping. The path picture has clear ground at
        // the house and wherever a coin can be.
        private const double PathPeriod = 4320, BackPeriod = 2160;

        // A coin every minute, and a flag with three coins every five
        private const double CoinGap = 60 * UnitsPerSecond, FlagGap = 5 * CoinGap, FlagCoinOffset = 64, HeroReach = 28;

        private static readonly BitmapSource MountainsImage = Load("mountains"), ForestImage = Load("forest"), PathImage = Load("path"),
            StandImage = Load("hero-stand"), CoinImage = Load("coin"), FlagImage = Load("flag"),
            LitHouseImage = Load("house-lit"), DarkHouseImage = Load("house-dark");
        private static readonly BitmapSource[] WalkImages = { Load("hero-walk1"), Load("hero-walk2") };

        private readonly DrawingVisual _mountains = new(), _forest = new(), _path = new(), _things = new(), _hero = new();
        private readonly DrawingVisual[] _layers;
        private readonly DispatcherTimer _stepTimer = new(DispatcherPriority.Background);
        private readonly Stopwatch _sinceUpdate = new();
        private Window? _window;
        private (double coins, bool arrived, bool journey)? _thingsDrawn;
        private double _thingsDistance;
        private BitmapSource? _heroDrawn;
        private double _heroDrawnX;

        public static readonly DependencyProperty RemainingSecondsProperty = DependencyProperty.Register(
            nameof(RemainingSeconds), typeof(double), typeof(QuestScene),
            new PropertyMetadata(0.0, (d, e) => ((QuestScene)d).OnRemainingChanged((double)e.OldValue, (double)e.NewValue)));
        public static readonly DependencyProperty IsJourneyProperty = DependencyProperty.Register(
            nameof(IsJourney), typeof(bool), typeof(QuestScene), new PropertyMetadata(false, (d, _) => ((QuestScene)d).OnJourneyChanged()));
        public static readonly DependencyProperty IsPausedProperty = DependencyProperty.Register(
            nameof(IsPaused), typeof(bool), typeof(QuestScene), new PropertyMetadata(false, (d, _) => ((QuestScene)d).UpdateRunning()));

        public QuestScene()
        {
            // Set here because it has no effect on a DrawingVisual itself; the layers inherit it
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);

            _layers = new[] { _mountains, _forest, _path, _things, _hero };
            foreach (var layer in _layers)
            {
                layer.Transform = new TranslateTransform();
                AddVisualChild(layer);
            }

            DrawTiles(_mountains, MountainsImage, BackPeriod, Ground);
            DrawTiles(_forest, ForestImage, BackPeriod, Ground);
            DrawTiles(_path, PathImage, PathPeriod, Ground + 8 * Pixel);
            ShowPosition();

            _stepTimer.Tick += (_, _) => { ShowPosition(); ScheduleStep(); };
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            IsVisibleChanged += (_, _) => UpdateRunning();
        }

        /// <summary>Time left in whole seconds, rounded up as on the clock.</summary>
        public double RemainingSeconds { get => (double)GetValue(RemainingSecondsProperty); set => SetValue(RemainingSecondsProperty, value); }

        /// <summary>True during the countdown.</summary>
        public bool IsJourney { get => (bool)GetValue(IsJourneyProperty); set => SetValue(IsJourneyProperty, value); }
        public bool IsPaused { get => (bool)GetValue(IsPausedProperty); set => SetValue(IsPausedProperty, value); }

        protected override int VisualChildrenCount => _layers.Length;
        protected override Visual GetVisualChild(int index) => _layers[index];

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_window != null)
                _window.StateChanged -= OnWindowStateChanged;
            _window = Window.GetWindow(this);
            if (_window != null)
                _window.StateChanged += OnWindowStateChanged;
            UpdateRunning();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_window != null)
                _window.StateChanged -= OnWindowStateChanged;
            _window = null;
            UpdateRunning();
        }

        private void OnWindowStateChanged(object? sender, EventArgs e) => UpdateRunning();

        private void OnRemainingChanged(double oldValue, double newValue)
        {
            // The value falls once a second. When it rises ("+ 30 min") the part of the current
            // second already walked still counts.
            if (newValue < oldValue)
                RestartClock();
            ShowPosition();
            ScheduleStep();
        }

        private void OnJourneyChanged()
        {
            RestartClock();
            UpdateRunning();
        }

        private void RestartClock()
        {
            _sinceUpdate.Reset();
            if (IsJourney && !IsPaused)
                _sinceUpdate.Start();
        }

        private void UpdateRunning()
        {
            if (IsJourney && !IsPaused)
                _sinceUpdate.Start();
            else
                _sinceUpdate.Stop();

            ShowPosition();
            ScheduleStep();
        }

        /// <summary>
        /// False when the walk only moves with the once-a-second clock updates, which is also what
        /// people who have turned Windows' animations off get.
        /// </summary>
        private bool IsStepping => IsJourney && !IsPaused && RemainingSeconds > 0 && IsLoaded && IsVisible
            && _window?.WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation;

        private double SecondsLeft => Math.Max(0, RemainingSeconds - (SystemParameters.ClientAreaAnimation ? Math.Min(1, _sinceUpdate.Elapsed.TotalSeconds) : 0));

        private void ScheduleStep()
        {
            _stepTimer.Stop();
            if (!IsStepping)
                return;

            // Wake up just after the next step is due
            double steps = SecondsLeft * StepsPerSecond;
            double untilNext = (steps - Math.Ceiling(steps) + 1) / StepsPerSecond;
            _stepTimer.Interval = TimeSpan.FromSeconds(untilNext + 0.005);
            _stepTimer.Start();
        }

        private void ShowPosition()
        {
            bool journey = IsJourney;
            bool arrived = journey && RemainingSeconds <= 0;
            double step = Math.Ceiling(SecondsLeft * StepsPerSecond);
            double distance = journey ? step * Pixel : SetupDistance;

            MoveTo(_mountains, HeroX + Snap(distance / 4) % BackPeriod);
            MoveTo(_forest, HeroX + Snap(distance / 2) % BackPeriod);
            MoveTo(_path, HeroX + distance % PathPeriod);

            // Coins, flags and the house are redrawn only when a coin is collected (or added)
            var things = (CoinsAhead(distance), arrived, journey);
            if (_thingsDrawn != things)
            {
                _thingsDrawn = things;
                _thingsDistance = distance;
                DrawThings(distance, arrived, journey);
            }
            MoveTo(_things, HeroX + distance - _thingsDistance);

            // Once he arrives he is inside, and the lights go out
            var hero = arrived ? null : !journey || IsPaused ? StandImage : WalkImages[(int)(step / 2 % 2)];
            DrawHero(hero, journey ? HeroX : SetupHeroX);
        }

        private static double Snap(double value) => Math.Floor(value / Pixel) * Pixel;

        private static void MoveTo(DrawingVisual layer, double x)
        {
            var transform = (TranslateTransform)layer.Transform;
            if (transform.X != x)
                transform.X = x;
        }

        private static void DrawTiles(DrawingVisual layer, BitmapSource image, double period, double bottom)
        {
            using var dc = layer.RenderOpen();
            // The layer shifts right by HeroX plus up to one period
            double first = Math.Floor((Left - HeroX - period) / period) * period;
            for (double x = first; x < Right - HeroX; x += period)
                Draw(dc, image, x, bottom);
        }

        private void DrawHero(BitmapSource? image, double centre)
        {
            if (ReferenceEquals(image, _heroDrawn) && centre == _heroDrawnX)
                return;

            _heroDrawn = image;
            _heroDrawnX = centre;
            using var dc = _hero.RenderOpen();
            if (image != null)
                dc.DrawImage(image, new Rect(centre - HeroWidth / 2, Ground - HeroHeight, HeroWidth, HeroHeight));
        }

        /// <summary>How many coins lie between the hero and the house.</summary>
        private static double CoinsAhead(double distance)
        {
            double reach = distance - HeroReach;
            double Count(double offset, double gap) => Math.Max(0, Math.Floor((reach + offset) / gap));
            return Count(0, CoinGap) + Count(FlagCoinOffset, FlagGap) + Count(-FlagCoinOffset, FlagGap);
        }

        private void DrawThings(double distance, bool arrived, bool journey)
        {
            using var dc = _things.RenderOpen();

            // Places are measured back from the door, so something at `place` is `distance - place`
            // ahead of the hero. The door's middle is 11.5 art pixels into the house picture.
            if (distance - Right < CoinGap)
                Draw(dc, arrived ? DarkHouseImage : LitHouseImage, distance - 11 * Pixel, Ground);

            if (!journey)
            {
                for (double x = 170; x <= 780; x += 122)
                    DrawCoin(dc, x - HeroX);
                return;
            }

            void Coin(double place)
            {
                if (place <= distance - HeroReach)
                    DrawCoin(dc, distance - place);
            }

            // Far enough ahead to last until the next coin is collected and this is drawn again
            double nearest = Math.Max(1, Math.Floor((distance - Right - CoinGap) / CoinGap));
            for (double n = nearest; n * CoinGap < distance - Left; n++)
            {
                double place = n * CoinGap;
                Coin(place);
                if (place % FlagGap == 0)
                {
                    Coin(place - FlagCoinOffset);
                    Coin(place + FlagCoinOffset);
                    Draw(dc, FlagImage, distance - place - 2 * Pixel, Ground);
                }
            }
        }

        private static void DrawCoin(DrawingContext dc, double centre) => Draw(dc, CoinImage, centre - 4 * Pixel, Ground - 9 * Pixel);

        private static void Draw(DrawingContext dc, BitmapSource image, double x, double bottom) =>
            dc.DrawImage(image, new Rect(x, bottom - image.PixelHeight * Pixel, image.PixelWidth * Pixel, image.PixelHeight * Pixel));

        private static BitmapSource Load(string name)
        {
            var image = new BitmapImage(new Uri($"pack://application:,,,/Themes/Quest/{name}.png"));
            image.Freeze();
            return image;
        }
    }
}
