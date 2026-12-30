using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed class InlineYouTubePlayer : UserControl
{
    private const string AppId = "AnimationZones.Desktop";
    private const string Origin = "https://animationzones.desktop";
    private const string Page = Origin + "/player.html";
    private readonly WebView2 browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
    private readonly Timer watchdog = new Timer { Interval = 500 };
    private readonly Uri address;
    private DateTime deadline = DateTime.UtcNow.AddSeconds(25);
    private bool ready;
    private bool paused;
    private bool failed;

    public event Action<string> PlaybackStatus;
    public event Action<string, bool> PlaybackFailed;
    public bool IsReady { get { return ready; } }

    public InlineYouTubePlayer(string id)
    {
        address = new Uri(Page + "?video=" + Uri.EscapeDataString(id));
        BackColor = Color.Black;
        AutoScaleMode = AutoScaleMode.None;
        Controls.Add(browser);
        watchdog.Tick += delegate
        {
            if (DateTime.UtcNow >= deadline)
                Fail("YouTube did not finish loading. Playing your local animation.", true);
        };
    }

    public static void RegisterAppIdentity()
    {
        SetCurrentProcessExplicitAppUserModelID(AppId);
    }

    public static bool Fits(Size viewport, int dpi)
    {
        int minimum = (int)Math.Ceiling(200 * dpi / 96.0);
        return viewport.Width >= minimum && viewport.Height >= minimum;
    }

    public async void LoadPlayer(string profile)
    {
        watchdog.Start();
        try
        {
            string playerDirectory = Path.Combine(profile, "YouTube Player");
            Directory.CreateDirectory(playerDirectory);
            using (Stream content = typeof(InlineYouTubePlayer).Assembly.GetManifestResourceStream("YouTubePlayer.html"))
            using (var output = File.Create(Path.Combine(playerDirectory, "player.html")))
                content.CopyTo(output);
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(profile, "YouTube Browser"));
            if (IsDisposed || Disposing || failed) return;
            await browser.EnsureCoreWebView2Async(environment);
            if (IsDisposed || Disposing || failed) return;
            CoreWebView2 core = browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs e)
            {
                e.State = CoreWebView2PermissionState.Deny;
            };
            core.SetVirtualHostNameToFolderMapping(address.Host, playerDirectory, CoreWebView2HostResourceAccessKind.Deny);
            core.AddWebResourceRequestedFilter("https://www.youtube.com/embed/*", CoreWebView2WebResourceContext.Document,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += delegate(object sender, CoreWebView2WebResourceRequestedEventArgs e)
            {
                if (e.Request.Uri.StartsWith("https://www.youtube.com/embed/", StringComparison.Ordinal))
                    e.Request.Headers.SetHeader("Referer", Origin + "/");
            };
            core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e)
            {
                if (e.Uri == address.AbsoluteUri) return;
                e.Cancel = true;
                if (e.IsUserInitiated) OpenInBrowser(e.Uri);
            };
            core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e)
            {
                e.Handled = true;
                if (e.IsUserInitiated) OpenInBrowser(e.Uri);
            };
            core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    QueueFailure("YouTube could not connect. Playing your local animation.", true);
            };
            core.ProcessFailed += delegate { QueueFailure("The YouTube player closed. Playing your local animation.", true); };
            core.WebMessageReceived += OnPlayerMessage;
            core.Navigate(address.AbsoluteUri);
        }
        catch (Exception error)
        {
            if (!(error is WebView2RuntimeNotFoundException || error is COMException ||
                  error is InvalidOperationException || error is IOException || error is UnauthorizedAccessException ||
                  error is DllNotFoundException || error is BadImageFormatException)) throw;
            if (!IsDisposed && !Disposing)
                Fail("YouTube playback needs Microsoft Edge WebView2. Playing your local animation.", false);
        }
    }

    private void OnPlayerMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (failed || e.Source != address.AbsoluteUri) return;
        string message;
        try { message = e.TryGetWebMessageAsString(); }
        catch (ArgumentException) { return; }
        BeginInvoke((MethodInvoker)delegate
        {
            if (IsDisposed || Disposing || failed) return;
            switch (message)
            {
                case "ready":
                    ready = true;
                    deadline = DateTime.MaxValue;
                    ReportStatus("Select Play in the YouTube player.");
                    break;
                case "playing":
                    deadline = DateTime.MaxValue;
                    ReportStatus(null);
                    break;
                case "paused":
                    deadline = DateTime.MaxValue;
                    break;
                case "buffering":
                    if (deadline == DateTime.MaxValue) deadline = DateTime.UtcNow.AddSeconds(30);
                    break;
                case "autoplay-blocked":
                    deadline = DateTime.MaxValue;
                    ReportStatus("Select Play in the YouTube player.");
                    break;
                case "offline":
                    Fail("YouTube is offline. Playing your local animation.", true);
                    break;
                default:
                    if (message.StartsWith("error:", StringComparison.Ordinal)) ReportPlayerError(message.Substring(6));
                    break;
            }
        });
    }

    private void ReportPlayerError(string code)
    {
        bool permanent = code == "2" || code == "100" || code == "101" || code == "150" || code == "153";
        string reason = code == "101" || code == "150" ? "This video does not allow embedded playback." :
            code == "100" ? "This YouTube video is unavailable." :
            code == "153" ? "YouTube could not verify the embedded player." : "YouTube could not play this video.";
        Fail(reason + " Playing your local animation.", !permanent);
    }

    public void SetPaused(bool value)
    {
        paused = value;
        if (paused && ready) deadline = DateTime.MaxValue;
        SendPlaybackState();
    }

    private void SendPlaybackState()
    {
        if (ready && browser.CoreWebView2 != null)
            browser.CoreWebView2.PostWebMessageAsString(paused ? "pause" : "play");
    }

    private void ReportStatus(string status)
    {
        if (PlaybackStatus != null) PlaybackStatus(status);
    }

    private void QueueFailure(string message, bool retry)
    {
        if (!IsDisposed && IsHandleCreated)
            BeginInvoke((MethodInvoker)delegate { Fail(message, retry); });
    }

    private void Fail(string message, bool retry)
    {
        if (failed || IsDisposed || Disposing) return;
        failed = true;
        watchdog.Stop();
        if (PlaybackFailed != null) PlaybackFailed(message, retry);
    }

    private static void OpenInBrowser(string url)
    {
        Uri target;
        if (!OnlineVideo.TryParse(url, out target)) return;
        try { Process.Start(new ProcessStartInfo { FileName = target.AbsoluteUri, UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) watchdog.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
}
