using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MixerWindow());
    }
}

internal sealed class MixerWindow : Form
{
    private const string RoutingMutex = @"Local\WiredRealtekToJBLCharge5Mirror";
    private readonly Dictionary<string, SpeakerRow> rows = new Dictionary<string, SpeakerRow>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> checkedOutputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly FlowLayoutPanel speakers;
    private readonly Label status;
    private readonly Button start, stop;
    private readonly FrequencyPanel frequencies;
    private readonly System.Windows.Forms.Timer devices = new System.Windows.Forms.Timer { Interval = 950 };
    private readonly System.Windows.Forms.Timer meters = new System.Windows.Forms.Timer { Interval = 85 };
    private string sourceId;
    private string bluetoothTarget;
    private bool bluetoothSource;
    private SpeakerRouting.SpectrumMonitor spectrum;
    private Mutex routing;
    private bool sessionBlocked;

    internal MixerWindow()
    {
        Text = "Speaker Mixer Lite";
        Icon = WindowsSpeakerIcon.Load();
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9);
        BackColor = Color.Black;
        ForeColor = Color.White;
        ClientSize = new Size(680, 510);
        MinimumSize = new Size(530, 365);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 140));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        Controls.Add(layout);

        var commands = new FlowLayoutPanel { Dock = DockStyle.Fill };
        start = Button("Start", (sender, args) => StartMix());
        stop = Button("Stop", (sender, args) => { StopMix(); UpdateStatus(); });
        commands.Controls.AddRange(new Control[] { start, stop });
        layout.Controls.Add(commands, 0, 0);

        speakers = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true,
            FlowDirection = FlowDirection.TopDown, WrapContents = false };
        speakers.SizeChanged += (sender, args) => ResizeRows();
        layout.Controls.Add(speakers, 0, 1);
        frequencies = new FrequencyPanel();
        layout.Controls.Add(frequencies, 0, 2);
        status = new Label { Dock = DockStyle.Fill, ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        layout.Controls.Add(status, 0, 3);

        Shown += (sender, args) => { RefreshDevices(); devices.Start(); meters.Start(); };
        devices.Tick += (sender, args) => RefreshDevices();
        meters.Tick += (sender, args) =>
        {
            foreach (var row in rows.Values) row.PollLevel();
            frequencies.ShowBands(spectrum == null ? null : spectrum.Bands);
        };
        FormClosed += (sender, args) =>
        {
            devices.Dispose();
            meters.Dispose();
            StopMix();
            if (spectrum != null) spectrum.Dispose();
            foreach (var row in rows.Values) row.ReleaseAudio();
        };
    }

    private static Button Button(string text, EventHandler handler)
    {
        var button = new Button { Text = text, Width = 82, Height = 30, FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(25, 25, 25), ForeColor = Color.White, UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderColor = Color.DimGray;
        button.Click += handler;
        return button;
    }

    private void RefreshDevices()
    {
        try
        {
            var outputs = SpeakerRouting.ConnectedSpeakers();
            string currentSource = SpeakerRouting.GetDefaultOutput(1);
            if (!Same(sourceId, currentSource))
            {
                foreach (var row in rows.Values) row.StopMirror();
                if (spectrum != null) spectrum.Dispose();
                sourceId = currentSource;
                spectrum = sourceId == null ? null : new SpeakerRouting.SpectrumMonitor(sourceId);
                frequencies.ShowBands(null);
            }
            bluetoothSource = outputs.Any(output => Same(output.Id, sourceId) && IsBluetooth(output));
            if (bluetoothSource) bluetoothTarget = null;

            var present = new HashSet<string>(outputs.Select(output => output.Id), StringComparer.OrdinalIgnoreCase);
            foreach (string id in rows.Keys.Where(id => !present.Contains(id)).ToArray())
            {
                var row = rows[id];
                rows.Remove(id);
                speakers.Controls.Remove(row);
                row.ReleaseAudio();
                row.Dispose();
            }
            foreach (var output in outputs)
            {
                SpeakerRow row;
                if (!rows.TryGetValue(output.Id, out row))
                {
                    row = new SpeakerRow(output);
                    row.SelectionChanged += OnSelection;
                    rows.Add(output.Id, row);
                    speakers.Controls.Add(row);
                }
                bool bluetooth = IsBluetooth(output);
                bool isSelected = bluetooth ? Same(output.Id, bluetoothTarget) : checkedOutputs.Contains(output.Id);
                row.Refresh(output, Same(output.Id, sourceId), isSelected, bluetooth && bluetoothSource);
            }
            ResizeRows();
            UpdateMirrors();
        }
        catch (COMException) { status.Text = "Windows audio is unavailable."; }
        catch (UnauthorizedAccessException) { status.Text = "Windows audio is unavailable."; }
    }

    private void OnSelection(object sender, EventArgs args)
    {
        var row = (SpeakerRow)sender;
        if (row.IsBluetooth)
        {
            if (row.Selected && !bluetoothSource)
            {
                string previous = bluetoothTarget;
                bluetoothTarget = row.Id;
                SpeakerRow old;
                if (previous != null && !Same(previous, row.Id) && rows.TryGetValue(previous, out old))
                {
                    old.SetSelected(false);
                    old.StopMirror();
                }
            }
            else if (Same(row.Id, bluetoothTarget)) bluetoothTarget = null;
        }
        else if (row.Selected) checkedOutputs.Add(row.Id);
        else checkedOutputs.Remove(row.Id);
        UpdateMirrors();
    }

    private void StartMix()
    {
        if (routing != null || sourceId == null || !rows.Values.Any(IsTarget)) return;
        sessionBlocked = false;
        Mutex gate = null;
        try
        {
            gate = new Mutex(false, RoutingMutex);
            bool acquired;
            try { acquired = gate.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
            {
                sessionBlocked = true;
                UpdateStatus();
                return;
            }
            routing = gate;
            gate = null;
            UpdateMirrors();
        }
        catch (UnauthorizedAccessException) { sessionBlocked = true; UpdateStatus(); }
        finally { if (gate != null) gate.Dispose(); }
    }

    private bool IsTarget(SpeakerRow row)
    {
        if (Same(row.Id, sourceId)) return false;
        return row.IsBluetooth ? !bluetoothSource && Same(row.Id, bluetoothTarget) : checkedOutputs.Contains(row.Id);
    }

    internal static bool IsBluetooth(SpeakerRouting.Endpoint output) { return Same(output.Transport, "Bluetooth"); }

    private void UpdateMirrors()
    {
        foreach (var row in rows.Values)
        {
            if (routing != null && sourceId != null && IsTarget(row)) row.StartMirror(sourceId);
            else row.StopMirror();
        }
        UpdateStatus();
    }

    private void StopMix()
    {
        foreach (var row in rows.Values) row.StopMirror();
        if (routing == null) return;
        routing.ReleaseMutex();
        routing.Dispose();
        routing = null;
    }

    private void UpdateStatus()
    {
        int targets = rows.Values.Count(IsTarget);
        start.Enabled = routing == null && sourceId != null && targets != 0;
        stop.Enabled = routing != null;
        SpeakerRow source;
        if (sourceId == null || !rows.TryGetValue(sourceId, out source))
            status.Text = "Connect or select a default output in Windows Sound.";
        else if (routing != null)
            status.Text = "Source: " + source.DeviceName + "  ·  " + rows.Values.Count(row => row.Mirroring) + " / " + targets + " outputs mirroring";
        else if (sessionBlocked && targets != 0)
            status.Text = "Stop the other Speaker Mixer session, then click Start again.";
        else status.Text = "Select outputs, then click Start. Lite supports one Bluetooth output at a time.";
    }

    private void ResizeRows()
    {
        if (speakers == null) return;
        int width = Math.Max(0, speakers.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 3);
        foreach (var row in rows.Values) row.Width = width;
    }

    private static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
}

internal sealed class SpeakerRow : Panel
{
    private readonly CheckBox selected;
    private readonly Label sourceName;
    private readonly Label description, volumeLabel;
    private readonly TrackBar volume;
    private readonly PeakBar bar;
    private SpeakerRouting.LevelMeter level;
    private SpeakerRouting.Mirror mirror;
    private bool updating;
    private float audibleScale;
    internal string Id { get; private set; }
    internal string DeviceName { get { return selected.Text; } }
    internal bool Selected { get { return selected.Checked; } }
    internal bool IsBluetooth { get; private set; }
    internal bool Mirroring { get { return mirror != null && mirror.Status == "Mirroring"; } }
    internal event EventHandler SelectionChanged;

    internal SpeakerRow(SpeakerRouting.Endpoint device)
    {
        Id = device.Id;
        IsBluetooth = MixerWindow.IsBluetooth(device);
        Height = 77;
        Margin = new Padding(0, 0, 0, 6);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 2,
            BackColor = Color.FromArgb(15, 15, 15), Padding = new Padding(7, 0, 7, 1) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 174));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);

        selected = new CheckBox { Text = device.Name, Dock = DockStyle.Fill, AutoEllipsis = true,
            ForeColor = Color.White, Margin = Padding.Empty };
        selected.CheckedChanged += (sender, args) =>
        {
            var handler = SelectionChanged;
            if (!updating && handler != null) handler(this, EventArgs.Empty);
        };
        sourceName = new Label { Text = device.Name, Dock = DockStyle.Fill, ForeColor = Color.White,
            AutoEllipsis = true, Padding = new Padding(3, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
        var title = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        title.Controls.Add(selected);
        title.Controls.Add(sourceName);
        layout.Controls.Add(title, 0, 0);
        description = new Label { Dock = DockStyle.Fill, ForeColor = Color.White, Margin = new Padding(3, 0, 3, 0) };
        layout.Controls.Add(description, 0, 1);
        bar = new PeakBar { Dock = DockStyle.Fill, Margin = new Padding(3, 3, 12, 4), AccessibleName = device.Name + " level" };
        layout.Controls.Add(bar, 0, 2);
        volumeLabel = new Label { Text = "Volume", Dock = DockStyle.Fill, ForeColor = Color.White };
        layout.Controls.Add(volumeLabel, 1, 0);
        volume = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, Dock = DockStyle.Fill,
            AutoSize = false, Margin = Padding.Empty, BackColor = Color.FromArgb(15, 15, 15),
            AccessibleName = device.Name + " volume" };
        volume.ValueChanged += (sender, args) =>
        {
            if (updating || level == null) return;
            try { level.SetVolume(volume.Value); ReadVolume(); }
            catch (COMException) { ReleaseMeter(); }
            catch (UnauthorizedAccessException) { ReleaseMeter(); }
        };
        layout.Controls.Add(volume, 1, 1);
        layout.SetRowSpan(volume, 2);
    }

    internal void Refresh(SpeakerRouting.Endpoint device, bool source, bool isSelected, bool bluetoothBlocked)
    {
        IsBluetooth = MixerWindow.IsBluetooth(device);
        selected.Text = device.Name;
        sourceName.Text = device.Name;
        sourceName.Visible = source || bluetoothBlocked;
        selected.Visible = !source && !bluetoothBlocked;
        SetSelected(!source && !bluetoothBlocked && isSelected);
        string kind = String.IsNullOrEmpty(device.Transport) ? "Audio output" : device.Transport;
        string state = source ? "Windows default source" : bluetoothBlocked ? "The default output uses Lite’s Bluetooth slot" : mirror == null ? "" :
            Mirroring ? "Mirroring" : mirror.Status == "Connecting" ? "Connecting" : "Audio unavailable";
        description.Text = String.IsNullOrEmpty(state) ? kind : kind + "  ·  " + state;
        try
        {
            if (level == null) level = new SpeakerRouting.LevelMeter(Id);
            ReadVolume();
        }
        catch (COMException) { ReleaseMeter(); }
        catch (UnauthorizedAccessException) { ReleaseMeter(); }
        volume.Enabled = level != null;
    }

    internal void SetSelected(bool value)
    {
        updating = true;
        try { selected.Checked = value; }
        finally { updating = false; }
    }

    private void ReadVolume()
    {
        audibleScale = level.AudibleScale();
        if (volume.Capture) return;
        updating = true;
        try { volume.Value = Math.Max(0, Math.Min(100, level.Volume())); }
        finally { updating = false; }
        volumeLabel.Text = "Volume " + volume.Value + "%";
    }

    internal void PollLevel()
    {
        float peak = 0;
        try { if (level != null && audibleScale > 0) peak = level.Peak() * audibleScale; }
        catch (COMException) { ReleaseMeter(); }
        catch (UnauthorizedAccessException) { ReleaseMeter(); }
        bar.ShowPeak(peak);
    }

    internal void StartMirror(string source)
    {
        if (mirror == null) mirror = new SpeakerRouting.Mirror(source, Id);
    }

    internal void StopMirror()
    {
        if (mirror == null) return;
        mirror.Dispose();
        mirror = null;
    }

    private void ReleaseMeter()
    {
        if (level != null) { level.Dispose(); level = null; }
        audibleScale = 0;
        volume.Enabled = false;
    }

    internal void ReleaseAudio() { StopMirror(); ReleaseMeter(); }
}

