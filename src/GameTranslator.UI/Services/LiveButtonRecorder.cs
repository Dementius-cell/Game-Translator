using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GameTranslator.Application.Debug;
using GameTranslator.UI.ViewModels;

namespace GameTranslator.UI.Services;

/// <summary>Read button events delivered to our own window during an opted-in live session.</summary>
internal sealed class LiveButtonRecorder : IDisposable
{
    private readonly HwndSource source;
    private readonly MainViewModel vm;
    private readonly HashSet<ushort> held = new();
    private bool registered;
    private bool disposed;
    private readonly IGamepadInputSource gamepads;
    private readonly DispatcherTimer gamepadTimer;
    private GamepadButtonTracker[] gamepadTrackers = [];
    private readonly long[] nextGamepadProbe = new long[4];

    internal LiveButtonRecorder(Window window, MainViewModel vm)
        : this(window, vm, new XInputGamepadInputSource()) { }

    internal LiveButtonRecorder(Window window, MainViewModel vm, IGamepadInputSource gamepads)
    {
        this.vm = vm;
        this.gamepads = gamepads;
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!;
        gamepadTimer = new DispatcherTimer(DispatcherPriority.Background, source.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(20)
        };
        gamepadTimer.Tick += PollGamepads;
        source.AddHook(HandleMessage);
        vm.PropertyChanged += Changed;
        Update();
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(vm.DiagnosticsEnabled) or nameof(vm.DiagnosticsInput)
            or nameof(vm.DiagnosticsButtons) or nameof(vm.IsLiveTranslationRunning))
        {
            if (source.Dispatcher.CheckAccess()) Update();
            else source.Dispatcher.InvokeAsync(Update);
        }
    }

    private void Update()
    {
        if (disposed) return;
        var enable = vm.ButtonCaptureActive;
        if (enable && !gamepadTimer.IsEnabled)
        {
            gamepadTrackers = Enumerable.Range(0, 4).Select(_ => new GamepadButtonTracker()).ToArray();
            Array.Clear(nextGamepadProbe);
            vm.GamepadCaptureStatus = "XInput polling enabled (20 ms target; disconnected slots 1 s)";
            gamepadTimer.Start();
        }
        else if (!enable) gamepadTimer.Stop();
        if (enable == registered) return;
        // INPUTSINK delivers background events without suppressing normal game/window input.
        if (SetDevices(enable))
        {
            registered = enable;
            if (enable) vm.ButtonDeviceAvailable = true;
            held.Clear();
        }
    }

    private void PollGamepads(object? sender, EventArgs e)
    {
        if (disposed || !vm.ButtonCaptureActive) return;
        try
        {
            var now = Environment.TickCount64;
            for (var slot = 0; slot < 4; slot++)
            {
                if (now < nextGamepadProbe[slot]) continue;
                var state = gamepads.Read(slot);
                nextGamepadProbe[slot] = state is null ? now + 1000 : 0;
                foreach (var button in gamepadTrackers[slot].Observe(state))
                    vm.RecordButton($"Gamepad{slot + 1}.{button}");
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or Win32Exception)
        {
            gamepadTimer.Stop();
            vm.GamepadCaptureStatus = $"XInput unavailable: {exception.GetType().Name}";
            System.Diagnostics.Trace.TraceWarning(vm.GamepadCaptureStatus);
        }
    }

    private bool SetDevices(bool enable)
    {
        var device = new Device { Page = 1, Usage = 2, Flags = enable ? 0x100u : 1u,
            Target = enable ? source.Handle : IntPtr.Zero };
        var keyboard = device;
        keyboard.Usage = 6;
        return RegisterRawInputDevices([device, keyboard], 2, (uint)Marshal.SizeOf<Device>());
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0xff || !registered || !vm.ButtonCaptureActive) return IntPtr.Zero;
        uint size = (uint)Marshal.SizeOf<Packet>();
        var headerSize = (uint)Marshal.SizeOf<Header>();
        var read = GetRawInputData(lParam, 0x10000003, out var packet, ref size, headerSize);
        if (read == uint.MaxValue || read < headerSize + 16) return IntPtr.Zero;
        var data = packet.Data;
        if (packet.Header.Type == 1)
        {
            var released = (data.KeyFlags & 1) != 0;
            if (vm.EffectiveKeyboardWindow is { Handle: var handle } game && handle != IntPtr.Zero)
                RecordGameKey(data.VirtualKey, data.MakeCode, data.KeyFlags, released, game.IsForeground());
            else
                RecordKey(data.VirtualKey, released);
        }
        else if (packet.Header.Type == 0)
        {
            var flags = data.MouseFlags;
            if ((flags & 1) != 0) vm.RecordButton("MouseLeft");
            if ((flags & 4) != 0) vm.RecordButton("MouseRight");
            if ((flags & 16) != 0) vm.RecordButton("MouseMiddle");
            if ((flags & 64) != 0) vm.RecordButton("MouseX1");
            if ((flags & 256) != 0) vm.RecordButton("MouseX2");
            if ((flags & 1024) != 0) vm.RecordButton(data.Wheel > 0 ? "WheelUp" : "WheelDown");
            if ((flags & 2048) != 0) vm.RecordButton(data.Wheel > 0 ? "WheelRight" : "WheelLeft");
        }
        return IntPtr.Zero;
    }

    private void RecordKey(ushort virtualKey, bool released)
    {
        var name = NavigationName(virtualKey);
        if (name is null) return;
        if (released) held.Remove(virtualKey);
        else if (held.Add(virtualKey)) vm.RecordButton(name);
    }

    private void RecordGameKey(ushort key, ushort scan, ushort flags, bool released, bool foreground)
    {
        if (key is 0 or >= 255) return;
        var extended = (flags & 2) != 0;
        var identity = (ushort)(key switch
        {
            0x10 => scan == 0x36 ? 0xA1 : 0xA0,
            0x11 => extended ? 0xA3 : 0xA2,
            0x12 => extended ? 0xA5 : 0xA4,
            0x0D when extended => 0x10D,
            _ => key,
        });
        if (released) { held.Remove(identity); return; }
        if (!foreground || !held.Add(identity)) return;
        var name = identity == 0x10D ? "NumPadEnter" : NavigationName(identity);
        if (name is null)
        {
            var mapped = System.Windows.Input.KeyInterop.KeyFromVirtualKey(identity);
            name = mapped == System.Windows.Input.Key.None ? $"VK-{identity:X2}" : mapped.ToString();
        }
        vm.RecordButton(name);
    }

    private static string? NavigationName(ushort key) => key switch
    {
        8 => "Backspace", 9 => "Tab", 13 => "Enter", 27 => "Escape", 32 => "Space",
        33 => "PageUp", 34 => "PageDown", 35 => "End", 36 => "Home", 37 => "Left",
        38 => "Up", 39 => "Right", 40 => "Down", 45 => "Insert", 46 => "Delete",
        0x51 => "Q", 0x45 => "E", _ => null
    };

    public void Dispose()
    {
        disposed = true;
        gamepadTimer.Stop();
        gamepadTimer.Tick -= PollGamepads;
        vm.PropertyChanged -= Changed;
        if (registered) SetDevices(false);
        source.RemoveHook(HandleMessage);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public uint Type, Size; public IntPtr Device, Parameter; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Payload
    {
        [FieldOffset(0)] public ushort MakeCode;
        [FieldOffset(2)] public ushort KeyFlags;
        [FieldOffset(4)] public ushort MouseFlags;
        [FieldOffset(6)] public short Wheel;
        [FieldOffset(6)] public ushort VirtualKey;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Packet { public Header Header; public Payload Data; }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices([In] Device[] devices, uint count, uint size);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetRawInputData(IntPtr input, uint command, out Packet data, ref uint size, uint headerSize);
}
