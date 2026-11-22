using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameTranslator.UI.ViewModels;

public sealed record GameKeyboardWindow(string Name, int ProcessId, IntPtr Handle, long StartedTicks)
{
    internal static IReadOnlyList<GameKeyboardWindow> ListOpen()
    {
        var windows = new List<GameKeyboardWindow>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var handle = process.MainWindowHandle;
                    if (process.Id != Environment.ProcessId && handle != IntPtr.Zero)
                        windows.Add(new($"{process.ProcessName} ({process.Id})", process.Id, handle, process.StartTime.Ticks));
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    // Windows can close while the list is being built.
                }
            }
        }
        windows.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        windows.Insert(0, new("—", 0, IntPtr.Zero, 0));
        return windows;
    }

    internal static GameKeyboardWindow? FromForeground()
    {
        var handle = GetForegroundWindow();
        GetWindowThreadProcessId(handle, out var pid);
        if (handle == IntPtr.Zero || pid == 0 || pid == Environment.ProcessId) return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return new(process.ProcessName, process.Id, handle, process.StartTime.Ticks);
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    internal bool IsForeground()
    {
        if (Handle == IntPtr.Zero || GetForegroundWindow() != Handle) return false;
        GetWindowThreadProcessId(Handle, out var pid);
        if (pid != ProcessId) return false;
        try
        {
            using var process = Process.GetProcessById(ProcessId);
            return process.StartTime.Ticks == StartedTicks;
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
