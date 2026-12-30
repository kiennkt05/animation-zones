using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool startup = args.Any(arg => string.Equals(arg, "--startup", StringComparison.OrdinalIgnoreCase));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AnimationZones.Standalone.OpenLibrary"))
        using (var instance = new Mutex(false, @"Local\AnimationZones.Standalone.Instance"))
        {
            bool first;
            try { first = instance.WaitOne(0); }
            catch (AbandonedMutexException) { first = true; }
            if (!first)
            {
                if (!startup) signal.Set();
                return;
            }
            try
            {
                InlineYouTubePlayer.RegisterAppIdentity();
                string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Animation Zones");
                using (var app = new ZoneApp(profile, signal, startup))
                    Application.Run(app);
            }
            finally { instance.ReleaseMutex(); }
        }
    }
}

internal sealed class ZoneApp : ApplicationContext
{
    private readonly EventWaitHandle openLibrary;
    private readonly string selectionFile;
    private readonly string libraryFolder;
    private readonly string placementFile;
    private readonly string urlFile;
    private readonly string onlineFolder;
    private readonly string profile;
    private DisplayPlacement placement;
    private readonly DesktopBand band = new DesktopBand();
    private readonly AnimationWindow overlay = new AnimationWindow();
    private readonly Timer updates = new Timer { Interval = 650 };
    private readonly NotifyIcon tray;
    private readonly Icon icon;
    private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    private readonly ToolStripMenuItem visibleItem = new ToolStripMenuItem();
    private readonly ToolStripMenuItem pauseItem = new ToolStripMenuItem();
    private LibraryWindow library;
    private ZoneSlot slot;
    private bool visible = true;
    private string positionStatus;
    private string message;
    private string fallbackFile = AnimationWindow.BuiltIn;
    private Uri onlineUri;
    private string onlineFile;
    private InlineYouTubePlayer youTube;
    private CancellationTokenSource pendingDownload;
    private DateTime retryOnlineAt;
    private bool hadNetwork = true;

    public ZoneApp(string profile, EventWaitHandle openLibrary, bool startup)
    {
        this.profile = profile;
        this.openLibrary = openLibrary;
        libraryFolder = Path.Combine(profile, "Animations");
        selectionFile = Path.Combine(profile, "AnimationZones.selection");
        placementFile = Path.Combine(profile, "display.json");
        urlFile = Path.Combine(profile, "video-url.txt");
        onlineFolder = Path.Combine(profile, "Online");
        placement = DisplayPlacement.Load(placementFile);
        overlay.WorkAreaChanged += band.NotifyPositionChanged;
        overlay.ShellRestarted += band.Release;
        overlay.PlaybackFailed += delegate(string file, string error)
        {
            if (file == onlineFile)
            {
                RestoreLocalPlayback();
                retryOnlineAt = DateTime.MaxValue;
                message = "Windows could not play the online video. Using your local animation.";
            }
            else
            {
                fallbackFile = AnimationWindow.BuiltIn;
                SaveSelection(fallbackFile);
                message = error;
            }
            RefreshLibrary();
            if (library == null || !library.Visible)
                tray.ShowBalloonTip(3500, "Animation Zones", message, ToolTipIcon.Warning);
        };

        icon = new Icon(typeof(Program), "AnimationZones.ico");
        tray = new NotifyIcon
        {
            Icon = icon,
            Text = "Animation Zones",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        trayMenu.Items.Add("Animation library", null, delegate { OpenLibrary(); });
        visibleItem.Click += delegate { ToggleVisibility(); };
        pauseItem.Click += delegate { TogglePause(); };
        trayMenu.Items.Add(visibleItem);
        trayMenu.Items.Add(pauseItem);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Exit and release lower row", null, delegate { ExitThread(); });
        tray.MouseClick += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) OpenLibrary();
        };

