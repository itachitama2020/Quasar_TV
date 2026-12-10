using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace WinMira
{
    internal sealed class SettingsPanel : Panel
    {
        public event Action<string, AuthMode, List<BlockedDevice>> Saved;
        public event Action DisplayChanged;
        readonly Settings settings;
        readonly TableLayoutPanel rows;
        readonly TextBox receiverName;
        readonly ComboBox auth;
        readonly ListBox blocked;
        readonly CheckBox start, fit, remember, locked, top, mute;
        readonly TrackBar light;
        readonly Label percent;
        bool loading;

        public SettingsPanel(Settings settings)
        {
            this.settings = settings;
            RightToLeft = RightToLeft.Yes;
            ForeColor = Color.FromArgb(24, 39, 55);
            BackColor = Color.FromArgb(240, 247, 251);
            Padding = new Padding(12);
            AutoScroll = true;
            rows = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top, ColumnCount = 1, Padding = new Padding(2, 0, 4, 6) };
            Controls.Add(rows);
            Add(Heading("إعدادات العرض والاتصال"));
            top = Check("تثبيت فوق النوافذ");
            locked = Check("قفل حجم النافذة");
            remember = Check("حفظ آخر حجم");
            fit = Check("قص الهوامش لبث الهاتف العمودي");
            mute = Check("كتم الصوت");
            percent = Heading("سطوع صورة الهاتف"); Add(percent);
            light = new TrackBar { Minimum = 75, Maximum = 200, TickFrequency = 25, SmallChange = 5, LargeChange = 10,
                AutoSize = false, Height = VideoForm.ScalePx(33), RightToLeft = RightToLeft.No,
                AccessibleName = "سطوع صورة الهاتف" };
            Add(light);
            Add(VideoForm.UiButton("إعادة السطوع إلى ١٠٠٪", () => light.Value = 100));
            Add(Heading("اسم الحاسوب في Smart View"));
            receiverName = new TextBox { MaxLength = 50, AccessibleName = "اسم الحاسوب في Smart View" }; Add(receiverName);
            Add(Heading("طريقة السماح بالاتصال"));
            auth = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "طريقة السماح بالاتصال" };
            auth.Items.AddRange(new object[] { "السماح دون تأكيد", "استخدام رمز إقران", "طلب الموافقة" }); Add(auth);
            Add(Heading("الأجهزة المحظورة"));
            blocked = new ListBox { Height = VideoForm.ScalePx(58), IntegralHeight = false, AccessibleName = "الأجهزة المحظورة" }; Add(blocked);
            Add(VideoForm.UiButton("إلغاء حظر الجهاز المحدد", () => { if (blocked.SelectedIndex >= 0) blocked.Items.RemoveAt(blocked.SelectedIndex); }));
            start = Check("التشغيل مع ويندوز");
            start.Enabled = !Startup.InTempFolder;
            Add(VideoForm.UiButton("حفظ إعدادات الاتصال", SaveConnection));
            Add(VideoForm.UiButton("العودة إلى العرض", Hide));
            Add(new Label { Text = "فريق كوازار للبرمجة · مبني على WinMira", AutoSize = true,
                ForeColor = Color.FromArgb(60, 78, 97), TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 8, 0, 0) });
            foreach (var box in new[] { top, locked, remember, fit, mute }) box.CheckedChanged += (_, __) => SaveDisplay();
            light.ValueChanged += (_, __) => SaveDisplay();
            RefreshValues();
        }

        private Label Heading(string title)
        {
            return new Label { Text = title, Font = new Font("Segoe UI", 11, FontStyle.Bold), AutoSize = true,
                Margin = new Padding(3, 10, 3, 5), TextAlign = ContentAlignment.MiddleRight };
        }

        private void Add(Control control)
        {
            control.Dock = DockStyle.Top;
            rows.Controls.Add(control, 0, rows.RowCount++);
        }

        private CheckBox Check(string text)
        {
            var box = new CheckBox { Text = text, AutoSize = true, Padding = new Padding(2, 3, 2, 3) };
            Add(box); return box;
        }

        internal void RefreshValues()
        {
            loading = true;
            top.Checked = settings.OnTop; locked.Checked = settings.LockSize;
            remember.Checked = settings.RememberSize; fit.Checked = settings.FitPortrait; mute.Checked = settings.Muted;
            light.Value = Math.Max(light.Minimum, Math.Min(light.Maximum, settings.Brightness));
            percent.Text = "سطوع صورة الهاتف · " + light.Value + "٪";
            receiverName.Text = settings.Name;
            auth.SelectedIndex = (int)settings.Auth;
            blocked.Items.Clear();
            foreach (var device in settings.BlockedList) blocked.Items.Add(device);
            start.Checked = Settings.StartWithWindows;
            loading = false;
        }

        private void SaveDisplay()
        {
            if (loading) return;
            settings.OnTop = top.Checked; settings.LockSize = locked.Checked;
            settings.RememberSize = remember.Checked; settings.FitPortrait = fit.Checked; settings.Muted = mute.Checked;
            settings.Brightness = light.Value;
            percent.Text = "سطوع صورة الهاتف · " + light.Value + "٪";
            if (DisplayChanged != null) DisplayChanged();
        }

        private void SaveConnection()
        {
            if (start.Enabled && start.Checked != Settings.StartWithWindows) Settings.StartWithWindows = start.Checked;
            var devices = new List<BlockedDevice>();
            foreach (BlockedDevice item in blocked.Items) devices.Add(item);
            var name = receiverName.Text.Trim();
            if (Saved != null) Saved(name.Length == 0 ? "%COMPUTERNAME%" : name, (AuthMode)auth.SelectedIndex, devices);
            Hide();
        }
    }

    internal sealed class InlinePrompt : Panel
    {
        public event Action Rejected;
        public event Action<string, string> Blocked;
        readonly Label message, detail;
        readonly Button accept;
        readonly Timer countdown = new Timer { Interval = 1000 };
        Action<bool> answer;
        string device, address, pin;
        int until;
        bool showPin;

        public InlinePrompt()
        {
            BackColor = Color.FromArgb(20, 33, 48);
            ForeColor = Color.White;
            RightToLeft = RightToLeft.Yes;
            var stack = new TableLayoutPanel { Dock = DockStyle.Top, Padding = new Padding(15), AutoSize = true, ColumnCount = 1 };
            message = new Label { AutoSize = true, Font = new Font("Segoe UI", 13, FontStyle.Bold), Dock = DockStyle.Top, Padding = new Padding(0, 10, 0, 8) };
            detail = new Label { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 5, 0, 10) };
            accept = VideoForm.UiButton("موافقة", Accept);
            stack.Controls.Add(message, 0, 0); stack.Controls.Add(detail, 0, 1);
            stack.Controls.Add(accept, 0, 2);
            stack.Controls.Add(VideoForm.UiButton("رفض", Cancel), 0, 3);
            stack.Controls.Add(VideoForm.UiButton("حظر الجهاز", () => { if (Blocked != null) Blocked(address, device); Cancel(); }), 0, 4);
            Controls.Add(stack);
            countdown.Tick += (_, __) => Tick();
            VisibleChanged += (_, __) => { if (!Visible) countdown.Stop(); };
        }

        public void ShowApprove(string name, string mac, Action<bool> response)
        {
            BeginRequest(name, mac, null, unchecked(Environment.TickCount + 30000), response);
        }

        public void ShowPin(string name, string mac, string code, int deadline)
        {
            BeginRequest(name, mac, code, deadline, null);
        }

        void BeginRequest(string name, string mac, string code, int deadline, Action<bool> response)
        {
            device = name; address = mac; pin = code; until = deadline; answer = response; showPin = false;
            message.Text = device + " يطلب عرض شاشته";
            accept.Text = pin == null ? "موافقة" : "إظهار رمز الإقران";
            Tick(); countdown.Start();
        }

        void Tick()
        {
            int seconds = Math.Max(0, (unchecked(until - Environment.TickCount) + 999) / 1000);
            if (seconds == 0) { Cancel(); return; }
            detail.Text = (pin == null ? "يمكنك قبول الطلب أو رفضه."
                : "أدخل الرمز على الهاتف: " + (showPin ? pin : new string('•', pin.Length))) + "  (" + seconds + " ث)";
        }

        void Accept()
        {
            if (pin == null) { Finish(); return; }
            showPin = !showPin;
            accept.Text = showPin ? "إخفاء رمز الإقران" : "إظهار رمز الإقران";
            Tick();
        }

        public void Finish() { Resolve(true); }
        public void Cancel() { Resolve(false); }

        void Resolve(bool accepted)
        {
            countdown.Stop();
            var callback = answer;
            var wasPin = pin != null;
            answer = null; pin = null;
            Hide();
            if (callback != null) callback(accepted);
            else if (wasPin && !accepted && Rejected != null) Rejected();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) countdown.Dispose();
            base.Dispose(disposing);
        }
    }
}
