namespace GamingMonitor.Infrastructure;

using Serilog;
using System.Text.Json;

public static class AppSettings
{
    public const float DefaultGpuThresholdPercent = 25.0f;
    public const float MinGpuThresholdPercent = 5.0f;
    public const float MaxGpuThresholdPercent = 90.0f;

    public const int DefaultCheckIntervalMs = 10000;
    public const int MinCheckIntervalMs = 2000;
    public const int MaxCheckIntervalMs = 60000;

    public const int DefaultGamepadInactivityCycles = 30;
    public const int DefaultDownloadInactivityCycles = 5;
    public const int DefaultGpuInactivityCycles = 10;
    public const int MinInactivityCycles = 1;
    public const int MaxInactivityCycles = 600;

    public const int DefaultAfkTimeoutMinutes = 120;
    public const int MaxAfkTimeoutMinutes = 720;

    public const int DefaultShutdownGraceMinutes = 0;
    public const int MaxShutdownGraceMinutes = 60;

    private static readonly string _settingsPath = Path.Combine(AppContext.BaseDirectory, "assets", "settings.json");

    private static float _gpuThresholdPercent = DefaultGpuThresholdPercent;
    private static bool _showStateNotifications = true;
    private static int _checkIntervalMs = DefaultCheckIntervalMs;
    private static int _gamepadInactivityCycles = DefaultGamepadInactivityCycles;
    private static int _downloadInactivityCycles = DefaultDownloadInactivityCycles;
    private static int _gpuInactivityCycles = DefaultGpuInactivityCycles;
    private static int _afkTimeoutMinutes = DefaultAfkTimeoutMinutes;
    private static int _shutdownGraceMinutes = DefaultShutdownGraceMinutes;
    private static List<string> _downloadProcesses = new List<string> { "steam", "gamingservicesnet" };
    private static string _skippedUpdateVersion = string.Empty;
    private static bool _dirty;
    private static string? _lastLoadError;

    // (write time, size) of settings.json as last parsed by Reload; null forces a read.
    private static (DateTime WriteTimeUtc, long Length)? _loadedStamp;

    // The flyout (UI thread) writes while the engine (worker) reloads every
    // cycle. Without the lock a slider change landing between the _dirty
    // check and the file read was silently reverted.
    private static readonly object _sync = new object();

    private static void SetField<T>(ref T field, T value)
    {
        lock (_sync)
        {
            if (!EqualityComparer<T>.Default.Equals(field, value))
            {
                field = value;
                _dirty = true;
            }
        }
    }

    public static float GpuThresholdPercent
    {
        get => _gpuThresholdPercent;
        set => SetField(ref _gpuThresholdPercent, Math.Clamp(value, MinGpuThresholdPercent, MaxGpuThresholdPercent));
    }

    public static bool ShowStateNotifications
    {
        get => _showStateNotifications;
        set => SetField(ref _showStateNotifications, value);
    }

    public static int CheckIntervalMs
    {
        get => _checkIntervalMs;
        set => SetField(ref _checkIntervalMs, Math.Clamp(value, MinCheckIntervalMs, MaxCheckIntervalMs));
    }

    public static int GamepadInactivityCycles
    {
        get => _gamepadInactivityCycles;
        set => SetField(ref _gamepadInactivityCycles, Math.Clamp(value, MinInactivityCycles, MaxInactivityCycles));
    }

    public static int DownloadInactivityCycles
    {
        get => _downloadInactivityCycles;
        set => SetField(ref _downloadInactivityCycles, Math.Clamp(value, MinInactivityCycles, MaxInactivityCycles));
    }

    public static int GpuInactivityCycles
    {
        get => _gpuInactivityCycles;
        set => SetField(ref _gpuInactivityCycles, Math.Clamp(value, MinInactivityCycles, MaxInactivityCycles));
    }

    /// <summary>
    /// Minutes without any input (gamepad, keyboard, mouse) before Gaming
    /// is force-released. 0 means Never (disabled).
    /// </summary>
    public static int AfkTimeoutMinutes
    {
        get => _afkTimeoutMinutes;
        set => SetField(ref _afkTimeoutMinutes, Math.Clamp(value, 0, MaxAfkTimeoutMinutes));
    }

