using FlightRecorder.Client.Logics;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace FlightRecorder.Client;

/// <summary>
/// Closes Flight Recorder when the simulator is closed, saving what was not saved first.
/// </summary>
public partial class MainWindow
{
    private readonly SimExitLogic simExitLogic = new(SimExitLogic.IsMsfsRunning);
    private readonly DispatcherTimer simExitTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    private void StartSimExitWatcher()
    {
        simExitTimer.Tick += SimExitTimer_Tick;
        simExitTimer.Start();
    }

    private async void SimExitTimer_Tick(object? sender, EventArgs e)
    {
        if (!simExitLogic.HasExited()) return;

        // Let a save or a load in progress finish first.
        if (stateMachine.CurrentState is StateMachine.State.SavingIdle or StateMachine.State.SavingDisconnected
            or StateMachine.State.LoadingIdle or StateMachine.State.LoadingDisconnected) return;

        simExitTimer.Stop();
        logger.LogInformation("The simulator has been closed");

        if (await SaveBeforeExitAsync())
        {
            Close();
        }
        else
        {
            RestoreWindow();
            MessageBox.Show(this, "The simulator has been closed but the recording cannot be saved.\nPlease save it before closing Flight Recorder.", "Flight Recorder", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <returns>False when a recording is still unsaved.</returns>
    private async Task<bool> SaveBeforeExitAsync()
    {
        try
        {
            if (stateMachine.CurrentState is StateMachine.State.Recording
                or StateMachine.State.ReplayingSaved or StateMachine.State.ReplayingUnsaved
                or StateMachine.State.PausingSaved or StateMachine.State.PausingUnsaved)
            {
                if (stateMachine.CurrentState is StateMachine.State.ReplayingSaved or StateMachine.State.ReplayingUnsaved)
                {
                    await stateMachine.TransitAsync(StateMachine.Event.Pause);
                }
                await stateMachine.TransitAsync(StateMachine.Event.Stop);
            }

            if (stateMachine.CurrentState is not (StateMachine.State.IdleUnsaved or StateMachine.State.DisconnectedUnsaved)) return true;

            // No file picker: the recording goes to the folder the panel saves into.
            var call = new RemoteCall { SaveFolder = (await GetRecordingFoldersAsync())[0] };
            return await RemoteDialogLogic.RunAsync(call, () => stateMachine.TransitAsync(StateMachine.Event.Save));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            logger.LogError(ex, "Cannot save the recording before exiting!");
            return false;
        }
    }
}
