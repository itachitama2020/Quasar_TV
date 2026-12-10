// winmira, miracast receiver for windows. c# 5, build WinMira.csproj.
// receiver calls run on a worker thread since they can block, the ui thread does windows and video.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Windows.Media.Miracast;
using Windows.Media.Playback;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

// version shown in the exe details, the release build uses it too
[assembly: AssemblyTitle("Quasar_TV")]
[assembly: AssemblyCompany("فريق كوازار للبرمجة")]
[assembly: AssemblyCopyright("مبني على WinMira © 2026 AldoTN · GPL-3.0-or-later")]
[assembly: AssemblyDescription("كوازار لعرض شاشة الهاتف لاسلكيًا")]
[assembly: AssemblyProduct("Quasar_TV")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace WinMira
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            NativeMethods.SetProcessDPIAware();
            // Avoid background collection while the app is waiting for a cast.
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.Batch;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (Array.Exists(args, a => a == "--render-check")) return RenderCheck();
            bool first;
            using (var mutex = new Mutex(true, "Local\\Quasar_TV", out first))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Quasar_TV.Show"))
            {
                if (!first) { showSignal.Set(); return 0; }
                using (var receiverMutex = new Mutex(false, "Local\\WinMira"))
                {
                    bool available;
                    try { available = receiverMutex.WaitOne(0); }
                    catch (AbandonedMutexException) { available = true; }
                    if (!available)
                    {
                        MessageBox.Show("أغلق WinMira من أيقونته قرب الساعة، ثم أعد فتح Quasar_TV.",
                            "مستقبل Miracast قيد الاستخدام", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 1;
                    }
                    try { return RunReceiver(showSignal); }
                    finally { receiverMutex.ReleaseMutex(); mutex.ReleaseMutex(); }
                }
            }
        }

        static int RunReceiver(EventWaitHandle showSignal)
        {
            Application.ThreadException += (s, e) => Log.Write("UI exception: " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Unhandled: " + e.ExceptionObject);
            Log.Start();

            string problem = Startup.Check();
            if (problem != null)
            {
                Log.Write("startup check failed: " + problem);
                MessageBox.Show(problem, "تعذّر فتح كوازار", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            ReceiverContext ctx;
            try { ctx = new ReceiverContext(showSignal); }
            catch (Exception ex)
            {
                Log.Write("startup failed: " + ex);
                MessageBox.Show(Startup.Explain(ex), "تعذّر فتح كوازار", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            Application.Run(ctx);
            Log.Write("exit");
            return 0;
        }

        static int RenderCheck()
        {
            var wide = VideoForm.VideoBounds(600, 620, 0.5);
            var narrow = VideoForm.VideoBounds(260, 620, 0.5);
            var shorter = VideoForm.VideoBounds(260, 500, 0.5);
            if (wide.Width != narrow.Width || narrow.Left >= 0 || shorter.Width >= narrow.Width) return 2;
            try
            {
                NativeMethods.EnsureDispatcherQueue();
                using (var compositor = new Compositor())
                using (var sample = compositor.CreateColorBrush(Windows.UI.Colors.Gray))
                using (var corrected = BrightnessEffect.Create(compositor, sample, 1.4f))
                    return corrected.GetSourceParameter("PhoneVideo") == null ? 3 : 0;
            }
            catch (Exception error) { Log.Write("render check: " + error); return 4; }
        }
    }

    static class Memory
    {
        public static void Trim()
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            // return unused pages to windows, they come back when needed
            NativeMethods.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
    }

    // friendly errors for missing windows parts
    static class Startup
    {
        const string NeedsWindows = "يحتاج كوازار إلى ويندوز 10 إصدار 2004 أو أحدث.";

        // null when everything is present
        public static string Check()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    object release = k == null ? null : k.GetValue("Release");
                    if (!(release is int) || (int)release < 528040)
                        return "يحتاج كوازار إلى ‎.NET Framework 4.8‎. ثبّته من مايكروسوفت ثم أعد فتح التطبيق.";
                }
            }
            catch (Exception ex) { Log.Write(".NET version check: " + ex.Message); }

            if (!File.Exists(Path.Combine(Environment.SystemDirectory, "CoreMessaging.dll")))
                return "ملف ويندوز CoreMessaging.dll مفقود.\n\n" + NeedsWindows;
            try
            {
                string[,] parts =
                {
                    { "Windows.Media.Miracast.MiracastReceiver", "مستقبل Miracast" },
                    { "Windows.Media.Playback.MediaPlayer", "مشغّل الوسائط" },
                    { "Windows.UI.Composition.Desktop.DesktopWindowTarget", "مكوّن عرض النوافذ" },
                };
                for (int i = 0; i < parts.GetLength(0); i++)
                    if (!Windows.Foundation.Metadata.ApiInformation.IsTypePresent(parts[i, 0]))
                        return "هذا الإصدار من ويندوز لا يحتوي على " + parts[i, 1] + ".\n\n" + NeedsWindows;
            }
            catch (Exception ex) { return Explain(ex); }
            return null;
        }

        // opened straight from the zip, windows deletes that folder later
        public static bool InTempFolder
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase); }
        }

        public static string Explain(Exception ex)
        {
            Exception e = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            string code = " (0x" + e.HResult.ToString("X8") + ")";
            if (e is DllNotFoundException || e is EntryPointNotFoundException)
                return "ملف يحتاجه كوازار مفقود من ويندوز" + code + ".\n\n" + NeedsWindows;
            if (e is TypeLoadException || e is FileNotFoundException || e.HResult == unchecked((int)0x80040154)) // class not registered
                return "مكوّن يحتاجه كوازار مفقود من ويندوز أو غير مسجّل" + code
                    + "\n\nإذا كان إصدار ويندوز N، أضف حزمة الوسائط Media Feature Pack. " + NeedsWindows;
            return "أبلغ ويندوز عن خطأ أثناء تشغيل الاستقبال" + code + ".";
        }
    }

    enum AuthMode { None, Pin, Approve }

    class BlockedDevice
    {
        public string Mac;
        public string Name;
        public override string ToString() { return Name + "  (" + Mac + ")"; }
    }

    // Per-user settings for portable and installed builds.
    class Settings
    {
        public string Name = "%COMPUTERNAME%";
        public bool OnTop, LockSize, FitPortrait, Muted;
        public bool RememberSize = true;
        public int WindowWidth = 410, WindowHeight = 690, Brightness = 100;
        internal static string DataDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quasar_TV_WinMira"); } }
        public volatile AuthMode Auth = AuthMode.Approve;
        readonly List<BlockedDevice> blocked = new List<BlockedDevice>(); // worker reads, ui writes, so lock it

        public bool IsBlocked(string mac)
        {
            if (string.IsNullOrEmpty(mac)) return false;
            lock (blocked) return blocked.Exists(b => string.Equals(b.Mac, mac, StringComparison.OrdinalIgnoreCase));
        }

        public void Block(string mac, string name)
        {
            if (string.IsNullOrEmpty(mac) || IsBlocked(mac)) return;
            lock (blocked) blocked.Add(new BlockedDevice { Mac = mac, Name = string.IsNullOrEmpty(name) ? mac : name });
        }

        public List<BlockedDevice> BlockedList
        {
            get { lock (blocked) return new List<BlockedDevice>(blocked); }
            set { lock (blocked) { blocked.Clear(); blocked.AddRange(value); } }
        }

        static string FilePath { get { return Path.Combine(DataDirectory, "settings.ini"); } }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        // kept in the registry run key, not the ini, saving it again fixes a moved exe
        public static bool StartWithWindows
        {
            get
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                        return k != null && k.GetValue("Quasar_TV") != null;
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue("Quasar_TV", "\"" + Application.ExecutablePath + "\"");
                        else k.DeleteValue("Quasar_TV", false);
                    }
                }
                catch (Exception ex) { Log.Write("start with windows: " + ex.Message); }
            }
        }

        // name senders see, max 50 chars
        public string DisplayName
        {
            get
            {
                string n = Environment.ExpandEnvironmentVariables(Name).Trim();
                if (n.Length == 0) n = Environment.MachineName;
                return n.Length > 50 ? n.Substring(0, 50) : n;
            }
        }

        public static Settings Load()
        {
            var s = new Settings();
            if (!File.Exists(FilePath)) return s;
            foreach (string raw in File.ReadAllLines(FilePath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim().ToLowerInvariant();
                if (key == "name" && val.Length > 0) s.Name = line.Substring(eq + 1).Trim();
                else if (key == "auth")
                {
                    if (val == "none") s.Auth = AuthMode.None;
                    else if (val == "approve") s.Auth = AuthMode.Approve;
                    else if (val == "pin") s.Auth = AuthMode.Pin;
                }
                else if (key == "pin") s.Auth = (val == "false" || val == "0" || val == "off") ? AuthMode.None : AuthMode.Pin; // old format
                else if (key == "ontop") s.OnTop = val == "true";
                else if (key == "locked") s.LockSize = val == "true";
                else if (key == "remember") s.RememberSize = val != "false";
                else if (key == "fitportrait") s.FitPortrait = val == "true";
                else if (key == "muted") s.Muted = val == "true";
                else if (key == "width") s.WindowWidth = BoundedNumber(val, 260, 5000, s.WindowWidth);
                else if (key == "height") s.WindowHeight = BoundedNumber(val, 300, 5000, s.WindowHeight);
                else if (key == "brightness") s.Brightness = BoundedNumber(val, 75, 200, s.Brightness);
                else if (key == "block")
                {
                    string v = line.Substring(eq + 1).Trim();
                    int sp = v.IndexOf(' ');
                    if (sp < 0) s.Block(v, v);
                    else s.Block(v.Substring(0, sp), v.Substring(sp + 1).Trim());
                }
            }
            return s;
        }

        static int BoundedNumber(string value, int min, int max, int fallback)
        {
            int number;
            return int.TryParse(value, out number) && number >= min && number <= max ? number : fallback;
        }

        public void Save()
        {
            var lines = new List<string>
            {
                "# إعدادات كوازار — غيّرها من داخل التطبيق.",
                "name=" + Name,
                "auth=" + Auth.ToString().ToLowerInvariant(),
                "ontop=" + OnTop,
                "locked=" + LockSize,
                "remember=" + RememberSize,
                "fitportrait=" + FitPortrait,
                "muted=" + Muted,
                "width=" + WindowWidth,
                "height=" + WindowHeight,
                "brightness=" + Brightness,
            };
            foreach (BlockedDevice b in BlockedList) lines.Add("block=" + b.Mac + " " + b.Name);
            Directory.CreateDirectory(DataDirectory);
            string temporary = FilePath + ".tmp";
            File.WriteAllLines(temporary, lines);
            if (File.Exists(FilePath)) File.Replace(temporary, FilePath, null);
            else File.Move(temporary, FilePath);
        }
    }

    static class AppIcon
    {
        public static Icon Get(Size size)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                    return new Icon(s, size);
            }
            catch { return SystemIcons.Application; }
        }
    }

    static class Log
    {
        static readonly object gate = new object();
        static readonly string file = Path.Combine(Settings.DataDirectory, "Quasar_TV.log");

        public static void Start()
        {
            Write("---- start ----");
        }

        // starts over past 256 kb, writes are rare so the size check is cheap
        public static void Write(string s)
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Settings.DataDirectory);
                    var info = new FileInfo(file);
                    if (info.Exists && info.Length > 256 * 1024) info.Delete();
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + s + Environment.NewLine);
                }
                catch { }
            }
        }
    }

    // one mta thread running queued actions in order
    class Worker
    {
        readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        public volatile string Op;
        public int OpStart;

        public Worker()
        {
            var t = new Thread(() => { foreach (Action a in queue.GetConsumingEnumerable()) a(); });
            t.IsBackground = true;
            t.Name = "miracast worker";
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        public void Post(string name, Action a)
        {
            try
            {
                queue.Add(() =>
                {
                    Thread.VolatileWrite(ref OpStart, Environment.TickCount);
                    Op = name;
                    try { a(); }
                    catch (Exception ex) { Log.Write(name + " error: " + ex); }
                    finally { Op = null; }
                });
            }
            catch (InvalidOperationException) { } // shutting down
        }
    }

    // logs when the ui thread or the worker is stuck
    static class Watchdog
    {
        public static volatile string UiOp;
        static int uiBeat;
        static System.Threading.Timer timer;

        public static void Start(Worker worker, Control ui)
        {
            Thread.VolatileWrite(ref uiBeat, Environment.TickCount);
            Action beat = () => Thread.VolatileWrite(ref uiBeat, Environment.TickCount);
            bool uiStuck = false, workerStuck = false;
            timer = new System.Threading.Timer(_ =>
            {
                // the ui answers a ping each second, an old answer means it's blocked
                int uiStale = Environment.TickCount - Thread.VolatileRead(ref uiBeat);
                try { if (!ui.IsDisposed) ui.BeginInvoke(beat); } catch (InvalidOperationException) { }
                if (uiStale > 3000 && !uiStuck) { uiStuck = true; Log.Write("WATCHDOG: UI thread blocked " + uiStale + " ms, in: " + (UiOp ?? "(idle/unknown)")); }
                else if (uiStale <= 3000 && uiStuck) { uiStuck = false; Log.Write("WATCHDOG: UI thread recovered"); }

                string op = worker.Op;
                int opTime = op == null ? 0 : Environment.TickCount - Thread.VolatileRead(ref worker.OpStart);
                if (opTime > 5000 && !workerStuck) { workerStuck = true; Log.Write("WATCHDOG: worker blocked " + opTime + " ms, in: " + op); }
                else if (opTime <= 5000 && workerStuck) { workerStuck = false; Log.Write("WATCHDOG: worker recovered"); }
            }, null, Timeout.Infinite, Timeout.Infinite); // off until a device connects
        }

        // only while connected, nothing runs while idle
        public static void SetActive(bool on)
        {
            if (timer == null) return;
            Thread.VolatileWrite(ref uiBeat, Environment.TickCount);
            if (on) timer.Change(1000, 1000); else timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    class ReceiverContext : ApplicationContext
    {
        // ui thread
        readonly Settings settings;
        readonly VideoForm video;
        InlinePrompt prompt;
        SettingsPanel settingsPanel;
        RegisteredWaitHandle secondLaunch;
        readonly Worker worker;
        MediaPlayer player;
        volatile bool exiting;
        string readyName;      // null while not listening
        readonly System.Windows.Forms.Timer trimTimer;

        // worker thread
        MiracastReceiver receiver;
        MiracastReceiverSession session;
        MiracastReceiverConnection connection;
        bool mediaActive;
        bool approved;
        Windows.Media.Core.MediaSource pendingSource;     // video that arrived before approve
        System.Threading.Timer deadTimer;
        System.Threading.Timer listenCheck;
        string lastProblem;    // already reported
        int lastStartTick;     // throttles restarts
        const int PinSeconds = 60; // the sender may give up sooner
        List<Windows.Devices.Radios.Radio> wifiRadios;   // kept so their events keep firing
        volatile bool wifiOff;
        System.Threading.Timer restartTimer;
        bool restartPending;   // wifi just came back, errors until the restart are expected

        public ReceiverContext(EventWaitHandle showSignal)
        {
            settings = Settings.Load();
            try { settings.Save(); } catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); }

            worker = new Worker();

            video = new VideoForm(settings);
            video.EndRequested += () => worker.Post("end cast", EndConnection);
            video.SettingsRequested += OpenSettings;
            video.SessionEnding += () => { exiting = true; ExitThread(); };
            video.ExitRequested += ExitApp;
            IntPtr forceHandle = video.Handle;
            secondLaunch = ThreadPool.RegisterWaitForSingleObject(showSignal,
                (o, timedOut) => Ui("show (second launch)", OpenWindow), null, -1, false);

            Watchdog.Start(worker, video);
            worker.Post("init", Init);
            video.ShowIdle();
            ReportIfStuck("init");

            // free memory when idle, never during a cast or the sound stutters
            trimTimer = new System.Windows.Forms.Timer { Interval = 3000 };
            trimTimer.Tick += (s, e) => { trimTimer.Stop(); if (player == null && prompt == null) Memory.Trim(); };
            video.VisibleChanged += (s, e) => { if (!video.Visible) TrimSoon(); };
            var startupTrim = new System.Windows.Forms.Timer { Interval = 5000 };
            startupTrim.Tick += (s, e) => { startupTrim.Dispose(); if (player == null && prompt == null) Memory.Trim(); };
            startupTrim.Start();
        }

        // the miracast service can hang inside windows, say so instead of starting forever. one check, no polling
        void ReportIfStuck(string op)
        {
            System.Threading.Timer check = null;
            check = new System.Threading.Timer(_ =>
            {
                check.Dispose();
                // a later run of the same op that just started isn't stuck
                if (worker.Op != op || Environment.TickCount - Thread.VolatileRead(ref worker.OpStart) < 10000) return;
                Log.Write(op + " is not answering");
                Ui("stuck", () => ShowProblem("خدمة Miracast في ويندوز لا تستجيب", "أعد تشغيل الحاسوب ثم افتح كوازار مجددًا."));
            }, null, 15000, Timeout.Infinite);
        }

        // worker thread

        void Init()
        {
            try
            {
                receiver = new MiracastReceiver();
                receiver.StatusChanged += OnReceiverStatusChanged;
                WatchWifi();
                ApplySettings();
                StartNewSession();
                CheckStatus(receiver.GetStatus());
            }
            catch (Exception ex)
            {
                Log.Write("receiver init failed: " + ex);
                string msg = Startup.Explain(ex);
                Ui("init error", () => ShowProblem("تعذّر بدء الاستقبال", msg));
            }
        }

        // the receiver doesn't report wifi turned off, the radio does, by event so nothing polls
        void WatchWifi()
        {
            try
            {
                wifiRadios = new List<Windows.Devices.Radios.Radio>();
                var op = Windows.Devices.Radios.Radio.GetRadiosAsync();
                using (var done = new ManualResetEvent(false))
                {
                    op.Completed = (o, st) => { try { done.Set(); } catch (ObjectDisposedException) { } }; // late after a timeout
                    done.WaitOne(5000);
                }
                if (op.Status != Windows.Foundation.AsyncStatus.Completed) { Log.Write("wifi radio: " + op.Status); return; }
                foreach (Windows.Devices.Radios.Radio r in op.GetResults())
                {
                    if (r.Kind != Windows.Devices.Radios.RadioKind.WiFi) continue;
                    r.StateChanged += (s, o) => OnWifiChanged();
                    wifiRadios.Add(r);
                }
                if (wifiRadios.Count == 0) Log.Write("no wifi radio found, wifi off won't be shown");
                wifiOff = WifiIsOff();
            }
            catch (Exception ex) { Log.Write("wifi radio: " + ex.Message); }
        }

        bool WifiIsOff()
        {
            if (wifiRadios == null || wifiRadios.Count == 0) return false;
            // unknown counts as on, better than a wrong wifi off message
            return wifiRadios.TrueForAll(r => r.State == Windows.Devices.Radios.RadioState.Off || r.State == Windows.Devices.Radios.RadioState.Disabled);
        }

        readonly object wifiLock = new object();

        // radio event thread, the screen updates right away even if the worker is busy
        void OnWifiChanged()
        {
            bool off;
            lock (wifiLock)
            {
                off = WifiIsOff();
                if (off == wifiOff) return;
                wifiOff = off;
            }
            Log.Write(off ? "wifi turned off" : "wifi turned on, restarting the receiver");
            string name = settings.DisplayName;
            Ui("wifi", () => { if (off) SetReady(name); else SetStatus("جارٍ تجهيز الاستقبال…"); });
            worker.Post("wifi", () => WifiChanged(off));
        }

        // off only changes the text, on restarts the session once after the adapter wakes up
        void WifiChanged(bool off)
        {
            if (off != wifiOff || off) return; // changed again meanwhile, or nothing to do
            lastProblem = null;
            StopRestart();
            restartPending = true;
            restartTimer = new System.Threading.Timer(_ =>
            {
                worker.Post("wifi restart", () =>
                {
                    restartPending = false;
                    if (!exiting && !wifiOff && connection == null) StartNewSession();
                });
                ReportIfStuck("wifi restart");
            }, null, 5000, Timeout.Infinite); // toggling again re-arms it
        }

        void StopRestart()
        {
            if (restartTimer != null) { restartTimer.Dispose(); restartTimer = null; }
            restartPending = false;
        }

        void ApplySettings()
        {
            MiracastReceiverSettings s = receiver.GetDefaultSettings();
            s.FriendlyName = settings.DisplayName;
            AuthMode mode = settings.Auth;
            s.AuthorizationMethod = mode == AuthMode.Pin ? MiracastReceiverAuthorizationMethod.PinDisplayRequired
                : MiracastReceiverAuthorizationMethod.None; // approve is handled by the app
            MiracastReceiverApplySettingsResult r = receiver.DisconnectAllAndApplySettings(s);
            if (r.Status != MiracastReceiverApplySettingsStatus.Success)
                Log.Write("apply settings (name=\"" + s.FriendlyName + "\", auth=" + mode + "): " + r.Status + ErrText(r.ExtendedError));
        }

        void StartNewSession()
        {
            if (exiting || receiver == null) return;
            DropConnection();
            CloseSession();

            MiracastReceiverSession s = receiver.CreateSession(null);
            s.AllowConnectionTakeover = true;
            s.MaxSimultaneousConnections = 1;
            s.ConnectionCreated += OnConnectionCreated;
            s.MediaSourceCreated += OnMediaSourceCreated;
            s.Disconnected += OnDisconnected;
            session = s;

            lastStartTick = Environment.TickCount;
            MiracastReceiverSessionStartResult r = s.Start();
            string name = settings.DisplayName;
            if (r.Status == MiracastReceiverSessionStartStatus.Success)
            {
                Log.Write("listening as \"" + name + "\" (" + settings.Auth + ")");
                Ui("status", () => SetReady(name));
            }
            else
            {
                CloseSession();
                string why = r.Status + ErrText(r.ExtendedError);
                Log.Write("session start failed: " + why);
                if (wifiOff) Ui("status", () => SetReady(name)); // starts again when wifi is back
                else Ui("start failed", () => ShowProblem("تعذّر بدء الاستقبال",
                    "تأكد من إغلاق أي مستقبل Miracast آخر، ثم أعد فتح التطبيق." + ErrText(r.ExtendedError)));
            }
        }

        void CloseSession()
        {
            if (session == null) return;
            try { session.Dispose(); } catch (Exception ex) { Log.Write("session dispose: " + ex.Message); }
            session = null;
        }

        // stop video and prompt, drop the connection, keep the session
        void DropConnection()
        {
            Watchdog.SetActive(false);
            StopDeadTimer();
            mediaActive = false;
            approved = false;
            pendingSource = null;
            Ui("stop video", StopVideoAndPrompt);
            if (connection != null)
            {
                MiracastReceiverConnection c = connection;
                connection = null;
                try { c.Disconnect(MiracastReceiverDisconnectReason.Finished); } catch (Exception ex) { Log.Write("disconnect: " + ex.Message); }
            }
        }

        // end current cast, keep the session. it goes back to listening by itself
        void EndConnection()
        {
            DropConnection();
            if (listenCheck != null) listenCheck.Dispose();
            listenCheck = new System.Threading.Timer(_ => worker.Post("listen check", () =>
            {
                if (exiting || receiver == null || connection != null) return;
                MiracastReceiverListeningStatus st = receiver.GetStatus().ListeningStatus;
                if (session == null || st == MiracastReceiverListeningStatus.NotListening)
                {
                    Log.Write("receiver not listening after cast (" + st + "), restarting session");
                    StartNewSession();
                }
            }), null, 3000, Timeout.Infinite);
        }

        // drop a connection that never sends video
        void StartDeadTimer(MiracastReceiverConnection conn, int ms)
        {
            StopDeadTimer();
            deadTimer = new System.Threading.Timer(_ => worker.Post("dead check", () =>
            {
                if (conn == connection && !mediaActive)
                {
                    Log.Write("no video after " + ms / 1000 + " s, dropping connection");
                    EndConnection();
                }
            }), null, ms, Timeout.Infinite);
        }

        void StopDeadTimer()
        {
            if (deadTimer != null) { deadTimer.Dispose(); deadTimer = null; }
        }

        // winrt events come on system threads, they go to the worker, old sessions are ignored

        void OnReceiverStatusChanged(MiracastReceiver sender, object args)
        {
            worker.Post("status", () => CheckStatus(sender.GetStatus()));
        }

        // shows wifi or policy problems, restarts the receiver when fixed, at most every 10 s
        void CheckStatus(MiracastReceiverStatus st)
        {
            string problem = null;
            if (st.WiFiStatus == MiracastReceiverWiFiStatus.MiracastNotSupported)
                problem = "تحقق من تشغيل Wi-Fi ومن دعم المحوّل لميزة Miracast ‏(Wi-Fi Direct).";
            else if (st.ListeningStatus == MiracastReceiverListeningStatus.DisabledByPolicy)
                problem = "سياسة ويندوز على هذا الحاسوب تمنع استقبال Miracast.";
            if (problem != null)
            {
                if (wifiOff || restartPending) return; // already says wifi is off or starting
                if (problem == lastProblem) return;
                lastProblem = problem;
                Log.Write("receiver status: listening=" + st.ListeningStatus + ", wifi=" + st.WiFiStatus);
                Ui("status problem", () => ShowProblem("استقبال Miracast غير متاح", problem));
                return;
            }
            bool hadProblem = lastProblem != null;
            lastProblem = null;
            if (session == null && connection == null && !exiting && !wifiOff && !restartPending && Environment.TickCount - lastStartTick > 10000)
            {
                Log.Write("Miracast available (wifi=" + st.WiFiStatus + "), restarting the receiver");
                StartNewSession();
            }
            else if (hadProblem && session != null)
            {
                Log.Write("Miracast available again");
                string name = settings.DisplayName;
                Ui("status", () => SetReady(name));
            }
        }

        void OnConnectionCreated(MiracastReceiverSession sender, MiracastReceiverConnectionCreatedEventArgs args)
        {
            MiracastReceiverConnection conn = args.Connection;
            string pin = args.Pin;
            string name = TransmitterName(conn);
            string mac = TransmitterMac(conn);
            bool ask = settings.Auth == AuthMode.Approve;

            if (settings.IsBlocked(mac))
            {
                Log.Write("refused blocked device " + name + " (" + mac + ")");
                worker.Post("refuse blocked", () =>
                {
                    try { conn.Disconnect(MiracastReceiverDisconnectReason.ConnectionNotAccepted); } catch (Exception ex) { Log.Write("refuse disconnect: " + ex.Message); }
                });
                return;
            }
            Log.Write("connection from " + name + " (" + mac + ")" + (ask ? " (asking to approve)" : string.IsNullOrEmpty(pin) ? " (no PIN)" : " (PIN)"));

            worker.Post("connection created", () =>
            {
                if (sender != session) { DropStale(conn, "connection"); return; }
                connection = conn;
                Watchdog.SetActive(true);
                mediaActive = false;
                approved = !ask;
                pendingSource = null;
                try { conn.InputDevices.Keyboard.TransmitInput = false; } catch { }
                bool needsPin = !ask && !string.IsNullOrEmpty(pin);
                StartDeadTimer(conn, ask || needsPin ? PinSeconds * 1000 : 30000);

                if (ask)
                {
                    // confirmconnection needs the connect app, so hold the video until approve
                    Ui("approve prompt", () =>
                    {
                        var panel = Prompt;
                        panel.ShowApprove(name, mac, ok => worker.Post(ok ? "approve" : "decline", () =>
                    {
                        if (conn != connection) return;
                        Log.Write(ok ? "approved " + name : "declined " + name);
                        if (ok)
                        {
                            approved = true;
                            if (pendingSource != null)
                            {
                                Windows.Media.Core.MediaSource src = pendingSource;
                                pendingSource = null;
                                Ui("start video", () => StartVideo(src, name));
                            }
                            return;
                        }
                        try { conn.Disconnect(MiracastReceiverDisconnectReason.ConnectionNotAccepted); } catch (Exception ex) { Log.Write("decline disconnect: " + ex.Message); }
                        connection = null;
                        EndConnection();
                        }));
                        video.ShowPrompt(panel);
                    });
                }
                if (needsPin)
                {
                    // the popup and the not connected screen count down together
                    int deadline = Environment.TickCount + PinSeconds * 1000;
                    Ui("pin prompt", () =>
                    {
                        var panel = Prompt;
                        panel.ShowPin(name, mac, pin, deadline);
                        video.ShowPrompt(panel);
                    });
                }
                else Ui("status", () => SetStatus("جارٍ الاتصال بـ " + name));
            });
        }

        void OnMediaSourceCreated(MiracastReceiverSession sender, MiracastReceiverMediaSourceCreatedEventArgs args)
        {
            Windows.Media.Core.MediaSource source = args.MediaSource;
            MiracastReceiverConnection conn = args.Connection;
            string name = TransmitterName(conn);
            worker.Post("media source", () =>
            {
                if (sender != session) { DropStale(conn, "media source"); return; }
                StopDeadTimer();
                mediaActive = true;
                if (connection == null) { connection = conn; Watchdog.SetActive(true); }
                if (!approved)
                {
                    pendingSource = source;
                    return;
                }
                Ui("start video", () => StartVideo(source, name));
            });
        }

        void OnDisconnected(MiracastReceiverSession sender, MiracastReceiverDisconnectedEventArgs args)
        {
            MiracastReceiverConnection gone = args.Connection;
            Log.Write("disconnected");
            worker.Post("disconnected", () =>
            {
                if (sender != session) { Log.Write("(disconnect from an old session, ignored)"); return; }
                if (gone != null && connection != null && gone != connection) { Log.Write("(an older connection ended, current one kept)"); return; }
                connection = null; // already gone
                EndConnection();
            });
        }

        // event from a replaced session, drop it so the sender retries
        void DropStale(MiracastReceiverConnection conn, string what)
        {
            Log.Write(what + " arrived on an old session, dropping it so the device retries");
            try { conn.Disconnect(MiracastReceiverDisconnectReason.Finished); } catch { }
        }

        // ui thread

        void StartVideo(Windows.Media.Core.MediaSource source, string name)
        {
            if (prompt != null) prompt.Finish();
            StopVideo();

            player = new MediaPlayer();
            player.CommandManager.IsEnabled = false; // no media overlay or media keys
            player.RealTimePlayback = true;
            player.AutoPlay = true;
            player.MediaFailed += (p, f) => Log.Write("media failed: " + f.Error + " " + f.ErrorMessage + ErrText(f.ExtendedErrorCode));
            player.PlaybackSession.NaturalVideoSizeChanged += (ps, o) => Log.Write("video: " + ps.NaturalVideoWidth + "x" + ps.NaturalVideoHeight);
            player.Source = source;
            Watchdog.UiOp = "start video: attach";
            video.Attach(player, name);
            Watchdog.UiOp = "start video: show";
            video.ShowVideo();
            Watchdog.UiOp = "start video: play";
            player.Play();
            SetStatus("يعرض شاشة " + name);
        }

        void StopVideo()
        {
            video.Detach();
            if (player == null) return;
            video.BackToIdle();
            try { player.Pause(); player.Source = null; player.Dispose(); } catch (Exception ex) { Log.Write("player dispose: " + ex.Message); }
            player = null;
            TrimSoon();
        }

        void TrimSoon()
        {
            trimTimer.Stop();
            trimTimer.Start();
        }

        void StopVideoAndPrompt()
        {
            if (prompt != null) prompt.Cancel();
            StopVideo();
            if (readyName != null) SetReady(readyName); // back to waiting
        }

        // made on demand, disposed when closed
        InlinePrompt Prompt
        {
            get
            {
                if (prompt != null) return prompt;
                var p = new InlinePrompt();
                p.Rejected += () => { Log.Write("PIN window: rejected"); worker.Post("reject", EndConnection); };
                p.Blocked += (mac, name) =>
                {
                    settings.Block(mac, name);
                    Log.Write("blocked " + name + " (" + mac + ")");
                    try { settings.Save(); } catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); }
                };
                return prompt = p;
            }
        }

        // the cast if any, else the not connected screen
        void OpenWindow()
        {
            if (player != null) video.ShowVideo(); else video.ShowIdle();
        }

        // restarts the receiver only if name or mode changed
        void ApplyChanges(string name, AuthMode mode, List<BlockedDevice> blockedList)
        {
            bool restart = name != settings.Name || mode != settings.Auth;
            settings.Name = name;
            settings.Auth = mode;
            settings.BlockedList = blockedList;
            try { settings.Save(); } catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); }
            if (!restart) return;
            worker.Post("apply new settings", () =>
            {
                if (receiver == null) return;
                DropConnection();
                ApplySettings();
                StartNewSession();
            });
        }

        void OpenSettings()
        {
            if (settingsPanel == null)
            {
                settingsPanel = new SettingsPanel(settings);
                settingsPanel.Saved += ApplyChanges;
                settingsPanel.DisplayChanged += () =>
                {
                    video.ApplyWindowOptions();
                    video.SetMute(settings.Muted);
                    try { settings.Save(); } catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); }
                };
            }
            video.ToggleSettings(settingsPanel);
        }

        void ExitApp()
        {
            if (exiting) return;
            exiting = true;
            if (secondLaunch != null) secondLaunch.Unregister(null);
            StopVideoAndPrompt();
            var done = new ManualResetEvent(false);
            worker.Post("exit", () =>
            {
                StopDeadTimer();
                if (listenCheck != null) listenCheck.Dispose();
                if (connection != null) { try { connection.Disconnect(MiracastReceiverDisconnectReason.Finished); } catch { } connection = null; }
                CloseSession();
                StopRestart();
                wifiRadios = null;
                receiver = null;
                done.Set();
            });
            // a call already stuck won't finish, don't make exit wait for it
            bool stuck = worker.Op != null && Environment.TickCount - Thread.VolatileRead(ref worker.OpStart) > 2000;
            if (stuck) Log.Write("exit: receiver is stuck in " + worker.Op + ", not waiting");
            else if (!done.WaitOne(3000)) Log.Write("exit: receiver cleanup did not finish in 3 s");
            video.CloseForReal();
            ExitThread();
        }

        // run on the ui thread
        void Ui(string op, Action a)
        {
            if (exiting || video.IsDisposed) return;
            try
            {
                video.BeginInvoke(new Action(() =>
                {
                    Watchdog.UiOp = op;
                    try { a(); }
                    catch (Exception ex) { Log.Write(op + " error: " + ex); }
                    finally { Watchdog.UiOp = null; }
                }));
            }
            catch (InvalidOperationException) { }
        }

        // detail shows only on the not connected screen
        void SetStatus(string text, string detail = null, bool error = false)
        {
            video.SetIdleText(text, detail, error);
        }

        void SetReady(string name)
        {
            readyName = name;
            if (wifiOff) SetStatus("اتصال Wi-Fi متوقف", "شغّل Wi-Fi لبدء استقبال العرض.", true);
            else SetStatus("بانتظار اتصال الهاتف · «" + name + "»");
        }

        // only on the not connected screen and the tray tooltip, no popups
        void ShowProblem(string title, string detail)
        {
            readyName = null;
            SetStatus(title, detail, true);
        }

        static string TransmitterName(MiracastReceiverConnection c)
        {
            try
            {
                string n = c.Transmitter.Name;
                return string.IsNullOrWhiteSpace(n) ? c.Transmitter.MacAddress : n;
            }
            catch { return "جهاز غير معروف"; }
        }

        static string TransmitterMac(MiracastReceiverConnection c)
        {
            try { return c.Transmitter.MacAddress; }
            catch { return ""; }
        }

        static string ErrText(Exception e)
        {
            return e == null ? "" : " (" + e.Message.Trim() + ", 0x" + e.HResult.ToString("X8") + ")";
        }
    }

    static class Style
    {
        public static readonly Color Accent = Color.FromArgb(255, 125, 25);
        public static readonly Color Danger = Color.FromArgb(200, 50, 50);
        public static readonly Color Neutral = Color.FromArgb(232, 232, 232);
        public static readonly Color GradTop = Color.White;
        public static readonly Color GradBottom = Color.FromArgb(222, 236, 250);
        public static readonly Color Line = Color.FromArgb(196, 212, 232);

        static Image logo, logoWhite;

        static float scale;

        // system dpi, it can't change while the app runs
        public static float Scale()
        {
            if (scale == 0)
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            return scale;
        }

        public static void PaintGradient(Graphics g, Rectangle r)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(r, GradTop, GradBottom, 90f))
                g.FillRectangle(b, r);
        }

        public static Image Logo { get { return logo ?? (logo = LoadImage("logo.png")); } }

        public static Image LogoWhite { get { return logoWhite ?? (logoWhite = LoadImage("logo-white.png")); } }

        static Image LoadImage(string resource)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
                    return new Bitmap(s);
            }
            catch { return new Bitmap(1, 1); }
        }

        public static void Button(Button b, Color back)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = back == Neutral ? Color.FromArgb(30, 30, 30) : Color.White;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(back, back == Neutral ? 0.1f : 0.25f);
            b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(back, 0.05f);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
        }
    }

    // no focus rectangle or default button border
    class FlatButton : Button
    {
        protected override bool ShowFocusCues { get { return false; } }
        public override void NotifyDefault(bool value) { base.NotifyDefault(false); }
    }

    class CleanRadio : RadioButton
    {
        protected override bool ShowFocusCues { get { return false; } }
    }

    class LogoBox : Control
    {
        public ContentAlignment Align = ContentAlignment.MiddleCenter;

        public LogoBox()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Image img = Style.Logo;
            Rectangle box = new Rectangle(Padding.Left, Padding.Top, Width - Padding.Horizontal, Height - Padding.Vertical);
            if (box.Width <= 0 || box.Height <= 0) return;
            float scale = Math.Min(box.Width / (float)img.Width, box.Height / (float)img.Height);
            int w = (int)(img.Width * scale), h = (int)(img.Height * scale);
            int x = Align == ContentAlignment.MiddleLeft ? box.X : Align == ContentAlignment.MiddleRight ? box.Right - w : box.X + (box.Width - w) / 2;
            int y = box.Y + (box.Height - h) / 2;
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            e.Graphics.DrawImage(img, x, y, w, h);
        }
    }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost,
            [MarshalAs(UnmanagedType.IInspectable)] out object target);
    }

    static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("kernel32.dll")]
        public static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct DispatcherQueueOptions
        {
            public int dwSize;
            public int threadType;    // DQTYPE_THREAD_CURRENT = 2
            public int apartmentType; // DQTAT_COM_STA = 2
        }

        [DllImport("CoreMessaging.dll")]
        static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

        static IntPtr dispatcherQueueController; // kept for the life of the process

        // composition needs a dispatcher queue on the ui thread
        public static void EnsureDispatcherQueue()
        {
            if (dispatcherQueueController != IntPtr.Zero) return;
            var o = new DispatcherQueueOptions { dwSize = Marshal.SizeOf(typeof(DispatcherQueueOptions)), threadType = 2, apartmentType = 2 };
            int hr = CreateDispatcherQueueController(o, out dispatcherQueueController);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        }
    }
}
