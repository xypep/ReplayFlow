using ReplayClip.Core;

namespace ReplayClip;

internal sealed class SettingsForm : Form
{
    private const int HotkeySlots = 3;
    private static readonly int[] Heights = [0, 1440, 1080, 720, 480];

    private readonly AppSettings _original;
    private readonly NumericUpDown _buffer = Number(1, 120);
    private readonly NumericUpDown _fps = Number(15, 240);
    private readonly NumericUpDown _bitrate = Number(2, 150);
    private readonly NumericUpDown _monitor = Number(1, 16);
    private readonly ComboBox _resolution = DropDown(150);
    private readonly ComboBox _microphoneDevice = DropDown(300);
    private readonly CheckBox _system = Check("System audio");
    private readonly CheckBox _microphone = Check("Microphone");
    private readonly CheckBox _separate = Check("Separate tracks (off = one mixed track)");
    private readonly CheckBox _autostart = Check("Start with Windows");
    private readonly TextBox _clipFolder = new() { Width = 300 };
    private readonly TextBox _bufferFolder = new() { Width = 300 };
    private readonly Label _estimate = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly HotkeyBox[] _hotkeys = [.. Enumerable.Range(0, HotkeySlots).Select(_ => new HotkeyBox { Width = 150 })];
    private readonly NumericUpDown[] _seconds = [.. Enumerable.Range(0, HotkeySlots).Select(_ => Number(5, 7200))];

