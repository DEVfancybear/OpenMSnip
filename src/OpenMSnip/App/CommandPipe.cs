using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using OpenMSnip.Core;

namespace OpenMSnip;

/// <summary>Carries the command of a second start to the running copy. Only programs of the same user can connect, and only short texts are read.</summary>
public static partial class CommandPipe
{
    const int MaxLength = 160;
    /// <summary>Every signed-in user has a copy of their own.</summary>
    public static readonly string Name = $"OpenMSnip.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    [LibraryImport("kernel32.dll")] private static partial int GetNamedPipeServerProcessId(SafeHandle pipe, out uint process);
    [LibraryImport("user32.dll")] private static partial int AllowSetForegroundWindow(uint process);

    /// <summary>False when no running copy answers in time.</summary>
    /// <param name="message">Has at least one word. Windows waits until that was read, but forgets a connection on which nothing was written when it ends early.</param>
    public static bool Send(string name, string[] message, int timeout = 3000)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(timeout);
            // The user has just started this process, so it may hand the right to come to the front to the other one.
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint process) != 0) _ = AllowSetForegroundWindow(process);
            pipe.Write(Encoding.UTF8.GetBytes(string.Join('\n', message)));
            pipe.Flush();
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Hands over one message after the other until it is stopped.</summary>
    public static async Task ServeAsync(string name, Action<string[]> received, CancellationToken stop)
    {
        var buffer = new byte[MaxLength + 1];
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                // A client that connects and stays silent must not block the next one.
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
                patience.CancelAfter(1000);
                int length = await pipe.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, patience.Token);
                if (length <= MaxLength) received(length == 0 ? [] : Encoding.UTF8.GetString(buffer, 0, length).Split('\n'));
                else Log.Warn("start", "Ignored a message that is too long");
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Another copy, started with --allow-second, owns the name.
                Log.Warn("start", "Waiting for commands failed", e);
                try { await Task.Delay(2000, stop); } catch (OperationCanceledException) { }
            }
        }
    }
}
