using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class OnlineVideo
{
    private static readonly HttpClient Client = new HttpClient(new HttpClientHandler
    {
        UseCookies = false,
        MaxAutomaticRedirections = 8
    }) { Timeout = TimeSpan.FromSeconds(15) };

    public static bool TryParse(string value, out Uri uri)
    {
        return Uri.TryCreate(value.Trim(), UriKind.Absolute, out uri) &&
               (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
               !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo);
    }

    public static async Task<string> DownloadAsync(Uri uri, string folder, CancellationToken cancellation)
    {
        string file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".mp4");
        string partial = file + ".part";
        try
        {
            using (HttpResponseMessage response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead,
                cancellation).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                string kind = response.Content.Headers.ContentType == null ? null :
                    response.Content.Headers.ContentType.MediaType;
                if (kind != null && kind.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Use a direct video file URL.");

                Directory.CreateDirectory(folder);
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                using (var abort = idle.Token.Register(response.Dispose))
                {
                    idle.CancelAfter(TimeSpan.FromSeconds(20));
                    using (Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write,
                        FileShare.None, 65536, true))
                    {
                        var buffer = new byte[65536];
                        int count;
                        while ((count = await source.ReadAsync(buffer, 0, buffer.Length, idle.Token)
                            .ConfigureAwait(false)) != 0)
                        {
                            idle.CancelAfter(TimeSpan.FromSeconds(20));
                            await output.WriteAsync(buffer, 0, count, idle.Token).ConfigureAwait(false);
                        }
                        if (output.Length == 0) throw new InvalidDataException("The URL returned an empty file.");
                    }
                    idle.Token.ThrowIfCancellationRequested();
                }
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(partial, file);
            return file;
        }
        finally
        {
            Delete(partial);
        }
    }

    public static void Delete(string file)
    {
        if (file == null) return;
        try { File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed class VideoUrlDialog : Form
{
    private readonly TextBox address = new TextBox { Width = 420, AccessibleName = "Video URL" };
    public Uri VideoUri { get; private set; }

    public VideoUrlDialog(Uri current)
    {
        Text = "Video URL";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 155);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Padding = new Padding(13, 12, 10, 8)
        };
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "YouTube link or direct video URL", AutoSize = true });
        address.Text = current == null ? "" : current.AbsoluteUri;
        address.SelectAll();
        layout.Controls.Add(address);
        var note = new Label { Text = "A local animation plays while the video loads.", AutoSize = true };
        layout.Controls.Add(note);

        var actions = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        var play = new Button { Text = "Play URL", Size = new Size(100, 30) };
        var cancel = new Button { Text = "Cancel", Size = new Size(86, 30), DialogResult = DialogResult.Cancel };
        play.Click += delegate
        {
            Uri uri;
            if (OnlineVideo.TryParse(address.Text, out uri))
            {
                string videoId;
                if (YouTubeLink.IsYouTube(uri) && !YouTubeLink.TryGetVideoId(uri, out videoId))
                {
                    note.Text = "Choose a link to an individual YouTube video.";
                    address.Focus();
                }
                else
                {
                    VideoUri = uri;
                    DialogResult = DialogResult.OK;
                }
            }
            else
            {
                note.Text = "Enter a full HTTP or HTTPS video file URL.";
                address.Focus();
            }
        };
        actions.Controls.Add(play);
        actions.Controls.Add(cancel);
        layout.Controls.Add(actions);
        AcceptButton = play;
        CancelButton = cancel;
        ActiveControl = address;
    }
}