internal sealed class PeakBar : Control
{
    private const int Segments = 24;
    private static readonly Brush Off = new SolidBrush(Color.FromArgb(37, 37, 37));
    private static readonly Brush Green = new SolidBrush(Color.FromArgb(53, 201, 111));
    private static readonly Brush Yellow = new SolidBrush(Color.FromArgb(242, 192, 52));
    private static readonly Brush Red = new SolidBrush(Color.FromArgb(230, 75, 75));
    private int lit;
    internal bool Vertical { get; set; }

    internal PeakBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    internal void ShowPeak(float amplitude)
    {
        double position = amplitude > 0.001f ? (20 * Math.Log10(amplitude) + 60) / 60 : 0;
        int value = Math.Min(Segments, (int)Math.Ceiling(Segments * position));
        if (value == lit) return;
        lit = value;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int length = Vertical ? Height : Width;
        int breadth = Vertical ? Width : Height;
        if (length < Segments || breadth <= 0) return;
        for (int i = 0; i < Segments; i++)
        {
            int begin = i * length / Segments;
            int end = (i + 1) * length / Segments;
            int segment = Math.Max(1, end - begin - 2);
            Brush paint = i >= lit ? Off : i >= 22 ? Red : i >= 17 ? Yellow : Green;
            if (Vertical) e.Graphics.FillRectangle(paint, 0, Height - begin - segment, breadth, segment);
            else e.Graphics.FillRectangle(paint, begin, 0, segment, breadth);
        }
    }
}

