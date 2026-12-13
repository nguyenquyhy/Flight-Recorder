using FlightRecorder.Client.Logics;
using System;
using System.Linq;
using System.Threading.Tasks;
using static FlightRecorder.Client.StateMachine;

namespace FlightRecorder.Client;

/// <summary>
/// The tape-recorder commands of the in-simulator panel. The replay engine can only be moved while
/// paused, so seeking during a replay pauses it, moves, then resumes. Must be used from one thread.
/// </summary>
public class PanelTransport(IStateMachine stateMachine, IReplayLogic replayLogic, MainViewModel viewModel)
{
    private const int FirstShuttleSpeed = 2;
    private const int LastShuttleSpeed = 16;

    private bool resumeAfter;
    private bool scrubbing;
    private double shuttlePosition;

    /// <summary>Winding speed: positive is fast forward, negative is rewind, 0 is off.</summary>
    public int ShuttleSpeed { get; private set; }

    private bool IsReplaying => stateMachine.CurrentState is State.ReplayingSaved or State.ReplayingUnsaved;
    private bool IsPaused => stateMachine.CurrentState is State.PausingSaved or State.PausingUnsaved;
    private bool IsStopped => stateMachine.CurrentState is State.IdleSaved or State.IdleUnsaved
        or State.DisconnectedSaved or State.DisconnectedUnsaved;

    public bool CanSeek => replayLogic.Records.Count > 0 && (IsReplaying || IsPaused || IsStopped);

    private long Duration => replayLogic.Records[^1].milliseconds - replayLogic.Records[0].milliseconds;

    private long Position
    {
        get
        {
            var records = replayLogic.Records;
            return records[Math.Clamp(viewModel.CurrentFrame, 0, records.Count - 1)].milliseconds - records[0].milliseconds;
        }
    }

    public async Task<bool> PlayAsync()
    {
        CancelWinding();
        if (IsPaused) return await stateMachine.TransitAsync(Event.Resume);
        if (stateMachine.CurrentState is State.IdleSaved or State.IdleUnsaved)
        {
            return await stateMachine.TransitAsync(Event.Replay);
        }
        return IsReplaying;
    }

    public async Task<bool> PauseAsync()
    {
        var winding = ShuttleSpeed != 0;
        CancelWinding();
        if (IsReplaying) return await stateMachine.TransitAsync(Event.Pause);
        return winding;
    }

    public async Task<bool> StopAsync()
    {
        var winding = ShuttleSpeed != 0;
        CancelWinding();
        if (stateMachine.CurrentState == State.Recording) return await stateMachine.TransitAsync(Event.Stop);
        if (IsReplaying || IsPaused) return await stateMachine.TransitAsync(Event.RequestStopping);
        return winding;
    }

    /// <summary>Starts winding, or winds twice as fast when already going that way.</summary>
    public async Task<bool> ShuttleAsync(int direction)
    {
        if (!CanSeek) return false;

        direction = Math.Sign(direction);
        if (direction == 0) return false;

        var speed = Math.Sign(ShuttleSpeed) == direction
            ? Math.Min(Math.Abs(ShuttleSpeed) * 2, LastShuttleSpeed)
            : FirstShuttleSpeed;

        await HoldAsync();
        if (ShuttleSpeed == 0) shuttlePosition = Position;
        ShuttleSpeed = direction * speed;
        return true;
    }

    /// <summary>Called regularly while winding.</summary>
    public void Advance(TimeSpan elapsed)
    {
        if (ShuttleSpeed == 0) return;

        // The desktop window or a shortcut key may have resumed or stopped the replay meanwhile.
        if (!CanSeek || IsReplaying)
        {
            CancelWinding();
            return;
        }

        var duration = Duration;
        shuttlePosition = Math.Clamp(shuttlePosition + elapsed.TotalMilliseconds * ShuttleSpeed, 0, duration);
        MoveTo((long)shuttlePosition);

        // The end of the tape: stay there, paused.
        if (ShuttleSpeed > 0 ? shuttlePosition >= duration : shuttlePosition <= 0)
        {
            CancelWinding();
        }
    }

    public Task<bool> SeekAsync(double fraction) => JumpAsync(() => (long)(Math.Clamp(fraction, 0, 1) * Duration));

    public Task<bool> SkipAsync(double seconds) => JumpAsync(() => Math.Clamp(Position + (long)(seconds * 1000), 0, Duration));

    /// <summary>The pilot grabbed the timeline: the replay waits until it is released.</summary>
    public async Task<bool> StartScrubAsync()
    {
        if (!CanSeek) return false;

        ShuttleSpeed = 0;
        await HoldAsync();
        scrubbing = true;
        return true;
    }

    public async Task<bool> EndScrubAsync()
    {
        if (!scrubbing) return false;

        scrubbing = false;
        await ReleaseAsync();
        return true;
    }

    /// <summary>Forgets about winding and resuming, before a command that changes the recording.</summary>
    public void CancelWinding()
    {
        ShuttleSpeed = 0;
        resumeAfter = false;
        scrubbing = false;
    }

    private async Task<bool> JumpAsync(Func<long> target)
    {
        if (!CanSeek) return false;

        var busy = scrubbing || ShuttleSpeed != 0;
        if (!busy) await HoldAsync();

        var milliseconds = target();
        MoveTo(milliseconds);
        shuttlePosition = milliseconds;

        if (!busy) await ReleaseAsync();
        return true;
    }

    private async Task HoldAsync()
    {
        if (IsReplaying && await stateMachine.TransitAsync(Event.Pause))
        {
            resumeAfter = true;
        }
    }

    private async Task ReleaseAsync()
    {
        var resume = resumeAfter && IsPaused;
        resumeAfter = false;
        if (resume) await stateMachine.TransitAsync(Event.Resume);
    }

    private void MoveTo(long milliseconds)
    {
        var records = replayLogic.Records;
        var time = records[0].milliseconds + milliseconds;
        var frame = records.FindIndex(o => o.milliseconds >= time);
        if (frame < 0) frame = records.Count - 1;

        // Seek before updating the view model: the window's slider then has nothing left to do.
        replayLogic.Seek(frame);
        viewModel.CurrentFrame = frame;
    }
}
