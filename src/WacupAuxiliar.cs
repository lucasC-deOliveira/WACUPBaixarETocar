using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class PlayerWindow : Form
{
    private readonly TextBox link = new TextBox();
    private readonly TextBox destination = new TextBox();
    private readonly Button browse = new InkButton();
    private readonly LogBox log = new LogBox();
    private readonly ComboBox mode = new ComboBox();
    private readonly Button start = new InkButton();
    private readonly Button cancel = new InkButton();
    private readonly Label status = new Label();
    private readonly Button session = new InkButton();
    private readonly Button clearSession = new InkButton();
    private AppPreferences preferences = new AppPreferences();
    private readonly bool rememberPreferences;
    private string CurrentCookies { get { return File.Exists(preferences.CookiesPath) ? preferences.CookiesPath : null; } }
    private CancellationTokenSource worker;
    private DownloadQueue activeQueue;
    private readonly Button previous = new InkButton();
    private readonly Button next = new InkButton();
    private readonly Button pause = new InkButton();
    private readonly CheckBox autoEq = new CheckBox();
    private readonly Button modelImport = new InkButton();
    private bool importingModel;
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    private bool exitRequested;
    private readonly Button previewPlaylist = new InkButton();
    private readonly Button themeButton = new InkButton();
    private readonly Button miniPlayerButton = new InkButton();
    private readonly ContextMenuStrip themeMenu = new ContextMenuStrip();
    private ContextMenuStrip modeMenu;
    private MiniPlayerWindow miniPlayer;
    private readonly TrackList playlist = new TrackList();
    private readonly ScrollRail tracksScroll = new ScrollRail(false);
    private readonly ScrollRail titlesScroll = new ScrollRail(true);
    private readonly ScrollRail activityScroll = new ScrollRail(false);
    private int titleWidth;
    private readonly Button historyButton = new InkButton();
    private readonly Label playlistCount = new Label();
    private Uri listedUrl;
    private string listedSession;
    private DownloadQueue listedQueue;
    private int currentTrack = -1;


    private const string InstanceMutex = @"Local\WACUPBaixarETocar.UI";
    private const string ActivateEvent = @"Local\WACUPBaixarETocar.Ativar";

    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if ((args.Length == 1 && args[0] == "--install") ||
            Path.GetFileNameWithoutExtension(Application.ExecutablePath).Equals("InstalarWACUPBaixarETocar", StringComparison.OrdinalIgnoreCase))
        {
            InstallForCurrentUser();
            return;
        }
        using (var window = new PlayerWindow(args.Length == 0))
        {
            if (args.Length == 1 && args[0] == "--self-test")
            {
                Uri url;
                if (!TryLink("https://youtu.be/-mh0vism1c4", out url) ||
                    TryLink("file:///C:/track.mp3", out url) ||
                    DownloadQueue.Quote("a b") != "\"a b\"" ||
                    window.mode.Items.Count != 4 || window.mode.SelectedIndex != 2 || !Path.IsPathRooted(window.destination.Text) || !window.browse.Enabled)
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
            using (var activation = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEvent))
            using (var mutex = new Mutex(false, InstanceMutex))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired)
                {
                    activation.Set();
                    return;
                }

                RegisteredWaitHandle listener = null;
                try
                {
                    window.Shown += delegate {
                        listener = ThreadPool.RegisterWaitForSingleObject(activation, delegate {
                            try { window.BeginInvoke((Action)window.RestoreWindow); }
                            catch (InvalidOperationException) { }
                        }, null, Timeout.Infinite, false);
                    };
                    Application.Run(window);
                }
                finally
                {
                    if (listener != null) listener.Unregister(null);
                    mutex.ReleaseMutex();
                }
            }
        }
    }

    private static void InstallForCurrentUser()
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                      "Programs", "WACUPBaixarETocar");
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, "WACUPBaixarETocar.exe");
            if (!String.Equals(Application.ExecutablePath, target, StringComparison.OrdinalIgnoreCase))
                File.Copy(Application.ExecutablePath, target, true);

            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            var shortcutPath = Path.Combine(programs, "WACUP Baixar e Tocar.lnk");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = folder;
            shortcut.IconLocation = target + ",0";
            shortcut.Save();
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = folder });
        }
        catch (Exception error)
        {
            Environment.ExitCode = 1;
            MessageBox.Show("Não foi possível instalar o auxiliar. Se a versão instalada estiver aberta, use Sair do auxiliar na bandeja e tente novamente.\n\n" +
                error.Message, "WACUP Baixar e Tocar", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static AppTheme activeTheme = AppThemes.Find(AppThemes.DefaultId);
    private static Color Canvas = activeTheme.Canvas;
    private static Color Surface = activeTheme.Surface;
    private static Color Field = activeTheme.Field;
    private static Color Edge = activeTheme.Edge;
    private static Color Ink = activeTheme.Ink;
    private static Color Muted = activeTheme.Muted;
    private static Color Accent = activeTheme.Accent;


    private sealed class ScrollRail : Control
    {
        private readonly bool horizontal;
        private int maximum, page, position, dragOffset = -1;
        internal event Action<int> ScrollTo;

        internal ScrollRail(bool horizontal)
        {
            this.horizontal = horizontal;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Field;
            TabStop = false;
            Cursor = Cursors.Hand;
            if (horizontal) Height = 11; else Width = 11;
        }

        internal void UpdateRange(int value, int max, int visible)
        {
            int current = Math.Max(0, Math.Min(value, max));
            if (current == position && maximum == max && page == visible) return;
            position = current;
            maximum = max;
            page = visible;
            Invalidate();
        }

        private int Extent { get { return (horizontal ? Width : Height) - 4; } }
        private int ThumbLength { get { return Math.Min(Extent, Math.Max(19, (int)((long)Extent * page / Math.Max(1, page + maximum)))); } }
        private int ThumbStart { get { return 2 + (int)((long)(Extent - ThumbLength) * position / Math.Max(1, maximum)); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (maximum <= 0 || Extent < 4) return;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var thumb = horizontal ? new Rectangle(ThumbStart, (Height - 5) / 2, ThumbLength, 5)
                                   : new Rectangle((Width - 5) / 2, ThumbStart, 5, ThumbLength);
            using (var brush = new SolidBrush(Capture || ClientRectangle.Contains(PointToClient(Cursor.Position)) ? Accent : Edge))
            {
                const int diameter = 5;
                using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    if (horizontal)
                    {
                        path.AddArc(thumb.Left, thumb.Top, diameter, diameter, 90, 180);
                        path.AddArc(thumb.Right - diameter, thumb.Top, diameter, diameter, 270, 180);
                    }
                    else
                    {
                        path.AddArc(thumb.Left, thumb.Top, diameter, diameter, 180, 180);
                        path.AddArc(thumb.Left, thumb.Bottom - diameter, diameter, diameter, 0, 180);
                    }
                    path.CloseFigure();
                    e.Graphics.FillPath(brush, path);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || maximum <= 0) return;
            int point = horizontal ? e.X : e.Y;
            dragOffset = point >= ThumbStart && point < ThumbStart + ThumbLength ? point - ThumbStart : ThumbLength / 2;
            Capture = true;
            UpdateFromPointer(point);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && dragOffset >= 0) UpdateFromPointer(horizontal ? e.X : e.Y);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Capture = false;
            dragOffset = -1;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }

        private void UpdateFromPointer(int point)
        {
            if (ScrollTo == null) return;
            int travel = Math.Max(1, Extent - ThumbLength);
            ScrollTo(Math.Max(0, Math.Min(maximum, (int)Math.Round((point - 2 - dragOffset) * (double)maximum / travel))));
        }
    }

    private sealed class TrackList : ListBox
    {
        internal int OffsetX;
        internal int PlayingIndex = -1;
        internal event Action ScrollChanged;

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.Style &= ~0x00200000; // Use the custom rail instead of WS_VSCROLL.
                return parameters;
            }
        }

        internal int VisibleRows { get { return Math.Max(1, ClientSize.Height / Math.Max(1, ItemHeight)); } }
        internal void ScrollTo(int index)
        {
            if (Items.Count == 0) return;
            TopIndex = Math.Max(0, Math.Min(index, Math.Max(0, Items.Count - VisibleRows)));
            if (ScrollChanged != null) ScrollChanged();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Items.Count > 0) ScrollTo(TopIndex - Math.Sign(e.Delta) * 3);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            bool active = e.Index == PlayingIndex;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(active || selected ? Surface : Field)) e.Graphics.FillRectangle(bg, e.Bounds);
            var marker = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, 28, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, active ? "▶" : (e.Index + 1).ToString("00"), Font, marker, active ? Accent : Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            var area = new Rectangle(e.Bounds.X + 38, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 42), e.Bounds.Height);
            var graphicsState = e.Graphics.Save();
            try
            {
                e.Graphics.SetClip(area);
                var title = Convert.ToString(Items[e.Index]);
                int y = e.Bounds.Y + Math.Max(0, (e.Bounds.Height - Font.Height) / 2);
                TextRenderer.DrawText(e.Graphics, title, Font, new Point(area.X - OffsetX, y), active ? Accent : Ink,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping);
            }
            finally { e.Graphics.Restore(graphicsState); }
            if (selected && Focused) e.DrawFocusRectangle();
        }
    }

    private sealed class MiniPlayerWindow : Form
    {
        private readonly PlayerWindow owner;
        private readonly Label trackTitle = new Label();
        private readonly Button playPause = new InkButton();
        private readonly System.Windows.Forms.Timer stateTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        private readonly ToolTip tips = new ToolTip();
        private Point dragStart;
        private Point windowStart;
        private bool dragging;
        private bool closingForExit;
        private bool checkingState;

        internal MiniPlayerWindow(PlayerWindow owner)
        {
            this.owner = owner;
            Text = "WACUP Mini Player";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Canvas;
            ForeColor = Ink;
            Font = new Font("Segoe UI", 9);
            ClientSize = new Size(358, 126);

            var card = new Card { Dock = DockStyle.Fill, BackColor = Canvas, Padding = new Padding(13, 8, 13, 9), Margin = Padding.Empty };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.Controls.Add(layout);
            Controls.Add(card);

            var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty };
            var title = Caption("WACUP  ·  PLAYER", 9, true, Accent);
            title.Location = new Point(0, 3);
            var close = new InkButton { Text = "×", Size = new Size(24, 22), Dock = DockStyle.Right, Margin = Padding.Empty, AccessibleName = "Ocultar mini player" };
            StyleButton(close, "×", false);
            close.Font = new Font("Segoe UI Symbol", 11);
            close.Click += delegate { Hide(); };
            header.Controls.Add(title);
            header.Controls.Add(close);
            header.MouseDown += BeginDrag;
            header.MouseMove += DragWindow;
            header.MouseUp += EndDrag;
            title.MouseDown += BeginDrag;
            title.MouseMove += DragWindow;
            title.MouseUp += EndDrag;
            layout.Controls.Add(header, 0, 0);

            trackTitle.Dock = DockStyle.Fill;
            trackTitle.AutoEllipsis = true;
            trackTitle.TextAlign = ContentAlignment.MiddleLeft;
            trackTitle.ForeColor = Muted;
            trackTitle.Text = "Controles rápidos";
            layout.Controls.Add(trackTitle, 0, 1);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Color.Transparent };
            var previous = CreateControlButton("⏮", "Faixa anterior", 56);
            var replay = CreateControlButton("↺", "Reiniciar faixa", 56);
            playPause.AccessibleName = "Reproduzir ou pausar";
            StyleButton(playPause, "▶", false);
            playPause.Font = new Font("Segoe UI Symbol", 16);
            playPause.Size = new Size(68, 38);
            playPause.Margin = new Padding(5, 1, 5, 1);
            var next = CreateControlButton("⏭", "Próxima faixa", 56);
            previous.Click += delegate { owner.NavigateFromMini(-1); };
            replay.Click += delegate { owner.RestartFromMini(); };
            playPause.Click += delegate { owner.TogglePause(); };
            next.Click += delegate { owner.NavigateFromMini(1); };
            actions.Controls.AddRange(new Control[] { previous, replay, playPause, next });
            layout.Controls.Add(actions, 0, 2);

            tips.SetToolTip(previous, "Faixa anterior");
            tips.SetToolTip(replay, "Recomeçar a faixa atual");
            tips.SetToolTip(playPause, "Reproduzir ou pausar");
            tips.SetToolTip(next, "Próxima faixa");

            HandleCreated += delegate { ApplyWindowCorners(this); };
            VisibleChanged += delegate {
                stateTimer.Enabled = Visible;
                owner.MiniPlayerVisibilityChanged(Visible);
                if (Visible) RefreshStateSoon();
            };
            stateTimer.Tick += async delegate {
                if (checkingState || !Visible) return;
                checkingState = true;
                try { await owner.RefreshMiniState(this); }
                finally { checkingState = false; }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (!closingForExit && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
            Disposed += delegate { stateTimer.Dispose(); tips.Dispose(); };
        }

        private Button CreateControlButton(string glyph, string accessibleName, int width)
        {
            var button = new InkButton { AccessibleName = accessibleName, Size = new Size(width, 38), Margin = new Padding(5, 1, 5, 1) };
            StyleButton(button, glyph, false);
            button.Font = new Font("Segoe UI Symbol", 15);
            return button;
        }

        internal void ShowNearCorner()
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Right - Width - 20, area.Bottom - Height - 20);
            Show();
            TopMost = true;
            BringToFront();
        }

        internal void SetTrackTitle(string title)
        {
            trackTitle.Text = String.IsNullOrWhiteSpace(title) ? "Controles rápidos" : title;
        }

        internal void SetPlaybackState(int state)
        {
            playPause.Text = state == 1 ? "Ⅱ" : "▶";
            playPause.AccessibleName = state == 1 ? "Pausar reprodução" : state == 3 ? "Retomar reprodução" : "Reproduzir";
        }

        internal void CloseForExit()
        {
            closingForExit = true;
            stateTimer.Stop();
            Close();
        }

        private void BeginDrag(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            dragStart = Cursor.Position;
            windowStart = Location;
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            var cursor = Cursor.Position;
            Location = new Point(windowStart.X + cursor.X - dragStart.X, windowStart.Y + cursor.Y - dragStart.Y);
        }

        private void EndDrag(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) dragging = false;
        }

        private async void RefreshStateSoon()
        {
            await owner.RefreshMiniState(this);
        }
    }

    private sealed class LogBox : TextBox
    {
        internal int FirstLine { get { return IsHandleCreated ? (int)SendMessage(Handle, 0x00CE, IntPtr.Zero, IntPtr.Zero) : 0; } }
        internal int VisibleRows { get { return Math.Max(1, ClientSize.Height / Math.Max(1, Font.Height)); } }
        internal int MaxLine { get { return IsHandleCreated ? Math.Max(0, GetLineFromCharIndex(TextLength) + 1 - VisibleRows) : 0; } }
        internal void ScrollTo(int line)
        {
            int offset = Math.Max(0, Math.Min(line, MaxLine)) - FirstLine;
            if (offset != 0) SendMessage(Handle, 0x00B6, IntPtr.Zero, (IntPtr)offset);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollTo(FirstLine - Math.Sign(e.Delta) * 3);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static void ApplyWindowCorners(Form window)
    {
        int round = 2;
        DwmSetWindowAttribute(window.Handle, 33, ref round, sizeof(int));
        int dark = activeTheme.Dark ? 1 : 0;
        DwmSetWindowAttribute(window.Handle, 20, ref dark, sizeof(int));
    }

    private sealed class InkButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var bounds = ClientRectangle;
            int radius = Math.Max(4, (int)Math.Round(6 * DeviceDpi / 96.0));
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var background = Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position)) ? FlatAppearance.MouseOverBackColor : BackColor;
            using (var path = RoundedRectangle(bounds, radius))
            using (var brush = new SolidBrush(background)) e.Graphics.FillPath(brush, path);
            if (FlatAppearance.BorderSize > 0)
            {
                var border = RectangleF.Inflate(bounds, -0.5f, -0.5f);
                using (var path = RoundedRectangle(Rectangle.Round(border), Math.Max(3, radius - 1)))
                using (var pen = new Pen(FlatAppearance.BorderColor)) e.Graphics.DrawPath(pen, path);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, Enabled ? ForeColor : Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -4, -4));
        }

        private static System.Drawing.Drawing2D.GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int diameter = Math.Max(2, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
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
        button.Tag = primary ? "primary" : "secondary";
        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = primary ? Accent : Field;
        button.ForeColor = primary ? activeTheme.AccentInk : Ink;
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Edge;
        button.FlatAppearance.MouseOverBackColor = primary ? Lighten(Accent, 0.16) : Edge;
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

    private static Color Lighten(Color color, double amount)
    {
        return Color.FromArgb(
            (int)Math.Min(255, color.R + (255 - color.R) * amount),
            (int)Math.Min(255, color.G + (255 - color.G) * amount),
            (int)Math.Min(255, color.B + (255 - color.B) * amount));
    }

    private PlayerWindow(bool rememberPreferences)
    {
        this.rememberPreferences = rememberPreferences;
        Text = "WACUP • Baixar e tocar";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Canvas;
        ForeColor = Ink;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1110, 720);
        MinimumSize = new Size(1015, 720);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(26, 22, 26, 22), ColumnCount = 2, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 430));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        Controls.Add(layout);

        var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Canvas };
        var headerTitle = new FlowLayoutPanel { Dock = DockStyle.Left, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty, AutoSize = true, BackColor = Color.Transparent };
        headerTitle.Controls.Add(Caption("WACUP", 9, true, Accent));
        headerTitle.Controls.Add(Caption("Baixar e tocar", 25, true, Ink));
        var headerActions = new TableLayoutPanel { Dock = DockStyle.Right, Width = 332, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        headerActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136));
        headerActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 196));
        StyleButton(miniPlayerButton, "Mini player", false);
        miniPlayerButton.Size = new Size(126, 38);
        miniPlayerButton.Anchor = AnchorStyles.None;
        miniPlayerButton.Click += delegate { ToggleMiniPlayer(); };
        StyleButton(themeButton, "Tema · " + activeTheme.Name + "  ▾", false);
        themeButton.Size = new Size(188, 38);
        themeButton.Anchor = AnchorStyles.None;
        BuildThemeMenu();
        themeButton.Click += delegate { themeMenu.Show(themeButton, new Point(0, themeButton.Height)); };
        header.Controls.Add(headerTitle);
        headerActions.Controls.Add(miniPlayerButton, 0, 0);
        headerActions.Controls.Add(themeButton, 1, 0);
        header.Controls.Add(headerActions);
        layout.Controls.Add(header, 0, 0);
        layout.SetColumnSpan(header, 2);

        var settings = new Card { Dock = DockStyle.Fill, BackColor = Canvas, Padding = new Padding(20, 17, 20, 15), Margin = new Padding(0, 0, 0, 14) };
        var form = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, ColumnCount = 1, RowCount = 11, Margin = Padding.Empty };
        foreach (int h in new[] { 31, 23, 45, 25, 45, 25, 45, 23, 42, 40, 39 }) form.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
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
        modeMenu = new ContextMenuStrip { BackColor = Surface, ForeColor = Ink, ShowImageMargin = false };
        for (int i = 0; i < mode.Items.Count; i++)
        {
            int choice = i;
            var item = modeMenu.Items.Add(mode.Items[i].ToString());
            item.ForeColor = Ink;
            item.Click += delegate {
                mode.SelectedIndex = choice;
                preferences.PlaybackMode = choice;
                SavePreferences();
            };
        }
        mode.SelectedIndexChanged += delegate { modeButton.Text = mode.SelectedItem.ToString() + "   ▾"; };
        mode.EnabledChanged += delegate { modeButton.Enabled = mode.Enabled; };
        modeButton.Click += delegate { modeMenu.Show(modeButton, new Point(0, modeButton.Height)); };
        Disposed += delegate { modeMenu.Dispose(); themeMenu.Dispose(); mode.Dispose(); };
        mode.SelectedIndex = 2;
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
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    destination.Text = dialog.SelectedPath;
                    preferences.DownloadFolder = destination.Text;
                    SavePreferences();
                }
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
                    preferences.CookiesPath = dialog.FileName;
                    RefreshCookieSelection();
                    SavePreferences();
                }
            }
        };
        clearSession.Click += delegate {
            preferences.CookiesPath = null;
            RefreshCookieSelection();
            SavePreferences();
        };
        sessionRow.Controls.AddRange(new Control[] { session, clearSession });
        form.Controls.Add(sessionRow);

        var eqRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        autoEq.Text = "EQ automático";
        autoEq.ForeColor = Ink;
        autoEq.AutoSize = true;
        autoEq.Margin = new Padding(0, 7, 12, 0);
        StyleButton(modelImport, AutoEqualizer.Bundled ? "Modelo v1 incluído" : AutoEqualizer.Installed ? "Modelo local v1" : "Importar modelo…", false);
        modelImport.Size = new Size(156, 34);
        modelImport.Margin = Padding.Empty;
        modelImport.Enabled = !AutoEqualizer.Bundled;
        modelImport.Click += delegate { ImportEqualizerModel(); };
        var editPresets = new InkButton { Size = new Size(126, 34), Margin = new Padding(8, 0, 0, 0) };
        StyleButton(editPresets, "Editar presets…", false);
        editPresets.Click += delegate {
            try
            {
                var editor = Path.Combine(Environment.SystemDirectory, "notepad.exe");
                Process.Start(new ProcessStartInfo(editor, DownloadQueue.Quote(AutoEqualizer.GetPresetFile())) { UseShellExecute = true });
            }
            catch (Exception error)
            {
                log.AppendText("Não foi possível abrir a configuração do EQ: " + error.Message + Environment.NewLine);
            }
        };
        eqRow.Controls.AddRange(new Control[] { autoEq, modelImport, editPresets });
        form.Controls.Add(eqRow);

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
        status.ForeColor = Accent;
        status.Text = "Pronto";
        activityHeader.Controls.Add(status);
        details.Controls.Add(activityHeader);
        log.Multiline = true;
        log.ReadOnly = true;
        log.BorderStyle = BorderStyle.None;
        log.ScrollBars = ScrollBars.None;
        log.Dock = DockStyle.Fill;
        log.Margin = Padding.Empty;
        log.AccessibleName = "Progresso e erros";
        log.BackColor = Field;
        log.ForeColor = Muted;
        log.Font = new Font("Consolas", 9);
        activityScroll.Dock = DockStyle.Right;
        activityScroll.ScrollTo += line => {
            log.ScrollTo(line);
            UpdateActivityOverflow();
        };
        log.TextChanged += delegate { UpdateActivityOverflow(); };
        log.Resize += delegate { UpdateActivityOverflow(); };
        var logViewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Field };
        logViewport.Controls.Add(log);
        logViewport.Controls.Add(activityScroll);
        details.Controls.Add(logViewport);
        activity.Controls.Add(details);
        layout.Controls.Add(activity, 0, 2);
        AddPlaylistCard(layout);
        AcceptButton = start;
        ConfigureTray();
        if (rememberPreferences) RestorePreferences();
        autoEq.CheckedChanged += delegate {
            preferences.AutomaticEq = autoEq.Checked;
            SavePreferences();
        };
        HandleCreated += delegate { ApplyWindowCorners(this); };
        var overflow = new System.Windows.Forms.Timer { Interval = 120 };
        overflow.Tick += delegate {
            UpdatePlaylistOverflow();
            UpdateActivityOverflow();
        };
        VisibleChanged += delegate { overflow.Enabled = Visible; };
        Disposed += delegate { overflow.Dispose(); };
    }


    private void RestorePreferences()
    {
        try
        {
            preferences = AppPreferences.Load(AppPreferences.FilePath);
            ApplyTheme(preferences.ThemeId, false);
            if (preferences.PlaybackMode.HasValue && preferences.PlaybackMode.Value >= 0 &&
                preferences.PlaybackMode.Value < mode.Items.Count) mode.SelectedIndex = preferences.PlaybackMode.Value;
            if (!String.IsNullOrWhiteSpace(preferences.DownloadFolder) && Path.IsPathRooted(preferences.DownloadFolder))
                destination.Text = preferences.DownloadFolder;
            autoEq.Checked = preferences.AutomaticEq;
            RefreshCookieSelection();
            RefreshModelSelection();
        }
        catch (Exception error)
        {
            log.AppendText("Não foi possível recuperar as configurações: " + error.Message + Environment.NewLine);
        }
    }

    private void BuildThemeMenu()
    {
        themeMenu.ShowImageMargin = false;
        themeMenu.Items.Add(new ToolStripMenuItem("Escuros") { Enabled = false });
        foreach (var palette in AppThemes.All.Where(item => item.Dark)) AddThemeMenuItem(palette);
        themeMenu.Items.Add(new ToolStripSeparator());
        themeMenu.Items.Add(new ToolStripMenuItem("Claros") { Enabled = false });
        foreach (var palette in AppThemes.All.Where(item => !item.Dark)) AddThemeMenuItem(palette);
        ApplyMenuTheme(themeMenu);
        RefreshThemeMenu();
    }

    private void AddThemeMenuItem(AppTheme palette)
    {
        var item = new ToolStripMenuItem(palette.Name) { Tag = palette.Id, CheckOnClick = false };
        item.Click += delegate { ApplyTheme(palette.Id, true); };
        themeMenu.Items.Add(item);
    }

    private void ApplyTheme(string id, bool save)
    {
        var selected = AppThemes.Find(id);
        var previous = activeTheme;
        if (!String.Equals(previous.Id, selected.Id, StringComparison.Ordinal))
            RecolorTree(this, previous, selected);
        if (miniPlayer != null && !miniPlayer.IsDisposed && !String.Equals(previous.Id, selected.Id, StringComparison.Ordinal))
            RecolorTree(miniPlayer, previous, selected);

        activeTheme = selected;
        Canvas = selected.Canvas;
        Surface = selected.Surface;
        Field = selected.Field;
        Edge = selected.Edge;
        Ink = selected.Ink;
        Muted = selected.Muted;
        Accent = selected.Accent;

        if (IsHandleCreated) ApplyWindowCorners(this);
        themeButton.Text = "Tema · " + selected.Name + "  ▾";
        ApplyMenuTheme(themeMenu);
        ApplyMenuTheme(modeMenu);
        ApplyMenuTheme(trayMenu);
        RefreshThemeMenu();
        if (miniPlayer != null && miniPlayer.IsHandleCreated) ApplyWindowCorners(miniPlayer);

        if (save)
        {
            preferences.ThemeId = selected.Id;
            SavePreferences();
        }
    }

    private static void RecolorTree(Control control, AppTheme previous, AppTheme selected)
    {
        if (control.BackColor == previous.Canvas) control.BackColor = selected.Canvas;
        else if (control.BackColor == previous.Surface) control.BackColor = selected.Surface;
        else if (control.BackColor == previous.Field) control.BackColor = selected.Field;

        if (control.ForeColor == previous.Ink) control.ForeColor = selected.Ink;
        else if (control.ForeColor == previous.Muted) control.ForeColor = selected.Muted;
        else if (control.ForeColor == previous.Accent) control.ForeColor = selected.Accent;

        var button = control as Button;
        if (button != null)
        {
            bool primary = String.Equals(button.Tag as string, "primary", StringComparison.Ordinal);
            button.BackColor = primary ? selected.Accent : selected.Field;
            button.ForeColor = primary ? selected.AccentInk : selected.Ink;
            button.FlatAppearance.BorderColor = selected.Edge;
            button.FlatAppearance.MouseOverBackColor = primary ? Lighten(selected.Accent, 0.16) : selected.Edge;
        }

        var card = control as Card;
        if (card != null) card.Invalidate();
        if (control is ScrollRail || control is TrackList) control.Invalidate();
        foreach (Control child in control.Controls) RecolorTree(child, previous, selected);
        control.Invalidate();
    }

    private static void ApplyMenuTheme(ToolStrip menu)
    {
        if (menu == null) return;
        menu.BackColor = Surface;
        menu.ForeColor = Ink;
        foreach (ToolStripItem item in menu.Items)
        {
            item.BackColor = Surface;
            item.ForeColor = item.Enabled ? Ink : Muted;
        }
    }

    private void RefreshThemeMenu()
    {
        foreach (ToolStripItem entry in themeMenu.Items)
        {
            var item = entry as ToolStripMenuItem;
            if (item == null) continue;
            var id = item.Tag as string;
            if (id != null) item.Checked = String.Equals(id, activeTheme.Id, StringComparison.Ordinal);
        }
    }

    private void RefreshCookieSelection()
    {
        bool remembered = !String.IsNullOrWhiteSpace(preferences.CookiesPath);
        session.Text = !remembered ? "Usar sessão do YouTube…" :
            CurrentCookies != null ? "Trocar sessão do YouTube…" : "Sessão não encontrada…";
        clearSession.Enabled = worker == null && remembered;
    }

    private void RefreshModelSelection()
    {
        modelImport.Text = AutoEqualizer.Bundled ? "Modelo v1 incluído" :
            AutoEqualizer.Installed || AutoEqualizer.HasModelFiles(preferences.ModelPath) ? "Modelo local v1" : "Importar modelo…";
        modelImport.Enabled = !AutoEqualizer.Bundled && !importingModel && worker == null;
    }

    private void SavePreferences()
    {
        if (!rememberPreferences) return;
        try { preferences.Save(AppPreferences.FilePath); }
        catch (Exception error)
        {
            log.AppendText("Não foi possível salvar as configurações: " + error.Message + Environment.NewLine);
        }
    }

    private void ConfigureTray()
    {
        try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application; }
        catch { tray.Icon = SystemIcons.Application; }
        tray.Text = "WACUP Baixar e Tocar";
        tray.ContextMenuStrip = trayMenu;
        trayMenu.Items.Add("Abrir auxiliar", null, delegate { RestoreWindow(); });
        var trayPause = trayMenu.Items.Add("Pausar", null, delegate { if (pause.Enabled) TogglePause(); });
        pause.TextChanged += delegate { trayPause.Text = pause.Text; };
        var trayMini = trayMenu.Items.Add("Abrir mini player", null, delegate { ToggleMiniPlayer(); });
        miniPlayerButton.TextChanged += delegate { trayMini.Text = miniPlayer != null && miniPlayer.Visible ? "Ocultar mini player" : "Abrir mini player"; };
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Sair do auxiliar", null, delegate {
            exitRequested = true;
            Close();
        });
        tray.DoubleClick += delegate { RestoreWindow(); };
        Shown += delegate { tray.Visible = true; };
        Resize += delegate { if (WindowState == FormWindowState.Minimized) Hide(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing)
            {
                if (worker != null) worker.Cancel();
                return;
            }
            if (!exitRequested && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (worker != null)
            {
                e.Cancel = true;
                RequestStop();
            }
        };
        Disposed += delegate {
            var widget = miniPlayer;
            miniPlayer = null;
            if (widget != null)
            {
                widget.CloseForExit();
                widget.Dispose();
            }
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
        };
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ToggleMiniPlayer()
    {
        if (miniPlayer == null || miniPlayer.IsDisposed)
        {
            miniPlayer = new MiniPlayerWindow(this);
            miniPlayer.FormClosed += delegate { miniPlayer = null; miniPlayerButton.Text = "Mini player"; };
            miniPlayer.SetTrackTitle(CurrentTrackTitle());
        }
        if (miniPlayer.Visible)
        {
            miniPlayer.Hide();
            miniPlayerButton.Text = "Mini player";
        }
        else
        {
            miniPlayer.SetTrackTitle(CurrentTrackTitle());
            miniPlayer.ShowNearCorner();
            miniPlayerButton.Text = "Ocultar mini player";
        }
    }

    private void MiniPlayerVisibilityChanged(bool visible)
    {
        miniPlayerButton.Text = visible ? "Ocultar mini player" : "Mini player";
    }

    private string CurrentTrackTitle()
    {
        return currentTrack >= 0 && currentTrack < playlist.Items.Count
            ? Convert.ToString(playlist.Items[currentTrack]) : "Controles rápidos";
    }

    private async void NavigateFromMini(int direction)
    {
        try
        {
            if (activeQueue != null && previous.Enabled && next.Enabled)
            {
                activeQueue.Navigate(direction);
                return;
            }
            var player = new DownloadQueue(() => false, _ => {});
            if (!await Task.Run(() => player.NavigatePlayer(direction)))
                log.AppendText("O WACUP não está aberto." + Environment.NewLine);
        }
        catch (Exception error) { log.AppendText(error.Message + Environment.NewLine); }
    }

    private async void RestartFromMini()
    {
        try
        {
            var player = activeQueue ?? new DownloadQueue(() => false, _ => {});
            int state = await Task.Run(() => player.RestartCurrentTrack());
            if (state == 0) log.AppendText("O WACUP não está tocando nenhuma faixa para reiniciar." + Environment.NewLine);
            if (miniPlayer != null && !miniPlayer.IsDisposed) miniPlayer.SetPlaybackState(state);
        }
        catch (Exception error) { log.AppendText(error.Message + Environment.NewLine); }
    }

    private async Task RefreshMiniState(MiniPlayerWindow target)
    {
        try
        {
            var player = activeQueue ?? new DownloadQueue(() => false, _ => {});
            int state = await Task.Run(() => player.GetPlaybackState());
            if (miniPlayer == target && !target.IsDisposed) target.SetPlaybackState(state);
        }
        catch (InvalidOperationException) { }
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
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var titleRow = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var title = Caption("Playlist", 13, true, Ink);
        title.Location = new Point(0, 4);
        StyleButton(historyButton, "Histórico…", false);
        historyButton.Dock = DockStyle.Right;
        historyButton.Width = 103;
        historyButton.Click += delegate { ShowHistory(); };
        titleRow.Controls.Add(title);
        titleRow.Controls.Add(historyButton);
        content.Controls.Add(titleRow);
        playlistCount.Text = "Até 10 faixas";
        playlistCount.ForeColor = Muted;
        playlistCount.AutoSize = true;
        content.Controls.Add(playlistCount);
        playlist.BorderStyle = BorderStyle.None;
        playlist.BackColor = Field;
        playlist.ForeColor = Ink;
        playlist.Dock = DockStyle.Fill;
        playlist.IntegralHeight = false;
        playlist.DrawMode = DrawMode.OwnerDrawFixed;
        playlist.ItemHeight = 28;
        playlist.AccessibleName = "Faixas da playlist. Clique para tocar.";
        playlist.MouseClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button != MouseButtons.Left) return;
            int index = playlist.IndexFromPoint(e.Location);
            if (index >= 0) PlayPlaylistItem(index);
        };
        playlist.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Enter && playlist.SelectedIndex >= 0)
            {
                e.Handled = e.SuppressKeyPress = true;
                PlayPlaylistItem(playlist.SelectedIndex);
            }
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                e.Handled = e.SuppressKeyPress = true;
                ScrollTitles(playlist.OffsetX + (e.KeyCode == Keys.Left ? -65 : 65));
            }
        };
        playlist.Resize += delegate { UpdatePlaylistOverflow(); };
        playlist.ScrollChanged += UpdatePlaylistOverflow;
        var titleTip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 650 };
        int hoverIndex = -1;
        playlist.MouseMove += delegate(object sender, MouseEventArgs e) {
            int row = playlist.IndexFromPoint(e.Location);
            if (row == hoverIndex) return;
            hoverIndex = row;
            titleTip.SetToolTip(playlist, row < 0 ? null : Convert.ToString(playlist.Items[row]));
        };
        playlist.MouseLeave += delegate { hoverIndex = -1; titleTip.SetToolTip(playlist, null); };
        Disposed += delegate { titleTip.Dispose(); };
        var viewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Field };
        tracksScroll.Dock = DockStyle.Right;
        titlesScroll.Dock = DockStyle.Bottom;
        tracksScroll.ScrollTo += playlist.ScrollTo;
        titlesScroll.ScrollTo += ScrollTitles;
        viewport.Controls.Add(playlist);
        viewport.Controls.Add(tracksScroll);
        viewport.Controls.Add(titlesScroll);
        content.Controls.Add(viewport);
        card.Controls.Add(content);
        layout.Controls.Add(card, 1, 1);
        layout.SetRowSpan(card, 2);
    }

    private void UpdateActivityOverflow()
    {
        activityScroll.UpdateRange(log.FirstLine, log.MaxLine, log.VisibleRows);
    }

    private void UpdatePlaylistOverflow()
    {
        if (!playlist.IsHandleCreated) return;
        int maxY = Math.Max(0, playlist.Items.Count - playlist.VisibleRows);
        tracksScroll.UpdateRange(playlist.Items.Count == 0 ? 0 : playlist.TopIndex, maxY, playlist.VisibleRows);
        int visible = Math.Max(1, playlist.ClientSize.Width - 42);
        int maxX = Math.Max(0, titleWidth - visible);
        titlesScroll.Visible = maxX > 0;
        if (playlist.OffsetX > maxX)
        {
            playlist.OffsetX = maxX;
            playlist.Invalidate();
        }
        titlesScroll.UpdateRange(playlist.OffsetX, maxX, visible);
    }

    private void ScrollTitles(int offset)
    {
        playlist.OffsetX = Math.Max(0, Math.Min(offset, titleWidth - Math.Max(1, playlist.ClientSize.Width - 42)));
        playlist.Invalidate();
        UpdatePlaylistOverflow();
    }

    private void ShowHistory()
    {
        if (worker != null) return;
        var history = new PlaylistHistory();
        PlaylistHistory.Entry selected = null;
        using (var window = new Form { Text = "Histórico de playlists", Size = new Size(655, 420),
            MinimumSize = new Size(515, 300), StartPosition = FormStartPosition.CenterParent,
            BackColor = Canvas, ForeColor = Ink, Font = Font, ShowInTaskbar = false })
        {
            window.HandleCreated += delegate { ApplyWindowCorners(window); };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 3 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            window.Controls.Add(layout);
            var historyStatus = Caption("Playlists tocadas", 12, true, Ink);
            layout.Controls.Add(historyStatus);
            var entries = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
                MultiSelect = false, BackColor = Field, ForeColor = Ink, AccessibleName = "Histórico de playlists" };
            entries.Columns.Add("Playlist", 415);
            entries.Columns.Add("Última reprodução", 150);
            entries.Resize += delegate { entries.Columns[0].Width = Math.Max(120, entries.ClientSize.Width - 165); };
            layout.Controls.Add(entries);

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), WrapContents = false };
            var open = new InkButton { Width = 112, Height = 34 };
            var remove = new InkButton { Width = 112, Height = 34 };
            var close = new InkButton { Width = 90, Height = 34, DialogResult = DialogResult.Cancel };
            StyleButton(open, "Reabrir", true);
            StyleButton(remove, "Remover…", false);
            StyleButton(close, "Fechar", false);
            open.Enabled = remove.Enabled = false;
            buttons.Controls.AddRange(new Control[] { open, remove, close });
            layout.Controls.Add(buttons);
            window.CancelButton = close;

            Action refresh = delegate {
                entries.Items.Clear();
                try
                {
                    foreach (var record in history.List())
                        entries.Items.Add(new ListViewItem(new[] { record.Title, record.PlayedUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm") }) { Tag = record });
                    historyStatus.Text = entries.Items.Count == 0 ? "Nenhuma playlist tocada ainda" : "Playlists tocadas";
                }
                catch (Exception error)
                {
                    historyStatus.Text = "Não foi possível abrir o histórico";
                    log.AppendText(error.Message + Environment.NewLine);
                }
            };
            Action choose = delegate {
                if (entries.SelectedItems.Count == 0) return;
                selected = (PlaylistHistory.Entry)entries.SelectedItems[0].Tag;
                window.DialogResult = DialogResult.OK;
            };
            entries.SelectedIndexChanged += delegate { open.Enabled = remove.Enabled = entries.SelectedItems.Count == 1; };
            entries.DoubleClick += delegate { choose(); };
            open.Click += delegate { choose(); };
            remove.Click += delegate {
                if (entries.SelectedItems.Count == 0) return;
                var record = (PlaylistHistory.Entry)entries.SelectedItems[0].Tag;
                var decision = MessageBox.Show(window, "Remover a playlist e excluir também os MP3 baixados exclusivamente para ela?\n\n" +
                    "Sim: excluir esses MP3 do disco.\nNão: remover a playlist e manter os MP3.\nCancelar: manter a playlist.",
                    "Remover playlist", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (decision == DialogResult.Cancel) return;
                try
                {
                    int deleted = history.Remove(record.Id, decision == DialogResult.Yes);
                    Uri shown;
                    if (TryLink(link.Text, out shown) && shown.AbsoluteUri == record.Url)
                    {
                        listedQueue = null;
                        listedUrl = null;
                        currentTrack = -1;
                        ShowPlaylist(new string[0]);
                        ScrollTitles(0);
                        playlistCount.Text = "Até 10 faixas";
                    }
                    log.AppendText("Playlist removida. MP3 excluídos: " + deleted + "." + Environment.NewLine);
                    refresh();
                }
                catch (Exception error)
                {
                    MessageBox.Show(window, error.Message, "Não foi possível concluir a remoção", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    refresh();
                }
            };
            refresh();
            if (window.ShowDialog(this) != DialogResult.OK || selected == null) return;
        }
        link.Text = selected.Url;
        destination.Text = selected.Folder;
        if (selected.Mode >= 1 && selected.Mode < mode.Items.Count) mode.SelectedIndex = selected.Mode;
        StartWork(true);
    }

    private void ShowPlaylist(string[] titles)
    {
        playlist.BeginUpdate();
        playlist.Items.Clear();
        titleWidth = 0;
        foreach (string title in titles)
        {
            playlist.Items.Add(title);
            titleWidth = Math.Max(titleWidth, TextRenderer.MeasureText(title, playlist.Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 4);
        }
        playlist.EndUpdate();
        playlistCount.Text = titles.Length == 1 ? "1 faixa" : titles.Length + " faixas";
        UpdatePlaylistOverflow();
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
        if (listedQueue == null || !TryLink(link.Text, out url) || !url.Equals(listedUrl) || CurrentCookies != listedSession) return;
        if (mode.SelectedIndex < 2) mode.SelectedIndex = 2;
        StartWork(false, index);
    }

    private async void ImportEqualizerModel()
    {
        if (importingModel || AutoEqualizer.Bundled) return;
        string selected;
        using (var dialog = new OpenFileDialog {
            Title = "Selecione o Discogs-EffNet v1 (.onnx). Mantenha o JSON oficial na mesma pasta.",
            Filter = "Modelo ONNX (*.onnx)|*.onnx", CheckFileExists = true
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            selected = dialog.FileName;
        }
        importingModel = true;
        modelImport.Enabled = false;
        modelImport.Text = "Validando…";
        try
        {
            await Task.Run(() => AutoEqualizer.ImportModel(selected));
            preferences.ModelPath = selected;
            SavePreferences();
            log.AppendText("Discogs-EffNet v1 importado. O EQ pode analisar áudio offline." + Environment.NewLine);
        }
        catch (Exception error)
        {
            log.AppendText("Não foi possível importar o modelo: " + error.Message + Environment.NewLine);
        }
        finally
        {
            importingModel = false;
            RefreshModelSelection();
        }
    }

    private async void TogglePause()
    {
        pause.Enabled = false;
        try
        {
            var queue = activeQueue ?? new DownloadQueue(() => false, _ => {});
            int state = await Task.Run(() => queue.TogglePlaybackPause());
            pause.Text = state == 3 ? "Retomar" : "Pausar";
            if (miniPlayer != null && !miniPlayer.IsDisposed) miniPlayer.SetPlaybackState(state);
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
        if (miniPlayer != null && !miniPlayer.IsDisposed) miniPlayer.SetTrackTitle(CurrentTrackTitle());
        playlist.PlayingIndex = index;
        playlist.Invalidate();
        if (index >= 0 && index < playlist.Items.Count)
        {
            playlist.ScrollTo(index);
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
        string cookies = CurrentCookies;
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
        queue.AutomaticEq = autoEq.Checked;
        queue.ModelPath = preferences.ModelPath;
        autoEq.Enabled = modelImport.Enabled = historyButton.Enabled = false;
        queue.TrackPlaying = ((IProgress<int>)playing).Report;
        if (!listOnly && listedQueue != null && url.Equals(listedUrl) && cookies == listedSession)
        {
            queue.PreviewSources = listedQueue.PreviewSources;
            queue.PreviewNextPosition = listedQueue.PreviewNextPosition;
            queue.PlaylistTitle = listedQueue.PlaylistTitle;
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
            RefreshCookieSelection();
            autoEq.Enabled = historyButton.Enabled = true;
            RefreshModelSelection();
            cancel.Enabled = false;
            if (exitRequested) Close();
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
