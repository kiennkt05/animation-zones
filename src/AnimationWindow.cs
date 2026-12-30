using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using MediaElement = System.Windows.Controls.MediaElement;
using MediaState = System.Windows.Controls.MediaState;

internal sealed class AnimationWindow : Form
{
    internal const string BuiltIn = "";
    private readonly AuroraScene aurora = new AuroraScene();
    private readonly Stopwatch clock = new Stopwatch();
    private readonly Timer animation = new Timer { Interval = 33 };
    private GifLoop gif;
    private ElementHost videoHost;
    private MediaElement video;

    public event Action<string, string> PlaybackFailed;
    public event Action WorkAreaChanged;
    public event Action ShellRestarted;
    public bool Paused { get; private set; }
    public string ActiveFile { get; private set; }

    private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    public AnimationWindow()
    {
        ActiveFile = BuiltIn;
        Text = "Aurora · Animation Zones";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        animation.Tick += delegate { Invalidate(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var styles = base.CreateParams;
            const int ClickThroughLayer = 0x00080000 | 0x00000020 | 0x08000000 | 0x00000080;
            styles.ExStyle |= ClickThroughLayer;
            return styles;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetLayeredWindowAttributes(Handle, 0, 255, 2);
        int square = 1;
        DwmSetWindowAttribute(Handle, 33, ref square, sizeof(int));
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg == DesktopBand.Callback && message.WParam.ToInt32() == 1)
        {
            if (WorkAreaChanged != null) WorkAreaChanged();
        }
        if (message.Msg == TaskbarCreated && ShellRestarted != null)
            ShellRestarted();
    }

    public void ShowInZone(Rectangle bounds)
    {
        if (Bounds != bounds) Bounds = bounds;
        if (!Visible) Show();
        // A monitor DPI transition can change the proposed WinForms bounds.
        if (Bounds != bounds) Bounds = bounds;
        UpdatePlayback();
    }

    public void Play(string file)
    {
        if (string.Equals(file, ActiveFile, StringComparison.OrdinalIgnoreCase)) return;
        GifLoop next = null;
        if (file.Length > 0 && !File.Exists(file))
            throw new IOException("That animation file is no longer available.");
        if (Path.GetExtension(file).Equals(".gif", StringComparison.OrdinalIgnoreCase))
            next = new GifLoop(file);

        ClearMedia();
        gif = next;
        ActiveFile = file;
        clock.Reset();
        if (file.Length > 0 && next == null) OpenVideo(file);
        UpdatePlayback();
        Invalidate();
    }

    public void TogglePause()
    {
        Paused = !Paused;
        UpdatePlayback();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Disposing && !IsDisposed) UpdatePlayback();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        if (gif != null)
        {
            gif.Paint(e.Graphics, ClientSize, clock.ElapsedMilliseconds);
        }
        else if (video == null)
        {
            aurora.Paint(e.Graphics, ClientSize, clock.Elapsed.TotalSeconds);
        }
        else
        {
            e.Graphics.Clear(Color.Black);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            animation.Dispose();
            ClearMedia();
            aurora.Dispose();
        }
        base.Dispose(disposing);
    }

    private void OpenVideo(string file)
    {
        video = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            IsMuted = true,
            ScrubbingEnabled = true,
            Stretch = System.Windows.Media.Stretch.UniformToFill,
            ClipToBounds = true
        };
        MediaElement current = video;
        current.MediaEnded += delegate
        {
            if (video != current) return;
            current.Position = TimeSpan.Zero;
            UpdatePlayback();
        };
        current.MediaOpened += delegate
        {
            if (current.NaturalVideoWidth <= 0)
                ReportVideoError(current, "This MP4 does not contain a playable video track.");
        };
        current.MediaFailed += delegate
        {
            ReportVideoError(current, "Windows could not play this MP4. Try an H.264 MP4 or an animated GIF.");
        };
        videoHost = new ElementHost { Dock = DockStyle.Fill, Child = video, BackColor = Color.Black, TabStop = false };
        Controls.Add(videoHost);
        video.Source = new Uri(file);
    }

    private void ReportVideoError(MediaElement source, string message)
    {
        source.Dispatcher.BeginInvoke(new Action(delegate
        {
            if (IsDisposed || video != source) return;
            string failedFile = ActiveFile;
            Play(BuiltIn);
            if (PlaybackFailed != null) PlaybackFailed(failedFile, message);
        }));
    }

    private void UpdatePlayback()
    {
        bool running = Visible && !Paused;
        if (running) clock.Start();
        else clock.Stop();
        animation.Enabled = running && video == null;
        if (video != null)
        {
            if (running) video.Play();
            else video.Pause();
        }
    }

    private void ClearMedia()
    {
        if (gif != null) gif.Dispose();
        gif = null;
        if (video != null)
        {
            video.Close();
            video = null;
        }
        if (videoHost != null)
        {
            Controls.Remove(videoHost);
            videoHost.Dispose();
            videoHost = null;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr handle, uint key, byte alpha, uint flags);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
}

internal sealed class GifLoop : IDisposable
{
    private readonly MemoryStream stream;
    private readonly Image image;
    private readonly long[] frameEnd;
    private int frame;

    public GifLoop(string file)
    {
        stream = new MemoryStream(File.ReadAllBytes(file), false);
        try
        {
            image = Image.FromStream(stream, false, true);
            if (!ImageFormat.Gif.Equals(image.RawFormat))
                throw new ArgumentException("Choose a valid GIF file.");
            int count = image.GetFrameCount(FrameDimension.Time);
            frameEnd = new long[count];
            byte[] delays = Array.IndexOf(image.PropertyIdList, 0x5100) >= 0
                ? image.GetPropertyItem(0x5100).Value : new byte[0];
            long total = 0;
            for (int i = 0; i < count; i++)
            {
                int delay = delays.Length >= (i + 1) * 4 ? BitConverter.ToInt32(delays, i * 4) : 10;
                total += Math.Max(2, delay) * 10L;
                frameEnd[i] = total;
            }
        }
        catch
        {
            if (image != null) image.Dispose();
            stream.Dispose();
            throw;
        }
    }

    public void Paint(Graphics graphics, Size size, long milliseconds)
    {
        long position = milliseconds % frameEnd[frameEnd.Length - 1];
        int index = Array.BinarySearch(frameEnd, position + 1);
        if (index < 0) index = ~index;
        if (index != frame)
        {
            image.SelectActiveFrame(FrameDimension.Time, index);
            frame = index;
        }
        float scale = Math.Max((float)size.Width / image.Width, (float)size.Height / image.Height);
        float width = image.Width * scale;
        float height = image.Height * scale;
        var target = new RectangleF((size.Width - width) / 2, (size.Height - height) / 2, width, height);
        graphics.Clear(Color.Black);
        graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        graphics.DrawImage(image, target, new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel);
    }

    public void Dispose()
    {
        image.Dispose();
        stream.Dispose();
    }
}
