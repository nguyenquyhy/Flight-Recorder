using System;
using System.Diagnostics;
using System.Linq;

namespace FlightRecorder.Client.Logics;

/// <summary>
/// Tells when the simulator has been closed. It watches the process rather than SimConnect, which
/// does not always announce a quit, and which may drop the connection while the simulator stays open.
/// </summary>
public class SimExitLogic(Func<bool> isSimRunning)
{
    private bool hasBeenRunning;

    /// <summary>True once the simulator has been seen running and is now gone.</summary>
    public bool HasExited()
    {
        if (isSimRunning())
        {
            hasBeenRunning = true;
            return false;
        }
        return hasBeenRunning;
    }

    public static bool IsMsfsRunning() => new[] { "FlightSimulator2024", "FlightSimulator" }.Any(name =>
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    });
}
