using System.Runtime.InteropServices;

namespace XboxControllerEmu;

internal sealed class JoystickInput : IDisposable
{
    private readonly Dictionary<uint, Device> devices = [];
    private readonly HashSet<uint> preexistingXboxIds = [];
    private readonly Dictionary<InputBinding, bool> captureHeld = [];
    private long nextScan;
    private bool outputActive;
    private bool initialized;

    public string? Error { get; }
    public string Summary => Error is not null ? "Другие контроллеры недоступны"
        : devices.Count == 0 ? "Клавиатура и мышь" : $"Клавиатура, мышь · контроллеров: {devices.Count}";

    public JoystickInput()
    {
        try
        {
            Native.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            initialized = Native.SDL_InitSubSystem(Native.Joystick);
            if (initialized)
            {
                Native.SDL_SetJoystickEventsEnabled(false);
                Update();
            }
            else
            {
                Error = Text(Native.SDL_GetError());
            }
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            Error = error.Message;
        }
    }

    public void SetOutputActive(bool active)
    {
        if (active)
        {
            nextScan = 0;
            Update();
            preexistingXboxIds.UnionWith(devices.Keys);
        }
        else
        {
            preexistingXboxIds.Clear();
        }
        outputActive = active;
        nextScan = 0;
    }

    public void Update()
    {
        if (!initialized)
            return;
        Native.SDL_UpdateJoysticks();
        long now = Environment.TickCount64;
        if (now < nextScan)
            return;
        nextScan = now + 500;

        var list = Native.SDL_GetJoysticks(out int count);
        if (list == 0)
            return;
        try
        {
            var connected = new HashSet<uint>();
            for (var i = 0; i < count; i++)
            {
                uint id = (uint)Marshal.ReadInt32(list, i * sizeof(uint));
                connected.Add(id);
                if (!devices.ContainsKey(id))
                    Open(id);
            }
            foreach (uint id in devices.Keys.Where(id => !connected.Contains(id)).ToArray())
            {
                Native.SDL_CloseJoystick(devices[id].Handle);
                devices.Remove(id);
                preexistingXboxIds.Remove(id);
            }
        }
        finally
        {
            Native.SDL_free(list);
        }
    }

    private void Open(uint id)
    {
        ushort vendor = Native.SDL_GetJoystickVendorForID(id), product = Native.SDL_GetJoystickProductForID(id);
        string path = Text(Native.SDL_GetJoystickPathForID(id));
        if (path.Contains("hidmaestro", StringComparison.OrdinalIgnoreCase)
            || outputActive && vendor == 0x045E && product == 0x0B13 && !preexistingXboxIds.Contains(id))
            return;

        nint handle = Native.SDL_OpenJoystick(id);
        if (handle == 0)
            return;
        string name = Text(Native.SDL_GetJoystickName(handle));
        string serial = Text(Native.SDL_GetJoystickSerial(handle));
        int buttons = Math.Clamp(Native.SDL_GetNumJoystickButtons(handle), 0, 256);
        int axes = Math.Clamp(Native.SDL_GetNumJoystickAxes(handle), 0, 256);
        int hats = Math.Clamp(Native.SDL_GetNumJoystickHats(handle), 0, 256);
        string model = $"{vendor:X4}:{product:X4}:{buttons}:{axes}:{hats}:{name}";
        string identity = serial.Length > 0 ? $"serial:{serial}" : path.Length > 0 ? $"path:{path}" : "model";
        devices.Add(id, new Device(handle, model + ":" + identity, model, name, buttons, axes, hats));
    }

    public void BeginCapture()
    {
        captureHeld.Clear();
        foreach (var device in devices.Values)
            Scan(device, snapshot: true);
    }

    public InputBinding? Capture()
    {
        foreach (var device in devices.Values)
        {
            if (Scan(device, snapshot: false) is { } binding)
                return binding;
        }
        return null;
    }