    /// <summary>
    /// Grace period after downloads finish before offering shutdown.
    /// 0 means Never (disabled).
    /// </summary>
    public static int ShutdownGraceMinutes
    {
        get => _shutdownGraceMinutes;
        set => SetField(ref _shutdownGraceMinutes, Math.Clamp(value, 0, MaxShutdownGraceMinutes));
    }

    /// <summary>
    /// Release tag the user chose to skip. Empty means none skipped.
    /// </summary>
    public static string SkippedUpdateVersion
    {
        get => _skippedUpdateVersion;
        set => SetField(ref _skippedUpdateVersion, value ?? string.Empty);
    }

    public static List<string> DownloadProcesses
    {
        get => _downloadProcesses;
        set
        {
            var cleaned = value?
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList() ?? new List<string>();
            lock (_sync)
            {
                if (!cleaned.SequenceEqual(_downloadProcesses, StringComparer.OrdinalIgnoreCase))
                {
                    _downloadProcesses = cleaned;
                    _dirty = true;
                }
            }
        }
    }

    /// <summary>
    /// Loads settings from settings.json if it exists, otherwise keeps defaults.
    /// </summary>
    public static void Load(bool log = true)
    {
        lock (_sync)
        {
            LoadCore(log);
        }
    }

    private static void LoadCore(bool log)
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                if (log)
                {
                    Log.Information($"[Settings] No settings file at '{_settingsPath}', using defaults " +
                        $"(shutdown after download: {ShutdownGraceMinutes} min).");
                }

