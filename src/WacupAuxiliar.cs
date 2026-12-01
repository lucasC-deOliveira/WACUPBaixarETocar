using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class PlayerWindow : Form
{
    private readonly TextBox link = new TextBox();
    private readonly TextBox destination = new TextBox();
    private readonly Button browse = new InkButton();
    private readonly TextBox log = new TextBox();
    private readonly ComboBox mode = new ComboBox();
    private readonly Button start = new InkButton();
    private readonly Button cancel = new InkButton();
    private readonly Label status = new Label();
    private readonly Button session = new InkButton();
    private readonly Button clearSession = new InkButton();
    private string sessionPath;
    private CancellationTokenSource worker;
    private DownloadQueue activeQueue;
    private readonly Button previous = new InkButton();
    private readonly Button next = new InkButton();
    private readonly Button pause = new InkButton();
    private readonly Button previewPlaylist = new InkButton();
    private readonly ListView playlist = new ListView();
    private readonly Label playlistCount = new Label();
    private Uri listedUrl;
    private string listedSession;
    private DownloadQueue listedQueue;
    private int currentTrack = -1;


    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var window = new PlayerWindow())
        {
            if (args.Length == 1 && args[0] == "--self-test")
            {
                Uri url;
                if (!TryLink("https://youtu.be/-mh0vism1c4", out url) ||
                    TryLink("file:///C:/track.mp3", out url) ||
                    DownloadQueue.Quote("a b") != "\"a b\"" ||
                    window.mode.Items.Count != 4 || window.mode.SelectedIndex != 3 || !Path.IsPathRooted(window.destination.Text) || !window.browse.Enabled)
                    Environment.ExitCode = 1;
                return;
            }
            if (args.Length == 2 && args[0] == "--preview")
            {
                window.Show();
                Application.DoEvents();
                using (var bitmap = new Bitmap(window.ClientSize.Width, window.ClientSize.Height))
                {
                    window.Controls[0].DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                }
                return;
            }
            Application.Run(window);
        }
    }

    private static readonly Color Canvas = ColorTranslator.FromHtml("#141218");
    private static readonly Color Surface = ColorTranslator.FromHtml("#201D27");
    private static readonly Color Field = ColorTranslator.FromHtml("#17141D");
    private static readonly Color Edge = ColorTranslator.FromHtml("#383142");
    private static readonly Color Ink = ColorTranslator.FromHtml("#F4F0FA");
    private static readonly Color Muted = ColorTranslator.FromHtml("#B9AEC7");
    private static readonly Color Violet = ColorTranslator.FromHtml("#C8A4FF");

    private sealed class InkButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var bounds = ClientRectangle;
            var background = Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position)) ? FlatAppearance.MouseOverBackColor : BackColor;
            using (var brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, bounds);
            if (FlatAppearance.BorderSize > 0)
                using (var pen = new Pen(FlatAppearance.BorderColor)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, Enabled ? ForeColor : ColorTranslator.FromHtml("#948AA1"),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -4, -4));
        }
    }

    private sealed class Card : Panel
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var b = new Rectangle(0, 0, Width - 1, Height - 1);
            if (b.Width < 24 || b.Height < 24) return;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var p = new System.Drawing.Drawing2D.GraphicsPath())
            using (var fill = new SolidBrush(Surface))
            using (var edge = new Pen(Edge))
            {
                const int d = 24;
                p.AddArc(0, 0, d, d, 180, 90);
                p.AddArc(b.Width - d, 0, d, d, 270, 90);
                p.AddArc(b.Width - d, b.Height - d, d, d, 0, 90);
                p.AddArc(0, b.Height - d, d, d, 90, 90);
                p.CloseFigure();
                e.Graphics.FillPath(fill, p);
                e.Graphics.DrawPath(edge, p);
            }
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
    }

    private static Label Caption(string text, float size, bool strong, Color color)
    {
        return new Label { Text = text, AutoSize = true, Margin = new Padding(0),
            ForeColor = color, BackColor = Color.Transparent, Font = new Font("Segoe UI", size, strong ? FontStyle.Bold : FontStyle.Regular) };
    }

    private static void StyleButton(Button button, string text, bool primary)
    {
        button.Text = text;
        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = primary ? Violet : Field;
        button.ForeColor = primary ? Canvas : Ink;
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Edge;
        button.FlatAppearance.MouseOverBackColor = primary ? ColorTranslator.FromHtml("#DABFFF") : Edge;
        button.Font = new Font("Segoe UI Semibold", 10);
        button.Cursor = Cursors.Hand;
    }

    private static Panel WrapInput(Control control)
    {
        var frame = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Field, Padding = new Padding(12, 9, 12, 0) };
        frame.Controls.Add(control);
        control.Dock = DockStyle.Top;
        control.BackColor = Field;
        control.ForeColor = Ink;
        return frame;
    }

    private PlayerWindow()
    {
        Text = "WACUP • Baixar e tocar";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Canvas;
        ForeColor = Ink;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1030, 680);
        MinimumSize = new Size(1015, 680);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(26, 22, 26, 22), ColumnCount = 2, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 390));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        Controls.Add(layout);

        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        header.Controls.Add(Caption("WACUP", 9, true, Violet));
        header.Controls.Add(Caption("Baixar e tocar", 25, true, Ink));
        layout.Controls.Add(header, 0, 0);
        layout.SetColumnSpan(header, 2);

        var settings = new Card { Dock = DockStyle.Fill, BackColor = Canvas, Padding = new Padding(20, 17, 20, 15), Margin = new Padding(0, 0, 0, 14) };
        var form = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, ColumnCount = 1, RowCount = 10, Margin = Padding.Empty };
        foreach (int h in new[] { 31, 23, 45, 25, 45, 25, 45, 23, 42, 39 }) form.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        settings.Controls.Add(form);
        layout.Controls.Add(settings, 0, 1);

        form.Controls.Add(Caption("Nova reprodução", 13, true, Ink));
        form.Controls.Add(Caption("Link da faixa ou playlist", 9, true, Muted));
        link.AccessibleName = "Link da faixa ou playlist";
        link.BorderStyle = BorderStyle.None;
        link.TextChanged += delegate {
            Uri uri;
            if (TryLink(link.Text, out uri) && (uri.AbsolutePath == "/playlist" || uri.Query.IndexOf("list=", StringComparison.OrdinalIgnoreCase) >= 0) && mode.SelectedIndex == 0)
                mode.SelectedIndex = 1;
        };
        var linkFrame = WrapInput(link);
        linkFrame.Margin = new Padding(0, 0, 0, 8);
        var linkRow = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8) };
        StyleButton(previewPlaylist, "Ver playlist", false);
        previewPlaylist.Dock = DockStyle.Right;
        previewPlaylist.Width = 112;
        previewPlaylist.Click += delegate { StartWork(true); };
        linkRow.Controls.Add(linkFrame);
        linkRow.Controls.Add(previewPlaylist);
        form.Controls.Add(linkRow);

        form.Controls.Add(Caption("Modo de reprodução", 9, true, Muted));
        mode.Items.AddRange(new object[] { "Uma faixa", "Playlist · baixar tudo", "Playlist · sob demanda", "Sob demanda · apagar depois de tocar" });
        var modeButton = new InkButton { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8), AccessibleName = "Modo de reprodução" };
        StyleButton(modeButton, "", false);
        var menu = new ContextMenuStrip { BackColor = Surface, ForeColor = Ink, ShowImageMargin = false };
        for (int i = 0; i < mode.Items.Count; i++)
        {
            int choice = i;
            var item = menu.Items.Add(mode.Items[i].ToString());
            item.ForeColor = Ink;
            item.Click += delegate { mode.SelectedIndex = choice; };
        }
        mode.SelectedIndexChanged += delegate { modeButton.Text = mode.SelectedItem.ToString() + "   ▾"; };
        mode.EnabledChanged += delegate { modeButton.Enabled = mode.Enabled; };
        modeButton.Click += delegate { menu.Show(modeButton, new Point(0, modeButton.Height)); };
        Disposed += delegate { menu.Dispose(); mode.Dispose(); };
        mode.SelectedIndex = 3;
        form.Controls.Add(modeButton);

        form.Controls.Add(Caption("Pasta de download", 9, true, Muted));
        var folderRow = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8) };
        destination.ReadOnly = true;
        destination.AccessibleName = "Pasta de download";
        destination.BorderStyle = BorderStyle.None;
        destination.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "WACUP Downloads");
        StyleButton(browse, "Escolher pasta…", false);
        browse.Dock = DockStyle.Right;
        browse.Width = 141;
        browse.Margin = new Padding(8, 0, 0, 0);
        browse.Click += delegate {
            using (var dialog = new FolderBrowserDialog { Description = "Escolha onde salvar as músicas", ShowNewFolderButton = true })
            {
                if (Directory.Exists(destination.Text)) dialog.SelectedPath = destination.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK) destination.Text = dialog.SelectedPath;
            }
        };
        folderRow.Controls.Add(WrapInput(destination));
        folderRow.Controls.Add(browse);
        form.Controls.Add(folderRow);

        form.Controls.Add(Caption("Sessão do YouTube (opcional)", 9, true, Muted));
        var sessionRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        StyleButton(session, "Usar sessão do YouTube…", false);
        session.Size = new Size(220, 34);
        session.Margin = new Padding(0, 0, 8, 0);
        StyleButton(clearSession, "Remover", false);
        clearSession.Size = new Size(90, 34);
        clearSession.Margin = Padding.Empty;
        clearSession.Enabled = false;
        session.Click += delegate {
            using (var dialog = new OpenFileDialog { Title = "Selecione os cookies do YouTube", Filter = "Cookies em texto (*.txt)|*.txt", CheckFileExists = true })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    sessionPath = dialog.FileName;
                    session.Text = "Trocar sessão do YouTube…";
                    clearSession.Enabled = true;
                }
            }
        };
        clearSession.Click += delegate {
            sessionPath = null;
            session.Text = "Usar sessão do YouTube…";
            clearSession.Enabled = false;
        };
        sessionRow.Controls.AddRange(new Control[] { session, clearSession });
        form.Controls.Add(sessionRow);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        StyleButton(start, "Baixar e tocar", true);
        start.Size = new Size(148, 35);
        start.Margin = new Padding(0, 0, 8, 0);
        start.Click += delegate { StartWork(); };
        StyleButton(cancel, "Parar fila", false);
        cancel.Size = new Size(99, 35);
        cancel.Margin = Padding.Empty;
        cancel.Enabled = false;
        cancel.Click += delegate { RequestStop(); };
        StyleButton(previous, "Anterior", false);
        StyleButton(next, "Próxima", false);
        previous.Size = new Size(78, 35);
        next.Size = new Size(78, 35);
        previous.Margin = new Padding(12, 0, 8, 0);
        next.Margin = Padding.Empty;
        previous.Enabled = next.Enabled = false;
        previous.Click += delegate { if (activeQueue != null) activeQueue.Navigate(-1); };
        next.Click += delegate { if (activeQueue != null) activeQueue.Navigate(1); };
        StyleButton(pause, "Pausar", false);
        pause.Size = new Size(80, 35);
        pause.Margin = new Padding(8, 0, 0, 0);
        pause.Click += delegate { TogglePause(); };
        actions.Controls.AddRange(new Control[] { start, cancel, previous, next, pause });
        form.Controls.Add(actions);

        var activity = new Card { Dock = DockStyle.Fill, BackColor = Canvas, Padding = new Padding(20, 15, 20, 15), Margin = Padding.Empty };
        var details = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.Transparent, Margin = Padding.Empty };
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var activityHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        activityHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        activityHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        activityHeader.Controls.Add(Caption("Atividade", 12, true, Ink));
        status.AutoSize = true;
        status.Margin = new Padding(8, 3, 0, 0);
        status.ForeColor = Violet;
        status.Text = "Pronto";
        activityHeader.Controls.Add(status);
        details.Controls.Add(activityHeader);
        log.Multiline = true;
        log.ReadOnly = true;
        log.BorderStyle = BorderStyle.None;
        log.ScrollBars = ScrollBars.Vertical;
        log.Dock = DockStyle.Fill;
        log.Margin = Padding.Empty;
        log.AccessibleName = "Progresso e erros";
        log.BackColor = Field;
        log.ForeColor = Muted;
        log.Font = new Font("Consolas", 9);
        details.Controls.Add(log);
        activity.Controls.Add(details);
        layout.Controls.Add(activity, 0, 2);
        AddPlaylistCard(layout);
        AcceptButton = start;
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (worker == null) return;
            e.Cancel = true;
            RequestStop();
        };
    }


    private static bool TryLink(string value, out Uri url)
    {
        return Uri.TryCreate(value.Trim(), UriKind.Absolute, out url) &&
            (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp) &&
            !String.IsNullOrEmpty(url.Host);
    }

    private void AddPlaylistCard(TableLayoutPanel layout)
    {
        var card = new Card { Dock = DockStyle.Fill, BackColor = Canvas, Padding = new Padding(16), Margin = new Padding(14, 0, 0, 0) };
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.Controls.Add(Caption("Playlist", 13, true, Ink));
        playlistCount.Text = "Até 10 faixas";
        playlistCount.ForeColor = Muted;
        playlistCount.AutoSize = true;
        content.Controls.Add(playlistCount);
        playlist.View = View.Details;
        playlist.HeaderStyle = ColumnHeaderStyle.None;
        playlist.BorderStyle = BorderStyle.None;
        playlist.BackColor = Field;
        playlist.ForeColor = Ink;
        playlist.Dock = DockStyle.Fill;
        playlist.FullRowSelect = true;
        playlist.MultiSelect = false;
        playlist.HideSelection = false;
        playlist.AccessibleName = "Faixas da playlist. Clique para tocar.";
        playlist.MouseClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button != MouseButtons.Left) return;
            var item = playlist.GetItemAt(e.X, e.Y);
            if (item != null) PlayPlaylistItem(item.Index);
        };
        playlist.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode != Keys.Enter || playlist.SelectedIndices.Count == 0) return;
            e.Handled = e.SuppressKeyPress = true;
            PlayPlaylistItem(playlist.SelectedIndices[0]);
        };
        playlist.Columns.Add("Número", 40);
        playlist.Columns.Add("Faixa", 260);
        playlist.Resize += delegate { playlist.Columns[1].Width = Math.Max(60, playlist.ClientSize.Width - 43); };
        content.Controls.Add(playlist);
        card.Controls.Add(content);
        layout.Controls.Add(card, 1, 1);
        layout.SetRowSpan(card, 2);
    }

    private void ShowPlaylist(string[] titles)
    {
        playlist.BeginUpdate();
        playlist.Items.Clear();
        for (int i = 0; i < titles.Length; i++)
            playlist.Items.Add(new ListViewItem(new[] { (i + 1).ToString("00"), titles[i] }) { ToolTipText = titles[i] });
        playlist.ShowItemToolTips = true;
        playlist.EndUpdate();
        playlistCount.Text = titles.Length == 1 ? "1 faixa" : titles.Length + " faixas";
        if (currentTrack >= 0 && currentTrack < titles.Length) HighlightTrack(currentTrack);
    }

    private void PlayPlaylistItem(int index)
    {
        if (activeQueue != null)
        {
            if (previous.Enabled || next.Enabled) activeQueue.JumpTo(index);
            return;
        }
        Uri url;
        if (listedQueue == null || !TryLink(link.Text, out url) || !url.Equals(listedUrl) || sessionPath != listedSession) return;
        if (mode.SelectedIndex < 2) mode.SelectedIndex = 2;
        StartWork(false, index);
    }

    private async void TogglePause()
    {
        pause.Enabled = false;
        try
        {
            var queue = activeQueue ?? new DownloadQueue(() => false, _ => {});
            int state = await Task.Run(() => queue.TogglePlaybackPause());
            pause.Text = state == 3 ? "Retomar" : "Pausar";
            if (state == 0) log.AppendText("O WACUP não está tocando nenhuma faixa." + Environment.NewLine);
        }
        catch (Exception error)
        {
            log.AppendText(error.Message + Environment.NewLine);
        }
        finally { pause.Enabled = true; }
    }

    private void HighlightTrack(int index)
    {
        currentTrack = index;
        foreach (ListViewItem item in playlist.Items)
        {
            item.ForeColor = item.Index == index ? Violet : Ink;
            item.Text = item.Index == index ? "▶" : (item.Index + 1).ToString("00");
        }
        if (index >= 0 && index < playlist.Items.Count)
        {
            playlist.EnsureVisible(index);
            playlist.TopItem = playlist.Items[index];
            var ahead = playlist.Items.Count - index - 1;
            playlistCount.Text = ahead == 1 ? "1 próxima faixa" : ahead + " próximas faixas";
        }
    }

    private async void StartWork(bool listOnly = false, int index = -1)
    {
        Uri url;
        if (!TryLink(link.Text, out url))
        {
            status.Text = "Cole um link válido";
            link.Focus();
            return;
        }

        var folder = destination.Text;
        int selection = mode.SelectedIndex;
        string cookies = sessionPath;
        worker = new CancellationTokenSource();
        var token = worker.Token;
        currentTrack = -1;
        log.Clear();
        playlist.Items.Clear();
        playlistCount.Text = "Até 10 faixas";
        status.Text = "Preparando...";
        start.Enabled = link.Enabled = mode.Enabled = browse.Enabled = session.Enabled = clearSession.Enabled = previewPlaylist.Enabled = false;
        cancel.Enabled = true;
        var progress = new Progress<string>(message => {
            log.AppendText(message + Environment.NewLine);
            if (cancel.Enabled && message.StartsWith("Faixa ", StringComparison.Ordinal)) status.Text = message;
        });
        var queue = new DownloadQueue(() => token.IsCancellationRequested, ((IProgress<string>)progress).Report);
        var listed = new Progress<string[]>(ShowPlaylist);
        var playing = new Progress<int>(indexPlaying => {
            pause.Text = "Pausar";
            HighlightTrack(indexPlaying);
        });
        queue.PlaylistLoaded = ((IProgress<string[]>)listed).Report;
        queue.StartIndex = index;
        queue.TrackPlaying = ((IProgress<int>)playing).Report;
        if (!listOnly && listedQueue != null && url.Equals(listedUrl) && cookies == listedSession)
        {
            queue.PreviewSources = listedQueue.PreviewSources;
            queue.PreviewNextPosition = listedQueue.PreviewNextPosition;
            foreach (var pair in listedQueue.Titles) queue.Titles[pair.Key] = pair.Value;
        }
        activeQueue = queue;
        previous.Enabled = next.Enabled = !listOnly && selection >= 2;
        try
        {
            await Task.Run(() => queue.Run(url, folder, selection, cookies, listOnly));
            if (listOnly)
            {
                listedUrl = url;
                listedSession = cookies;
                listedQueue = queue;
            }
            status.Text = listOnly ? "Playlist pronta" : "Concluído";
        }
        catch (OperationCanceledException)
        {
            status.Text = "Fila interrompida";
        }
        catch (Exception error)
        {
            status.Text = "Confira o registro";
            log.AppendText(error.Message + Environment.NewLine);
        }
        finally
        {
            activeQueue = null;
            previous.Enabled = next.Enabled = false;
            worker.Dispose();
            worker = null;
            start.Enabled = link.Enabled = mode.Enabled = browse.Enabled = session.Enabled = previewPlaylist.Enabled = true;
            clearSession.Enabled = sessionPath != null;
            cancel.Enabled = false;
        }
    }

    private void RequestStop()
    {
        if (worker == null || worker.IsCancellationRequested) return;
        previous.Enabled = next.Enabled = false;
        worker.Cancel();
        status.Text = "Parando a fila...";
        cancel.Enabled = false;
    }
}