        UpdateZone();
        RestoreSelection();
        RestoreVideoUrl();
        updates.Tick += delegate
        {
            UpdateZone();
            UpdateOnlinePlayback();
            if (openLibrary.WaitOne(0)) OpenLibrary();
        };
        updates.Start();
        if (!startup && (slot == null || !File.Exists(selectionFile)))
        {
            // Expose the library on first launch; closing it keeps the tray and row running.
            var firstRun = new Timer { Interval = 350 };
            firstRun.Tick += delegate
            {
                firstRun.Dispose();
                OpenLibrary();
            };
            firstRun.Start();
        }
    }

    private void UpdateZone()
    {
        slot = placement.ReadLowerRow(band, out positionStatus);
        if (slot == null || !visible)
        {
            CloseYouTube();
            band.Release();
            if (overlay.Visible) overlay.Hide();
        }
        else
        {
            overlay.ShowInZone(youTube == null ? slot.Bounds : slot.Display.Bounds);
            if (!band.Reserve(overlay.Handle, slot))
                positionStatus = "The animation is positioned. Windows could not reserve the lower work area.";
            if (youTube != null && !InlineYouTubePlayer.Fits(overlay.ClientSize, overlay.DeviceDpi))
                CloseYouTube();
            DesktopBand.KeepWindowsAbove(slot);
            if (library != null && library.Visible && library.Bounds.Bottom > slot.Bounds.Top)
                library.PlaceIn(UpperArea());
        }
        visibleItem.Text = visible ? "Hide animation and release row" : "Show animation and reserve row";
        pauseItem.Text = overlay.Paused ? "Resume animation" : "Pause animation";
        RefreshLibrary();
    }

    private void OpenLibrary()
    {
        if (library == null || library.IsDisposed)
        {
            library = new LibraryWindow(Choose, Import, ToggleVisibility, TogglePause, OpenFolder,
                SelectVideoUrl, ConfigureDisplay, ExitThread);
            library.Icon = icon;
        }
        if (!library.Visible)
        {
            library.PlaceIn(UpperArea());
            RefreshLibrary();
            library.Show();
        }
        if (library.WindowState == FormWindowState.Minimized) library.WindowState = FormWindowState.Normal;
        library.Activate();
    }

    private void ConfigureDisplay()
    {
        using (var dialog = new DisplaySettings(placement))
        {
            dialog.Icon = icon;
            if (dialog.ShowDialog(library) != DialogResult.OK) return;
            DisplayPlacement next = dialog.Placement;
            try
            {
                next.Save(placementFile);
                message = null;
            }
            catch (IOException) { message = "The display selection could not be saved."; }
            catch (UnauthorizedAccessException) { message = "The display selection could not be saved."; }
            placement = next;
            visible = true;
            UpdateZone();
            library.PlaceIn(UpperArea());
        }
    }

    private Rectangle UpperArea()
    {
        return slot == null ? Screen.PrimaryScreen.WorkingArea :
            Rectangle.FromLTRB(slot.WorkArea.Left, slot.WorkArea.Top, slot.WorkArea.Right, slot.Bounds.Top);
    }

    private void Choose(string path)
    {
        try
        {
            overlay.Play(path);
            DisableVideoUrl();
            fallbackFile = path;
            message = null;
            SaveSelection(path);
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException ||
                  error is ArgumentException || error is ExternalException)) throw;
            message = error.Message;
        }
        RefreshLibrary();
    }

    private void SelectVideoUrl()
    {
        using (var dialog = new VideoUrlDialog(onlineUri))
        {
            dialog.Icon = icon;
            if (dialog.ShowDialog(library) != DialogResult.OK) return;
            CancelDownload();
            RestoreLocalPlayback();
            onlineUri = dialog.VideoUri;
            retryOnlineAt = DateTime.MinValue;
            try { SaveText(urlFile, onlineUri.AbsoluteUri); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            message = null;
            hadNetwork = true;
            UpdateOnlinePlayback();
        }
    }

    private void RestoreVideoUrl()
    {
        try
        {
            Uri remembered;
            if (File.Exists(urlFile) && OnlineVideo.TryParse(File.ReadAllText(urlFile), out remembered))
                onlineUri = remembered;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void DisableVideoUrl()
    {
        if (onlineUri != null)
        {
            onlineUri = null;
            OnlineVideo.Delete(urlFile);
        }
        CancelDownload();
        CloseYouTube();
        ClearOnlineFile();
    }

    private void UpdateOnlinePlayback()
    {
        if (onlineUri == null) return;
        bool connected = NetworkInterface.GetIsNetworkAvailable();
        if (!connected)
        {
            if (hadNetwork)
            {
                CancelDownload();
                RestoreLocalPlayback();
                message = "Offline. Using your local animation.";
                RefreshLibrary();
            }
            hadNetwork = false;
            return;
        }
        if (!hadNetwork) retryOnlineAt = DateTime.MinValue;
        hadNetwork = true;
        if (YouTubeLink.IsYouTube(onlineUri))
        {
            UpdateYouTubePlayback();
            return;
        }
        if (pendingDownload == null && onlineFile == null && DateTime.UtcNow >= retryOnlineAt)
            LoadVideoUrl();
    }

    private void UpdateYouTubePlayback()
    {
        if (youTube != null || DateTime.UtcNow < retryOnlineAt || slot == null || !visible) return;

        string videoId;
        if (!YouTubeLink.TryGetVideoId(onlineUri, out videoId))
        {
            retryOnlineAt = DateTime.MaxValue;
            message = "Choose a link to an individual YouTube video.";
            RefreshLibrary();
            return;
        }

        if (!InlineYouTubePlayer.Fits(slot.Display.Bounds.Size, overlay.DeviceDpi))
        {
            retryOnlineAt = DateTime.UtcNow.AddSeconds(3);
            message = "The display is too small for YouTube. Playing your local animation.";
            RefreshLibrary();
            return;
        }

        var player = new InlineYouTubePlayer(videoId);
        youTube = player;
        player.PlaybackStatus += delegate(string status)
        {
            if (youTube != player) return;
            message = status;
            RefreshLibrary();
        };
        player.PlaybackFailed += delegate(string reason, bool retry)
        {
            if (youTube != player) return;
            RestoreLocalPlayback();
            retryOnlineAt = retry ? DateTime.UtcNow.AddMinutes(1) : DateTime.MaxValue;
            message = reason;
            RefreshLibrary();
        };
        message = "Loading YouTube…";
        overlay.AttachPlayer(player, slot.Display.Bounds);
        RefreshLibrary();
        player.LoadPlayer(profile);
    }

    private void CloseYouTube()
    {
        var player = youTube;
        if (player == null) return;
        youTube = null;
        overlay.DetachPlayer(player, visible && slot != null ? slot.Bounds : (Rectangle?)null);
        player.Dispose();
    }

    private async void LoadVideoUrl()
    {
        var request = new CancellationTokenSource();
        pendingDownload = request;
        string file = null;
        message = "Loading online video. Your local animation keeps playing.";
        RefreshLibrary();
        try
        {
            file = await OnlineVideo.DownloadAsync(onlineUri, onlineFolder, request.Token);
            if (pendingDownload != request) return;
            overlay.Play(file);
            onlineFile = file;
            file = null;
            message = null;
        }
        catch (Exception error)
        {
            if (!(error is HttpRequestException || error is InvalidDataException || error is IOException ||
                error is OperationCanceledException || error is ObjectDisposedException ||
                error is UnauthorizedAccessException || error is ArgumentException || error is ExternalException))
                throw;
            if (pendingDownload != request) return;
            RestoreLocalPlayback();
            retryOnlineAt = error is InvalidDataException ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(1);
            message = error is InvalidDataException
                ? "Use a direct video file URL. Playing your local animation."
                : "Online video unavailable. Playing your local animation.";
        }
        finally
        {
            OnlineVideo.Delete(file);
            if (pendingDownload == request)
            {
                pendingDownload = null;
                RefreshLibrary();
            }
            request.Dispose();
        }
    }

    private void RestoreLocalPlayback()
    {
        CloseYouTube();
        try { overlay.Play(fallbackFile); }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException ||
                  error is ArgumentException || error is ExternalException)) throw;
            fallbackFile = AnimationWindow.BuiltIn;
            overlay.Play(fallbackFile);
            SaveSelection(fallbackFile);
        }
        ClearOnlineFile();
    }

    private void ClearOnlineFile()
    {
        OnlineVideo.Delete(onlineFile);
        onlineFile = null;
    }

    private void CancelDownload()
    {
        var request = pendingDownload;
        pendingDownload = null;
        if (request != null) request.Cancel();
    }

    private async void Import(string[] files)
    {
        try
        {
            string first = await Task.Run(() =>
            {
                Directory.CreateDirectory(libraryFolder);
                string imported = null;
                foreach (string source in files.Where(Supported))
                {
                    string file = Path.GetFileName(source);
                    string destination = Path.Combine(libraryFolder, file);
                    if (!string.Equals(Path.GetFullPath(source), destination, StringComparison.OrdinalIgnoreCase))
                    {
                        int suffix = 2;
                        while (File.Exists(destination))
                        {
                            destination = Path.Combine(libraryFolder, string.Format("{0} ({1}){2}",
                                Path.GetFileNameWithoutExtension(file), suffix++, Path.GetExtension(file)));
                        }
                        string temporary = destination + ".importing";
                        try
                        {
                            File.Copy(source, temporary, true);
                            File.Move(temporary, destination);
                        }
                        finally
                        {
                            if (File.Exists(temporary)) File.Delete(temporary);
                        }
                    }
                    if (imported == null) imported = destination;
                }
                return imported;
            });
            if (first != null) Choose(first);
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
            message = "Could not import the animation. " + error.Message;
            RefreshLibrary();
        }
        finally
        {
            if (library != null && !library.IsDisposed) library.FinishImport();
        }
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(libraryFolder);
            Process.Start(new ProcessStartInfo { FileName = libraryFolder, UseShellExecute = true });
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException ||
                  error is System.ComponentModel.Win32Exception)) throw;
            message = error.Message;
            RefreshLibrary();
        }
    }

    private void ToggleVisibility()
    {
        visible = !visible;
        UpdateZone();
    }

    private void TogglePause()
    {
        overlay.TogglePause();
        if (youTube != null) youTube.SetPaused(overlay.Paused);
        UpdateZone();
    }

    private void RefreshLibrary()
    {
        if (library == null || library.IsDisposed) return;
        string[] paths = new string[0];
        try
        {
            if (Directory.Exists(libraryFolder))
                paths = Directory.EnumerateFiles(libraryFolder).Where(Supported)
                    .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        string name = youTube != null && youTube.IsReady ? "YouTube · Full display" :
            onlineFile != null ? "Online video · " + onlineUri.Host :
            overlay.ActiveFile == AnimationWindow.BuiltIn ? "Aurora" : Path.GetFileNameWithoutExtension(overlay.ActiveFile);
        library.RefreshItems(paths, overlay.ActiveFile, positionStatus, message, name, visible, overlay.Paused);
    }

    private void RestoreSelection()
    {
        try
        {
            if (!File.Exists(selectionFile)) return;
            string name = File.ReadAllText(selectionFile).Trim();
            if (name.Length > 0 && name == Path.GetFileName(name) && Supported(name))
            {
                string path = Path.Combine(libraryFolder, name);
                if (File.Exists(path))
                {
                    fallbackFile = path;
                    RestoreLocalPlayback();
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SaveSelection(string path)
    {
        try
        {
            SaveText(selectionFile, Path.GetFileName(path));
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
            message = "The animation is playing, but its selection could not be saved.";
        }
    }

    private static void SaveText(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string pending = file + ".tmp";
        File.WriteAllText(pending, text);
        if (File.Exists(file)) File.Replace(pending, file, null);
        else File.Move(pending, file);
    }

    private static bool Supported(string path)
    {
        string extension = Path.GetExtension(path);
        return string.Equals(extension, ".gif", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase);
    }

    protected override void ExitThreadCore()
    {
        updates.Stop();
        CancelDownload();
        CloseYouTube();
        band.Release();
        overlay.Close();
        ClearOnlineFile();
        tray.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            updates.Dispose();
            CloseYouTube();
            band.Dispose();
            overlay.Dispose();
            if (library != null) library.Dispose();
            tray.Dispose();
            trayMenu.Dispose();
            icon.Dispose();
        }
        base.Dispose(disposing);
    }

}