                return;
            }

            string json = File.ReadAllText(_settingsPath);
            var data = JsonSerializer.Deserialize<SettingsData>(json);
            if (data != null)
            {
                GpuThresholdPercent = data.GpuThresholdPercent;
                ShowStateNotifications = data.ShowStateNotifications;
                CheckIntervalMs = data.CheckIntervalMs;
                GamepadInactivityCycles = data.GamepadInactivityCycles;
                DownloadInactivityCycles = data.DownloadInactivityCycles;
                GpuInactivityCycles = data.GpuInactivityCycles;
                AfkTimeoutMinutes = data.AfkTimeoutMinutes;
                DownloadProcesses = data.DownloadProcesses;
                SkippedUpdateVersion = data.SkippedUpdateVersion;
                ShutdownGraceMinutes = data.ShutdownGraceMinutes;
            }

            if (log)
            {
                Log.Information($"[Settings] Loaded from '{_settingsPath}'. GPU threshold: {GpuThresholdPercent:F0}%, interval: {CheckIntervalMs}ms, " +
                    $"download timeout: {DownloadInactivityCycles} cycles, shutdown after download: {ShutdownGraceMinutes} min.");
            }

            // Memory now matches the file; only unsaved user edits are dirty.
            _dirty = false;

            if (_lastLoadError != null)
            {
                Log.Information("[Settings] Settings file readable again.");
                _lastLoadError = null;
            }
        }
        catch (Exception ex)
        {
            // Reload runs every cycle: a broken file used to log the same
            // error every ~10 s. Log once per distinct failure instead.
            if (log || ex.Message != _lastLoadError)
            {
                Log.Error($"[Settings ERROR] Failed to load settings, keeping current values: {ex.Message}");
            }

            _lastLoadError = ex.Message;
        }
    }

    /// <summary>
    /// Reloads settings from disk, logging only when something actually changed.
    /// Picks up hand edits to settings.json.
    /// </summary>
    public static void Reload()
    {
        lock (_sync)
        {
            ReloadCore();
        }
    }

    /// <summary>
    /// Write time and size of settings.json, or null when it is missing or
    /// cannot be read (fail-open: no stamp means "read the file").
    /// </summary>
    private static (DateTime WriteTimeUtc, long Length)? ReadFileStamp()
    {
        try
        {
            var info = new FileInfo(_settingsPath);
            return info.Exists ? (info.LastWriteTimeUtc, info.Length) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void ReloadCore()
    {
        // Never clobber edits the user made but has not saved yet: the
        // settings form persists on close, so a cycle in between would
        // otherwise read the old file and silently revert the change.
        if (_dirty)
        {
            return;
        }

        // Skip the read while the file is unchanged. Stamp taken BEFORE
        // reading: a write racing the read costs one extra read next cycle
        // instead of a missed edit. Compared for inequality, not "newer":
        // a copied or restored file can carry an older timestamp.
        var stamp = ReadFileStamp();
        if (stamp != null && stamp == _loadedStamp)
        {
            return;
        }

        float oldThreshold = GpuThresholdPercent;
        bool oldNotifications = ShowStateNotifications;
        int oldInterval = CheckIntervalMs;
        int oldGamepad = GamepadInactivityCycles;
        int oldDownload = DownloadInactivityCycles;
        int oldGpu = GpuInactivityCycles;
        int oldAfk = AfkTimeoutMinutes;
        var oldProcesses = DownloadProcesses;
        string oldSkipped = SkippedUpdateVersion;
        int oldShutdown = ShutdownGraceMinutes;

        Load(log: false);

        // Trust the stamp only after a clean parse: a read that caught an
        // editor mid-save may already carry the final timestamp, and must
        // be retried next cycle.
        _loadedStamp = _lastLoadError == null ? stamp : null;

        if (GpuThresholdPercent != oldThreshold ||
            ShowStateNotifications != oldNotifications ||
            CheckIntervalMs != oldInterval ||
            GamepadInactivityCycles != oldGamepad ||
            DownloadInactivityCycles != oldDownload ||
            GpuInactivityCycles != oldGpu ||
            AfkTimeoutMinutes != oldAfk ||
            !DownloadProcesses.SequenceEqual(oldProcesses, StringComparer.OrdinalIgnoreCase) ||
            SkippedUpdateVersion != oldSkipped ||
            ShutdownGraceMinutes != oldShutdown)
        {
            Log.Information($"[Settings] Reloaded. GPU threshold: {GpuThresholdPercent:F0}%, interval: {CheckIntervalMs}ms.");
        }
    }

    /// <summary>
    /// Persists current settings to settings.json, but only if something changed.
    /// Returns true when the file was actually written.
    /// </summary>
    public static bool Save()
    {
        lock (_sync)
        {
            return SaveCore();
        }
    }

    private static bool SaveCore()
    {
        if (!_dirty)
        {
            return false;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var data = new SettingsData
            {
                GpuThresholdPercent = GpuThresholdPercent,
                ShowStateNotifications = ShowStateNotifications,
                CheckIntervalMs = CheckIntervalMs,
                GamepadInactivityCycles = GamepadInactivityCycles,
                DownloadInactivityCycles = DownloadInactivityCycles,
                GpuInactivityCycles = GpuInactivityCycles,
                AfkTimeoutMinutes = AfkTimeoutMinutes,
                DownloadProcesses = DownloadProcesses,
                SkippedUpdateVersion = SkippedUpdateVersion,
                ShutdownGraceMinutes = ShutdownGraceMinutes
            };
            string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            // Write aside and swap in, so a crash mid-write cannot leave
            // a truncated settings.json behind.
            string tempPath = _settingsPath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _settingsPath, overwrite: true);
            _dirty = false;

            Log.Information($"[Settings] Saved. GPU threshold: {GpuThresholdPercent:F0}%.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"[Settings ERROR] Failed to save settings: {ex.Message}");
            return false;
        }
    }

    private sealed class SettingsData
    {
        public float GpuThresholdPercent { get; set; } = DefaultGpuThresholdPercent;
        public bool ShowStateNotifications { get; set; } = true;
        public int CheckIntervalMs { get; set; } = DefaultCheckIntervalMs;
        public int GamepadInactivityCycles { get; set; } = DefaultGamepadInactivityCycles;
        public int DownloadInactivityCycles { get; set; } = DefaultDownloadInactivityCycles;
        public int GpuInactivityCycles { get; set; } = DefaultGpuInactivityCycles;
        public int AfkTimeoutMinutes { get; set; } = DefaultAfkTimeoutMinutes;
        public List<string> DownloadProcesses { get; set; } = new List<string> { "steam", "gamingservicesnet" };
        public string SkippedUpdateVersion { get; set; } = string.Empty;
        public int ShutdownGraceMinutes { get; set; } = DefaultShutdownGraceMinutes;
    }
}
