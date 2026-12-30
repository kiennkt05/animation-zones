using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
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
                using (var app = new ZoneApp(signal, startup))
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

    public ZoneApp(EventWaitHandle openLibrary, bool startup)
    {
        this.openLibrary = openLibrary;
        string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Animation Zones");
        libraryFolder = Path.Combine(local, "Animations");
        selectionFile = Path.Combine(local, "AnimationZones.selection");
        placementFile = Path.Combine(local, "display.json");
        placement = DisplayPlacement.Load(placementFile);
        overlay.WorkAreaChanged += band.NotifyPositionChanged;
        overlay.ShellRestarted += band.Release;
        overlay.PlaybackFailed += delegate(string error)
        {
            message = error;
            SaveSelection(AnimationWindow.BuiltIn);
            RefreshLibrary();
            if (library == null || !library.Visible)
                tray.ShowBalloonTip(3500, "Animation Zones", error, ToolTipIcon.Warning);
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
        updates.Tick += delegate
        {
            UpdateZone();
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
            band.Release();
            if (overlay.Visible) overlay.Hide();
        }
        else
        {
            overlay.ShowInZone(slot.Bounds);
            if (!band.Reserve(overlay.Handle, slot))
                positionStatus = "The animation is positioned. Windows could not reserve the lower work area.";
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
            library = new LibraryWindow(Choose, Import, ToggleVisibility, TogglePause, OpenFolder, ConfigureDisplay, ExitThread);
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
        library.RefreshItems(paths, overlay.ActiveFile, positionStatus, message, visible, overlay.Paused);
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
                if (File.Exists(path)) Choose(path);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SaveSelection(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(selectionFile));
            string pending = selectionFile + ".tmp";
            File.WriteAllText(pending, Path.GetFileName(path));
            if (File.Exists(selectionFile)) File.Replace(pending, selectionFile, null);
            else File.Move(pending, selectionFile);
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
            message = "The animation is playing, but its selection could not be saved.";
        }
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
        band.Release();
        overlay.Close();
        tray.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            updates.Dispose();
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
