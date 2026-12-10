using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace WinMira
{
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
