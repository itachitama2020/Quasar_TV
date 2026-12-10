using System;
using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using Windows.Media.Playback;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace WinMira
{
    internal sealed class VideoForm : Form
    {
        public event Action EndRequested, SettingsRequested, ExitRequested, SessionEnding;
        readonly Panel body, display;
        readonly Label title, detail, notice;
        readonly Timer noticeTimer;
        readonly Panel waiting;
        readonly Settings settings;
        SettingsPanel options;
        InlinePrompt prompt;
        Compositor compositor;
        DesktopWindowTarget target;
        ContainerVisual viewport;
        SpriteVisual sprite;
        MediaPlayer player;
        MediaPlayerSurface surface;
        CompositionSurfaceBrush surfaceBrush;
        CompositionEffectBrush correction;
        bool fullscreen, allowClose, hasVideo, opened;
        Rectangle restoreBounds;
        Size surfaceSize;
        int appliedBrightness;
        int? previewBrightness;

        public VideoForm(Settings settings)
        {
            this.settings = settings;
            Text = "Quasar_TV";
            Icon = AppIcon.Get(new Size(32, 32));
            BackColor = Color.FromArgb(11, 20, 31);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10);
            MinimumSize = new Size(275, 340);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false, BackColor = Color.FromArgb(24, 39, 55), Padding = new Padding(4) };
            bar.Controls.Add(UiButton("الإعدادات", () => { if (SettingsRequested != null) SettingsRequested(); }));
            bar.Controls.Add(UiButton("ملء الشاشة", ToggleFullscreen));
            bar.Controls.Add(UiButton("قطع الاتصال", () => { if (hasVideo && EndRequested != null) EndRequested(); }));

            display = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black, TabStop = false };
            display.HandleCreated += (_, __) => BindVideo();
            display.SizeChanged += (_, __) => UpdateSurfaceSize();
            display.DoubleClick += (_, __) => ToggleFullscreen();

            waiting = new Panel { Dock = DockStyle.Fill, BackColor = BackColor, RightToLeft = RightToLeft.Yes };
            var card = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(18) };
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(82)));
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            var logo = new PictureBox { Image = Style.Logo, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12) };
            title = new Label { Text = "جارٍ تجهيز الاتصال…", TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Top,
                Font = new Font("Segoe UI", 15, FontStyle.Bold), AutoSize = true, Anchor = AnchorStyles.None, Padding = new Padding(0, 8, 0, 6) };
            detail = new Label { TextAlign = ContentAlignment.MiddleCenter, AutoSize = true, Anchor = AnchorStyles.None,
                ForeColor = Color.FromArgb(185, 206, 223), Padding = new Padding(0, 6, 0, 6) };
            card.Controls.Add(logo, 0, 1); card.Controls.Add(title, 0, 2); card.Controls.Add(detail, 0, 3);
            waiting.Controls.Add(card);
            body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            body.Controls.Add(display); body.Controls.Add(waiting);
            waiting.BringToFront();
            notice = new Label { Visible = false, AutoEllipsis = true, ForeColor = Color.White, BackColor = Color.FromArgb(24, 39, 55),
                Height = ScalePx(36), RightToLeft = RightToLeft.Yes, TextAlign = ContentAlignment.MiddleCenter };
            body.Controls.Add(notice);
            noticeTimer = new Timer { Interval = 5500 };
            noticeTimer.Tick += (_, __) => { notice.Hide(); noticeTimer.Stop(); };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(48)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(bar, 0, 0); layout.Controls.Add(body, 0, 1);
            Controls.Add(layout);
            body.Resize += (_, __) =>
            {
                PositionSettings();
                notice.SetBounds(0, Math.Max(0, body.ClientSize.Height - notice.Height), body.ClientSize.Width, notice.Height);
            };
            ClientSize = new Size(settings.RememberSize ? settings.WindowWidth : 410, settings.RememberSize ? settings.WindowHeight : 690);
            var area = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            ApplyWindowOptions();
            SizeChanged += (_, __) =>
            {
                var limit = new Size(Math.Max(120, ClientSize.Width - 60), 0);
                title.MaximumSize = limit;
                detail.MaximumSize = limit;
                UpdateSurfaceSize();
            };
            ResizeEnd += (_, __) => SaveDimensions();
        }

        internal static int ScalePx(int size) { return (int)Math.Round(size * Style.Scale()); }

        internal static Button UiButton(string text, Action click)
        {
            var control = new Button { Text = text, AutoSize = true, MinimumSize = new Size(0, ScalePx(34)), Padding = new Padding(4, 0, 4, 0) };
            Style.Button(control, Color.FromArgb(54, 79, 103));
            control.Click += (_, __) => click();
            return control;
        }

        public void ApplyWindowOptions()
        {
            TopMost = fullscreen || settings.OnTop;
            MaximizeBox = !settings.LockSize;
            UpdateSurfaceSize();
            UpdateBrightness();
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (settings == null || !settings.LockSize || message.Msg != 0x84) return;
            long hit = message.Result.ToInt64();
            if (hit >= 10 && hit <= 17) message.Result = new IntPtr(18);
        }

        internal void ToggleSettings(SettingsPanel panel)
        {
            if (options == panel && options.Visible) { options.Hide(); return; }
            options = panel;
            if (!body.Controls.Contains(panel))
            {
                body.Controls.Add(panel);
                PositionSettings();
            }
            panel.RefreshValues();
            panel.Show();
            panel.BringToFront();
        }

        void PositionSettings()
        {
            if (options == null) return;
            int width = Math.Min(body.ClientSize.Width, ScalePx(370));
            options.SetBounds(body.ClientSize.Width - width, 0, width, body.ClientSize.Height);
        }

        internal void ShowPrompt(InlinePrompt panel)
        {
            if (options != null) options.Hide();
            prompt = panel;
            if (!waiting.Controls.Contains(panel))
            {
                panel.Dock = DockStyle.Fill;
                waiting.Controls.Add(panel);
                panel.VisibleChanged += (_, __) => { if (Visible && !panel.Visible && hasVideo) waiting.Hide(); };
            }
            waiting.Show(); waiting.BringToFront();
            ShowVideo();
            panel.Show(); panel.BringToFront();
        }

        public void ShowIdle()
        {
            if (hasVideo) { ShowVideo(); return; }
            waiting.Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (!Visible) Show();
            opened = true;
            Activate();
        }

        public void SetIdleText(string text, string message, bool error)
        {
            title.Text = text;
            title.ForeColor = error ? Color.FromArgb(255, 185, 162) : ForeColor;
            detail.Text = message ?? "افتح Smart View على هاتفك، ثم اختر اسم هذا الحاسوب.";
        }

        public void SetNotice(string message)
        {
            notice.Text = message;
            notice.Show();
            notice.BringToFront();
            noticeTimer.Stop();
            noticeTimer.Start();
        }

        public void BackToIdle()
        {
            if (fullscreen) ToggleFullscreen();
            waiting.Show();
        }

        void BindVideo()
        {
            if (compositor == null)
            {
                NativeMethods.EnsureDispatcherQueue();
                compositor = new Compositor();
                viewport = compositor.CreateContainerVisual();
                viewport.Clip = compositor.CreateInsetClip();
                sprite = compositor.CreateSpriteVisual();
                viewport.Children.InsertAtTop(sprite);
            }
            if (target != null) { target.Root = null; target.Dispose(); }
            object compositionTarget;
            ((ICompositorDesktopInterop)(object)compositor).CreateDesktopWindowTarget(display.Handle, true, out compositionTarget);
            target = (DesktopWindowTarget)compositionTarget;
            target.Root = viewport;
        }

        public void Attach(MediaPlayer source, string device)
        {
            Detach();
            if (!display.IsHandleCreated) { var handle = display.Handle; }
            player = source;
            surface = player.GetSurface(compositor);
            surfaceBrush = compositor.CreateSurfaceBrush(surface.CompositionSurface);
            surfaceBrush.Stretch = CompositionStretch.Uniform;
            player.IsMuted = settings.Muted;
            player.PlaybackSession.NaturalVideoSizeChanged += NaturalSizeChanged;
            hasVideo = true;
            waiting.Hide();
            UpdateBrightness();
            UpdateSurfaceSize();
        }

        void NaturalSizeChanged(MediaPlaybackSession sender, object args)
        {
            try { if (!IsDisposed) BeginInvoke(new Action(() => { if (player != null && player.PlaybackSession == sender) UpdateSurfaceSize(); })); }
            catch (InvalidOperationException) { }
        }

        public void ShowVideo()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (!Visible) Show();
            opened = true;
            Activate();
        }

        public void Detach()
        {
            hasVideo = false;
            var previous = player;
            player = null;
            if (previous != null)
            {
                try { previous.PlaybackSession.NaturalVideoSizeChanged -= NaturalSizeChanged; }
                catch (Exception error) { Log.Write("detach playback session: " + error.Message); }
            }
            if (sprite != null) sprite.Brush = null;
            DisposeSurface(ref correction);
            DisposeSurface(ref surfaceBrush);
            DisposeSurface(ref surface);
            surfaceSize = Size.Empty;
            appliedBrightness = 0;
        }

        static void DisposeSurface<T>(ref T item) where T : class, IDisposable
        {
            if (item == null) return;
            try { item.Dispose(); }
            catch (Exception error) { Log.Write("dispose video surface: " + error.Message); }
            finally { item = null; }
        }

        internal void SetMute(bool muted)
        {
            if (player != null) player.IsMuted = muted;
        }

        internal void PreviewBrightness(int? brightness)
        {
            previewBrightness = brightness;
            UpdateBrightness();
        }

        internal void UpdateBrightness()
        {
            int brightness = previewBrightness ?? settings.Brightness;
            if (surfaceBrush == null || appliedBrightness == brightness) return;
            sprite.Brush = surfaceBrush;
            if (correction != null) { correction.Dispose(); correction = null; }
            if (brightness == 100) { appliedBrightness = 100; return; }
            try
            {
                correction = BrightnessEffect.Create(compositor, surfaceBrush, brightness / 100f);
                sprite.Brush = correction;
                appliedBrightness = brightness;
            }
            catch (Exception error) { Log.Write("brightness effect: " + error.Message); }
        }

        internal static RectangleF VideoBounds(int width, int height, double ratio)
        {
            float scaledWidth = (float)(height * ratio);
            return new RectangleF((width - scaledWidth) / 2, 0, scaledWidth, height);
        }

        internal static Size RenderSurfaceSize(int naturalWidth, int naturalHeight, StreamQuality quality)
        {
            var natural = new Windows.Graphics.SizeInt32 { Width = naturalWidth, Height = naturalHeight };
            Windows.Graphics.SizeInt32 local;
            int unusedBitrate;
            PlaybackHealth.LimitFormat(natural, 0, quality, out local, out unusedBitrate);
            return new Size(local.Width, local.Height);
        }

        void UpdateSurfaceSize()
        {
            if (player == null || display.Width <= 0 || display.Height <= 0) return;
            try
            {
                var playback = player.PlaybackSession;
                var ratio = playback.NaturalVideoHeight > 0 ? playback.NaturalVideoWidth / (double)playback.NaturalVideoHeight : 16d / 9;
                if (ratio <= 0) ratio = 16d / 9;
                int width = display.ClientSize.Width, height = display.ClientSize.Height;
                var bounds = VideoBounds(width, height, ratio);
                viewport.Size = new Vector2(width, height);
                float clip = settings.FitPortrait && ratio > 1 ? Math.Max(0, (width - height * (1440f / 3080f)) / 2f) : 0;
                var inset = (InsetClip)viewport.Clip;
                inset.LeftInset = inset.RightInset = clip;
                sprite.Size = new Vector2(bounds.Width, bounds.Height);
                sprite.Offset = new Vector3(bounds.Left, 0, 0);
                int naturalWidth = (int)playback.NaturalVideoWidth, naturalHeight = (int)playback.NaturalVideoHeight;
                var requestedSize = naturalWidth > 0 && naturalHeight > 0 ? RenderSurfaceSize(naturalWidth, naturalHeight, settings.Quality)
                    : RenderSurfaceSize(1280, 720, settings.Quality);
                if (requestedSize != surfaceSize)
                {
                    player.SetSurfaceSize(new Windows.Foundation.Size(requestedSize.Width, requestedSize.Height));
                    surfaceSize = requestedSize;
                }
            }
            catch (Exception error) { Log.Write("video layout: " + error.Message); }
        }

        void ToggleFullscreen()
        {
            if (!hasVideo && !fullscreen) return;
            if (!fullscreen)
            {
                restoreBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                var screen = Screen.FromControl(this);
                WindowState = FormWindowState.Normal;
                fullscreen = true;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = screen.Bounds;
            }
            else
            {
                fullscreen = false;
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = restoreBounds;
            }
            ApplyWindowOptions();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.F11) { ToggleFullscreen(); return true; }
            if (key == Keys.Escape)
            {
                if (options != null && options.Visible) { options.Hide(); return true; }
                if (prompt != null && prompt.Visible) { prompt.Cancel(); return true; }
                if (fullscreen) { ToggleFullscreen(); return true; }
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        void SaveDimensions()
        {
            if (!opened || fullscreen || WindowState != FormWindowState.Normal || !settings.RememberSize) return;
            settings.WindowWidth = ClientSize.Width;
            settings.WindowHeight = ClientSize.Height;
            try { settings.Save(); } catch (Exception error) { Log.Write(error.Message); }
        }

        public void CloseForReal()
        {
            allowClose = true;
            noticeTimer.Dispose();
            SaveDimensions();
            Detach();
            if (target != null) { target.Root = null; target.Dispose(); }
            if (compositor != null) compositor.Dispose();
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                if (SessionEnding != null) SessionEnding();
            }
            else if (!allowClose)
            {
                e.Cancel = true;
                if (ExitRequested != null) BeginInvoke(ExitRequested);
            }
            base.OnFormClosing(e);
        }
    }
}