    public SettingsForm(AppSettings settings)
    {
        _original = settings;
        Result = settings;

        Text = "ReplayClip Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        BuildLayout();
        LoadValues(settings);
        foreach (NumericUpDown input in (NumericUpDown[])[_buffer, _bitrate]) input.ValueChanged += (_, _) => UpdateEstimate();
        foreach (CheckBox input in (CheckBox[])[_system, _microphone]) input.CheckedChanged += (_, _) => UpdateEstimate();
        _microphone.CheckedChanged += (_, _) => _microphoneDevice.Enabled = _microphone.Checked;
        _microphoneDevice.Enabled = _microphone.Checked;
        UpdateEstimate();
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public AppSettings Result { get; private set; }

    private void BuildLayout()
    {
        var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
        void Row(string label, Control control)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            table.Controls.Add(control);
        }

        Row("Buffer (minutes)", _buffer);
        Row("Frame rate (FPS)", _fps);
        Row("Bitrate (Mbit/s)", _bitrate);
        Row("Monitor", _monitor);
        Row("Resolution", _resolution);
        Row("", _estimate);
        Row("Audio", _system);
        Row("", _microphone);
        Row("", _microphoneDevice);
        Row("", _separate);
        for (int i = 0; i < HotkeySlots; i++)
            Row($"Hotkey {i + 1}", Flow(_hotkeys[i], Caption("saves last"), _seconds[i], Caption("seconds")));
        Row("Clip folder", Flow(_clipFolder, BrowseButton(_clipFolder)));
        Row("Buffer folder", Flow(_bufferFolder, BrowseButton(_bufferFolder)));
        Row("", _autostart);
        Row("", new Label
        {
            Text = "Changing buffer or video settings, or switching an audio source on or off, clears the buffer.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
        });

        var save = new Button { Text = "Save", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        save.Click += (_, _) => SaveAndClose();
        FlowLayoutPanel buttons = Flow(save, cancel);
        buttons.Anchor = AnchorStyles.Right;
        Row("", buttons);

        AcceptButton = save;
        CancelButton = cancel;
        Controls.Add(table);
    }

    private void LoadValues(AppSettings settings)
    {
        SetValue(_buffer, settings.BufferMinutes);
        SetValue(_fps, settings.Fps);
        SetValue(_bitrate, settings.BitrateMbps);
        SetValue(_monitor, settings.MonitorIndex + 1);
        FillResolutions(settings.MaxHeight);
        FillMicrophones(settings.MicrophoneId);
        _system.Checked = settings.RecordSystemAudio;
        _microphone.Checked = settings.RecordMicrophone;
        _separate.Checked = settings.SeparateAudioTracks;
        _clipFolder.Text = settings.ClipFolder;
        _bufferFolder.Text = settings.BufferFolder;
        _autostart.Checked = Autostart.IsEnabled;
        for (int i = 0; i < HotkeySlots; i++)
        {
            HotkeySetting hotkey = i < settings.Hotkeys.Count ? settings.Hotkeys[i] : new(0, 60);
            _hotkeys[i].Hotkey = (Keys)hotkey.Keys;
            SetValue(_seconds[i], hotkey.Seconds);
        }
    }

    private AppSettings ReadValues() => _original with
    {
        BufferMinutes = (int)_buffer.Value,
        Fps = (int)_fps.Value,
        BitrateMbps = (int)_bitrate.Value,
        MonitorIndex = (int)_monitor.Value - 1,
        MaxHeight = ((Choice<int>)_resolution.SelectedItem!).Value,
        MicrophoneId = ((Choice<string?>)_microphoneDevice.SelectedItem!).Value,
        RecordSystemAudio = _system.Checked,
        RecordMicrophone = _microphone.Checked,
        SeparateAudioTracks = _separate.Checked,
        ClipFolder = _clipFolder.Text.Trim(),
        BufferFolder = _bufferFolder.Text.Trim(),
        Hotkeys = [.. _hotkeys.Zip(_seconds, (box, seconds) => new HotkeySetting((int)box.Hotkey, (int)seconds.Value))],
    };

    private void FillResolutions(int selected)
    {
        // A value edited into the file by hand is kept as an additional choice.
        foreach (int height in Heights.Union([selected]))
        {
            var choice = new Choice<int>(height, height == 0 ? "Native (monitor)" : $"{height}p");
            _resolution.Items.Add(choice);
            if (height == selected) _resolution.SelectedItem = choice;
        }
    }

    private void FillMicrophones(string? selected)
    {
        _microphoneDevice.Items.Add(new Choice<string?>(null, "Windows default"));
        foreach ((string id, string name) in Microphones.List())
            _microphoneDevice.Items.Add(new Choice<string?>(id, name));

        Choice<string?>? current = _microphoneDevice.Items.Cast<Choice<string?>>().FirstOrDefault(c => c.Value == selected);
        if (current is null)
        {
            // Keep the choice while the device is unplugged instead of silently falling back.
            current = new Choice<string?>(selected, "Selected microphone (not connected)");
            _microphoneDevice.Items.Add(current);
        }
        _microphoneDevice.SelectedItem = current;
    }

    private void SaveAndClose()
    {
        AppSettings settings = ReadValues();
        try
        {
            // Fails here, visibly, instead of later in the background.
            Directory.CreateDirectory(Path.GetFullPath(settings.ClipFolder));
            Directory.CreateDirectory(Path.GetFullPath(settings.BufferFolder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show(this, $"Folder cannot be used:\n{e.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Autostart.IsEnabled = _autostart.Checked;
        Result = settings;
        DialogResult = DialogResult.OK;
    }

    private void UpdateEstimate() =>
        _estimate.Text = $"Uses up to {ReadValues().EstimatedBufferBytes / 1e9:F1} GB of disk space";

    private static NumericUpDown Number(int min, int max) => new() { Minimum = min, Maximum = max, Width = 70 };

    private static ComboBox DropDown(int width) => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true };

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };

    private static void SetValue(NumericUpDown input, int value) =>
        input.Value = Math.Clamp(value, input.Minimum, input.Maximum);

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static Button BrowseButton(TextBox target)
    {
        var button = new Button { Text = "Browse...", AutoSize = true };
        button.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { SelectedPath = target.Text };
            if (dialog.ShowDialog() == DialogResult.OK) target.Text = dialog.SelectedPath;
        };
        return button;
    }

    private sealed record Choice<T>(T Value, string Text)
    {
        public override string ToString() => Text; // Shown by the ComboBox.
    }
}