    private InputBinding? Scan(Device device, bool snapshot)
    {
        // A newly seen input is sampled once before it can be captured, including after hot-plug.
        bool Edge(InputBinding binding, bool active)
        {
            bool wasActive = !captureHeld.TryGetValue(binding, out bool previous) || previous;
            captureHeld[binding] = active;
            return active && !wasActive && !snapshot;
        }

        for (var i = 0; i < device.Buttons; i++)
        {
            if (Edge(device.Binding(InputKind.Button, i), Native.SDL_GetJoystickButton(device.Handle, i)))
                return device.Binding(InputKind.Button, i);
        }
        for (var i = 0; i < device.Hats; i++)
        {
            int value = Native.SDL_GetJoystickHat(device.Handle, i);
            for (int direction = 1; direction <= 8; direction <<= 1)
            {
                if (Edge(device.Binding(InputKind.Hat, i, direction), (value & direction) != 0))
                    return device.Binding(InputKind.Hat, i, direction);
            }
        }
        for (var i = 0; i < device.Axes; i++)
        {
            int raw = Native.SDL_GetJoystickAxis(device.Handle, i);
            if (device.Centers[i] is null && Native.SDL_GetJoystickAxisInitialState(device.Handle, i, out short initial))
                device.Centers[i] = Math.Abs((int)initial) > 24500 ? initial : 0;
            int center = device.Centers[i] ?? 0;
            for (int direction = -1; direction <= 1; direction += 2)
            {
                var binding = device.Binding(InputKind.Axis, i, direction, center);
                if (Edge(binding, InputBinding.AxisLevel(raw, center, direction) >= 0.58f))
                    return binding;
            }
        }
        return null;
    }

    public float Read(InputBinding binding)
    {
        Device? candidate = null;
        int matches = 0;
        int exactMatches = 0;
        Device? exact = null;
        foreach (var device in devices.Values)
        {
            if (device.Model != binding.Model)
                continue;
            candidate = device;
            matches++;
            if (device.Id == binding.Device)
            {
                exact = device;
                exactMatches++;
            }
        }
        var source = exactMatches == 1 ? exact : matches == 1 ? candidate : null;
        if (source is null)
            return 0;
        return binding.Kind switch
        {
            InputKind.Button when binding.Index < source.Buttons => Native.SDL_GetJoystickButton(source.Handle, binding.Index) ? 1 : 0,
            InputKind.Hat when binding.Index < source.Hats => (Native.SDL_GetJoystickHat(source.Handle, binding.Index) & binding.Direction) != 0 ? 1 : 0,
            InputKind.Axis when binding.Index < source.Axes =>
                InputBinding.AxisLevel(Native.SDL_GetJoystickAxis(source.Handle, binding.Index), binding.Center, binding.Direction),
            _ => 0
        };
    }

    public void Dispose()
    {
        if (!initialized)
            return;
        foreach (var device in devices.Values)
            Native.SDL_CloseJoystick(device.Handle);
        devices.Clear();
        Native.SDL_QuitSubSystem(Native.Joystick);
        initialized = false;
    }

    private static string Text(nint pointer) => Marshal.PtrToStringUTF8(pointer) ?? "";

    private sealed record Device(nint Handle, string Id, string Model, string Name, int Buttons, int Axes, int Hats)
    {
        public int?[] Centers { get; } = new int?[Axes];
        public InputBinding Binding(InputKind kind, int index, int direction = 0, int center = 0) =>
            new(kind, index, direction, center, Id, Model, Name);
    }

    internal static class Native
    {
        private const string Library = "SDL3";
        public const uint Joystick = 0x200;

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool SDL_InitSubSystem(uint flags);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void SDL_QuitSubSystem(uint flags);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void SDL_SetJoystickEventsEnabled([MarshalAs(UnmanagedType.I1)] bool enabled);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void SDL_UpdateJoysticks();
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint SDL_GetError();
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint SDL_GetJoysticks(out int count);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void SDL_free(nint memory);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern ushort SDL_GetJoystickVendorForID(uint id);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern ushort SDL_GetJoystickProductForID(uint id);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint SDL_GetJoystickPathForID(uint id);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint SDL_OpenJoystick(uint id);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void SDL_CloseJoystick(nint joystick);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint SDL_GetJoystickName(nint joystick);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint SDL_GetJoystickSerial(nint joystick);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int SDL_GetNumJoystickButtons(nint joystick);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int SDL_GetNumJoystickAxes(nint joystick);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int SDL_GetNumJoystickHats(nint joystick);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool SDL_GetJoystickButton(nint joystick, int button);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern short SDL_GetJoystickAxis(nint joystick, int axis);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool SDL_GetJoystickAxisInitialState(nint joystick, int axis, out short state);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern byte SDL_GetJoystickHat(nint joystick, int hat);
    }
}
