using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed class LibraryWindow : Form
{
    private static readonly Color Surface = Color.FromArgb(18, 25, 40);
    private static readonly Color Card = Color.FromArgb(26, 36, 54);
    private static readonly Color Fore = Color.FromArgb(236, 246, 255);
    private static readonly Color Quiet = Color.FromArgb(167, 189, 211);
    private static readonly Color Accent = Color.FromArgb(112, 230, 185);
    private readonly Label status = new Label();
    private readonly Label notice = new Label();
    private readonly ListBox items = new ListBox();
    private readonly Button add;
    private readonly Button play;
    private readonly Button toggle;
    private readonly Button pause;
    private readonly Action<string> choose;
    private string[] paths = new string[0];
    private string active;

    public LibraryWindow(Action<string> choose, Action<string[]> import, Action toggleVisibility,
                         Action togglePause, Action openFolder, Action configureDisplay, Action exit)
    {
        this.choose = choose;
        Text = "Animation Zones";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(590, 432);
        MinimumSize = new Size(560, 390);
        StartPosition = FormStartPosition.Manual;
        BackColor = Surface;
        ForeColor = Fore;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(23, 17, 23, 16),
            BackColor = Surface
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        Controls.Add(layout);

        var title = new Label
        {
            Dock = DockStyle.Fill, Text = "Animation library", ForeColor = Fore,
            Font = new Font("Segoe UI Semibold", 21), TextAlign = ContentAlignment.MiddleLeft
        };
        layout.Controls.Add(title, 0, 0);
        status.Dock = DockStyle.Fill;
        status.ForeColor = Quiet;
        status.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(status, 0, 1);

        items.AccessibleName = "Available animations";
        items.Dock = DockStyle.Fill;
        items.DrawMode = DrawMode.OwnerDrawFixed;
        items.ItemHeight = 39;
        items.IntegralHeight = false;
        items.BorderStyle = BorderStyle.None;
        items.BackColor = Card;
        items.ForeColor = Fore;
        items.DrawItem += DrawAnimation;
        items.Items.Add("Aurora");
        items.SelectedIndex = 0;
        items.DoubleClick += delegate { PlaySelection(); };
        items.KeyDown += delegate(object sender, KeyEventArgs args)
        {
            if (args.KeyCode == Keys.Enter) { PlaySelection(); args.Handled = true; args.SuppressKeyPress = true; }
        };
        layout.Controls.Add(items, 0, 2);

        var actions = NewActionRow();
        add = NewButton("Add animations…", delegate
        {
            using (var picker = new OpenFileDialog
            {
                Title = "Add animations to Animation Zones",
                Filter = "Animations (*.gif;*.mp4)|*.gif;*.mp4",
                Multiselect = true,
                CheckFileExists = true
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                add.Enabled = false;
                add.Text = "Adding…";
                import(picker.FileNames);
            }
        }, true);
        play = NewButton("Play selected", PlaySelection, false);
        actions.Controls.Add(add);
        actions.Controls.Add(play);
        actions.Controls.Add(NewButton("Open folder", openFolder, false));
        layout.Controls.Add(actions, 0, 3);

        var playback = NewActionRow();
        toggle = NewButton("Release lower row", toggleVisibility, false);
        pause = NewButton("Pause", togglePause, false);
        playback.Controls.Add(toggle);
        playback.Controls.Add(pause);
        playback.Controls.Add(NewButton("Display settings", configureDisplay, false));
        playback.Controls.Add(NewButton("Exit app", exit, false));
        layout.Controls.Add(playback, 0, 4);

        notice.Dock = DockStyle.Fill;
        notice.ForeColor = Quiet;
        notice.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(notice, 0, 5);
    }

    public void PlaceIn(Rectangle area)
    {
        Size adjusted = new Size(Math.Min(Width, Math.Max(1, area.Width - 24)),
                                 Math.Min(Height, Math.Max(1, area.Height - 24)));
        Bounds = new Rectangle(area.Left + (area.Width - adjusted.Width) / 2,
                               area.Top + (area.Height - adjusted.Height) / 2, adjusted.Width, adjusted.Height);
    }

    public void RefreshItems(string[] available, string playing, string position, string message,
                             bool visible, bool paused)
    {
        if (!paths.SequenceEqual(available, StringComparer.OrdinalIgnoreCase))
        {
            string selected = SelectedFile();
            paths = available;
            items.BeginUpdate();
            items.Items.Clear();
            items.Items.Add("Aurora");
            foreach (string file in paths) items.Items.Add(Path.GetFileNameWithoutExtension(file));
            int index = Array.FindIndex(paths, file => string.Equals(file, selected, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                index = Array.FindIndex(paths, file => string.Equals(file, playing, StringComparison.OrdinalIgnoreCase));
            items.SelectedIndex = index + 1;
            items.EndUpdate();
        }
        if (!string.Equals(active, playing, StringComparison.OrdinalIgnoreCase))
        {
            active = playing;
            items.Invalidate();
        }
        status.Text = position;
        toggle.Text = visible ? "Release lower row" : "Reserve lower row";
        pause.Text = paused ? "Resume" : "Pause";
        string nowPlaying = active == AnimationWindow.BuiltIn ? "Aurora" : Path.GetFileNameWithoutExtension(active);
        notice.Text = message ?? (visible ? "Selected animation  ·  " + nowPlaying : "Lower row released");
        notice.ForeColor = message == null ? Quiet : Color.FromArgb(255, 185, 140);
    }

    public void FinishImport()
    {
        add.Enabled = true;
        add.Text = "Add animations…";
    }

    private string SelectedFile()
    {
        int index = items.SelectedIndex - 1;
        return index >= 0 && index < paths.Length ? paths[index] : AnimationWindow.BuiltIn;
    }

    private void PlaySelection()
    {
        choose(SelectedFile());
    }

    private void DrawAnimation(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= items.Items.Count) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        string file = e.Index == 0 ? AnimationWindow.BuiltIn : paths[e.Index - 1];
        string kind = e.Index == 0 ? "BUILT-IN" : Path.GetExtension(file).Substring(1).ToUpperInvariant();
        bool playing = string.Equals(file, active, StringComparison.OrdinalIgnoreCase);
        using (var background = new SolidBrush(selected ? Color.FromArgb(38, 63, 80) : Card))
            e.Graphics.FillRectangle(background, e.Bounds);
        var name = Rectangle.Inflate(e.Bounds, -13, 0);
        name.Width -= 170;
        TextRenderer.DrawText(e.Graphics, items.Items[e.Index].ToString(), Font, name, Fore,
                              TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        var badge = new Rectangle(e.Bounds.Right - 184, e.Bounds.Top, 169, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, playing ? "ACTIVE  ·  " + kind : kind, Font, badge, playing ? Accent : Quiet,
                              TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        e.DrawFocusRectangle();
    }

    private static FlowLayoutPanel NewActionRow()
    {
        return new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
    }

    private static Button NewButton(string text, Action action, bool prominent)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, MinimumSize = new Size(85, 35),
            FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 6, 8, 0), Padding = new Padding(6, 0, 6, 0),
            BackColor = prominent ? Accent : Card, ForeColor = prominent ? Surface : Fore
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += delegate { action(); };
        return button;
    }
}
