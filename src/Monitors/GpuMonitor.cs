namespace GamingMonitor.Monitors;

using GamingMonitor.Infrastructure;
using Serilog;
using System.Diagnostics;

public class GpuMonitor : IActivityMonitor
{
    private const string CATEGORY_NAME = "GPU Engine";
    private const string COUNTER_NAME = "Utilization Percentage";
    private const int SAMPLE_DELAY_MS = 1000;

    private readonly PerformanceCounterCategory _category = new PerformanceCounterCategory(CATEGORY_NAME);
    // Last raw sample per engine instance, the baseline for the next reading.
    private readonly Dictionary<string, CounterSample> _baselines = new Dictionary<string, CounterSample>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> _nameCache = new Dictionary<int, string>();

    public AppState ActiveState => AppState.Gaming;

    /// <summary>
    /// Last measured total GPU utilization. Updated on every check cycle.
    /// </summary>
    public float LastUtilization { get; private set; }

    /// <summary>
    /// PID of the process with the highest GPU usage, if identifiable.
    /// </summary>
    public int LastTopPid { get; private set; }

    private int _lastActiveTopPid;

    /// <summary>
    /// GPU share of the top process, in percent.
    /// </summary>
    public float LastTopPercent { get; private set; }

    public bool CheckActive() => IsGpuActive();

    public bool IsDefinitivelyInactive()
    {
        // The top consumer is gone and nothing replaced its load:
        // no point waiting out the grace period. PID reuse falls back
        // to normal hysteresis, which is the safe direction.
        if (_lastActiveTopPid <= 0)
        {
            return false;
        }

        try
        {
            Process.GetProcessById(_lastActiveTopPid);
            return false;
        }
        catch (ArgumentException)
        {
            _nameCache.Remove(_lastActiveTopPid);
            return true;
        }
    }

    public string DescribeActive()
    {
        // No percentages here: this text is frozen at transition time,
        // the live load is shown separately.
        return TryGetActiveProcessName(out string name) ? name : "GPU";
    }

    /// <summary>
    /// Friendly name of the current top GPU consumer, if it can be resolved.
    /// Lets the flyout name the running game even when a gamepad drives
    /// the state, without a second perf-counter sampling pass.
    /// </summary>
    public bool TryGetActiveProcessName(out string name)
    {
        string? resolved = ResolveDisplayName(LastTopPid);
        name = resolved ?? string.Empty;
        return !string.IsNullOrWhiteSpace(resolved);
    }

    /// <summary>
    /// Task Manager style name. Resolution order: file description
    /// ("Cyberpunk 2077" for Cyberpunk2077.exe), main window title
    /// (covers packaged/WinGDK builds whose exe has no version info,
    /// e.g. "Solarpunk-WinGDK-Shipping" -> "Solarpunk"), then the raw
    /// exe name as the last resort.
    /// </summary>
    private string? ResolveDisplayName(int pid)
    {
        if (pid <= 0)
        {
            return null;
        }

        if (_nameCache.TryGetValue(pid, out string? cached))
        {
            return cached;
        }

        string processName;
        string? description = null;
        string? productName = null;
        string? windowTitle = null;
        try
        {
            using var process = Process.GetProcessById(pid);

            // Reading ProcessName is safe even for protected game processes.
            processName = process.ProcessName;

            try
            {
                var version = process.MainModule?.FileVersionInfo;
                description = version?.FileDescription;
                productName = version?.ProductName;
            }
            catch
            {
                // MainModule throws for protected/elevated processes; ignore.
            }

            // The window title is often readable even when MainModule is not.
            try { windowTitle = process.MainWindowTitle; } catch { }
        }
        catch
        {
            // Process exited or is inaccessible.
            return null;
        }

        // Prefer real metadata, skipping raw/placeholder names that Unreal
        // builds expose (e.g. "WardogsClient-Win64-Shipping").
        string? resolved = null;
        if (!IsPlaceholder(description, processName))
        {
            resolved = description;
        }
        else if (!IsPlaceholder(productName, processName))
        {
            resolved = productName;
        }
        else if (!IsPlaceholder(windowTitle, processName))
        {
            resolved = windowTitle;
        }

        if (resolved != null)
        {
            string name = resolved.Trim();
            CacheName(pid, name);
            Log.Debug($"[GPU Name] pid {pid}: exe='{processName}', desc='{description}', " +
                $"product='{productName}', title='{windowTitle}' -> '{name}'.");
            return name;
        }

        // Nothing friendly yet. Keep the raw exe name without caching, so
        // later cycles can pick up a window title that settles late.
        Log.Debug($"[GPU Name] pid {pid}: exe='{processName}', desc='{description}', " +
            $"product='{productName}', title='{windowTitle}' -> fallback.");
        return processName;
    }

