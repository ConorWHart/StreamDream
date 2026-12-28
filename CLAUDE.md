# Stream Dream: project guide

Read this first in any new session. It explains what the app does, how it is built and run, and where everything lives in the code. Keep it up to date when the code changes.

## What the app is

Stream Dream ("Digital Wellness Timer") is a small Windows desktop app that works as a sleep timer for streaming. The user sets a countdown. When it reaches zero the app closes any streaming apps and browser windows that are playing streaming content, then locks the PC.

It also has a **Quick Launch** panel with buttons for seven services (Disney+, Netflix, HBO Max, Paramount+, Prime Video, Peacock, and the Stremio desktop app). Each button opens the service, and lights up while that service is detected as running. The look can be switched between eight **themes**.

- Owner: Conor (GitHub `ConorWHart`)
- Repo: https://github.com/ConorWHart/StreamDream (default branch `master`)
- Conor keeps a local clone on his PC (with untracked `publish\` and `.vs\` folders). The repo is public, so keep personal details (full names, emails, user folder paths) out of files and commits; commits use the GitHub noreply address

## Tech stack and configuration

| Item | Value |
|---|---|
| UI framework | WPF (`UseWPF`) |
| Language | C# with `Nullable` and `ImplicitUsings` enabled |
| Target | `net10.0-windows` (.NET 10 LTS), `OutputType` `WinExe` |
| IDE | Visual Studio 2026 (18.x) or the .NET 10 SDK. VS 2022 can't build .NET 10 projects |
| Publish | Framework-dependent (needs the .NET 10 Desktop Runtime on the PC), `win-x64`, single file, ReadyToRun, English-only resources, non-concurrent GC. Exe is about 2.5 MB |
| Icon | `StreamDreamIcon.ico` (copies at repo root and in `StreamDream/`; the project uses the one in `StreamDream/`) |
| NuGet packages | None |
| Tests / CI | None yet |
| Settings / persistence | Only the chosen theme, in `%LocalAppData%\StreamDream\settings.json` (`AppSettings.cs`) |
| Fonts | Fredoka, Barlow Condensed, Outfit, Jost, Doto, Mali, Fraunces and Jersey 10 (SIL Open Font License) and Yellowtail (Apache 2.0) subsets embedded from `StreamDream/Fonts`, licence texts alongside. The Yellowtail and Mali Bold subsets hold only the letters of "Stream Dream" |
| Version | `<Version>` in the `.csproj` (starts at 1.0.0). Shown bottom-left of the Setup screen |
| Updates | Self-updater (`UpdateService.cs`) using GitHub Releases on this repo, which must be public |

The Windows-only parts are P/Invoke into `user32.dll` (`LockWorkStation`, `EnumWindows`, `GetWindowText`, `GetWindowTextLength`, `IsWindowVisible`, `GetWindowThreadProcessId`, `PostMessage`, `IsWindow`), `kernel32.dll` (`OpenProcess`, `CloseHandle`) and `ntdll.dll` (`NtQueryInformationProcess`, used to read a process's command line), `dwmapi.dll` (`DwmSetWindowAttribute`, title bar colours), plus the registry read in `GetDefaultBrowserPath`.

## Build and run

On Windows with the .NET 10 SDK (or Visual Studio 2026):

```powershell
# Run from source
dotnet run --project StreamDream/StreamDream.csproj

# Debug build
dotnet build StreamDream.sln

# Release single-file exe (framework-dependent: target PC needs the .NET 10 Desktop Runtime)
dotnet publish StreamDream/StreamDream.csproj -c Release -o publish
```

In Visual Studio: open `StreamDream.sln` and press F5. The published exe lands in `publish\StreamDream.exe` with the command above. Conor's untracked `Properties\PublishProfiles\FolderProfile.pubxml` overrides publish settings when publishing from Visual Studio, so keep it in step with the `.csproj`.

If the .NET 10 Desktop Runtime is missing, Windows shows a prompt with a download link when the exe starts. Get it from https://dotnet.microsoft.com/download/dotnet/10.0 (".NET Desktop Runtime", x64).

On Linux or a cloud container the app can't run (WPF and user32 are Windows-only), but it can be built: install `dotnet-sdk-10.0` and run `dotnet publish StreamDream/StreamDream.csproj -c Release -o /tmp/pubout -p:EnableWindowsTargeting=true`. That compiles the XAML and the code and produces the real exe. Running and manual testing must happen on Conor's PC.

Careful when testing: when the timer ends, the app really does kill processes and lock the PC. Use a short custom time (for example 0h 0m 10s) and save your work in other windows first.

## File map

```
StreamDream.sln               Solution, one project
StreamDream/
  StreamDream.csproj          Build and publish settings (see table above)
  App.xaml / App.xaml.cs      Application entry. StartupUri = MainWindow.xaml. No startup logic.
  MainWindow.xaml             Thin shell: `ThemeHost` (the current theme) and the `ThemePicker` overlay
  MainWindow.xaml.cs          All logic: timer, detection, closing, Quick Launch, updates, theme switching
  AppState.cs                 What themes bind to: `AppState`, `ServiceItem`, `RelayCommand`
  AppSettings.cs              Saves and loads the chosen theme
  Themes/
    ThemeCatalog.cs           List of themes: id, name, factory, title bar colours
    OriginalTheme.xaml        The original look
    LightsOutTheme.xaml       Moon and apartment building
    FlipClockTheme.xaml       Red flip clock
    SundownTheme.xaml         Flat colour, big type, setting sun
    LastShowTheme.xaml        Movie theater at dusk, neon marquee with bulbs
    PatchworkTheme.xaml       Dark quilt with stitched numbers
    CampfireTheme.xaml        Tent, fox and a campfire under pines, lanterns for services
    BedtimeQuestTheme.xaml    Pixel game: a hero walks home to bed through a scrolling forest
    QuestScene.cs             Bedtime Quest's world: scrolling, coins, the hero and his house
    Quest/                    Its pixel art (PNG, drawn at 4x)
    StitchedDigits.cs         Draws Patchwork's numbers (it uses no font for them)
    ThemePicker.xaml(.cs)     "Choose a theme" popup, same look over every theme
    ThemeHelpers.cs           Converters (moon ring, sunset, nightfall, marquee bulbs, quilt progress, campfire), `SelectAllOnFocus` and `ShrinkToFit`
    ThemeResources.xaml       Shared icons
    Previews/                 Picker pictures, named after the theme id
  Fonts/                      Embedded theme fonts and their licences
  UpdateService.cs            Self-updater: GitHub release check, download, verify, swap exe
  StreamDreamIcon.ico
README.md                     Just a title, no content
.gitignore / .gitattributes   Standard Visual Studio templates
release.ps1                   Builds the exe and publishes it as a GitHub release (see Updates)
```

The logic lives in `MainWindow`; the updater is the static class `UpdateService`. Themes contain no logic.

## Themes

Each theme is a `UserControl` that draws **both** screens (Setup and Countdown) and binds to the window's `DataContext`, an `AppState`. `MainWindow` keeps `AppState` up to date and handles its commands, so all themes behave the same and the logic never touches a theme's elements. Only the current theme is created.

- **Switching:** the palette button beside the "Stream Dream" title on each theme's Setup screen runs `ChooseTheme`, which opens `ThemePicker`. Picking a card applies the theme at once, saves it and closes the popup. The X, Esc or a click outside closes it without a change. There is no button on the Countdown screens.
- **Default:** `original`, also used if `settings.json` is missing, damaged or names an unknown theme.
- **Title bar:** `ThemeInfo` caption colours tint the Windows title bar on Windows 11; the original theme keeps the system colours.
- **Screens:** `IsSetup` / `IsCountdown` drive visibility. `IsInteractive` is false while apps are being closed.
- **Update notice:** every theme shows it on Setup only. The original uses `UpdateMessage`, the others the shorter `UpdateShortMessage`.
- **Original:** laid out at real size in a normal or larger window (Setup items don't grow). Below 960x640 `ShrinkToFit` scales the whole screen down, so nothing is cut off and the countdown stays readable. **The others** are drawn on a fixed 1000x668 canvas inside a `Viewbox`, so everything scales with the window; their scenery runs far past the canvas edges to fill any shape of window. The window itself can't go below 480x340.
- **Progress scenery:** Lights Out, Sundown, Last Show, Patchwork and Campfire change with `RemainingFraction`. It is reset to 1 on returning to Setup, so scenery shared by both screens starts fresh. Converters for large areas move in steps and reuse their last result, so the whole window isn't redrawn every second.
- **Bedtime Quest's journey:** `QuestScene` is a still picture on Setup. During a countdown the hero stays put and the world scrolls past at 24 units a second. The distance to his house comes from `RemainingSeconds`, so he reaches the door as the timer ends whatever its length; then he is inside and the lights go out. There is a coin every minute and a flag with three coins every five. It is kept light because it runs for the whole timer: six moves a second that only shift layers already drawn, and nothing runs while paused, minimised or on Setup. With Windows' animations turned off it moves once a second. The layers repeat at lengths that divide into 30 minutes of walking, so +30 min doesn't make the scenery jump, and `path.png` has clear ground wherever the house or a coin can stand. Keep both true if the art or speed changes.
- **Fonts:** `FredokaDigits`, `JostDigits`, `FrauncesDigits` and `JerseyTenDigits` are digits-only copies with equal-width numbers so the countdown doesn't jitter. `Doto`'s colon was redrawn, because the original looked like a dagger. `BarlowCondensed` was renamed (no space) because WPF otherwise reads "Condensed" as a stretch and picks the wrong weight. Jersey 10 is embedded as `JerseyTen`.

**To add a theme:** create the `UserControl`, bind it to `AppState`, add `Themes/Previews/<id>.png` (600x403), and add a line to `ThemeCatalog.All`.

## How the logic works (`MainWindow.xaml.cs`)

### Timers
- `_timer`: a `DispatcherTimer`. The countdown runs against a fixed end time, `_endTimeUtc`: each tick sets `_remainingTime = _endTimeUtc - now`, so it can't drift, and time spent asleep counts. After each tick the interval is reset to fire just after the displayed second changes. The display rounds up, so it shows 00:00 only at the end. At 0 or below it calls `TimerCompleted()`.
- `_refreshTimer`: re-runs `RefreshDetectedApps()` every 2.8 s on the Setup screen and every 1.4 s during a countdown, plus one pass at launch. `UpdateRefreshTimerState()` stops it while the window is minimised, except during the last 15 s (`FinalScanWindow`) of a running countdown, so the 1 s / 3 s detection rules still have time to confirm windows before the end. Restoring the window scans straight away.
- Pause freezes `_remainingTime`; resume sets a new `_endTimeUtc` from now. +30 min adds to both, and to `_totalTime`, which themes use to show progress.

### Flow
`StartTimer()` → `ValidateAndSetTime()` → `AppState.IsCountdown = true` → start `_timer`.
At zero: `TimerCompleted()` (async; sets `_isFinishing` and `AppState.IsFinishing`, which disables the countdown buttons) → `RefreshDetectedApps()` (if scans were paused, waits 3.2 s and scans again) → `await CloseDetectedAppsAsync()` → `ReturnToSetupScreen()` → `LockWorkStation()`.
Stop button: `StopAndReturn()`.

Input validation (`ValidateAndSetTime`): non-numeric input silently becomes 30 min and the timer starts. Out-of-range input (negative, or minutes/seconds ≥ 60) resets the fields to 0/30/0 and does **not** start. A total of zero becomes 30 min. No error messages are shown.

### Streaming detection (`RefreshDetectedApps`)
1. `GetStreamingWindowCandidates()` enumerates visible top-level windows with a title, using `EnumWindows`. It keeps those whose process name contains a name from `_browserProcesses` (chrome, firefox, msedge, opera, brave, safari) or `_streamingAppProcesses`.
2. **Quick Launch windows** (an `msedge` process whose command line contains the dedicated profile folder, see Quick Launch below) count as streaming whatever their title, once seen for 1 s. The command-line check is cached per process ID in `_quickLaunchProcessCache`.
3. For **standalone app** processes: any window with a title counts once it has been seen for 1 s.
4. For **browser** processes: the window title must pass `IsStreamingContent()` and be seen for 3 s (`_minimumDetectionTime`). `IsStreamingContent` checks these in order:
   - `_falsePositivePatterns` (search pages, GitHub, sign-in pages and so on) → not streaming
   - `IsLikelyStreamingUrl` (domains and paths like `/watch`) → streaming
   - `_streamingServicePatterns` dictionary (per-service title fragments) → streaming
   - `HasPlaybackIndicators` ("playing", "paused", "loading", "live", ...) → streaming
   - `HasBasicStreamingKeywords` ("episode", "movie", "show", ...) → streaming
5. Each match goes into `_detectedWindows` as a `DetectedStreamingWindow` (window handle, process ID, `CloseKind`). Normalised service names (`NormalizeDetectedStreamingName` → `TryGetCanonicalServiceName`) go into `_latestDetectedStreaming`, which drives `UpdateQuickLaunchRunningState` (sets `ServiceItem.IsRunning`; each theme lights its button its own way).
6. `_detectionHistory` maps `"{pid}_{title}"` to the time first seen. Entries that drop out are removed, so a title change restarts the 1 s or 3 s wait.

### Closing apps (`CloseDetectedAppsAsync`)
What happens depends on the window's `CloseKind`:
- `BrowserWindow` (a normal Chrome/Edge/Firefox/... window): posts `WM_CLOSE` to that one window. The browser and its other windows stay open. All tabs inside that window close with it.
- `QuickLaunchWindow`: posts `WM_CLOSE`, then waits up to 5 s for the dedicated Edge process to exit and kills its process tree if not. This is safe because that process only holds Quick Launch windows.
- `StreamingApp` (standalone apps such as Spotify, VLC or Stremio): `CloseMainWindow()` on the process, waits up to 5 s, then `Kill()`. Apps in `_killProcessTreeApps` (Stremio) are killed with their child processes.

Processes are stopped in parallel on the thread pool (`StopProcessAsync`), all sharing one 5 s grace period (`CloseGracePeriod`), so the UI never blocks and the PC locks at most about 5 s after the timer ends. Errors only go to `Debug.WriteLine`.

### Quick Launch (`LaunchService` → `TryLaunchService`)
Configs live in `_quickLaunchConfigs`, keyed by `ServiceItem.Key` (`disneyplus`, `netflix`, `hbomax`, `paramountplus`, `primevideo`, `peacock`, `stremio`). Each config has a display name, app targets (URI protocols and `shell:AppsFolder\...` IDs for Store apps), a website URL, browser args and `launchAsEdgeApp`. The launch order is:
1. If `LaunchAsEdgeApp` (true for all except Stremio): `msedge.exe --user-data-dir="%LocalAppData%\StreamDream\EdgeProfile" --no-first-run --no-default-browser-check --new-window --app="<url>"`, trying PATH and then the two standard Edge install paths. The separate `--user-data-dir` (`QuickLaunchEdgeProfileDir`) makes Edge run these windows in their own process, apart from the user's normal Edge. The user signs in to each service once in that profile and the login persists there.
2. Each app target through the shell. A target that is a file path (contains `\`, not `shell:`) has environment variables expanded and is skipped if the file doesn't exist
3. The default browser (read from the registry `UserChoice` ProgId) with `--new-window <url>`, or a plain shell open of the URL

So in practice Edge app windows are used whenever Edge is installed, and the Store-app targets are only fallbacks.

**Stremio** is the exception: it is a desktop app, so `LaunchAsEdgeApp` is false. Its app targets are Stremio 5 (`%LocalAppData%\Programs\Stremio\stremio-shell-ng.exe`), then Stremio 4 (`%LocalAppData%\Programs\LNV\Stremio-4\stremio.exe`), plus the Program Files equivalents. If none exist, `TryLaunchProtocolHandler` reads the exe registered for `stremio:` links (`LinkProtocol`) from the registry, which covers custom install folders. `https://web.stremio.com/` in the default browser is the last fallback. Detection is by the `stremio` entry in `_streamingAppProcesses`. Stremio runs its streaming server as a child process (`stremio-runtime`), so it is listed in `_killProcessTreeApps`, and a forced kill at timer end takes the whole process tree. A `MessageBox` appears if everything fails.

**To add a service:** add an entry to `_quickLaunchConfigs`, a `ServiceItem` (same key, plus a 20x20 icon path) in `CreateState`, and a case in `TryGetCanonicalServiceName` that returns the same name. Every theme except Original lists services automatically, but the grids are sized for seven (the eighth place is a sleeper in Lights Out and a cat in Patchwork, whose `ServicePatch` template also picks the teal patches by service key; Campfire hangs its lanterns at seven set heights to follow the rope). `OriginalTheme.xaml` needs a button on each screen.

## Updates (`UpdateService.cs` + the `Updates` region of `MainWindow.xaml.cs`)

Releases go on this repo, `ConorWHart/StreamDream`, which Conor makes **public** so the app can check and download anonymously (Conor's choice, Dec 2026; a separate releases-only repo was dropped). Each release is tagged `vX.Y.Z` and has `StreamDream.exe` attached. If the repo is private, the check gets a 404 and silently finds nothing.

- **When:** 10 s after launch, then every 6 h (`_updateCheckTimer`). Not while `_isFinishing`. Disabled in Debug builds and when the exe isn't named `StreamDream.exe` (`UpdateService.IsEnabled`).
- **Check:** anonymous `GET api.github.com/repos/ConorWHart/StreamDream/releases/latest` (drafts and pre-releases are skipped by GitHub). Newer only if the tag's major.minor.build is above the running assembly version. 404 (no releases) and network errors are silent.
- **Install:** downloads to `StreamDream.exe.download` next to the exe, checks size, the SHA-256 GitHub records for the asset (`digest`), and that the exe's file version matches the tag. Then renames the running exe to `StreamDream.exe.old` (Windows allows renaming a running exe) and moves the download into its place. If the second move fails the old exe is put back.
- **After install:** the banner says the new version is installed, with *Restart now* (starts the new exe, shuts this one down) and *Later*. Either way the next launch runs the new version, which deletes `StreamDream.exe.old` (`CleanupAsync`, retries for ~30 s).
- **If the folder isn't writable** (for example under Program Files) or install fails, the banner offers *Download*, which opens the release page.
- If the exe on disk is already at the new version (another running copy installed it), it skips the download and just shows the banner.
- The exe is unsigned. A file the app downloads itself carries no Mark of the Web, so SmartScreen doesn't prompt on update.

**Releasing a version:** bump `<Version>` in the `.csproj`, then run `.\release.ps1 -Notes "..."` from the repo root (needs the GitHub CLI, `gh auth login`). It publishes, checks the exe's version, and runs `gh release create vX.Y.Z publish\StreamDream.exe --repo ConorWHart/StreamDream`. `-DryRun` builds and checks only. Copies built before the updater was added can't update themselves, so install the first updater build by hand.

## Known quirks and risks

These are observations, not agreed bugs. Check with Conor before changing behaviour.

- **Over-broad kill list.** `_streamingAppProcesses` includes discord, slack, zoom, teams, skype, obs, streamlabs, spotify, vlc and others. Matching is substring-based, so short entries like `max`, `prime` and `disney` can catch unrelated processes. Anything matched with a visible titled window is closed at timer end.
- **Browser windows close whole.** Since Dec 2026 only the detected browser window closes (not the whole browser), but every tab in that window goes with it.
- **Loose browser keywords.** Words like "loading", "live", "show", "movie", "season", "/media" and "playing" mark any browser window as streaming.
- **Inconsistent validation.** See the input validation notes above.
- **Dead code.** `HasActiveStreamingIndicators`, `GetStreamingDisplayName` and the `// ...existing code...` comment are unused leftovers.
- **Naming.** Both `"disney+"` and `"disneyplus"` keys exist in `_streamingServicePatterns`, and so do both Prime keys.
- **HBO Max URL.** It points at `https://www.max.com/`. The service has since rebranded back to HBO Max (hbomax.com), so check this if launching misbehaves.
- No tests, no CI, no README content, no system tray, and no single-instance guard.
- **Release version must be bumped.** A release whose exe still reports the old version fails the updater's version check, so users get the *Download* banner instead of an automatic install.

## Git history

The public history starts fresh at the Dec 2026 public release (one initial commit). Earlier history (Apr to Dec 2026: initial project, Quick Launch, project guide, window-only closing, .NET 10, Stremio, updater) is kept in a private repo.
