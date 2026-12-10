using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace WinMira
{
    internal sealed class SettingsPanel : Panel, IMessageFilter
    {
        public Func<Settings, bool, bool> SaveRequested;
        public event Action<int?> PreviewBrightness;
        public event Action UpdateRequested;
        readonly Settings settings;
        readonly Panel scroll;
        readonly TableLayoutPanel rows;
        readonly TextBox receiverName;
        readonly ComboBox auth, quality;
        readonly ListBox blocked;
        readonly CheckBox start, fit, remember, locked, top, mute;
        readonly TrackBar light;
        readonly Label percent, feedback, receivedFormat;
        readonly Label updateNote;
        readonly Button update;
        readonly Panel actions;
        bool loading, initialStartup;
        int brightnessWheel;

        public SettingsPanel(Settings settings)
        {
            this.settings = settings;
            ForeColor = Color.FromArgb(22, 39, 57);
            BackColor = Color.FromArgb(235, 242, 248);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, VideoForm.ScalePx(60)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = new Padding(10) };
            var close = VideoForm.UiButton("رجوع", Hide);
            close.Dock = DockStyle.Left;
            var title = LabelFor("الإعدادات", 15, true);
            title.Dock = DockStyle.Fill;
            title.Padding = new Padding(0, 0, 4, 0);
            header.Controls.Add(title);
            header.Controls.Add(close);
            layout.Controls.Add(header, 0, 0);

            scroll = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, AutoScroll = true };
            rows = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Padding = new Padding(10, 10, 10, 8) };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scroll.Controls.Add(rows);
            scroll.SizeChanged += (_, __) => SizeRows();
            layout.Controls.Add(scroll, 0, 1);

            var display = Section("العرض");
            top = Check(display, "تثبيت فوق النوافذ");
            locked = Check(display, "قفل حجم النافذة");
            remember = Check(display, "حفظ آخر حجم");
            fit = Check(display, "قص هوامش العرض العمودي");
            mute = Check(display, "كتم الصوت");
            percent = LabelFor("سطوع صورة الهاتف", 10, true);
            Add(display, percent);
            light = new TrackBar { Minimum = 75, Maximum = 200, TickFrequency = 25, SmallChange = 5, LargeChange = 10,
                AutoSize = false, Height = VideoForm.ScalePx(33), AccessibleName = "سطوع صورة الهاتف" };
            Add(display, light);
            Add(display, VideoForm.UiButton("إعادة السطوع إلى ١٠٠٪", () => light.Value = 100));

            var stream = Section("جودة البث");
            quality = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "دقّة البث المطلوبة", RightToLeft = RightToLeft.Yes };
            quality.Items.AddRange(new object[] { "1080p · دقّة أعلى", "720p · دقّة متوازنة", "480p · حمل أقل", "360p · أقل حمل" });
            Add(stream, quality);
            receivedFormat = LabelFor("تظهر دقّة الفيديو المستلمة عند الاتصال.", 9, false);
            Add(stream, receivedFormat);

            var receiver = Section("الاتصال");
            Add(receiver, LabelFor("اسم الحاسوب في Smart View", 10, false));
            receiverName = new TextBox { MaxLength = 50, AccessibleName = "اسم الحاسوب في Smart View", RightToLeft = RightToLeft.Yes };
            Add(receiver, receiverName);
            Add(receiver, LabelFor("طريقة السماح بالاتصال", 10, false));
            auth = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "طريقة السماح بالاتصال", RightToLeft = RightToLeft.Yes };
            auth.Items.AddRange(new object[] { "السماح دون تأكيد", "استخدام رمز إقران", "طلب الموافقة" });
            Add(receiver, auth);
            Add(receiver, LabelFor("الأجهزة المحظورة", 10, false));
            blocked = new ListBox { Height = VideoForm.ScalePx(58), IntegralHeight = false, AccessibleName = "الأجهزة المحظورة", RightToLeft = RightToLeft.Yes };
            Add(receiver, blocked);
            var unblock = VideoForm.UiButton("إلغاء حظر الجهاز المحدد", () =>
            {
                if (blocked.SelectedIndex < 0) return;
                blocked.Items.RemoveAt(blocked.SelectedIndex);
                Changed();
            });
            unblock.Enabled = false;
            blocked.SelectedIndexChanged += (_, __) => unblock.Enabled = blocked.SelectedIndex >= 0;
            Add(receiver, unblock);
            var general = Section("التشغيل");
            start = Check(general, "التشغيل مع ويندوز");
            start.Enabled = !Startup.InTempFolder;
            var updates = Section("التحديثات");
            update = VideoForm.UiButton("التحقق من تحديث", () => { if (UpdateRequested != null) UpdateRequested(); });
            updateNote = LabelFor("الإصدار الحالي " + UpdateClient.InstalledVersion, 9, false);
            Add(updates, updateNote);
            Add(updates, update);
            Add(rows, LabelFor("فريق كوازار للبرمجة · مبني على WinMira", 9, false));

            actions = new Panel { Dock = DockStyle.Fill, Height = VideoForm.ScalePx(88), Margin = Padding.Empty, BackColor = Color.White };
            var save = new SaveButton { Text = "حفظ التعديلات", Size = new Size(VideoForm.ScalePx(156), VideoForm.ScalePx(36)) };
            save.Click += (_, __) => Commit();
            feedback = LabelFor("تغييرات غير محفوظة", 9, false);
            feedback.Dock = DockStyle.Top;
            feedback.Height = VideoForm.ScalePx(31);
            feedback.TextAlign = ContentAlignment.MiddleCenter;
            feedback.AutoSize = false;
            actions.Controls.Add(save);
            actions.Controls.Add(feedback);
            actions.Resize += (_, __) => save.Location = new Point((actions.Width - save.Width) / 2, VideoForm.ScalePx(33));
            layout.Controls.Add(actions, 0, 2);
            actions.Hide();

            foreach (var box in new[] { top, locked, remember, fit, mute, start }) box.CheckedChanged += (_, __) => Changed();
            auth.SelectedIndexChanged += (_, __) => Changed();
            quality.SelectedIndexChanged += (_, __) => Changed();
            receiverName.TextChanged += (_, __) => Changed();
            light.ValueChanged += (_, __) =>
            {
                Changed();
                if (!loading && PreviewBrightness != null) PreviewBrightness(light.Value);
            };
            VisibleChanged += (_, __) => { if (!Visible && PreviewBrightness != null) PreviewBrightness(null); };
            Application.AddMessageFilter(this);
        }

        static Label LabelFor(string text, int size, bool bold)
        {
            return new Label { Text = text, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                AutoSize = true, RightToLeft = RightToLeft.Yes, Margin = new Padding(3, 4, 3, 4), TextAlign = ContentAlignment.MiddleRight };
        }

        TableLayoutPanel Section(string title)
        {
            var card = new TableLayoutPanel { ColumnCount = 1, BackColor = Color.White, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 5, 10, 8), Margin = new Padding(0, 0, 0, 10) };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Add(card, LabelFor(title, 12, true));
            Add(rows, card);
            return card;
        }

        static void Add(TableLayoutPanel section, Control control)
        {
            control.Dock = DockStyle.Top;
            section.Controls.Add(control, 0, section.RowCount++);
            section.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        static CheckBox Check(TableLayoutPanel section, string text)
        {
            var box = new CheckBox { Text = text, AutoSize = true, RightToLeft = RightToLeft.Yes, Padding = new Padding(2, 3, 2, 3) };
            Add(section, box);
            return box;
        }

        void SizeRows()
        {
            int width = Math.Max(1, scroll.Width - SystemInformation.VerticalScrollBarWidth);
            rows.MaximumSize = new Size(width, 0);
            rows.MinimumSize = new Size(width, 0);
        }

        internal void RefreshValues()
        {
            loading = true;
            top.Checked = settings.OnTop; locked.Checked = settings.LockSize;
            remember.Checked = settings.RememberSize; fit.Checked = settings.FitPortrait; mute.Checked = settings.Muted;
            light.Value = settings.Brightness;
            receiverName.Text = settings.Name;
            auth.SelectedIndex = (int)settings.Auth;
            quality.SelectedIndex = (int)settings.Quality;
            blocked.Items.Clear();
            foreach (var device in settings.BlockedList) blocked.Items.Add(device);
            initialStartup = start.Checked = Settings.StartWithWindows;
            brightnessWheel = 0;
            loading = false;
            scroll.AutoScrollPosition = Point.Empty;
            Changed();
        }

        string ReceiverName { get { var name = receiverName.Text.Trim(); return name.Length == 0 ? "%COMPUTERNAME%" : name; } }

        void Changed()
        {
            if (loading) return;
            percent.Text = "سطوع صورة الهاتف · " + light.Value + "٪";
            feedback.Text = "تغييرات غير محفوظة";
            actions.Visible = top.Checked != settings.OnTop || locked.Checked != settings.LockSize || remember.Checked != settings.RememberSize
                || fit.Checked != settings.FitPortrait || mute.Checked != settings.Muted || light.Value != settings.Brightness
                || ReceiverName != settings.Name || auth.SelectedIndex != (int)settings.Auth || start.Checked != initialStartup
                || quality.SelectedIndex != (int)settings.Quality
                || !blocked.Items.Cast<BlockedDevice>().SequenceEqual(settings.BlockedList);
        }

        void Commit()
        {
            var changes = new Settings { OnTop = top.Checked, LockSize = locked.Checked, RememberSize = remember.Checked,
                FitPortrait = fit.Checked, Muted = mute.Checked, Brightness = light.Value, Name = ReceiverName,
                Auth = (AuthMode)auth.SelectedIndex, BlockedList = blocked.Items.Cast<BlockedDevice>().ToList(),
                Quality = (StreamQuality)quality.SelectedIndex,
                WindowWidth = settings.WindowWidth, WindowHeight = settings.WindowHeight };
            if (SaveRequested == null || !SaveRequested(changes, start.Checked))
            {
                feedback.Text = "تعذّر حفظ التعديلات";
                return;
            }
            initialStartup = start.Checked;
            actions.Hide();
        }

        internal void SetUpdateState(string message, bool install, bool busy)
        {
            updateNote.Text = message;
            update.Text = install ? "ثبّت التحديث وأعد التشغيل" : "التحقق من تحديث";
            update.Enabled = !busy;
        }

        internal void SetIncomingResolution(uint width, uint height)
        {
            if (width == 0 || height == 0) { receivedFormat.Text = "تظهر دقّة الفيديو المستلمة عند الاتصال."; return; }
            var localSize = VideoForm.RenderSurfaceSize((int)width, (int)height, settings.Quality);
            string actual = "دقّة البث المستلم " + Math.Min(width, height) + "p (" + width + "×" + height + ")";
            if (localSize.Width != width || localSize.Height != height)
                actual += "\nالعرض المحلي " + Math.Min(localSize.Width, localSize.Height) + "p";
            receivedFormat.Text = actual;
        }

        public bool PreFilterMessage(ref Message message)
        {
            if (!Visible || message.Msg != 0x020A) return false; // WM_MOUSEWHEEL
            Point cursor = Cursor.Position;
            bool overSettings = RectangleToScreen(ClientRectangle).Contains(cursor);
            var target = Control.FromChildHandle(message.HWnd);
            bool sentToSettings = target == this || (target != null && Contains(target));
            if (!overSettings) return sentToSettings;
            if (target != null && target.FindForm() != FindForm()) return false;
            int delta = unchecked((short)(message.WParam.ToInt64() >> 16));
            ScrollOrDim(cursor, delta);
            return true;
        }

        void ScrollOrDim(Point cursor, int delta)
        {
            if (light.RectangleToScreen(light.ClientRectangle).Contains(cursor) && scroll.RectangleToScreen(scroll.ClientRectangle).Contains(cursor))
            {
                brightnessWheel += delta;
                int steps = brightnessWheel / 120;
                brightnessWheel %= 120;
                light.Value = Math.Max(light.Minimum, Math.Min(light.Maximum, light.Value + steps * 5));
            }
            else
            {
                brightnessWheel = 0;
                int y = Math.Max(0, -scroll.AutoScrollPosition.Y - delta * VideoForm.ScalePx(48) / 120);
                scroll.AutoScrollPosition = new Point(0, y);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Application.RemoveMessageFilter(this);
            base.Dispose(disposing);
        }

        sealed class SaveButton : Button
        {
            public SaveButton()
            {
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                BackColor = Color.FromArgb(24, 87, 139);
                ForeColor = Color.White;
            }

            protected override void OnSizeChanged(EventArgs args)
            {
                base.OnSizeChanged(args);
                int diameter = Math.Min(Height, Width);
                if (diameter < 2) return;
                using (var shape = new GraphicsPath())
                {
                    shape.AddArc(0, 0, diameter, diameter, 90, 180);
                    shape.AddArc(Width - diameter, 0, diameter, diameter, 270, 180);
                    shape.CloseFigure();
                    var previous = Region;
                    Region = new Region(shape);
                    if (previous != null) previous.Dispose();
                }
            }
        }
    }
}
