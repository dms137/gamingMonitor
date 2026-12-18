namespace GamingMonitor.Infrastructure;

using Serilog;
using System.Runtime.InteropServices;
public static partial class PowerManagement
{
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;

    // POWER_INFORMATION_LEVEL.SystemExecutionState: the combined execution
    // state every process currently asks for. Readable without admin rights.
    private const int SystemExecutionStateLevel = 16;

    [LibraryImport("Kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint esFlags);

    [LibraryImport("powrprof.dll")]
    private static partial uint CallNtPowerInformation(int informationLevel, IntPtr inputBuffer, uint inputBufferLength, out uint outputBuffer, uint outputBufferLength);

    /// <summary>
    /// Reports whether any process asks Windows to keep the display on.
    /// Video players and browsers do this while a video plays (and drop it
    /// on pause), so it is a good "someone is watching" signal. Includes
    /// our own request: only meaningful while we do not hold the display.
    /// Returns false when the state cannot be read.
    /// </summary>
    public static bool TryIsDisplayRequiredBySystem(out bool required)
    {
        try
        {
            if (CallNtPowerInformation(SystemExecutionStateLevel, IntPtr.Zero, 0, out uint state, sizeof(uint)) == 0)
            {
                required = (state & ES_DISPLAY_REQUIRED) != 0;
                return true;
            }
        }
        catch { }

        required = false;
        return false;
    }

    private static uint _currentExecutionState = ES_CONTINUOUS;

    /// <summary>
    /// Sets or clears the display required requirement, ONLY IF the state changes.
    /// </summary>
    public static void SetDisplayRequired(bool required)
    {
        SetExecutionState(required, ES_DISPLAY_REQUIRED, "Display");
    }

    /// <summary>
    /// Sets or clears the system sleep prevention requirement, ONLY IF the state changes.
    /// </summary>
    public static void SetSystemRequired(bool required)
    {
        SetExecutionState(required, ES_SYSTEM_REQUIRED, "System Sleep");
    }

    private static void SetExecutionState(bool required, uint flagToChange, string logMessage)
    {
        uint newState = _currentExecutionState;

        if (required)
        {
            newState |= flagToChange;
        }
        else
        {
            newState &= ~flagToChange;
        }

        if (newState != _currentExecutionState)
        {
            _currentExecutionState = newState;
            SetThreadExecutionState(_currentExecutionState);
            Log.Information($"[Power] {logMessage} Required: {required}. API call made. State: 0x{_currentExecutionState.ToString("X")}");
        }
        else
        {
            // State unchanged, skipping API call
        }
    }
}