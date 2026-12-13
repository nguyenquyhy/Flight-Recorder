using FlightRecorder.Client.Logics;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FlightRecorder.Client;

/// <summary>
/// One command coming from the in-simulator panel. Nobody wearing a headset can see a Windows
/// dialog, so what a dialog would have asked is carried here instead.
/// </summary>
public class RemoteCall
{
    /// <summary>The pilot already answered "yes" to the confirmation on the panel.</summary>
    public bool Confirmed { get; init; }

    /// <summary>Where a new recording is saved.</summary>
    public string SaveFolder { get; init; } = "";

    /// <summary>The recording picked on the panel.</summary>
    public string? LoadPath { get; init; }

    /// <summary>Set when the command stopped on a question the panel has to ask.</summary>
    public string? Confirmation { get; set; }

    public string? Error { get; set; }
}

/// <summary>
/// Shows the normal dialogs, except while a <see cref="RemoteCall"/> is running: then it answers
/// from the call and never opens a window.
/// </summary>
public class RemoteDialogLogic(IDialogLogic inner) : IDialogLogic
{
    // Follows the asynchronous flow of one command only, so a click on the desktop window made
    // while a panel command is running still gets its dialog.
    private static readonly AsyncLocal<RemoteCall?> current = new();

    public static async Task<T> RunAsync<T>(RemoteCall call, Func<Task<T>> action)
    {
        current.Value = call;
        try
        {
            return await action();
        }
        finally
        {
            current.Value = null;
        }
    }

    public bool Confirm(string message)
    {
        if (current.Value is not { } call) return inner.Confirm(message);
        if (call.Confirmed) return true;

        call.Confirmation = message;
        return false;
    }

    public void Error(string error)
    {
        if (current.Value is { } call)
        {
            call.Error = error;
        }
        else
        {
            inner.Error(error);
        }
    }

    public Task<string?> PickSaveFileAsync()
    {
        if (current.Value is not { } call) return inner.PickSaveFileAsync();

        Directory.CreateDirectory(call.SaveFolder);
        return Task.FromResult<string?>(Path.Combine(call.SaveFolder, $"{DateTime.Now:yyyy-MM-dd-HH-mm-ss}.fltrec"));
    }

    public Task<(string filePath, Stream fileStream)?> PickOpenFileAsync()
    {
        if (current.Value is not { } call) return inner.PickOpenFileAsync();

        (string, Stream)? result = call.LoadPath is { } path ? (path, File.OpenRead(path)) : null;
        return Task.FromResult(result);
    }

    public Task<string?> PickSaveFolderAsync() => inner.PickSaveFolderAsync();
}
