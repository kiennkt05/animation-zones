using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Windows.Forms;

internal sealed class ZoneSlot
{
    public Screen Display;
    public Rectangle WorkArea;
    public Rectangle Bounds;
}

internal sealed class DisplayTarget
{
    public Screen Screen { get; private set; }
    public string Identity { get; private set; }

    private DisplayTarget(Screen screen)
    {
        Screen = screen;
        var monitor = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
        Identity = EnumDisplayDevices(screen.DeviceName, 0, ref monitor, 1) && !string.IsNullOrEmpty(monitor.Id)
            ? monitor.Id : screen.DeviceName;
    }

    public static DisplayTarget[] Connected()
    {
        return Screen.AllScreens.Select(screen => new DisplayTarget(screen))
            .OrderBy(screen => screen.Screen.DeviceName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public override string ToString()
    {
        const string prefix = @"\\.\DISPLAY";
        string name = Screen.DeviceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? "Display " + Screen.DeviceName.Substring(prefix.Length) : Screen.DeviceName;
        return string.Format("{0} · {1} × {2}{3}", name, Screen.Bounds.Width,
                             Screen.Bounds.Height, Screen.Primary ? " · Primary" : "");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string device, int index, ref DisplayDevice display, int flags);
}

[DataContract]
internal sealed class DisplayPlacement
{
    private static readonly DataContractJsonSerializer Serializer = new DataContractJsonSerializer(typeof(DisplayPlacement));

    [DataMember] public string DisplayIdentity { get; set; }
    [DataMember] public decimal HeightPercent { get; set; }

    public DisplayPlacement()
    {
        HeightPercent = 20.7m;
    }

    public static DisplayPlacement Load(string file)
    {
        try
        {
            using (var stream = File.OpenRead(file))
            {
                var result = (DisplayPlacement)Serializer.ReadObject(stream);
                if (result != null && result.HeightPercent >= 5 && result.HeightPercent <= 40)
                    return result;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (SerializationException) { }
        return new DisplayPlacement();
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string pending = file + ".tmp";
        using (var stream = File.Create(pending))
            Serializer.WriteObject(stream, this);
        if (File.Exists(file)) File.Replace(pending, file, null);
        else File.Move(pending, file);
    }

    public ZoneSlot ReadLowerRow(DesktopBand band, out string status)
    {
        if (string.IsNullOrEmpty(DisplayIdentity))
        {
            status = "Choose a display in Display settings.";
            return null;
        }
        DisplayTarget target = DisplayTarget.Connected()
            .FirstOrDefault(display => string.Equals(display.Identity, DisplayIdentity, StringComparison.OrdinalIgnoreCase));
        if (target == null)
        {
            status = "Waiting for the selected display to reconnect.";
            return null;
        }
        Rectangle work = band.GetWorkAreaBeforeReservation(target.Screen);
        Rectangle bounds = LowerRow(work, HeightPercent);
        status = string.Format("{0}  ·  Lower row {1} × {2}", target, bounds.Width, bounds.Height);
        return new ZoneSlot { Display = target.Screen, WorkArea = work, Bounds = bounds };
    }

    internal static Rectangle LowerRow(Rectangle work, decimal percent)
    {
        int height = (int)Math.Round(work.Height * percent / 100m);
        return new Rectangle(work.Left, work.Bottom - height, work.Width, height);
    }
}

internal sealed class DisplaySettings : Form
{
    private readonly ComboBox displays = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 325 };
    private readonly NumericUpDown height = new NumericUpDown
    {
        DecimalPlaces = 1, Increment = 0.5m, Minimum = 5, Maximum = 40, Width = 100
    };

    public DisplayPlacement Placement
    {
        get
        {
            var display = (DisplayTarget)displays.SelectedItem;
            return new DisplayPlacement { DisplayIdentity = display.Identity, HeightPercent = height.Value };
        }
    }

    public DisplaySettings(DisplayPlacement current)
    {
        Text = "Display settings";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(380, 213);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;

        DisplayTarget[] connected = DisplayTarget.Connected();
        displays.Items.AddRange(connected);
        int selected = Array.FindIndex(connected, item =>
            string.Equals(item.Identity, current.DisplayIdentity, StringComparison.OrdinalIgnoreCase));
        if (selected < 0) selected = Array.FindIndex(connected, item => !item.Screen.Primary);
        if (connected.Length > 0) displays.SelectedIndex = Math.Max(0, selected);
        height.Value = current.HeightPercent;
        displays.AccessibleName = "Display";
        height.AccessibleName = "Lower row height percent";

        var form = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(18, 12, 12, 12),
            FlowDirection = FlowDirection.TopDown, WrapContents = false
        };
        Controls.Add(form);
        form.Controls.Add(new Label { Text = "Display", AutoSize = true });
        form.Controls.Add(displays);
        form.Controls.Add(new Label { Text = "Lower row height (% of work area)", AutoSize = true,
                                     Margin = new Padding(3, 13, 3, 3) });
        form.Controls.Add(height);
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        var save = new Button
        {
            Text = "Apply", Size = new Size(86, 31), DialogResult = DialogResult.OK, Enabled = connected.Length > 0
        };
        var cancel = new Button { Text = "Cancel", Size = new Size(86, 31), DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        form.Controls.Add(buttons);
        AcceptButton = save;
        CancelButton = cancel;
    }
}
