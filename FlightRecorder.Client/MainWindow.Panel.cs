using FlightRecorder.Client.Remote;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;

namespace FlightRecorder.Client;

/// <summary>
/// What the in-simulator panel can see and do. Everything runs on the UI thread and goes through
/// the same state machine as the buttons of this window.
/// </summary>
public partial class MainWindow
{
    private static readonly double[] rates = [0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4, 8, 16];

    private readonly SemaphoreSlim panelCommandLock = new(1);
    private PanelServer? panelServer;
    private PanelTransport? panelTransport;
    private DispatcherTimer? shuttleTimer;
    private readonly Stopwatch shuttleClock = new();

    private PanelTransport PanelTransport => panelTransport ??= new(stateMachine, replayLogic, viewModel);

    private void StartPanelServer()
    {
        panelServer = new PanelServer(
            logger,
            () => Dispatcher.InvokeAsync<object>(GetPanelState).Task,
            () => Dispatcher.InvokeAsync(GetPanelFilesAsync).Task.Unwrap(),
            command => Dispatcher.InvokeAsync(() => ExecutePanelCommandAsync(command)).Task.Unwrap());
        panelServer.Start();
    }

    private object GetPanelState()
    {
        var records = replayLogic.Records;
        var frame = Math.Clamp(viewModel.CurrentFrame, 0, Math.Max(0, records.Count - 1));

        return new
        {
            state = viewModel.State.ToString(),
            frameCount = records.Count > 0 ? records.Count : viewModel.FrameCount,
            currentFrame = frame,
            positionMs = records.Count > 0 ? records[frame].milliseconds - records[0].milliseconds : 0,
            durationMs = records.Count > 0 ? records[^1].milliseconds - records[0].milliseconds : 0,
            fileName = viewModel.FileName,
            aircraft = viewModel.AircraftTitle,
            replayAs = viewModel.SimState?.AircraftTitle,
            rate = ButtonSpeed.Content as string,
            repeat = ButtonRepeat.IsChecked == true,
            shuttle = PanelTransport.ShuttleSpeed,
        };
    }

    private async Task<List<string>> GetRecordingFoldersAsync()
    {
        var folders = new List<string>();
        var configured = await settingsLogic.GetDefaultSaveFolderAsync();
        if (!string.IsNullOrEmpty(configured) && Directory.Exists(configured))
        {
            folders.Add(configured);
        }
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Flight Recorder"));
        return folders;
    }

