using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using HIDMaestro;

namespace XboxControllerEmu;

internal sealed class MainForm : Form
{
    private static readonly Color Background = Color.FromArgb(17, 21, 29);
    private static readonly Color Surface = Color.FromArgb(29, 36, 48);
    private static readonly Color Border = Color.FromArgb(67, 79, 98);
    private static readonly Color Ink = Color.FromArgb(231, 236, 245);
    private static readonly Color Muted = Color.FromArgb(163, 176, 196);
    private static readonly Color Active = Color.FromArgb(117, 221, 161);
    private static readonly Color Selected = Color.FromArgb(57, 97, 87);

    private readonly Button transport = MakeButton("");
    private readonly Button connection = MakeButton("Подключить", accent: true);
    private readonly Button pause = MakeButton("Пауза · F12");
    private readonly Label status = MakeLabel("");
    private readonly Label sourceStatus = MakeLabel("", Muted);
    private readonly Label instruction = MakeLabel("", Muted);
    private readonly Label presetName = MakeLabel("");
    private readonly ToolTip hints = new() { AutoPopDelay = 6000, InitialDelay = 350 };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 10 };
    private readonly float[] levels = new float[Binding.All.Length];
    private readonly bool[] held = new bool[256];
    private readonly Button[] buttons = new Button[Binding.All.Length];
    private readonly Settings settings;
    private readonly JoystickInput joysticks = new();
    private readonly ControllerView diagram;
    private HMContext? context;
    private HMController? controller;
    private HMProfile? profile;
    private PadState? lastReport;
    private PadControl? capture;
    private bool busy;
    private bool paused;
    private bool pauseKeyDown;
    private bool presetEdited;

    public MainForm()
    {
        Text = "Xbox Wireless Controller";
        Font = new Font("Segoe UI", 10);
        BackColor = Background;
        ForeColor = Ink;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1120, 680);
        MinimumSize = new Size(975, 680);
        StartPosition = FormStartPosition.CenterScreen;

        try
        {
            settings = Settings.Load();
            status.Text = "Отключён";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            settings = new Settings();
            status.Text = "Ошибка настроек · восстановлена раскладка";
        }

        diagram = new ControllerView(BeginCapture, hints) { Dock = DockStyle.Fill, BackColor = Surface };
        diagram.UpdateState(PadState.From(levels), null);
        BuildLayout();
        connection.Click += async (_, _) => await ToggleConnection();
        pause.Click += (_, _) => TogglePause();
        Deactivate += (_, _) => EndCapture();
        timer.Tick += (_, _) => PollInput();
        RefreshBindings();
        RefreshInstruction();
        sourceStatus.Text = joysticks.Summary;
        if (joysticks.Error is { } errorText)
            hints.SetToolTip(sourceStatus, errorText);
        timer.Start();
    }

    private void BuildLayout()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 15), ColumnCount = 1, RowCount = 5
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        var heading = MakeLabel("Xbox Wireless Controller");
        heading.Font = new Font(Font.FontFamily, 21, FontStyle.Bold);
        heading.Margin = new Padding(0, 0, 0, 0);
        layout.Controls.Add(heading, 0, 0);

        transport.AccessibleName = "Режим подключения";
        transport.AutoSize = false;
        transport.Size = new Size(199, 35);
        transport.TextAlign = ContentAlignment.MiddleLeft;
        transport.Margin = new Padding(0, 3, 7, 3);
        SetTransportLabel();
        var transportMenu = new ContextMenuStrip();
        foreach (bool usbIp in new[] { true, false })
        {
            var item = new ToolStripMenuItem(usbIp ? "Bluetooth · USB/IP" : "Bluetooth · UMDF2");
            item.Click += (_, _) =>
            {
                settings.UseUsbIp = usbIp;
                SetTransportLabel();
                SaveSettings();
            };
            transportMenu.Items.Add(item);
        }
        transport.Click += (_, _) =>
        {
            EndCapture();
            ((ToolStripMenuItem)transportMenu.Items[0]).Checked = settings.UseUsbIp;
            ((ToolStripMenuItem)transportMenu.Items[1]).Checked = !settings.UseUsbIp;
            transportMenu.Show(transport, new Point(0, transport.Height));
        };
        transport.Disposed += (_, _) => transportMenu.Dispose();

        var deviceBar = Bar(new Padding(0, 6, 0, 12));
        status.Margin = new Padding(10, 11, 0, 0);
        deviceBar.Controls.AddRange([transport, connection, ActionButton("Проверка Windows", ShowGameControllers), status]);
        layout.Controls.Add(deviceBar, 0, 1);

        var mapping = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        mapping.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        mapping.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        mapping.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        mapping.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var left = Bank("Левая сторона",
            [PadControl.LT, PadControl.LB, PadControl.View, PadControl.Xbox, PadControl.LS,
             PadControl.LeftUp, PadControl.LeftDown, PadControl.LeftLeft, PadControl.LeftRight]);
        left.Margin = new Padding(0, 0, 8, 0);
        mapping.Controls.Add(left, 0, 0);
        var center = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill, BackColor = Surface,
            Padding = new Padding(10), Margin = new Padding(0)
        };
        center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        center.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        center.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
        sourceStatus.Margin = new Padding(5, 4, 0, 4);
        center.Controls.Add(sourceStatus, 0, 0);
        center.Controls.Add(diagram, 0, 1);

        var dpad = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 3, Dock = DockStyle.Fill, Margin = Padding.Empty
        };
        dpad.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        dpad.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        dpad.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
        dpad.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        dpad.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        var dpadTitle = MakeLabel("Крестовина", Muted);
        dpadTitle.Margin = new Padding(4, 2, 0, 3);
        dpad.Controls.Add(dpadTitle, 0, 0);
        dpad.SetColumnSpan(dpadTitle, 2);
        AddBinding(dpad, PadControl.DpadUp, 0, 1, "↑");
        AddBinding(dpad, PadControl.DpadDown, 1, 1, "↓");
        AddBinding(dpad, PadControl.DpadLeft, 0, 2, "←");
        AddBinding(dpad, PadControl.DpadRight, 1, 2, "→");
        center.Controls.Add(dpad, 0, 2);
        mapping.Controls.Add(center, 1, 0);

        var right = Bank("Правая сторона",
            [PadControl.RT, PadControl.RB, PadControl.Y, PadControl.X, PadControl.B, PadControl.A,
             PadControl.Menu, PadControl.Share, PadControl.RS,
             PadControl.RightUp, PadControl.RightDown, PadControl.RightLeft, PadControl.RightRight]);
        right.Margin = new Padding(8, 0, 0, 0);
        mapping.Controls.Add(right, 2, 0);
        layout.Controls.Add(mapping, 0, 2);

        instruction.Margin = new Padding(0, 10, 0, 8);
        layout.Controls.Add(instruction, 0, 3);
        var presetBar = Bar(Padding.Empty);
        presetName.Margin = new Padding(0, 10, 13, 0);
        presetName.AutoSize = false;
        presetName.AutoEllipsis = true;
        presetName.Size = new Size(144, 24);
        presetBar.Controls.AddRange([presetName, ActionButton("Сохранить пресет…", SavePreset),
            ActionButton("Загрузить пресет…", LoadPreset), ActionButton("Сбросить", RestoreDefaultKeys),
            ActionButton("Очистить", ClearBindings), pause]);
        layout.Controls.Add(presetBar, 0, 4);
    }

    private TableLayoutPanel Bank(string title, PadControl[] controls)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = controls.Length + 2,
            Padding = new Padding(8), BackColor = Surface
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        var heading = MakeLabel(title, Muted);
        heading.Margin = new Padding(4, 5, 0, 0);
        panel.Controls.Add(heading, 0, 0);
        for (var i = 0; i < controls.Length; i++)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
            AddBinding(panel, controls[i], 0, i + 1);
        }
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return panel;
    }

    private void SetTransportLabel() => transport.Text = settings.UseUsbIp ? "Bluetooth · USB/IP  ▾" : "Bluetooth · UMDF2  ▾";

    private void AddBinding(TableLayoutPanel panel, PadControl control, int column, int row, string? label = null)
    {
        string name = Binding.All[(int)control].Name;
        var line = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, label is null ? 53 : 24));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, label is null ? 47 : 76));
        var title = MakeLabel(label ?? name);
        title.AutoSize = false;
        title.AutoEllipsis = true;
        title.Dock = DockStyle.Fill;
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.Margin = new Padding(4, 0, 1, 0);
        line.Controls.Add(title, 0, 0);
        var button = MakeButton("");
        button.AutoSize = false;
        button.AutoEllipsis = true;
        button.Dock = DockStyle.Fill;
        button.MinimumSize = new Size(0, 27);
        button.Margin = new Padding(1, 2, 3, 2);
        button.Padding = new Padding(4, 0, 2, 0);
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Click += (_, _) => BeginCapture(control);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Убрать назначение", null, (_, _) => ChangeBinding(control, null));
        button.ContextMenuStrip = menu;
        button.Disposed += (_, _) => menu.Dispose();
        buttons[(int)control] = button;
        line.Controls.Add(button, 1, 0);
        panel.Controls.Add(line, column, row);
    }

    private static FlowLayoutPanel Bar(Padding margin) => new()
    {
        AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = margin
    };

    private static Label MakeLabel(string text, Color? color = null) => new()
    {
        Text = text, ForeColor = color ?? Ink, AutoSize = true
    };

    private static Button MakeButton(string text, bool accent = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = accent ? Active : Surface, ForeColor = accent ? Background : Ink,
            Margin = new Padding(0, 3, 7, 3), Padding = new Padding(7, 2, 7, 2),
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderColor = accent ? Active : Border;
        button.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(153, 233, 184) : Color.FromArgb(49, 64, 82);
        return button;
    }

    private static Button ActionButton(string text, Action handler)
    {
        var button = MakeButton(text);
        button.Click += (_, _) => handler();
        return button;
    }

    private void BeginCapture(PadControl control)
    {
        EndCapture();
        capture = control;
        for (var key = 1; key < 255; key++)
            held[key] = InputBinding.IsDown((Keys)key);
        joysticks.BeginCapture();
        RefreshBinding(control);
        RefreshInstruction();
    }

    private void EndCapture()
    {
        if (capture is not { } control)
            return;
        capture = null;
        RefreshBinding(control);
        RefreshInstruction();
    }

    private void ChangeBinding(PadControl control, InputBinding? binding)
    {
        EndCapture();
        settings.Bindings[control] = binding;
        presetEdited = true;
        RefreshBindings();
        SaveSettings();
    }

    private void RefreshBindings()
    {
        foreach (var binding in Binding.All)
            RefreshBinding(binding.Control);
        presetName.Text = settings.PresetName + (presetEdited ? " *" : "");
        hints.SetToolTip(presetName, presetName.Text);
    }

    private void RefreshBinding(PadControl control)
    {
        int index = (int)control;
        var button = buttons[index];
        var source = settings.Bindings[control];
        button.Text = capture == control ? "Ожидание…" : source?.Label ?? "—";
        button.AccessibleName = $"{Binding.All[index].Name} · {source?.Description ?? "без назначения"}";
        hints.SetToolTip(button, $"{button.AccessibleName}\nПравый клик: убрать назначение");
        UpdateBindingColor(control);
    }

    private void UpdateBindingColor(PadControl control)
    {
        int index = (int)control;
        buttons[index].BackColor = capture == control ? Selected : Surface;
        buttons[index].ForeColor = levels[index] > 0 ? Active : Ink;
        buttons[index].FlatAppearance.BorderColor = capture == control || levels[index] > 0 ? Active : Border;
    }

    private void RefreshInstruction()
    {
        instruction.ForeColor = capture is null ? Muted : Active;
        instruction.Text = capture is { } control
            ? $"{Binding.All[(int)control].Name} · нажмите клавишу или кнопку, либо отклоните ось. Esc отменяет назначение."
            : paused ? "Ввод на паузе · F12 возобновляет ввод"
            : "Щёлкните по элементу, чтобы назначить ввод. Правый клик по привязке удаляет её.";
    }

    private void RestoreDefaultKeys()
    {
        EndCapture();
        ApplyBindings(Settings.Defaults(), "По умолчанию");
    }

    private void ClearBindings()
    {
        EndCapture();
        if (MessageBox.Show(this, "Удалить все назначения из текущей раскладки?", "Очистка раскладки",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            ApplyBindings(Binding.All.ToDictionary(item => item.Control, _ => (InputBinding?)null), "Пустая раскладка");
    }

    private void ApplyBindings(Dictionary<PadControl, InputBinding?> bindings, string name)
    {
        settings.Bindings = bindings;
        settings.PresetName = name;
        presetEdited = false;
        RefreshBindings();
        SaveSettings();
    }

    private void SavePreset()
    {
        EndCapture();
        try
        {
            Directory.CreateDirectory(Settings.PresetFolder);
            using var dialog = new SaveFileDialog
            {
                Title = "Сохранить пресет", DefaultExt = "json", AddExtension = true,
                Filter = "Пресет Xbox (*.json)|*.json", InitialDirectory = Settings.PresetFolder,
                FileName = settings.PresetName
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            settings.SavePreset(dialog.FileName);
            settings.PresetName = Path.GetFileNameWithoutExtension(dialog.FileName);
            presetEdited = false;
            RefreshBindings();
            SaveSettings();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowError("Не удалось сохранить пресет", error);
        }
    }

    private void LoadPreset()
    {
        EndCapture();
        try
        {
            Directory.CreateDirectory(Settings.PresetFolder);
            using var dialog = new OpenFileDialog
            {
                Title = "Загрузить пресет", Filter = "Пресет Xbox (*.json)|*.json",
                InitialDirectory = Settings.PresetFolder, CheckFileExists = true
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                ApplyBindings(Settings.LoadPreset(dialog.FileName), Path.GetFileNameWithoutExtension(dialog.FileName));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            ShowError("Не удалось загрузить пресет", error);
        }
    }

    private void SaveSettings()
    {
        try
        {
            settings.Save();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowError("Не удалось сохранить раскладку", error);
        }
    }

    private void TogglePause()
    {
        EndCapture();
        paused = !paused;
        pause.Text = paused ? "Продолжить · F12" : "Пауза · F12";
        RefreshInstruction();
    }

    private void CaptureInput(PadControl control)
    {
        for (var code = 1; code < 255; code++)
        {
            var key = (Keys)code;
            bool wasHeld = held[code];
            held[code] = InputBinding.IsDown(key);
            if (wasHeld || !held[code])
                continue;
            if (key == Keys.Escape)
            {
                EndCapture();
                return;
            }
            if (Binding.IsKeyboardKey(key))
            {
                ChangeBinding(control, InputBinding.Keyboard(key));
                return;
            }
            if (InputBinding.MouseButtons.Contains(key) && CanCaptureMouse())
            {
                ChangeBinding(control, new InputBinding(InputKind.Mouse, code));
                return;
            }
        }
        if (joysticks.Capture() is { } source)
            ChangeBinding(control, source);
    }

    private bool CanCaptureMouse()
    {
        Point position = Cursor.Position;
        if (diagram.IsOverTarget(position))
            return false;
        Control? control = this;
        while (control is not null)
        {
            if (control is Button)
                return false;
            control = control.GetChildAtPoint(control.PointToClient(position), GetChildAtPointSkip.Invisible);
        }
        return true;
    }

    private void PollInput()
    {
        joysticks.Update();
        var summary = joysticks.Summary;
        if (sourceStatus.Text != summary)
            sourceStatus.Text = summary;

        bool down = InputBinding.IsDown(Keys.F12);
        bool captureInProgress = capture.HasValue;
        if (down && !pauseKeyDown && !captureInProgress)
            TogglePause();
        pauseKeyDown = down;

        if (capture is { } control)
            CaptureInput(control);

        for (int i = 0; i < levels.Length; i++)
        {
            var source = settings.Bindings[Binding.All[i].Control];
            float level = paused || captureInProgress || source is null ? 0
                : source.Kind is InputKind.Keyboard or InputKind.Mouse ? source.ReadDesktop() : joysticks.Read(source);
            bool changed = (levels[i] > 0) != (level > 0);
            levels[i] = level;
            if (changed)
                UpdateBindingColor(Binding.All[i].Control);
        }

        var state = PadState.From(levels);
        diagram.UpdateState(state, capture);
        if (controller is null || lastReport == state)
            return;

        try
        {
            controller.SubmitState(state.ToReport(profile!));
            lastReport = state;
        }
        catch (Exception error)
        {
            _ = Disconnect($"Ошибка отправки ввода · {error.Message}");
        }
    }

    private async Task ToggleConnection()
    {
        EndCapture();
        if (controller is not null)
        {
            await Disconnect("Отключён");
            return;
        }

        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
        {
            MessageBox.Show(this, "Для подключения откройте XboxControllerEmu.exe от имени администратора, затем нажмите «Подключить».",
                "Нужны права администратора", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var backend = settings.UseUsbIp ? HMBackend.Usbip : HMBackend.Umdf2;
        joysticks.SetOutputActive(true);
        SetBusy(true, "Подключение…");
        try
        {
            (context, profile, controller) = await Task.Run(() => Connect(backend));
            lastReport = null;
            SetBusy(false, $"Подключён · {profile.VendorId:X4}:{profile.ProductId:X4}");
        }
        catch (Exception error)
        {
            joysticks.SetOutputActive(false);
            SetBusy(false, "Ошибка подключения");
            ShowError("Не удалось подключить контроллер", error);
        }
    }

    private static (HMContext, HMProfile, HMController) Connect(HMBackend backend)
    {
        var context = new HMContext(backend);
        try
        {
            var profile = Program.LoadProfile(context);
            context.InstallDriver();
            var controller = context.CreateController(profile, "XboxControllerEmu", backend);
            controller.SubmitState(PadState.From(new float[Binding.All.Length]).ToReport(profile));
            return (context, profile, controller);
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    private async Task Disconnect(string message)
    {
        var activeContext = context;
        controller = null;
        context = null;
        profile = null;
        SetBusy(true, "Отключение…");
        try
        {
            await Task.Run(() => activeContext?.Dispose());
            joysticks.SetOutputActive(false);
            SetBusy(false, message);
        }
        catch (Exception error)
        {
            SetBusy(false, $"Ошибка отключения · {error.Message}");
        }
    }

    private void SetBusy(bool value, string message)
    {
        busy = value;
        status.Text = message;
        connection.Enabled = !busy;
        transport.Enabled = !busy && controller is null;
        connection.Text = controller is null ? "Подключить" : "Отключить";
    }

    private void ShowGameControllers()
    {
        EndCapture();
        try
        {
            Process.Start(new ProcessStartInfo("control.exe", "joy.cpl") { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception error)
        {
            ShowError("Не удалось открыть joy.cpl", error);
        }
    }

    private void ShowError(string title, Exception error) =>
        MessageBox.Show(this, error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || e.CloseReason != CloseReason.UserClosing)
            return;
        if (busy)
        {
            e.Cancel = true;
            return;
        }
        if (context is not null)
        {
            e.Cancel = true;
            await Disconnect("Отключён");
            Close();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        capture.HasValue || base.ProcessCmdKey(ref msg, keyData);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            hints.Dispose();
            joysticks.Dispose();
            context?.Dispose();
        }
        base.Dispose(disposing);
    }
}
