using System.Text.Json;
using HIDMaestro;

namespace XboxControllerEmu;

internal enum PadControl
{
    A, B, X, Y, LB, RB, LT, RT, View, Menu, Xbox, Share, LS, RS,
    DpadUp, DpadDown, DpadLeft, DpadRight,
    LeftUp, LeftDown, LeftLeft, LeftRight, RightUp, RightDown, RightLeft, RightRight
}

internal sealed record Binding(PadControl Control, string Name, Keys DefaultKey, HMButton Button = HMButton.None)
{
    public static readonly Binding[] All =
    [
        new(PadControl.A, "A", Keys.Space, HMButton.A),
        new(PadControl.B, "B", Keys.LControlKey, HMButton.B),
        new(PadControl.X, "X", Keys.R, HMButton.X),
        new(PadControl.Y, "Y", Keys.E, HMButton.Y),
        new(PadControl.LB, "LB", Keys.Q, HMButton.LeftBumper),
        new(PadControl.RB, "RB", Keys.F, HMButton.RightBumper),
        new(PadControl.LT, "LT", Keys.Z),
        new(PadControl.RT, "RT", Keys.X),
        new(PadControl.View, "View", Keys.Tab, HMButton.Back),
        new(PadControl.Menu, "Menu", Keys.Enter, HMButton.Start),
        new(PadControl.Xbox, "Xbox", Keys.Home, HMButton.Guide),
        new(PadControl.Share, "Share", Keys.End, HMButton.Share),
        new(PadControl.LS, "LS · клик", Keys.LShiftKey, HMButton.LeftStick),
        new(PadControl.RS, "RS · клик", Keys.C, HMButton.RightStick),
        new(PadControl.DpadUp, "Крестовина ↑", Keys.D8),
        new(PadControl.DpadDown, "Крестовина ↓", Keys.D2),
        new(PadControl.DpadLeft, "Крестовина ←", Keys.D4),
        new(PadControl.DpadRight, "Крестовина →", Keys.D6),
        new(PadControl.LeftUp, "Левый стик ↑", Keys.W),
        new(PadControl.LeftDown, "Левый стик ↓", Keys.S),
        new(PadControl.LeftLeft, "Левый стик ←", Keys.A),
        new(PadControl.LeftRight, "Левый стик →", Keys.D),
        new(PadControl.RightUp, "Правый стик ↑", Keys.Up),
        new(PadControl.RightDown, "Правый стик ↓", Keys.Down),
        new(PadControl.RightLeft, "Правый стик ←", Keys.Left),
        new(PadControl.RightRight, "Правый стик →", Keys.Right)
    ];

    public static bool IsKeyboardKey(Keys key) => (int)key is >= 8 and <= 254
        && key is not (Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.F12)
        && Enum.IsDefined(key);
}