    // Keyed by file name: the panel never sends a path, only one of the names listed here.
    private async Task<Dictionary<string, FileInfo>> FindRecordingsAsync()
    {
        var result = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in await GetRecordingFoldersAsync())
        {
            if (!Directory.Exists(folder)) continue;

            foreach (var file in new DirectoryInfo(folder).EnumerateFiles()
                .Where(o => o.Extension.ToLowerInvariant() is ".fltrec" or ".flightrecorder"))
            {
                result.TryAdd(file.Name, file);
            }
        }
        return result;
    }

    private async Task<object> GetPanelFilesAsync()
    {
        var recordings = await FindRecordingsAsync();
        return new
        {
            files = recordings.Values
                .OrderByDescending(o => o.LastWriteTime)
                .Take(50)
                .Select(o => new { name = o.Name, date = o.LastWriteTime.ToString("dd/MM/yyyy HH:mm") })
        };
    }

    private async Task<object> ExecutePanelCommandAsync(PanelCommand command)
    {
        // Refused rather than queued: a second press while one is running would be a surprise.
        if (!await panelCommandLock.WaitAsync(0))
        {
            return new { ok = false, confirmation = (string?)null, error = "Flight Recorder is busy." };
        }

        try
        {
            var loadPath = command.Action == "load" && command.Name != null
                && (await FindRecordingsAsync()).TryGetValue(command.Name, out var recording) ? recording.FullName : null;

            var call = new RemoteCall
            {
                Confirmed = command.Confirm,
                SaveFolder = (await GetRecordingFoldersAsync())[0],
                LoadPath = loadPath,
            };

            var ok = await RemoteDialogLogic.RunAsync(call, () => RunPanelActionAsync(command, call));

            return new { ok, confirmation = call.Confirmation, error = call.Error };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Cannot run panel command {action}", command.Action);
            return new { ok = false, confirmation = (string?)null, error = "Not possible right now." };
        }
        finally
        {
            panelCommandLock.Release();
        }
    }

    private async Task<bool> RunPanelActionAsync(PanelCommand command, RemoteCall call)
    {
        var transport = PanelTransport;
        var state = viewModel.State;
        var canEdit = state is StateMachine.State.DisconnectedSaved or StateMachine.State.DisconnectedUnsaved
            or StateMachine.State.IdleSaved or StateMachine.State.IdleUnsaved
            or StateMachine.State.PausingSaved or StateMachine.State.PausingUnsaved;

        switch (command.Action)
        {
            case "record":
                transport.CancelWinding();
                return await stateMachine.TransitAsync(StateMachine.Event.Record);
            case "play":
                return await transport.PlayAsync();
            case "pause":
                return await transport.PauseAsync();
            case "stop":
                return await transport.StopAsync();
            case "shuttle" when command.Value is { } direction:
                var winding = await transport.ShuttleAsync(Math.Sign(direction));
                if (winding) StartShuttleTimer();
                return winding;
            case "seek" when command.Value is { } fraction:
                return await transport.SeekAsync(fraction);
            case "skip" when command.Value is { } seconds:
                return await transport.SkipAsync(seconds);
            case "scrubStart":
                return await transport.StartScrubAsync();
            case "scrubEnd":
                return await transport.EndScrubAsync();

            case "save":
                transport.CancelWinding();
                // "From shortcut" saves into the default folder without asking when one is set.
                return await stateMachine.TransitFromShortcutAsync(StateMachine.Event.Save);
            case "load":
                transport.CancelWinding();
                if (call.LoadPath == null)
                {
                    call.Error = "Recording not found.";
                    return false;
                }
                return await RedrawAfterAsync(StateMachine.Event.Load);
            case "trimStart":
                transport.CancelWinding();
                return await RedrawAfterAsync(StateMachine.Event.TrimStart);
            case "trimEnd":
                transport.CancelWinding();
                return await RedrawAfterAsync(StateMachine.Event.TrimEnd);

            // The new speed is taken into account when resuming, so a running replay is paused around it.
            case "rate" when command.Value is { } rate && rates.Contains(rate)
                    && (canEdit || state is StateMachine.State.ReplayingSaved or StateMachine.State.ReplayingUnsaved):
                var running = !canEdit && await stateMachine.TransitAsync(StateMachine.Event.Pause);
                ButtonSpeed.Content = FormattableString.Invariant($"x{rate}");
                replayLogic.ChangeRate(rate);
                if (running) await stateMachine.TransitAsync(StateMachine.Event.Resume);
                return true;
            case "repeat":
                ButtonRepeat.IsChecked = command.Value == 1;
                replayLogic.SetRepeat(command.Value == 1);
                return true;
            default:
                return false;
        }
    }

    private void StartShuttleTimer()
    {
        if (shuttleTimer == null)
        {
            shuttleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            shuttleTimer.Tick += (_, _) =>
            {
                var elapsed = shuttleClock.Elapsed;
                shuttleClock.Restart();
                PanelTransport.Advance(elapsed);
                if (PanelTransport.ShuttleSpeed == 0) shuttleTimer.Stop();
            };
        }
        if (!shuttleTimer.IsEnabled)
        {
            shuttleClock.Restart();
            shuttleTimer.Start();
        }
    }

    private async Task<bool> RedrawAfterAsync(StateMachine.Event e)
    {
        var done = await stateMachine.TransitAsync(e);
        if (done)
        {
            drawingLogic.ClearCache();
            Draw();
        }
        return done;
    }
}
