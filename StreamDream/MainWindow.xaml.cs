using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace StreamDream
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        // Import Windows API functions
        [DllImport("user32.dll")]
        public static extern bool LockWorkStation();

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(IntPtr processHandle, int processInformationClass, IntPtr processInformation, int processInformationLength, out int returnLength);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        private const uint WM_CLOSE = 0x0010;
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const int ProcessCommandLineInformation = 60;

        // Quick Launch opens services in Edge with this dedicated profile, so Edge runs them in
        // their own process, separate from the user's everyday Edge windows. Any window that
        // belongs to an Edge process started with this profile is a Quick Launch window.
        private static readonly string QuickLaunchEdgeProfileDir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "StreamDream",
            "EdgeProfile");

        private DispatcherTimer _timer;
        private DispatcherTimer _refreshTimer;
        // The countdown runs against a fixed end time on the clock, so a busy UI thread or a
        // sleeping PC can't make it drift. While paused, _remainingTime holds the frozen value
        // and _endTimeUtc is recalculated on resume.
        private TimeSpan _remainingTime;
        private DateTime _endTimeUtc;
        private bool _isPaused = false;
        private bool _isFinishing = false;
        // Detection scans stop while the window is minimised, except in the last part of a
        // countdown, so the window-age rules (1 s / 3 s) have time to confirm what to close.
        private static readonly TimeSpan FinalScanWindow = TimeSpan.FromSeconds(15);
        // One shared deadline for every process to exit at timer end before it is killed.
        private static readonly TimeSpan CloseGracePeriod = TimeSpan.FromSeconds(5);
        private readonly TimeSpan _setupDetectionInterval = TimeSpan.FromMilliseconds(2800);
        private readonly TimeSpan _countdownDetectionInterval = TimeSpan.FromMilliseconds(1400);
        private readonly List<DetectedStreamingWindow> _detectedWindows = new List<DetectedStreamingWindow>();
        private readonly Dictionary<int, bool> _quickLaunchProcessCache = new Dictionary<int, bool>();
        private HashSet<string> _currentDetectedStreaming = new HashSet<string>();
        private HashSet<string> _latestDetectedStreaming = new HashSet<string>();
        
        // Browser process names
        private readonly string[] _browserProcesses = {
            "chrome", "firefox", "msedge", "opera", "brave", "safari"
        };

        // Standalone streaming app process names - expanded and more flexible
        private readonly string[] _streamingAppProcesses = {
            "netflix", "hulu", "amazonprimevideo", "disneyplus", "disney+", "disney",
            "spotify", "vlc", "wmplayer", "potplayer", "mpv", "itunes", "applemusic",
            "discord", "slack", "zoom", "teams", "skype",
            "primevideo", "prime", "hbomax", "max", "paramount", "peacock",
            "crunchyroll", "funimation", "twitch", "obs", "streamlabs", "stremio"
        };

        // Apps whose helper processes must be stopped with them. Stremio runs its streaming
        // server as a child process (stremio-runtime), which keeps downloading if left behind.
        private static readonly string[] _killProcessTreeApps = { "stremio" };

        // More comprehensive streaming service patterns with broader matching
        private readonly Dictionary<string, string[]> _streamingServicePatterns = new Dictionary<string, string[]>
        {
            // Video streaming - more flexible patterns
            ["netflix"] = new[] { "netflix", "- netflix", "netflix.com", "watch now", "continue watching" },
            ["hulu"] = new[] { "hulu", "- hulu", "hulu.com", "watch on hulu" },
            ["disney+"] = new[] { "disney+", "disney plus", "disneyplus", "- disney+", "disneyplus.com", "watch on disney" },
            ["disneyplus"] = new[] { "disney+", "disney plus", "disneyplus", "- disney+", "disneyplus.com", "watch on disney" },
            ["amazon prime"] = new[] { "prime video", "amazon prime", "primevideo", "- prime video", "primevideo.com", "watch on prime" },
            ["prime video"] = new[] { "prime video", "amazon prime", "primevideo", "- prime video", "primevideo.com", "watch on prime" },
            ["youtube"] = new[] { "youtube", "- youtube", "youtube.com", "watching on youtube" },
            ["twitch"] = new[] { "twitch", "- twitch", "twitch.tv", "watching" },
            ["hbo max"] = new[] { "hbo max", "max", "- max", "max.com", "hbomax.com", "watch on max" },
            ["paramount+"] = new[] { "paramount+", "paramount plus", "- paramount+", "paramountplus.com" },
            ["peacock"] = new[] { "peacock", "- peacock", "peacocktv.com", "watch on peacock" },
            ["crunchyroll"] = new[] { "crunchyroll", "- crunchyroll", "crunchyroll.com" },
            ["funimation"] = new[] { "funimation", "- funimation", "funimation.com" },
            ["apple tv"] = new[] { "apple tv", "- apple tv", "tv.apple.com", "watch on apple tv" },
            ["stremio"] = new[] { "stremio", "- stremio", "web.stremio.com" },
            
            // Music streaming - broader patterns
            ["spotify"] = new[] { "spotify", "- spotify", "spotify.com", "open.spotify.com", "playing" },
            ["soundcloud"] = new[] { "soundcloud", "- soundcloud", "soundcloud.com" },
            ["pandora"] = new[] { "pandora", "- pandora", "pandora.com" },
            ["tidal"] = new[] { "tidal", "- tidal", "tidal.com" },
            ["deezer"] = new[] { "deezer", "- deezer", "deezer.com" },
            ["amazon music"] = new[] { "amazon music", "music.amazon.com", "- amazon music" },
            ["apple music"] = new[] { "apple music", "music.apple.com", "- apple music" },
            
            // Social media streaming - more lenient
            ["facebook watch"] = new[] { "facebook", "- facebook", "facebook.com", "watching" },
            ["instagram"] = new[] { "instagram", "- instagram", "instagram.com", "reels", "stories" },
            ["tiktok"] = new[] { "tiktok", "- tiktok", "tiktok.com" },
            ["vimeo"] = new[] { "vimeo", "- vimeo", "vimeo.com" },
            ["dailymotion"] = new[] { "dailymotion", "- dailymotion", "dailymotion.com" },
            ["rumble"] = new[] { "rumble", "- rumble", "rumble.com" }
        };

        // Reduced false positive patterns - only exclude obvious non-streaming content
        private readonly string[] _falsePositivePatterns = new string[]
        {
            "google search", "bing search", "search results", "wikipedia", 
            "documentation", "developer", "api docs", "github",
            "sign in", "log in", "create account", "forgot password",
            "privacy policy", "terms of service", "contact us"
        };

        private Dictionary<string, DateTime> _detectionHistory = new Dictionary<string, DateTime>();
        private readonly TimeSpan _minimumDetectionTime = TimeSpan.FromSeconds(3); // Reduced from 10 to 3 seconds

        private readonly Dictionary<string, QuickLaunchConfig> _quickLaunchConfigs = new Dictionary<string, QuickLaunchConfig>
        {
            ["disneyplus"] = new QuickLaunchConfig(
                displayName: "Disney+",
                appTargets: new[] { "disneyplus:", "shell:AppsFolder\\Disney.37853FC22B2CE_h6adky7gbf63m!App" },
                websiteUrl: "https://www.disneyplus.com/",
                browserArgsTemplate: "--new-window {0}",
                launchAsEdgeApp: true),

            ["netflix"] = new QuickLaunchConfig(
                displayName: "Netflix",
                appTargets: new[] { "netflix:", "shell:AppsFolder\\4DF9E0F8.Netflix_mcm4njqhnhss8!Netflix.App" },
                websiteUrl: "https://www.netflix.com/",
                browserArgsTemplate: "--new-window {0}",
                launchAsEdgeApp: true),

            ["hbomax"] = new QuickLaunchConfig(
                displayName: "HBO Max",
                appTargets: new[] { "max:", "hbomax:", "shell:AppsFolder\\WARNERBROS.DISCOVERY.Max_yt57zst6n5fdt!App" },
                websiteUrl: "https://www.max.com/",
                browserArgsTemplate: "--new-window {0}",
                launchAsEdgeApp: true),

            ["paramountplus"] = new QuickLaunchConfig(
                displayName: "Paramount+",
                appTargets: new[] { "paramountplus:" },
                websiteUrl: "https://www.paramountplus.com/",
                browserArgsTemplate: "--new-window {0}",
                launchAsEdgeApp: true),

            ["primevideo"] = new QuickLaunchConfig(
                displayName: "Prime Video",
                appTargets: new[] { "primevideo:", "amazonvideo:" },
                websiteUrl: "https://www.primevideo.com/",
                browserArgsTemplate: "--new-window {0}",
                launchAsEdgeApp: true),

            ["peacock"] = new QuickLaunchConfig(
                displayName: "Peacock",
                appTargets: new[] { "peacocktv:", "peacock:" },
                websiteUrl: "https://www.peacocktv.com/",
                browserArgsTemplate: "--new-window {0}",
                launchAsEdgeApp: true),

            // Stremio is a desktop app, so it opens directly instead of in an Edge app window.
            // The web version is only the last fallback if the app isn't installed.
            ["stremio"] = new QuickLaunchConfig(
                displayName: "Stremio",
                appTargets: new[]
                {
                    // Stremio 5
                    @"%LocalAppData%\Programs\Stremio\stremio-shell-ng.exe",
                    @"%ProgramFiles%\Stremio\stremio-shell-ng.exe",
                    // Stremio 4
                    @"%LocalAppData%\Programs\LNV\Stremio-4\stremio.exe",
                    @"%ProgramFiles%\LNV\Stremio-4\stremio.exe",
                    @"%ProgramFiles(x86)%\LNV\Stremio-4\stremio.exe"
                },
                websiteUrl: "https://web.stremio.com/",
                browserArgsTemplate: "--new-window {0}",
                launchAsEdgeApp: false,
                linkProtocol: "stremio")
        };

        public MainWindow()
        {
            InitializeComponent();
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += Timer_Tick;
            
            // Set up automatic refresh timer for detected apps
            _refreshTimer = new DispatcherTimer();
            _refreshTimer.Interval = _setupDetectionInterval;
            _refreshTimer.Tick += (s, e) => RefreshDetectedApps();
            _refreshTimer.Start();
            
            // Initial detection pass on launch
            RefreshDetectedApps();

            StateChanged += MainWindow_StateChanged;

            VersionTextBlock.Text = $"v{UpdateService.CurrentVersionText}";
            InitializeUpdates();
        }

        #region Updates

        // Checks GitHub for a new release shortly after launch, then every few hours. A new
        // version is downloaded and swapped in automatically, so the next launch runs it; the
        // banner on the Setup screen offers to restart into it straight away.
        private static readonly TimeSpan FirstUpdateCheckDelay = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(6);
        private DispatcherTimer? _updateCheckTimer;
        private bool _isCheckingForUpdate;
        private bool _updateInstalled;
        private string? _updateDownloadPageUrl;

        private void InitializeUpdates()
        {
            if (!UpdateService.IsEnabled)
                return;

            _ = UpdateService.CleanupAsync();

            _updateCheckTimer = new DispatcherTimer { Interval = FirstUpdateCheckDelay };
            _updateCheckTimer.Tick += async (s, e) =>
            {
                _updateCheckTimer.Interval = UpdateCheckInterval;
                await CheckForUpdatesAsync();
            };
            _updateCheckTimer.Start();
        }

        private async Task CheckForUpdatesAsync()
        {
            // Never update while the timer is closing apps; once installed there's nothing to do
            if (_isCheckingForUpdate || _updateInstalled || _isFinishing)
                return;

            _isCheckingForUpdate = true;
            UpdateService.UpdateInfo? update = null;
            try
            {
                update = await UpdateService.CheckAsync();
                if (update == null)
                    return;

                if (!UpdateService.IsAlreadyInstalled(update))
                {
                    await UpdateService.InstallAsync(update);
                }

                _updateInstalled = true;
                _updateCheckTimer?.Stop();
                ShowUpdateBanner($"Stream Dream {update.Version.ToString(3)} is installed. Restart to start using it.", "Restart now", null);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Update check failed: {ex.Message}");

                // Found an update but couldn't install it (for example the exe is in a folder
                // this user can't write to): offer the download page instead. Network errors
                // during the check itself stay silent.
                if (update != null)
                {
                    _updateCheckTimer?.Stop();
                    ShowUpdateBanner($"Stream Dream {update.Version.ToString(3)} is available but couldn't be installed automatically.", "Download", update.ReleasePageUrl);
                }
            }
            finally
            {
                _isCheckingForUpdate = false;
            }
        }

        private void ShowUpdateBanner(string message, string actionText, string? downloadPageUrl)
        {
            _updateDownloadPageUrl = downloadPageUrl;
            UpdateBannerText.Text = message;
            UpdateBannerActionButton.Content = actionText;
            UpdateBanner.Visibility = Visibility.Visible;
        }

        private void UpdateBannerLaterButton_Click(object sender, RoutedEventArgs e)
        {
            // The update is already in place, so it applies at the next launch anyway
            UpdateBanner.Visibility = Visibility.Collapsed;
        }

        private void UpdateBannerActionButton_Click(object sender, RoutedEventArgs e)
        {
            // The banner is only on the Setup screen, but double-check no countdown is active
            if (_timer.IsEnabled || _isFinishing)
                return;

            try
            {
                if (_updateDownloadPageUrl != null)
                {
                    Process.Start(new ProcessStartInfo(_updateDownloadPageUrl) { UseShellExecute = true });
                    UpdateBanner.Visibility = Visibility.Collapsed;
                    return;
                }

                UpdateService.StartUpdatedApp();
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Update restart failed: {ex.Message}");
                MessageBox.Show(this, "Stream Dream couldn't restart. Close it and open it again to use the new version.",
                    "Stream Dream", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        #endregion

        private void MainWindow_StateChanged(object? sender, EventArgs e)
        {
            UpdateRefreshTimerState();

            // Catch up straight away when the window comes back
            if (WindowState != WindowState.Minimized && !_isFinishing)
            {
                RefreshDetectedApps();
            }
        }

        private bool IsCountdownRunning => _timer.IsEnabled && !_isPaused;

        /// <summary>
        /// Runs the detection timer only when its results matter: while the window is visible,
        /// or in the last <see cref="FinalScanWindow"/> of a running countdown.
        /// </summary>
        private void UpdateRefreshTimerState()
        {
            bool shouldScan = !_isFinishing && (WindowState != WindowState.Minimized
                || (IsCountdownRunning && _endTimeUtc - DateTime.UtcNow <= FinalScanWindow));

            if (shouldScan && !_refreshTimer.IsEnabled)
            {
                _refreshTimer.Start();
            }
            else if (!shouldScan && _refreshTimer.IsEnabled)
            {
                _refreshTimer.Stop();
            }
        }

        // ...existing code...
        
        private void RefreshDetectedApps()
        {
            _detectedWindows.Clear();
            var detectedStreaming = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var windowCandidates = GetStreamingWindowCandidates();
                var currentDetections = new HashSet<string>();
                var now = DateTime.UtcNow;
                
                foreach (var candidate in windowCandidates)
                {
                    try
                    {
                        string processName = candidate.ProcessName.ToLowerInvariant();
                        string processKey = $"{candidate.ProcessId}_{candidate.WindowTitle.ToLowerInvariant()}";
                        
                        // Quick Launch windows (dedicated Edge profile) are streaming by definition
                        if (candidate.IsQuickLaunchWindow)
                        {
                            currentDetections.Add(processKey);

                            if (!_detectionHistory.ContainsKey(processKey))
                            {
                                _detectionHistory[processKey] = now;
                            }

                            if (now - _detectionHistory[processKey] >= TimeSpan.FromSeconds(1))
                            {
                                _detectedWindows.Add(new DetectedStreamingWindow(candidate.WindowHandle, candidate.ProcessId, CloseKind.QuickLaunchWindow));
                                string normalizedName = NormalizeDetectedStreamingName(candidate.ProcessName, candidate.WindowTitle);
                                detectedStreaming.Add(normalizedName);
                            }
                        }
                        // Check standalone streaming apps - more lenient matching
                        else if (_streamingAppProcesses.Any(name => processName.Contains(name) || processName.StartsWith(name)))
                        {
                            if (!string.IsNullOrEmpty(candidate.WindowTitle))
                            {
                                currentDetections.Add(processKey);
                                
                                // Add to detection history if not already present
                                if (!_detectionHistory.ContainsKey(processKey))
                                {
                                    _detectionHistory[processKey] = now;
                                }
                                
                                // Reduced minimum time for standalone apps
                                if (now - _detectionHistory[processKey] >= TimeSpan.FromSeconds(1))
                                {
                                    _detectedWindows.Add(new DetectedStreamingWindow(candidate.WindowHandle, candidate.ProcessId, CloseKind.StreamingApp));
                                    string normalizedName = NormalizeDetectedStreamingName(candidate.ProcessName, candidate.WindowTitle);
                                    detectedStreaming.Add(normalizedName);
                                }
                            }
                        }
                        // Check browsers for streaming content
                        else if (_browserProcesses.Any(name => processName.Contains(name)))
                        {
                            if (!string.IsNullOrEmpty(candidate.WindowTitle) && 
                                IsStreamingContent(candidate.WindowTitle))
                            {
                                currentDetections.Add(processKey);
                                
                                // Add to detection history if not already present
                                if (!_detectionHistory.ContainsKey(processKey))
                                {
                                    _detectionHistory[processKey] = now;
                                }
                                
                                // Only include if detected for minimum time
                                if (now - _detectionHistory[processKey] >= _minimumDetectionTime)
                                {
                                    _detectedWindows.Add(new DetectedStreamingWindow(candidate.WindowHandle, candidate.ProcessId, CloseKind.BrowserWindow));
                                    string normalizedName = NormalizeDetectedStreamingName(candidate.ProcessName, candidate.WindowTitle);
                                    detectedStreaming.Add(normalizedName);
                                }
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Process might have exited or access denied - ignore
                        continue;
                    }
                }
                
                // Clean up detection history for processes that are no longer detected
                var keysToRemove = _detectionHistory.Keys.Where(key => !currentDetections.Contains(key)).ToList();
                foreach (var key in keysToRemove)
                {
                    _detectionHistory.Remove(key);
                }

                _latestDetectedStreaming = detectedStreaming;
                UpdateQuickLaunchRunningState(_latestDetectedStreaming);
            }
            catch (Exception)
            {
                // Handle errors silently to keep the interface clean
                _latestDetectedStreaming.Clear();
                UpdateQuickLaunchRunningState(_latestDetectedStreaming);
            }
        }

        private List<StreamingWindowCandidate> GetStreamingWindowCandidates()
        {
            var candidates = new List<StreamingWindowCandidate>();
            var seenEdgeProcessIds = new HashSet<int>();

            EnumWindows((hWnd, _) =>
            {
                try
                {
                    if (!IsWindowVisible(hWnd))
                    {
                        return true;
                    }

                    int length = GetWindowTextLength(hWnd);
                    if (length <= 0)
                    {
                        return true;
                    }

                    var titleBuilder = new StringBuilder(length + 1);
                    GetWindowText(hWnd, titleBuilder, titleBuilder.Capacity);
                    string title = titleBuilder.ToString();
                    if (string.IsNullOrWhiteSpace(title))
                    {
                        return true;
                    }

                    GetWindowThreadProcessId(hWnd, out uint processIdValue);
                    if (processIdValue == 0)
                    {
                        return true;
                    }

                    int processId = (int)processIdValue;
                    using var process = Process.GetProcessById(processId);
                    string processName = process.ProcessName;
                    string lowerProcessName = processName.ToLowerInvariant();

                    bool isBrowser = _browserProcesses.Any(name => lowerProcessName.Contains(name));
                    bool isStreamingApp = _streamingAppProcesses.Any(name => lowerProcessName.Contains(name) || lowerProcessName.StartsWith(name));

                    if (!isBrowser && !isStreamingApp)
                    {
                        return true;
                    }

                    bool isQuickLaunchWindow = false;
                    if (lowerProcessName == "msedge")
                    {
                        seenEdgeProcessIds.Add(processId);
                        isQuickLaunchWindow = IsQuickLaunchEdgeProcess(processId);
                    }

                    candidates.Add(new StreamingWindowCandidate(hWnd, processId, processName, title, isQuickLaunchWindow));
                }
                catch
                {
                }

                return true;
            }, IntPtr.Zero);

            // Forget cached Edge processes that no longer have windows open
            foreach (var staleId in _quickLaunchProcessCache.Keys.Where(id => !seenEdgeProcessIds.Contains(id)).ToList())
            {
                _quickLaunchProcessCache.Remove(staleId);
            }

            return candidates;
        }

        private bool IsQuickLaunchEdgeProcess(int processId)
        {
            if (_quickLaunchProcessCache.TryGetValue(processId, out bool cached))
            {
                return cached;
            }

            string? commandLine = GetProcessCommandLine(processId);
            bool isQuickLaunch = commandLine != null &&
                commandLine.Contains(QuickLaunchEdgeProfileDir, StringComparison.OrdinalIgnoreCase);

            // Only cache a definite answer, so a failed read is retried on the next pass
            if (commandLine != null)
            {
                _quickLaunchProcessCache[processId] = isQuickLaunch;
            }

            return isQuickLaunch;
        }

        private static string? GetProcessCommandLine(int processId)
        {
            IntPtr processHandle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (processHandle == IntPtr.Zero)
            {
                return null;
            }

            IntPtr buffer = IntPtr.Zero;
            try
            {
                // First call returns the size needed for the UNICODE_STRING plus its text
                NtQueryInformationProcess(processHandle, ProcessCommandLineInformation, IntPtr.Zero, 0, out int requiredLength);
                if (requiredLength <= 0)
                {
                    return null;
                }

                buffer = Marshal.AllocHGlobal(requiredLength);
                if (NtQueryInformationProcess(processHandle, ProcessCommandLineInformation, buffer, requiredLength, out _) != 0)
                {
                    return null;
                }

                // UNICODE_STRING layout: ushort Length (bytes), ushort MaximumLength, then a pointer-aligned Buffer
                int byteLength = (ushort)Marshal.ReadInt16(buffer);
                IntPtr textPointer = Marshal.ReadIntPtr(buffer, IntPtr.Size);
                if (textPointer == IntPtr.Zero || byteLength == 0)
                {
                    return null;
                }

                return Marshal.PtrToStringUni(textPointer, byteLength / 2);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                }

                CloseHandle(processHandle);
            }
        }

        private bool IsStreamingContent(string windowTitle)
        {
            string lowerTitle = windowTitle.ToLower();
            
            // First check for obvious false positives only
            if (_falsePositivePatterns.Any(pattern => lowerTitle.Contains(pattern)))
            {
                return false;
            }
            
            // High confidence indicators - URL-based detection
            if (IsLikelyStreamingUrl(lowerTitle))
            {
                return true;
            }
            
            // Medium confidence - specific streaming patterns (more lenient matching)
            foreach (var servicePattern in _streamingServicePatterns)
            {
                string serviceName = servicePattern.Key;
                string[] patterns = servicePattern.Value;
                
                // If any specific pattern matches, this is likely actual streaming content
                if (patterns.Any(pattern => lowerTitle.Contains(pattern)))
                {
                    return true;
                }
            }
            
            // Low confidence - general playback indicators (standalone check, no additional validation required)
            if (HasPlaybackIndicators(lowerTitle))
            {
                return true;
            }
            
            // Very low confidence - basic streaming keywords
            if (HasBasicStreamingKeywords(lowerTitle))
            {
                return true;
            }
            
            return false;
        }

        private bool HasBasicStreamingKeywords(string lowerTitle)
        {
            string[] basicKeywords = {
                "playing", "watching", "streaming", "live stream", "video player",
                "media player", "now playing", "currently playing", "episode",
                "season", "movie", "show", "playlist", "queue", "full screen"
            };
            
            return basicKeywords.Any(keyword => lowerTitle.Contains(keyword));
        }

        private bool HasActiveStreamingIndicators(string lowerTitle)
        {
            // Look for indicators that suggest active streaming/playing
            string[] activeIndicators = {
                "playing", "watching", "live", "stream", 
                "now playing", "currently playing", "watch now", "play now",
                "full episode", "season", "episode", "playlist", "queue",
                "resume", "continue watching", "up next"
            };
            
            // Look for duration patterns (e.g., "1:23:45", "45:30")
            if (System.Text.RegularExpressions.Regex.IsMatch(lowerTitle, @"\d{1,2}:\d{2}"))
            {
                return activeIndicators.Any(indicator => lowerTitle.Contains(indicator));
            }
            
            return false;
        }

        // More comprehensive URL-based detection
        private bool IsLikelyStreamingUrl(string windowTitle)
        {
            string lowerTitle = windowTitle.ToLower();
            
            // Common streaming URL patterns and domains
            string[] streamingUrls = {
                "/watch", "/play", "/video", "/stream", "/live", "/player", "/media",
                "netflix.com", "hulu.com", "disneyplus.com", "disney.com", "primevideo.com",
                "youtube.com", "twitch.tv", "spotify.com", "soundcloud.com",
                "hbomax.com", "max.com", "paramount.com", "peacocktv.com",
                "crunchyroll.com", "funimation.com", "apple.com", "music.apple.com"
            };
            
            return streamingUrls.Any(url => lowerTitle.Contains(url));
        }

        // Check if window title suggests video/audio playback
        private bool HasPlaybackIndicators(string windowTitle)
        {
            string lowerTitle = windowTitle.ToLower();
            
            // Media control symbols and playback indicators (removed problematic Unicode)
            string[] playbackIndicators = {
                "playing", "paused", "buffering", "loading", "live",
                "full screen", "theater mode", "miniplayer"
            };
            
            return playbackIndicators.Any(indicator => lowerTitle.Contains(indicator));
        }

        private string GetStreamingDisplayName(string processName, string windowTitle)
        {
            // Extract streaming service name from window title
            string lowerTitle = windowTitle.ToLower();
            string detectedService = "Unknown Service";
            
            foreach (var servicePattern in _streamingServicePatterns)
            {
                string serviceName = servicePattern.Key;
                string[] patterns = servicePattern.Value;
                
                if (patterns.Any(pattern => lowerTitle.Contains(pattern)))
                {
                    detectedService = CapitalizeWords(serviceName);
                    break;
                }
            }
            
            return $"{CapitalizeWords(processName)} - {detectedService}";
        }

        private string CapitalizeWords(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            
            var words = input.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                if (words[i].Length > 0)
                {
                    words[i] = char.ToUpper(words[i][0]) + words[i].Substring(1).ToLower();
                }
            }
            return string.Join(" ", words);
        }

        private void StartTimerButton_Click(object sender, RoutedEventArgs e)
        {
            StartTimer();
        }

        private void PresetButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string tagValue)
            {
                string[] timeParts = tagValue.Split(',');
                if (timeParts.Length == 3)
                {
                    HoursTextBox.Text = timeParts[0];
                    MinutesTextBox.Text = timeParts[1];
                    SecondsTextBox.Text = timeParts[2];
                    
                    // Automatically start the timer after setting the preset
                    StartTimer();
                }
            }
        }

        private void StartTimer()
        {
            if (!ValidateAndSetTime())
                return;

            // Switch to countdown screen
            SetupScreen.Visibility = Visibility.Collapsed;
            CountdownScreen.Visibility = Visibility.Visible;
            
            // Start the timer
            _isPaused = false;
            _endTimeUtc = DateTime.UtcNow + _remainingTime;
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Start();
            _refreshTimer.Interval = _countdownDetectionInterval;
            UpdateRefreshTimerState();
            
            UpdateCountdownDisplay();
            UpdatePauseIndicator(); // Update the pause indicator display
        }

        private bool ValidateAndSetTime()
        {
            try
            {
                int hours = int.Parse(HoursTextBox.Text);
                int minutes = int.Parse(MinutesTextBox.Text);
                int seconds = int.Parse(SecondsTextBox.Text);

                if (hours < 0 || minutes < 0 || seconds < 0 || minutes >= 60 || seconds >= 60)
                {
                    // Reset to default values instead of showing error
                    HoursTextBox.Text = "0";
                    MinutesTextBox.Text = "30";
                    SecondsTextBox.Text = "0";
                    return false;
                }

                _remainingTime = new TimeSpan(hours, minutes, seconds);
                
                if (_remainingTime.TotalSeconds <= 0)
                {
                    // Set to default 30 minutes instead of showing error
                    HoursTextBox.Text = "0";
                    MinutesTextBox.Text = "30";
                    SecondsTextBox.Text = "0";
                    _remainingTime = new TimeSpan(0, 30, 0);
                }

                return true;
            }
            catch (Exception)
            {
                // Reset to default values instead of showing error
                HoursTextBox.Text = "0";
                MinutesTextBox.Text = "30";
                SecondsTextBox.Text = "0";
                _remainingTime = new TimeSpan(0, 30, 0);
                return true;
            }
        }

        private void Timer_Tick(object? sender, EventArgs e)
        {
            if (_isPaused)
            {
                return;
            }

            _remainingTime = _endTimeUtc - DateTime.UtcNow;

            if (_remainingTime <= TimeSpan.Zero)
            {
                _remainingTime = TimeSpan.Zero;
                UpdateCountdownDisplay();
                TimerCompleted();
                return;
            }

            UpdateCountdownDisplay();
            UpdateRefreshTimerState();

            // Wake up just after the displayed second changes, rather than on a fixed 1 s beat
            // that would slowly slip against the clock.
            var untilNextSecond = TimeSpan.FromTicks(_remainingTime.Ticks % TimeSpan.TicksPerSecond);
            if (untilNextSecond == TimeSpan.Zero)
            {
                untilNextSecond = TimeSpan.FromSeconds(1);
            }
            _timer.Interval = untilNextSecond + TimeSpan.FromMilliseconds(15);
        }

        private void UpdateCountdownDisplay()
        {
            // Round up, so the display reads 00:01 during the last second and 00:00 only at the end
            var shown = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, _remainingTime.TotalSeconds)));
            int hours = (int)shown.TotalHours;

            CountdownTextBlock.Text = hours > 0
                ? $"{hours:D2}:{shown.Minutes:D2}:{shown.Seconds:D2}"
                : $"{shown.Minutes:D2}:{shown.Seconds:D2}";
        }

        private void Add30MinButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isFinishing)
            {
                return;
            }

            // Add 30 minutes to the remaining time (and to the end time, if running)
            _remainingTime += TimeSpan.FromMinutes(30);
            if (!_isPaused)
            {
                _endTimeUtc += TimeSpan.FromMinutes(30);
            }
            UpdateRefreshTimerState();
            
            // Update the countdown display immediately
            UpdateCountdownDisplay();
        }

        private void StopTimerButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isFinishing)
            {
                return;
            }

            // Immediately stop timer without confirmation
            StopTimer();
            ReturnToSetupScreen();
        }

        private async void TimerCompleted()
        {
            if (_isFinishing)
            {
                return;
            }

            _timer.Stop();
            bool scansWereRunning = _refreshTimer.IsEnabled;
            _isFinishing = true;
            _refreshTimer.Stop();
            CountdownScreen.IsEnabled = false;

            try
            {
                // Refresh the detected apps list
                RefreshDetectedApps();

                if (!scansWereRunning)
                {
                    // Scans were paused (for example the PC slept while minimised), so windows have
                    // only just been seen. Wait past the detection age rule and look again.
                    await Task.Delay(_minimumDetectionTime + TimeSpan.FromMilliseconds(200));
                    RefreshDetectedApps();
                }

                // Close detected streaming apps and browsers with streaming content.
                // The waiting happens off the UI thread, so the window stays responsive.
                await CloseDetectedAppsAsync(_detectedWindows.ToList());
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error while closing apps at timer end: {ex.Message}");
            }
            finally
            {
                _isFinishing = false;
                CountdownScreen.IsEnabled = true;

                // Return to setup screen
                ReturnToSetupScreen();
            }

            // Lock the PC
            LockWorkStation();
        }

        private async Task CloseDetectedAppsAsync(IReadOnlyList<DetectedStreamingWindow> windows)
        {
            int closedWindows = 0;
            var processesToStop = new Dictionary<int, CloseKind>();

            foreach (var window in windows)
            {
                switch (window.Kind)
                {
                    case CloseKind.BrowserWindow:
                        // Close only this browser window. The browser and its other windows stay open.
                        if (IsWindow(window.WindowHandle) && PostMessage(window.WindowHandle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
                        {
                            closedWindows++;
                        }
                        break;

                    case CloseKind.QuickLaunchWindow:
                        // Ask the window to close, then make sure the dedicated Edge process ends.
                        // It only holds Quick Launch windows, so stopping it never touches the user's own browsing.
                        if (IsWindow(window.WindowHandle) && PostMessage(window.WindowHandle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
                        {
                            closedWindows++;
                        }
                        processesToStop[window.ProcessId] = CloseKind.QuickLaunchWindow;
                        break;

                    case CloseKind.StreamingApp:
                        processesToStop.TryAdd(window.ProcessId, CloseKind.StreamingApp);
                        break;
                }
            }

            // All processes get the same grace period, in parallel, instead of up to 5 s each in turn
            using var grace = new CancellationTokenSource(CloseGracePeriod);
            var results = await Task.WhenAll(processesToStop.Select(entry =>
                Task.Run(() => StopProcessAsync(entry.Key, entry.Value, grace.Token))));

            int closedProcesses = results.Count(closed => closed);
            Debug.WriteLine($"Closed {closedWindows} streaming windows and {closedProcesses} streaming processes");
        }

        private static async Task<bool> StopProcessAsync(int processId, CloseKind kind, CancellationToken graceToken)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                if (process.HasExited)
                {
                    return false;
                }

                if (kind == CloseKind.StreamingApp)
                {
                    process.CloseMainWindow();
                }

                try
                {
                    // Give the process until the shared deadline to close gracefully
                    await process.WaitForExitAsync(graceToken);
                }
                catch (OperationCanceledException)
                {
                    // Force kill if it doesn't close gracefully
                    process.Kill(entireProcessTree: kind == CloseKind.QuickLaunchWindow || ShouldKillProcessTree(process));
                }

                return true;
            }
            catch (Exception ex)
            {
                // Log error but continue with other processes
                Debug.WriteLine($"Error closing process id {processId}: {ex.Message}");
                return false;
            }
        }

        private static bool ShouldKillProcessTree(Process process)
        {
            try
            {
                string name = process.ProcessName.ToLowerInvariant();
                return _killProcessTreeApps.Any(app => name.Contains(app));
            }
            catch
            {
                return false;
            }
        }

        private void StopTimer()
        {
            _timer.Stop();
            _isPaused = false;
        }

        private void ReturnToSetupScreen()
        {
            StopTimer();
            _refreshTimer.Interval = _setupDetectionInterval;
            UpdateRefreshTimerState();
            
            // Switch back to setup screen
            CountdownScreen.Visibility = Visibility.Collapsed;
            SetupScreen.Visibility = Visibility.Visible;
            
            // Refresh the detected apps list
            RefreshDetectedApps();
            
            // Clear active services tracking and detection history
            _currentDetectedStreaming.Clear();
            _detectionHistory.Clear();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Always allow closing without confirmation
            StopTimer();
            base.OnClosing(e);
        }

        private string ExtractServiceName(string windowTitle)
        {
            string lowerTitle = windowTitle.ToLowerInvariant();

            if (TryGetCanonicalServiceName(lowerTitle, out string canonicalName))
            {
                return canonicalName;
            }
            
            foreach (var servicePattern in _streamingServicePatterns)
            {
                string serviceName = servicePattern.Key;
                string[] patterns = servicePattern.Value;
                
                if (patterns.Any(pattern => !IsGenericServicePattern(pattern) && lowerTitle.Contains(pattern)))
                {
                    return CapitalizeWords(serviceName);
                }
            }
            
            return "Unknown Service";
        }

        private string NormalizeDetectedStreamingName(string processName, string windowTitle)
        {
            if (!string.IsNullOrWhiteSpace(windowTitle))
            {
                if (TryGetCanonicalServiceName(windowTitle.ToLowerInvariant(), out string canonicalFromTitle))
                {
                    return canonicalFromTitle;
                }

                string titleService = ExtractServiceName(windowTitle);
                if (!string.Equals(titleService, "Unknown Service", StringComparison.OrdinalIgnoreCase))
                {
                    return titleService;
                }
            }

            string lowerProcess = processName.ToLowerInvariant();

            if (TryGetCanonicalServiceName(lowerProcess, out string canonicalFromProcess))
            {
                return canonicalFromProcess;
            }

            return CapitalizeWords(processName);
        }

        private bool TryGetCanonicalServiceName(string source, out string serviceName)
        {
            if (source.Contains("disney+") || source.Contains("disney plus") || source.Contains("disneyplus"))
            {
                serviceName = "Disney+";
                return true;
            }

            if (source.Contains("netflix"))
            {
                serviceName = "Netflix";
                return true;
            }

            if (source.Contains("hbo max") || source.Contains("hbomax") || source.Contains(" max.com") || source.Contains("max.com") || source.Contains("watch on max"))
            {
                serviceName = "HBO Max";
                return true;
            }

            if (source.Contains("paramount+") || source.Contains("paramount plus") || source.Contains("paramountplus"))
            {
                serviceName = "Paramount+";
                return true;
            }

            if (source.Contains("prime video") || source.Contains("primevideo") || source.Contains("amazon prime") || source.Contains("watch on prime"))
            {
                serviceName = "Prime Video";
                return true;
            }

            if (source.Contains("peacock"))
            {
                serviceName = "Peacock";
                return true;
            }

            if (source.Contains("stremio"))
            {
                serviceName = "Stremio";
                return true;
            }

            if (source.Contains("hulu"))
            {
                serviceName = "Hulu";
                return true;
            }

            if (source.Contains("youtube"))
            {
                serviceName = "YouTube";
                return true;
            }

            serviceName = string.Empty;
            return false;
        }

        private bool IsGenericServicePattern(string pattern)
        {
            return pattern is "watch now" or "continue watching" or "watching" or "playing";
        }

        private void UpdateQuickLaunchRunningState(HashSet<string> newDetectedStreaming)
        {
            if (_currentDetectedStreaming.SetEquals(newDetectedStreaming))
            {
                return;
            }

            _currentDetectedStreaming = new HashSet<string>(newDetectedStreaming, StringComparer.OrdinalIgnoreCase);

            ApplyQuickLaunchButtonState(DisneyPlusQuickLaunchButton, _currentDetectedStreaming.Contains("Disney+"));
            ApplyQuickLaunchButtonState(NetflixQuickLaunchButton, _currentDetectedStreaming.Contains("Netflix"));
            ApplyQuickLaunchButtonState(HboMaxQuickLaunchButton, _currentDetectedStreaming.Contains("HBO Max"));
            ApplyQuickLaunchButtonState(ParamountPlusQuickLaunchButton, _currentDetectedStreaming.Contains("Paramount+"));
            ApplyQuickLaunchButtonState(PrimeVideoQuickLaunchButton, _currentDetectedStreaming.Contains("Prime Video"));
            ApplyQuickLaunchButtonState(PeacockQuickLaunchButton, _currentDetectedStreaming.Contains("Peacock"));
            ApplyQuickLaunchButtonState(StremioQuickLaunchButton, _currentDetectedStreaming.Contains("Stremio"));

            ApplyQuickLaunchButtonState(DisneyPlusQuickLaunchButtonCountdown, _currentDetectedStreaming.Contains("Disney+"));
            ApplyQuickLaunchButtonState(NetflixQuickLaunchButtonCountdown, _currentDetectedStreaming.Contains("Netflix"));
            ApplyQuickLaunchButtonState(HboMaxQuickLaunchButtonCountdown, _currentDetectedStreaming.Contains("HBO Max"));
            ApplyQuickLaunchButtonState(ParamountPlusQuickLaunchButtonCountdown, _currentDetectedStreaming.Contains("Paramount+"));
            ApplyQuickLaunchButtonState(PrimeVideoQuickLaunchButtonCountdown, _currentDetectedStreaming.Contains("Prime Video"));
            ApplyQuickLaunchButtonState(PeacockQuickLaunchButtonCountdown, _currentDetectedStreaming.Contains("Peacock"));
            ApplyQuickLaunchButtonState(StremioQuickLaunchButtonCountdown, _currentDetectedStreaming.Contains("Stremio"));
        }

        private void ApplyQuickLaunchButtonState(Button button, bool isRunning)
        {
            if (isRunning)
            {
                button.BorderBrush = new SolidColorBrush(Color.FromRgb(0x66, 0xB8, 0xFF));
                button.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x78, 0xB0));
                button.Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(0x4A, 0xB8, 0xFF),
                    BlurRadius = 18,
                    ShadowDepth = 0,
                    Opacity = 0.9
                };
            }
            else
            {
                button.BorderBrush = new SolidColorBrush(Color.FromRgb(0x6C, 0x5C, 0xA8));
                button.Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x3A));
                button.Effect = null;
            }
        }

        private void UpdatePauseIndicator()
        {
            // Show/hide pause indicator and update hint text
            if (_isPaused)
            {
                PauseIndicator.Visibility = Visibility.Visible;
                ClickHint.Text = "paused";
                PauseButtonText.Text = "Resume";
                CountdownTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x7A, 0x4A)); // Orange when paused
            }
            else
            {
                PauseIndicator.Visibility = Visibility.Collapsed;
                ClickHint.Text = "running";
                PauseButtonText.Text = "Pause";
                CountdownTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0x8A, 0x4A)); // Green when running
            }
        }

        private void PauseTimerButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isFinishing)
            {
                return;
            }

            if (_isPaused)
            {
                // Resume: the remaining time restarts from now
                _endTimeUtc = DateTime.UtcNow + _remainingTime;
                _isPaused = false;
                _timer.Interval = TimeSpan.FromMilliseconds(50);
            }
            else
            {
                // Pause: freeze the remaining time
                _remainingTime = _endTimeUtc - DateTime.UtcNow;
                if (_remainingTime < TimeSpan.Zero)
                {
                    _remainingTime = TimeSpan.Zero;
                }
                _isPaused = true;
                UpdateCountdownDisplay();
            }

            UpdateRefreshTimerState();
            UpdatePauseIndicator();
        }

        private void QuickLaunchButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string serviceKey)
            {
                return;
            }

            if (!_quickLaunchConfigs.TryGetValue(serviceKey, out var config))
            {
                MessageBox.Show("Quick Launch configuration is missing for this service.", "Launch Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (TryLaunchService(config))
            {
                RefreshDetectedApps();
                return;
            }

            MessageBox.Show($"Unable to launch {config.DisplayName}. Please verify the app or browser is installed.", "Launch Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private bool TryLaunchService(QuickLaunchConfig config)
        {
            if (config.LaunchAsEdgeApp && TryLaunchEdgeAppWindow(config.WebsiteUrl))
            {
                return true;
            }

            foreach (var target in config.AppTargets)
            {
                if (TryLaunchTarget(target))
                {
                    return true;
                }
            }

            if (config.LinkProtocol != null && TryLaunchProtocolHandler(config.LinkProtocol))
            {
                return true;
            }

            if (TryLaunchWebsiteInNewWindow(config))
            {
                return true;
            }

            return false;
        }

        // Finds a desktop app installed in an unexpected folder through the link protocol its
        // installer registers (for example stremio:). The exe is started directly, because
        // opening an unregistered protocol makes Windows show a "get an app" prompt.
        private bool TryLaunchProtocolHandler(string protocol)
        {
            string? handlerPath;
            try
            {
                using var commandKey = Registry.ClassesRoot.OpenSubKey($@"{protocol}\shell\open\command");
                handlerPath = ExtractExecutablePath(commandKey?.GetValue(null) as string ?? string.Empty);
            }
            catch
            {
                return false;
            }

            // Skip handlers that aren't the app itself, such as a browser.
            if (handlerPath == null ||
                !System.IO.Path.GetFileName(handlerPath).Contains(protocol, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return TryLaunchTarget(handlerPath);
        }

        private bool TryLaunchEdgeAppWindow(string websiteUrl)
        {
            string edgeArguments = $"--user-data-dir=\"{QuickLaunchEdgeProfileDir}\" --no-first-run --no-default-browser-check --new-window --app=\"{websiteUrl}\"";

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "msedge.exe",
                    Arguments = edgeArguments,
                    UseShellExecute = true
                });
                return true;
            }
            catch
            {
            }

            string[] edgePaths =
            {
                @"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
                @"C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe"
            };

            foreach (var edgePath in edgePaths)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = edgePath,
                        Arguments = edgeArguments,
                        UseShellExecute = true
                    });
                    return true;
                }
                catch
                {
                }
            }

            return false;
        }

        private bool TryLaunchTarget(string target)
        {
            try
            {
                // File paths (not URI protocols or shell: IDs) may hold environment variables
                // and are only tried if the file is there, so a missing install falls through.
                if (target.Contains('\\') && !target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    target = Environment.ExpandEnvironmentVariables(target);
                    if (!System.IO.File.Exists(target))
                    {
                        return false;
                    }
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = target,
                    UseShellExecute = true
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        private bool TryLaunchWebsiteInNewWindow(QuickLaunchConfig config)
        {
            try
            {
                string? browserPath = GetDefaultBrowserPath();

                if (!string.IsNullOrWhiteSpace(browserPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = browserPath,
                        Arguments = string.Format(config.BrowserArgsTemplate, config.WebsiteUrl),
                        UseShellExecute = true
                    });
                    return true;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = config.WebsiteUrl,
                    UseShellExecute = true
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        private string? GetDefaultBrowserPath()
        {
            try
            {
                using var userChoiceKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice");
                var progId = userChoiceKey?.GetValue("ProgId") as string;
                if (string.IsNullOrWhiteSpace(progId))
                {
                    return null;
                }

                using var commandKey = Registry.ClassesRoot.OpenSubKey($@"{progId}\shell\open\command");
                var command = commandKey?.GetValue(null) as string;
                if (string.IsNullOrWhiteSpace(command))
                {
                    return null;
                }

                return ExtractExecutablePath(command);
            }
            catch
            {
                return null;
            }
        }

        private string? ExtractExecutablePath(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                return null;
            }

            string trimmed = command.Trim();
            if (trimmed.StartsWith("\""))
            {
                int endQuote = trimmed.IndexOf('"', 1);
                if (endQuote > 1)
                {
                    return trimmed.Substring(1, endQuote - 1);
                }
            }

            int exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIndex > 0)
            {
                return trimmed.Substring(0, exeIndex + 4).Trim();
            }

            return null;
        }

        private sealed class StreamingWindowCandidate
        {
            public IntPtr WindowHandle { get; }
            public int ProcessId { get; }
            public string ProcessName { get; }
            public string WindowTitle { get; }
            public bool IsQuickLaunchWindow { get; }

            public StreamingWindowCandidate(IntPtr windowHandle, int processId, string processName, string windowTitle, bool isQuickLaunchWindow)
            {
                WindowHandle = windowHandle;
                ProcessId = processId;
                ProcessName = processName;
                WindowTitle = windowTitle;
                IsQuickLaunchWindow = isQuickLaunchWindow;
            }
        }

        private enum CloseKind
        {
            // A window in a regular browser: close just that window
            BrowserWindow,
            // A window in the dedicated Quick Launch Edge profile: close it and end that Edge process
            QuickLaunchWindow,
            // A standalone streaming app: close the whole app
            StreamingApp
        }

        private readonly record struct DetectedStreamingWindow(IntPtr WindowHandle, int ProcessId, CloseKind Kind);

        private sealed class QuickLaunchConfig
        {
            public string DisplayName { get; }
            public string[] AppTargets { get; }
            public string WebsiteUrl { get; }
            public string BrowserArgsTemplate { get; }
            public bool LaunchAsEdgeApp { get; }
            public string? LinkProtocol { get; }

            public QuickLaunchConfig(string displayName, string[] appTargets, string websiteUrl, string browserArgsTemplate, bool launchAsEdgeApp, string? linkProtocol = null)
            {
                DisplayName = displayName;
                AppTargets = appTargets;
                WebsiteUrl = websiteUrl;
                BrowserArgsTemplate = browserArgsTemplate;
                LaunchAsEdgeApp = launchAsEdgeApp;
                LinkProtocol = linkProtocol;
            }
        }
    }
}