using System.Text.Json;
using HIDMaestro;

namespace XboxControllerEmu;

internal static class Program
{
    internal const string ProfileId = "xbox-series-xs-bt";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--self-test"))
            return SelfTest();

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    internal static HMProfile LoadProfile(HMContext context)
    {
        context.LoadDefaultProfiles();
        return context.GetProfile(ProfileId) ?? throw new InvalidOperationException(
            "В поставке HIDMaestro нет профиля Xbox Series X|S Bluetooth.");
    }

    private static int SelfTest()
    {
        using var context = new HMContext();
        var profile = LoadProfile(context);
        Require(profile.VendorId == 0x045E && profile.ProductId == 0x0B13
            && profile.IsDeployable && profile.SupportsBackend(HMBackend.Usbip)
            && profile.ProductString == "Xbox Wireless Controller", "Xbox Series profile");

        var keys = new float[Binding.All.Length];
        var neutral = PadState.From(keys);
        Require(neutral is { Buttons: HMButton.None, Hat: HMHat.None, LX: 0.5f, LY: 0.5f,
            RX: 0.5f, RY: 0.5f, LT: 0, RT: 0 }, "neutral state");

        foreach (var binding in Binding.All.Where(item => item.Button != HMButton.None))
        {
            keys[(int)binding.Control] = 1;
            Require(PadState.From(keys).Buttons == binding.Button, binding.Name);
            keys[(int)binding.Control] = 0;
        }

        foreach (var control in new[] { PadControl.LeftLeft, PadControl.LeftUp, PadControl.RightDown,
                     PadControl.LT, PadControl.DpadUp, PadControl.DpadRight, PadControl.Share })
            keys[(int)control] = 1;

        var active = PadState.From(keys);
        Require(active.LX is > 0.14f and < 0.15f && active.LY == active.LX
            && active.RY == 1 && active.LT == 1 && active.RT == 0
            && active.Buttons == HMButton.Share && active.Hat == HMHat.NorthEast, "combined state");
        keys[(int)PadControl.LeftRight] = 1;
        keys[(int)PadControl.DpadDown] = 1;
        Require(PadState.From(keys) is { LX: 0.5f, LY: 0, Hat: HMHat.East }, "opposite directions");

        var report = active.ToReport(profile);
        Require(report.Axes is { Count: 6 } axes && axes[HMAxis.X] == active.LX
            && axes[HMAxis.Z] == 1 && axes[HMAxis.Rz] == 0
            && report.Buttons == HMButton.Share, "SDK report");

        var settings = Settings.FromJson("""{"UseUsbIp":false,"KeysByControl":{"A":74,"B":0}}""");
        Require(!settings.UseUsbIp && settings.Bindings[PadControl.A] == InputBinding.Keyboard(Keys.J)
            && settings.Bindings[PadControl.B] is null, "legacy settings");
        var axis = new InputBinding(InputKind.Axis, 3, 1, short.MinValue, "test", "test", "Test joystick");
        settings.Bindings[PadControl.LT] = axis;
        var reloaded = Settings.FromJson(JsonSerializer.Serialize(settings));
        Require(reloaded.Bindings[PadControl.LT] == axis && reloaded.Bindings[PadControl.B] is null, "saved settings");
        keys[(int)PadControl.LT] = InputBinding.AxisLevel(0, axis.Center, axis.Direction);
        Require(PadState.From(keys).LT is > 0.4f and < 0.5f
            && InputBinding.AxisLevel(short.MinValue, axis.Center, axis.Direction) == 0
            && InputBinding.AxisLevel(short.MaxValue, axis.Center, axis.Direction) == 1, "analog trigger");
        Console.WriteLine($"OK: {profile.ProductString} ({profile.VendorId:X4}:{profile.ProductId:X4}), mappings and migration.");
        return 0;
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException("Self-test failed: " + name);
    }
}