internal sealed class FrequencyPanel : TableLayoutPanel
{
    private readonly PeakBar[] bands = new PeakBar[5];

    internal FrequencyPanel()
    {
        Dock = DockStyle.Fill;
        ColumnCount = bands.Length;
        RowCount = 3;
        Margin = new Padding(0, 7, 0, 0);
        RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        var title = new Label { Text = "Frequency spectrum", Dock = DockStyle.Fill, ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(title, 0, 0);
        SetColumnSpan(title, bands.Length);
        string[] names = { "20–125 Hz", "125–500 Hz", "0.5–2 kHz", "2–6 kHz", "6–20 kHz" };
        for (int i = 0; i < bands.Length; i++)
        {
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            bands[i] = new PeakBar { Vertical = true, Width = 36, Anchor = AnchorStyles.Top | AnchorStyles.Bottom,
                AccessibleName = names[i] + " frequency level" };
            Controls.Add(bands[i], i, 1);
            Controls.Add(new Label { Text = names[i], Dock = DockStyle.Fill, ForeColor = Color.White,
                TextAlign = ContentAlignment.MiddleCenter }, i, 2);
        }
    }

    internal void ShowBands(float[] readings)
    {
        for (int i = 0; i < bands.Length; i++) bands[i].ShowPeak(readings == null ? 0 : readings[i]);
    }
}
