using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;

namespace StreamDream
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void Raise([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return false;

            field = value;
            Raise(name);
            return true;
        }
    }

    public sealed class RelayCommand : ICommand
    {
        private readonly Action<object?> _execute;

        public RelayCommand(Action<object?> execute) => _execute = execute;

        // Commands are always available, so there is nothing to notify about
        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => _execute(parameter);
    }

    /// <summary>One Quick Launch service, as shown by a theme.</summary>
    public sealed class ServiceItem : ObservableObject
    {
        private bool _isRunning;

        public ServiceItem(string key, string name, string icon, Action<string> launch)
        {
            Key = key;
            Name = name;
            Icon = Geometry.Parse(icon);
            Icon.Freeze();
            Launch = new RelayCommand(_ => launch(key));
        }

        /// <summary>Key in MainWindow's Quick Launch configs.</summary>
        public string Key { get; }

        /// <summary>Display name. Must match the names streaming detection reports.</summary>
        public string Name { get; }

        /// <summary>Single-colour icon drawn in a 20x20 box.</summary>
        public Geometry Icon { get; }

        public ICommand Launch { get; }

        public bool IsRunning { get => _isRunning; set => Set(ref _isRunning, value); }
    }

    /// <summary>
    /// Everything a theme shows and every action it offers. MainWindow owns the logic and keeps
    /// this up to date; themes only bind to it, so all themes behave the same.
    /// </summary>
    public sealed class AppState : ObservableObject
    {
        private string _hours = "0", _minutes = "30", _seconds = "0";
        private bool _isCountdown, _isPaused, _isFinishing, _isUpdateVisible, _hasHours;
        private string _countdownText = "", _hoursPart = "0", _minutesPart = "00", _secondsPart = "00", _endTimeText = "";
        private string _updateMessage = "", _updateShortMessage = "", _updateActionText = "";
        private double _remainingFraction = 1, _remainingSeconds;

        public AppState(IReadOnlyList<ServiceItem> services)
        {
            Services = services;
            ServicesByKey = services.ToDictionary(s => s.Key);
        }

        // Setup screen
        public string Hours { get => _hours; set => Set(ref _hours, value); }
        public string Minutes { get => _minutes; set => Set(ref _minutes, value); }
        public string Seconds { get => _seconds; set => Set(ref _seconds, value); }
        public string VersionText { get; init; } = "";

        // Which screen is showing
        public bool IsSetup => !_isCountdown;
        public bool IsCountdown
        {
            get => _isCountdown;
            set
            {
                if (!Set(ref _isCountdown, value))
                    return;

                Raise(nameof(IsSetup));
                if (!value)
                    RemainingFraction = 1; // Setup shows a theme's scenery as it is at the start
            }
        }

        // Countdown screen
        public string CountdownText { get => _countdownText; private set => Set(ref _countdownText, value); }
        public string HoursPart { get => _hoursPart; private set => Set(ref _hoursPart, value); }
        public string MinutesPart { get => _minutesPart; private set => Set(ref _minutesPart, value); }
        public string SecondsPart { get => _secondsPart; private set => Set(ref _secondsPart, value); }
        public bool HasHours { get => _hasHours; private set => Set(ref _hasHours, value); }

        /// <summary>1 on the Setup screen and when the timer starts, falling to 0 at the end.</summary>
        public double RemainingFraction { get => _remainingFraction; private set => Set(ref _remainingFraction, value); }

        /// <summary>Time left in whole seconds, as shown on the clock.</summary>
        public double RemainingSeconds { get => _remainingSeconds; private set => Set(ref _remainingSeconds, value); }

        /// <summary>Clock time the timer ends, or empty while paused.</summary>
        public string EndTimeText { get => _endTimeText; private set => Set(ref _endTimeText, value); }

        public bool IsPaused
        {
            get => _isPaused;
            set
            {
                if (Set(ref _isPaused, value))
                {
                    Raise(nameof(PauseButtonText));
                    Raise(nameof(StatusText));
                }
            }
        }

        public string PauseButtonText => _isPaused ? "Resume" : "Pause";
        public string StatusText => _isPaused ? "paused" : "running";

        /// <summary>False while apps are being closed at the end, when the buttons are disabled.</summary>
        public bool IsInteractive => !_isFinishing;
        public bool IsFinishing
        {
            get => _isFinishing;
            set { if (Set(ref _isFinishing, value)) Raise(nameof(IsInteractive)); }
        }

        // Quick Launch
        public IReadOnlyList<ServiceItem> Services { get; }
        public IReadOnlyDictionary<string, ServiceItem> ServicesByKey { get; }

        // Update notice (Setup screen only)
        public bool IsUpdateVisible { get => _isUpdateVisible; set => Set(ref _isUpdateVisible, value); }
        public string UpdateMessage { get => _updateMessage; set => Set(ref _updateMessage, value); }
        public string UpdateShortMessage { get => _updateShortMessage; set => Set(ref _updateShortMessage, value); }
        public string UpdateActionText { get => _updateActionText; set => Set(ref _updateActionText, value); }

        // Actions
        public required ICommand Start { get; init; }
        /// <summary>Parameter is "hours,minutes,seconds".</summary>
        public required ICommand StartPreset { get; init; }
        public required ICommand TogglePause { get; init; }
        public required ICommand Add30Min { get; init; }
        public required ICommand Stop { get; init; }
        public required ICommand DismissUpdate { get; init; }
        public required ICommand ApplyUpdate { get; init; }
        public required ICommand ChooseTheme { get; init; }

        public void ShowTime(TimeSpan shown, TimeSpan total)
        {
            int hours = (int)shown.TotalHours;

            CountdownText = hours > 0
                ? $"{hours:D2}:{shown.Minutes:D2}:{shown.Seconds:D2}"
                : $"{shown.Minutes:D2}:{shown.Seconds:D2}";
            HasHours = hours > 0;
            HoursPart = hours.ToString();
            MinutesPart = shown.Minutes.ToString("D2");
            SecondsPart = shown.Seconds.ToString("D2");
            RemainingFraction = total > TimeSpan.Zero ? Math.Clamp(shown / total, 0, 1) : 0;
            RemainingSeconds = shown.TotalSeconds;
            EndTimeText = _isPaused ? "" : (DateTime.Now + shown).ToString("t");
        }
    }
}