    /// <summary>
    /// True when a candidate equals the exe name or looks like a raw Unreal
    /// build name rather than a real display title.
    /// </summary>
    private static bool IsPlaceholder(string? candidate, string processName)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return true;
        }

        string value = candidate.Trim();
        return value.Equals(processName, StringComparison.OrdinalIgnoreCase)
            || value.Equals(processName + ".exe", StringComparison.OrdinalIgnoreCase)
            || value.Contains("-Win64-Shipping", StringComparison.OrdinalIgnoreCase)
            || value.Contains("-WinGDK-Shipping", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith("-Shipping", StringComparison.OrdinalIgnoreCase);
    }

    private void CacheName(int pid, string name)
    {
        if (_nameCache.Count > 200)
        {
            _nameCache.Clear();
        }

        _nameCache[pid] = name;
    }

    /// <summary>
    /// Reads the utilization samples of every GPU engine in one pass.
    /// A PerformanceCounter per instance re-read and re-parsed the whole
    /// category on every NextValue() (hundreds of instances, ~0.5 s CPU
    /// per cycle); one ReadCategory() costs a few milliseconds.
    /// </summary>
    private InstanceDataCollection? ReadUtilizationSamples()
    {
        try
        {
            return _category.ReadCategory()[COUNTER_NAME];
        }
        catch (Exception ex)
        {
            Log.Error($"[CRITICAL ERROR] Cannot access GPU performance counters: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Returns total GPU utilization across all engines.
    /// An engine seen last cycle is measured against last cycle's sample
    /// (average over the whole cycle); a new one gets a fresh baseline
    /// and a one-second window.
    /// </summary>
    public float GetTotalUtilization()
    {
        // 1. Baselines for new instances only.
        InstanceDataCollection? first = ReadUtilizationSamples();
        if (first == null)
        {
            return 0;
        }

        if (first.Count == 0)
        {
            _baselines.Clear();
            LastUtilization = 0;
            LastTopPid = 0;
            LastTopPercent = 0;
            return 0;
        }

        foreach (InstanceData data in first.Values)
        {
            _baselines.TryAdd(data.InstanceName, data.Sample);
        }

        // 2. Wait for a valid sample, then sum all engines.
        Thread.Sleep(SAMPLE_DELAY_MS);

        InstanceDataCollection? second = ReadUtilizationSamples();
        if (second == null)
        {
            // Fail-open: an unreadable GPU counts as inactive.
            LastUtilization = 0;
            return 0;
        }

        float total = 0;
        var perPid = new Dictionary<int, float>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (InstanceData data in second.Values)
        {
            seen.Add(data.InstanceName);
            if (_baselines.TryGetValue(data.InstanceName, out CounterSample previous))
            {
                try
                {
                    float value = CounterSample.Calculate(previous, data.Sample);
                    total += value;
                    if (TryParsePid(data.InstanceName, out int pid))
                    {
                        perPid[pid] = perPid.TryGetValue(pid, out float current) ? current + value : value;
                    }
                }
                catch { }
            }

            _baselines[data.InstanceName] = data.Sample;
        }

        // 3. Forget engines of ended processes.
        foreach (string key in _baselines.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _baselines.Remove(key);
        }

        LastUtilization = total;
        if (perPid.Count > 0)
        {
            var top = perPid.MaxBy(kv => kv.Value);
            LastTopPid = top.Key;
            LastTopPercent = top.Value;
        }
        else
        {
            LastTopPid = 0;
            LastTopPercent = 0;
        }

        return total;
    }

    /// <summary>
    /// Instance names look like pid_1234_luid_..._phys_0_eng_0_engtype_3d.
    /// </summary>
    private static bool TryParsePid(string instanceName, out int pid)
    {
        pid = 0;
        string[] parts = instanceName.Split('_');
        return parts.Length > 1 &&
            string.Equals(parts[0], "pid", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(parts[1], out pid);
    }

    /// <summary>
    /// Checks if total GPU utilization exceeds the threshold.
    /// </summary>
    public bool IsGpuActive(float? thresholdPercent = null)
    {
        float threshold = thresholdPercent ?? AppSettings.GpuThresholdPercent;
        float total = GetTotalUtilization();
        bool isActive = total > threshold;

        if (isActive)
        {
            _lastActiveTopPid = LastTopPid;
        }

        Log.Debug($"[GPU Monitor]: {(isActive ? "Active" : "Inactive")}. Utilization: {total:F1}%.");

        return isActive;
    }
}
