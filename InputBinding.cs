using System.Runtime.InteropServices;

namespace XboxControllerEmu;

internal enum InputKind { Keyboard, Mouse, Button, Axis, Hat }

internal sealed record InputBinding(InputKind Kind, int Index, int Direction = 0, int Center = 0,
    string? Device = null, string? Model = null, string? DeviceName = null)
{
    public static readonly Keys[] MouseButtons = [Keys.LButton, Keys.RButton, Keys.MButton, Keys.XButton1, Keys.XButton2];

    public static InputBinding Keyboard(Keys key) => new(InputKind.Keyboard, (int)key);
    public bool IsValid() => Kind switch
    {
        InputKind.Keyboard => Binding.IsKeyboardKey((Keys)Index),
        InputKind.Mouse => MouseButtons.Contains((Keys)Index),
        InputKind.Button => HasDevice && Index is >= 0 and <= 255,
        InputKind.Axis => HasDevice && Index is >= 0 and <= 255 && Direction is -1 or 1 && Center is >= -32768 and <= 32767,
        InputKind.Hat => HasDevice && Index is >= 0 and <= 255 && Direction is 1 or 2 or 4 or 8,
        _ => false
    };

    private bool HasDevice => !string.IsNullOrWhiteSpace(Device) && !string.IsNullOrWhiteSpace(Model);

    public string Label => Kind switch
    {
        InputKind.Keyboard => KeyLabel((Keys)Index),
        InputKind.Mouse => (Keys)Index switch
        {
            Keys.LButton => "ЛКМ",
            Keys.RButton => "ПКМ",
            Keys.MButton => "Колесо · нажатие",
            Keys.XButton1 => "Мышь · кнопка 4",
            _ => "Мышь · кнопка 5"
        },
        InputKind.Button => $"Кнопка {Index + 1}",
        InputKind.Axis => $"Ось {Index + 1}{(Direction < 0 ? '−' : '+')}",
        InputKind.Hat => $"POV {Index + 1} {(Direction switch { 1 => "↑", 2 => "→", 4 => "↓", _ => "←" })}",
        _ => "—"
    };

    public string Description => DeviceName is { Length: > 0 } ? $"{DeviceName} · {Label}" : Label;

    public float ReadDesktop() => IsDown((Keys)Index) ? 1f : 0f;

    public static bool IsDown(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

    public static float AxisLevel(int value, int center, int direction)
    {
        int span = direction > 0 ? short.MaxValue - center : center - short.MinValue;
        if (span < 4096)
            return 0;
        float travel = (float)((value - center) * direction) / span;
        const float deadzone = 0.12f;
        return Math.Clamp((travel - deadzone) / (1 - deadzone), 0, 1);
    }

    private static string KeyLabel(Keys key) => key switch
    {
        Keys.Space => "Пробел",
        Keys.LControlKey => "Левый Ctrl",
        Keys.RControlKey => "Правый Ctrl",
        Keys.LShiftKey => "Левый Shift",
        Keys.RShiftKey => "Правый Shift",
        Keys.LMenu => "Левый Alt",
        Keys.RMenu => "Правый Alt",
        Keys.Up => "↑",
        Keys.Down => "↓",
        Keys.Left => "←",
        Keys.Right => "→",
        >= Keys.D0 and <= Keys.D9 => ((int)(key - Keys.D0)).ToString(),
        _ => key.ToString()
    };

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
