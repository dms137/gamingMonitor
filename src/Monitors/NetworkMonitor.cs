namespace GamingMonitor.Monitors;

using GamingMonitor.Infrastructure;
using Serilog;
using System.Diagnostics;

public class NetworkMonitor : IActivityMonitor, IDisposable
{
    private const int DOWNLOAD_THRESHOLD_BYTES_PER_SEC = 1_310_720; // ~10 Mbps

    private readonly PerformanceCounterCategory _category = new PerformanceCounterCategory("Process");

    private readonly Dictionary<string, ProcessMonitor> _monitors =
        new Dictionary<string, ProcessMonitor>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Syncs tracked processes with the configuration, disposing removed ones.
    /// </summary>
    private void SyncMonitors(IEnumerable<string> processNames)
    {
        var wanted = new HashSet<string>(processNames, StringComparer.OrdinalIgnoreCase);

        foreach (string name in wanted)
        {
            _monitors.TryAdd(name, new ProcessMonitor(name));
        }

        foreach (string expired in _monitors.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            try { _monitors[expired].Dispose(); }
            catch { }
            _monitors.Remove(expired);
        }
    }

    public AppState ActiveState => AppState.Downloading;

    /// <summary>
    /// Name and rate of the most active download, updated every cycle.
    /// </summary>
    public string LastActiveName { get; private set; } = string.Empty;

    public float LastActiveRateMbps { get; private set; }

    /// <summary>
    /// Last cycle's I/O rate summed over all tracked processes, active or
    /// not, and the busiest of them. Used for download episode statistics.
    /// </summary>
    public float LastTotalBytesPerSec { get; private set; }

    public string LastBusiestName { get; private set; } = string.Empty;

    public bool CheckActive() => CheckAllDownloads();

    public string DescribeActive() => string.IsNullOrEmpty(LastActiveName)
        ? "Game download"
        : $"{LastActiveName} · {LastActiveRateMbps:F1} MB/s";

    /// <summary>
    /// Main check method that calls GetInstanceNames() once per cycle.
    /// </summary>
    public bool CheckAllDownloads()
    {
        string[] allInstanceNames;

        try
        {
            allInstanceNames = _category.GetInstanceNames();
        }
        catch (Exception ex)
        {
            Log.Error($"[CRITICAL ERROR] Cannot access Process performance counters: {ex.Message}");
            LastTotalBytesPerSec = 0;
            return false;
        }

        SyncMonitors(AppSettings.DownloadProcesses);

        bool isAnyActive = false;
        string topName = string.Empty;
        float topRateMB = 0;
        float totalRate = 0;
        float busiestRate = -1;
        string busiestName = string.Empty;

        foreach (var monitor in _monitors.Values)
        {
            float rate = monitor.GetTotalRateBytesPerSec(allInstanceNames);
            totalRate += rate;
            if (rate > busiestRate)
            {
                busiestRate = rate;
                busiestName = monitor.BaseName;
            }

            bool isActive = rate > DOWNLOAD_THRESHOLD_BYTES_PER_SEC;
            float rateMB = rate / (1024f * 1024f);

            Log.Debug($"[DL Monitor] {monitor.BaseName}: {(isActive ? "Active" : "Inactive")}. Rate: {rateMB:F2} MB/s.");

            if (isActive)
            {
                isAnyActive = true;
                if (rateMB > topRateMB)
                {
                    topRateMB = rateMB;
                    topName = monitor.BaseName;
                }
            }
        }

        LastActiveName = isAnyActive ? topName : string.Empty;
        LastActiveRateMbps = isAnyActive ? topRateMB : 0;
        LastTotalBytesPerSec = totalRate;
        LastBusiestName = busiestName;

        return isAnyActive;
    }

    public void Dispose()
    {
        foreach (var monitor in _monitors.Values)
        {
            try { monitor.Dispose(); }
            catch { }
        }

        _monitors.Clear();
    }
}