internal sealed class Settings
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "XboxControllerEmu", "settings.json");
    public static string PresetFolder => Path.Combine(Path.GetDirectoryName(FilePath)!, "Presets");

    public bool UseUsbIp { get; set; } = true;
    public Dictionary<PadControl, Keys>? KeysByControl { get; set; }
    public Dictionary<PadControl, InputBinding?> Bindings { get; set; } = Defaults();
    public string PresetName { get; set; } = "Текущая раскладка";

    public static Dictionary<PadControl, InputBinding?> Defaults() =>
        Binding.All.ToDictionary(item => item.Control, item => (InputBinding?)InputBinding.Keyboard(item.DefaultKey));

    public static Settings Load()
    {
        if (!File.Exists(FilePath))
            return new Settings();

        return FromJson(File.ReadAllText(FilePath));
    }

    internal static Settings FromJson(string json)
    {
        var saved = JsonSerializer.Deserialize<Settings>(json) ?? throw new JsonException("Пустой файл настроек.");
        var bindings = Defaults();
        foreach (var (control, key) in saved.KeysByControl ?? [])
        {
            if (bindings.ContainsKey(control) && (key == Keys.None || Binding.IsKeyboardKey(key)))
                bindings[control] = key == Keys.None ? null : InputBinding.Keyboard(key);
        }
        foreach (var (control, binding) in saved.KeysByControl is null ? saved.Bindings ?? [] : [])
        {
            if (bindings.ContainsKey(control) && (binding is null || binding.IsValid()))
                bindings[control] = binding;
        }
        saved.Bindings = bindings;
        saved.KeysByControl = null;
        if (string.IsNullOrWhiteSpace(saved.PresetName))
            saved.PresetName = "Текущая раскладка";
        return saved;
    }

    public void Save() => WriteJson(FilePath, this);

    public void SavePreset(string path) => WriteJson(path, new Preset(1, Bindings));

    public static Dictionary<PadControl, InputBinding?> LoadPreset(string path)
    {
        var preset = JsonSerializer.Deserialize<Preset>(File.ReadAllText(path));
        if (preset is not { Version: 1, Bindings: not null } || preset.Bindings.Count == 0
            || preset.Bindings.Any(item => !Enum.IsDefined(item.Key) || item.Value is { } binding && !binding.IsValid()))
            throw new JsonException("Неверный формат файла пресета.");
        return Binding.All.ToDictionary(item => item.Control, item => preset.Bindings.GetValueOrDefault(item.Control));
    }

    private sealed record Preset(int Version, Dictionary<PadControl, InputBinding?> Bindings);

    private static void WriteJson<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, new JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            }));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

internal readonly record struct PadState(
    HMButton Buttons, HMHat Hat, float LX, float LY, float RX, float RY, float LT, float RT)
{
    public static PadState From(ReadOnlySpan<float> pressed)
    {
        var buttons = HMButton.None;
        foreach (var binding in Binding.All)
        {
            if (pressed[(int)binding.Control] >= 0.5f)
                buttons |= binding.Button;
        }

        var (lx, ly) = Stick(
            Direction(pressed, PadControl.LeftLeft, PadControl.LeftRight),
            Direction(pressed, PadControl.LeftUp, PadControl.LeftDown));
        var (rx, ry) = Stick(
            Direction(pressed, PadControl.RightLeft, PadControl.RightRight),
            Direction(pressed, PadControl.RightUp, PadControl.RightDown));
        var hat = (HatDirection(pressed, PadControl.DpadLeft, PadControl.DpadRight),
                   HatDirection(pressed, PadControl.DpadUp, PadControl.DpadDown)) switch
        {
            (0, -1) => HMHat.North,
            (1, -1) => HMHat.NorthEast,
            (1, 0) => HMHat.East,
            (1, 1) => HMHat.SouthEast,
            (0, 1) => HMHat.South,
            (-1, 1) => HMHat.SouthWest,
            (-1, 0) => HMHat.West,
            (-1, -1) => HMHat.NorthWest,
            _ => HMHat.None
        };
        return new(buttons, hat, lx, ly, rx, ry,
            pressed[(int)PadControl.LT], pressed[(int)PadControl.RT]);
    }

    private static float Direction(ReadOnlySpan<float> pressed, PadControl negative, PadControl positive) =>
        pressed[(int)positive] - pressed[(int)negative];

    private static int HatDirection(ReadOnlySpan<float> pressed, PadControl negative, PadControl positive) =>
        Convert.ToInt32(pressed[(int)positive] >= 0.5f) - Convert.ToInt32(pressed[(int)negative] >= 0.5f);

    private static (float X, float Y) Stick(float x, float y)
    {
        float scale = 0.5f / Math.Max(1f, MathF.Sqrt(x * x + y * y));
        return (0.5f + x * scale, 0.5f + y * scale);
    }

    public HMGamepadState ToReport(HMProfile profile) => new()
    {
        Axes = HMGamepadStateHelpers.StandardAxes(profile, LX, LY, RX, RY, LT, RT),
        Buttons = Buttons,
        Hat = Hat,
        BatteryLevel = 100,
        BatteryFull = true
    };
}
