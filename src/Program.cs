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
[assembly: AssemblyVersion("1.2.2.0")]
[assembly: AssemblyFileVersion("1.2.2.0")]

namespace WinMira
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--apply-update") return UpdateClient.Apply(args);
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
        public StreamQuality Quality;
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
                else if (key == "quality")
                {
                    StreamQuality quality;
                    if (Enum.TryParse(val, true, out quality) && Enum.IsDefined(typeof(StreamQuality), quality)) s.Quality = quality;
                }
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
                "quality=" + Quality,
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
        UpdateClient availableUpdate;
        RegisteredWaitHandle secondLaunch;
        readonly Worker worker;
        MediaPlayer player;
        volatile bool exiting;
        string readyName;      // null while not listening
        readonly System.Windows.Forms.Timer trimTimer;
        readonly System.Windows.Forms.Timer playbackCheck;
        readonly PlaybackHealth playbackHealth = new PlaybackHealth();
        int playbackId;
        MiracastReceiverConnection playbackConnection;
        StreamQuality? requestedQuality;
        StreamQuality desiredQuality;
        bool qualityPending;
        int qualityAttempts, lastQualityAttempt;
        Windows.Graphics.SizeInt32 originalFormat;
        int originalBitrate;

        // worker thread
        MiracastReceiver receiver;
        MiracastReceiverSession session;
        int sessionId, connectionId;
        Windows.Foundation.TypedEventHandler<MiracastReceiverSession, MiracastReceiverConnectionCreatedEventArgs> connectionCreated;
        Windows.Foundation.TypedEventHandler<MiracastReceiverSession, MiracastReceiverMediaSourceCreatedEventArgs> mediaSourceCreated;
        Windows.Foundation.TypedEventHandler<MiracastReceiverSession, MiracastReceiverDisconnectedEventArgs> disconnected;
        MiracastReceiverConnection connection;
        DateTime preferStableUntil;
        bool receiverSettingsPending;
        bool mediaActive;
        bool approved;
        Windows.Media.Core.MediaSource pendingSource;     // video that arrived before approve
        MiracastReceiverConnection earlyConnection;
        Windows.Media.Core.MediaSource earlySource;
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
            playbackCheck = new System.Windows.Forms.Timer { Interval = 1000 };
            playbackCheck.Tick += (_, __) => CheckPlayback();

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
                    if (!exiting && !wifiOff && connection == null && !ApplyPendingReceiverSettings()) StartNewSession();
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
            try
            {
                var current = receiver.GetCurrentSettings();
                if (current.FriendlyName == s.FriendlyName && current.AuthorizationMethod == s.AuthorizationMethod) return;
            }
            catch (Exception ex) { Log.Write("read receiver settings: " + ex.Message); }
            MiracastReceiverApplySettingsResult r = receiver.DisconnectAllAndApplySettings(s);
            if (r.Status != MiracastReceiverApplySettingsStatus.Success)
                Log.Write("apply settings (name=\"" + s.FriendlyName + "\", auth=" + mode + "): " + r.Status + ErrText(r.ExtendedError));
        }

        void StartNewSession()
        {
            if (exiting || receiver == null) return;
            DropConnection();
            CloseSession();

            int id = sessionId;
            MiracastReceiverSession s = receiver.CreateSession(null);
            s.AllowConnectionTakeover = true;
            s.MaxSimultaneousConnections = 1;
            connectionCreated = (_, args) => OnConnectionCreated(id, args);
            mediaSourceCreated = (_, args) => OnMediaSourceCreated(id, args);
            disconnected = (_, args) => OnDisconnected(id, args);
            s.ConnectionCreated += connectionCreated;
            s.MediaSourceCreated += mediaSourceCreated;
            s.Disconnected += disconnected;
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
            System.Threading.Interlocked.Increment(ref sessionId);
            earlyConnection = null;
            earlySource = null;
            if (session == null) return;
            var previous = session;
            session = null;
            try
            {
                previous.ConnectionCreated -= connectionCreated;
                previous.MediaSourceCreated -= mediaSourceCreated;
                previous.Disconnected -= disconnected;
            }
            catch (Exception ex) { Log.Write("session unsubscribe: " + ex.Message); }
            try { previous.Dispose(); } catch (Exception ex) { Log.Write("session dispose: " + ex.Message); }
        }

        // stop video and prompt, drop the connection, keep the session
        void DropConnection(bool showReady = true)
        {
            System.Threading.Interlocked.Increment(ref connectionId);
            Watchdog.SetActive(false);
            StopDeadTimer();
            mediaActive = false;
            approved = false;
            pendingSource = null;
            int stopped = connectionId;
            Ui("stop video", () =>
            {
                if (stopped == System.Threading.Volatile.Read(ref connectionId)) StopVideoAndPrompt(showReady);
            });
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
            if (ApplyPendingReceiverSettings()) return;
            ScheduleListenCheck();
        }

        void ScheduleListenCheck()
        {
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

        bool ApplyPendingReceiverSettings()
        {
            if (!receiverSettingsPending || receiver == null || exiting || wifiOff) return false;
            receiverSettingsPending = false;
            CloseSession();
            try { ApplySettings(); }
            catch (Exception ex) { Log.Write("apply receiver settings: " + ex); }
            StartNewSession();
            return true;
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

        void OnConnectionCreated(int sessionToken, MiracastReceiverConnectionCreatedEventArgs args)
        {
            if (sessionToken != System.Threading.Volatile.Read(ref sessionId)) return;
            MiracastReceiverConnection conn = args.Connection;
            string pin = args.Pin;

            worker.Post("connection created", () =>
            {
                if (sessionToken != sessionId) return;
                if (SameConnection(conn, connection)) return;
                string name = TransmitterName(conn);
                string mac = TransmitterMac(conn);
                bool ask = settings.Auth == AuthMode.Approve;
                if (settings.IsBlocked(mac))
                {
                    Log.Write("refused blocked device " + name);
                    try { conn.Disconnect(MiracastReceiverDisconnectReason.ConnectionNotAccepted); } catch (Exception ex) { Log.Write("refuse disconnect: " + ex.Message); }
                    return;
                }
                Log.Write("connection from " + name + (ask ? " (approval)" : string.IsNullOrEmpty(pin) ? " (no PIN)" : " (PIN)"));
                int id = System.Threading.Interlocked.Increment(ref connectionId);
                bool replacing = connection != null;
                connection = conn;
                Watchdog.SetActive(true);
                mediaActive = false;
                approved = !ask;
                pendingSource = null;
                try { conn.InputDevices.Keyboard.TransmitInput = false; } catch { }
                bool needsPin = !ask && !string.IsNullOrEmpty(pin);
                StartDeadTimer(conn, ask || needsPin ? PinSeconds * 1000 : 30000);
                if (replacing) Ui("replace cast", () => { if (IsCurrentConnection(id)) StopVideoAndPrompt(false); });

                if (ask)
                {
                    Ui("approve prompt", () =>
                    {
                        if (!IsCurrentConnection(id)) return;
                        var panel = Prompt;
                        panel.ShowApprove(name, mac, ok => worker.Post(ok ? "approve" : "decline", () =>
                    {
                        if (id != connectionId) return;
                        Log.Write(ok ? "approved " + name : "declined " + name);
                        if (ok)
                        {
                            approved = true;
                            if (pendingSource != null)
                            {
                                Windows.Media.Core.MediaSource src = pendingSource;
                                pendingSource = null;
                                QueueVideo(src, conn, name);
                            }
                            else StartDeadTimer(conn, 30000);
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
                    int deadline = Environment.TickCount + PinSeconds * 1000;
                    Ui("pin prompt", () =>
                    {
                        if (!IsCurrentConnection(id)) return;
                        var panel = Prompt;
                        panel.ShowPin(name, mac, pin, deadline);
                        video.ShowPrompt(panel);
                    });
                }
                else Ui("status", () => { if (IsCurrentConnection(id)) SetStatus("جارٍ الاتصال بـ " + name); });
                if (SameConnection(conn, earlyConnection))
                {
                    if (approved) QueueVideo(earlySource, conn, name);
                    else pendingSource = earlySource;
                }
                earlyConnection = null;
                earlySource = null;
            });
        }

        void OnMediaSourceCreated(int sessionToken, MiracastReceiverMediaSourceCreatedEventArgs args)
        {
            if (sessionToken != System.Threading.Volatile.Read(ref sessionId)) return;
            Windows.Media.Core.MediaSource source = args.MediaSource;
            MiracastReceiverConnection conn = args.Connection;
            worker.Post("media source", () =>
            {
                if (sessionToken != sessionId) return;
                if (connection == null)
                {
                    earlyConnection = conn;
                    earlySource = source;
                    return;
                }
                if (!SameConnection(conn, connection)) return;
                if (!approved)
                {
                    pendingSource = source;
                    return;
                }
                QueueVideo(source, connection, TransmitterName(connection));
            });
        }

        void OnDisconnected(int sessionToken, MiracastReceiverDisconnectedEventArgs args)
        {
            MiracastReceiverConnection gone = args.Connection;
            worker.Post("disconnected", () =>
            {
                if (sessionToken != sessionId || connection == null || (gone != null && !SameConnection(gone, connection))) return;
                Log.Write("disconnected");
                connection = null; // already gone
                EndConnection();
            });
        }

        static bool SameConnection(MiracastReceiverConnection left, MiracastReceiverConnection right)
        {
            if (left == null || right == null) return false;
            if (ReferenceEquals(left, right)) return true;
            IntPtr a = IntPtr.Zero, b = IntPtr.Zero;
            try
            {
                a = Marshal.GetIUnknownForObject(left);
                b = Marshal.GetIUnknownForObject(right);
                return a == b;
            }
            finally
            {
                if (a != IntPtr.Zero) Marshal.Release(a);
                if (b != IntPtr.Zero) Marshal.Release(b);
            }
        }

        bool IsCurrentConnection(int id) { return id == System.Threading.Volatile.Read(ref connectionId); }

        void QueueVideo(Windows.Media.Core.MediaSource source, MiracastReceiverConnection conn, string name)
        {
            StopDeadTimer();
            mediaActive = true;
            int id = connectionId;
            bool stable = DateTime.UtcNow < preferStableUntil;
            Ui("start video", () => { if (IsCurrentConnection(id)) StartVideo(source, conn, name, id, stable); });
        }

        // ui thread

        void StartVideo(Windows.Media.Core.MediaSource source, MiracastReceiverConnection conn, string name, int id, bool stable)
        {
            if (prompt != null) prompt.Finish();
            StopVideo();

            try
            {
                var current = new MediaPlayer();
                player = current;
                playbackId = id;
                playbackConnection = conn;
                requestedQuality = null;
                desiredQuality = settings.Quality == StreamQuality.Full1080 && stable ? StreamQuality.Smooth720 : settings.Quality;
                qualityPending = false;
                qualityAttempts = lastQualityAttempt = 0;
                originalFormat = default(Windows.Graphics.SizeInt32);
                originalBitrate = 0;
                playbackHealth.Reset(Environment.TickCount);
                current.CommandManager.IsEnabled = false;
                current.RealTimePlayback = true;
                current.MediaFailed += (_, error) =>
                {
                    string reason = error.Error + " " + error.ErrorMessage + ErrText(error.ExtendedErrorCode);
                    Ui("media failed", () => { if (ReferenceEquals(current, player)) RecoverPlayback(id, reason); });
                };
                current.MediaEnded += (_, __) => Ui("media ended", () =>
                {
                    if (ReferenceEquals(current, player) && IsCurrentConnection(id)) RecoverPlayback(id, "stream ended");
                });
                current.PlaybackSession.NaturalVideoSizeChanged += (ps, _) =>
                {
                    uint width = ps.NaturalVideoWidth, height = ps.NaturalVideoHeight;
                    Log.Write("video: " + width + "x" + height);
                    Ui("video resolution", () =>
                    {
                        if (ReferenceEquals(player, current) && settingsPanel != null) settingsPanel.SetIncomingResolution(width, height);
                    });
                };
                current.Source = source;
                video.Attach(current, name);
                video.ShowVideo();
                current.Play();
                playbackCheck.Start();
            }
            catch (Exception error) { RecoverPlayback(id, "media startup: " + error); }
        }

        void RequestVideoQuality(int id)
        {
            if (playbackConnection == null || qualityPending || requestedQuality == desiredQuality || qualityAttempts >= 4) return;
            int now = Environment.TickCount;
            if (qualityAttempts > 0 && unchecked(now - lastQualityAttempt) < 3000) return;
            qualityAttempts++;
            lastQualityAttempt = now;
            qualityPending = true;
            StreamQuality candidate = desiredQuality;
            try
            {
                var stream = playbackConnection.StreamControl;
                var request = stream.GetVideoStreamSettingsAsync();
                request.Completed = (_, state) => Ui("stream quality", () =>
                {
                    if (player == null || playbackId != id || !IsCurrentConnection(id)) return;
                    if (desiredQuality != candidate) { qualityPending = false; return; }
                    MiracastReceiverVideoStreamSettings format = null;
                    if (state == Windows.Foundation.AsyncStatus.Completed)
                    {
                        try { format = request.GetResults(); }
                        catch (Exception error) { Log.Write("read async stream format: " + error.Message); }
                    }
                    if (format != null) { ApplyVideoQuality(id, candidate, stream, format); return; }

                    // Windows may return no format through the async accessor. The synchronous accessor can block.
                    ThreadPool.QueueUserWorkItem(stateObject =>
                    {
                        MiracastReceiverVideoStreamSettings fallback = null;
                        try { fallback = stream.GetVideoStreamSettings(); }
                        catch (Exception error) { Log.Write("read stream format: " + error.Message); }
                        Ui("stream quality fallback", () => ApplyVideoQuality(id, candidate, stream, fallback));
                    });
                });
            }
            catch (Exception error)
            {
                qualityPending = false;
                if (!exiting && IsCurrentConnection(id)) Log.Write("video quality request: " + error.Message);
            }
        }

        void ApplyVideoQuality(int id, StreamQuality candidate, MiracastReceiverStreamControl stream, MiracastReceiverVideoStreamSettings format)
        {
            if (player == null || playbackId != id || !IsCurrentConnection(id)) return;
            qualityPending = false;
            if (desiredQuality != candidate) return;
            if (format == null)
            {
                if (qualityAttempts == 4) Log.Write("Windows exposes no adjustable Miracast stream format; kept the received resolution");
                return;
            }
            try
            {
                if (format.Size.Width <= 0 || format.Size.Height <= 0) return;
                if (originalFormat.Width == 0) { originalFormat = format.Size; originalBitrate = format.Bitrate; }
                Windows.Graphics.SizeInt32 size;
                int rate;
                if (!PlaybackHealth.LimitFormat(originalFormat, originalBitrate, candidate, out size, out rate)) return;
                if (format.Size.Width == size.Width && format.Size.Height == size.Height && format.Bitrate == rate)
                {
                    requestedQuality = candidate;
                    Log.Write("video already within " + candidate + ": " + format.Size.Width + "x" + format.Size.Height);
                    return;
                }
                format.Size = size;
                format.Bitrate = rate;
                var change = stream.SuggestVideoStreamSettingsAsync(format);
                qualityPending = true;
                change.Completed = (_, outcome) => Ui("quality response", () =>
                {
                    if (player == null || playbackId != id || !IsCurrentConnection(id)) return;
                    qualityPending = false;
                    Log.Write("video quality suggestion " + candidate + " " + size.Width + "x" + size.Height + ", " + rate + " bps: " + outcome);
                    if (outcome == Windows.Foundation.AsyncStatus.Completed) requestedQuality = candidate;
                });
            }
            catch (Exception error) { qualityPending = false; Log.Write("video quality suggestion: " + error.Message); }
        }

        void CheckPlayback()
        {
            if (player == null || !IsCurrentConnection(playbackId)) return;
            try
            {
                var playback = player.PlaybackSession;
                var result = playbackHealth.Observe(Environment.TickCount, playback.PlaybackState, playback.Position);
                if (result == PlaybackCondition.Stalled) { RecoverPlayback(playbackId, "playback stopped progressing"); return; }
                if (result == PlaybackCondition.Slow && desiredQuality == StreamQuality.Full1080 && settings.Quality == StreamQuality.Full1080)
                {
                    desiredQuality = StreamQuality.Smooth720;
                    qualityAttempts = 0;
                }
                if (playback.NaturalVideoWidth > 0 || result == PlaybackCondition.Slow) RequestVideoQuality(playbackId);
            }
            catch (Exception error) { RecoverPlayback(playbackId, "playback status: " + error.Message); }
        }

        void RecoverPlayback(int id, string reason)
        {
            if (exiting || !IsCurrentConnection(id)) return;
            Log.Write("recovering video: " + reason);
            StopVideo();
            SetStatus("تعطّل بث الهاتف", "أُعيد تجهيز المستقبل. اختر اسم الحاسوب مرة أخرى من Smart View.", true);
            worker.Post("recover playback", () =>
            {
                if (id != connectionId || connection == null || exiting) return;
                preferStableUntil = DateTime.UtcNow.AddMinutes(15);
                DropConnection(false);
                if (!ApplyPendingReceiverSettings()) ScheduleListenCheck();
            });
        }

        void StopVideo()
        {
            playbackCheck.Stop();
            playbackConnection = null;
            if (settingsPanel != null) settingsPanel.SetIncomingResolution(0, 0);
            video.Detach();
            if (player == null) return;
            var previous = player;
            player = null;
            video.BackToIdle();
            try { previous.Dispose(); } catch (Exception ex) { Log.Write("player dispose: " + ex.Message); }
            TrimSoon();
        }

        void TrimSoon()
        {
            trimTimer.Stop();
            trimTimer.Start();
        }

        void StopVideoAndPrompt(bool showReady = true)
        {
            if (prompt != null) prompt.Cancel();
            StopVideo();
            if (showReady && readyName != null) SetReady(readyName);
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

        bool ApplyChanges(Settings changes, bool startWithWindows)
        {
            bool receiverChanged = changes.DisplayName != settings.DisplayName || changes.Auth != settings.Auth;
            bool qualityChanged = changes.Quality != settings.Quality;
            try { changes.Save(); }
            catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); return false; }
            settings.Name = changes.Name;
            settings.Auth = changes.Auth;
            settings.BlockedList = changes.BlockedList;
            settings.OnTop = changes.OnTop;
            settings.LockSize = changes.LockSize;
            settings.RememberSize = changes.RememberSize;
            settings.FitPortrait = changes.FitPortrait;
            settings.Muted = changes.Muted;
            settings.Brightness = changes.Brightness;
            settings.Quality = changes.Quality;
            if (!Startup.InTempFolder && startWithWindows != Settings.StartWithWindows) Settings.StartWithWindows = startWithWindows;
            video.PreviewBrightness(null);
            video.ApplyWindowOptions();
            video.SetMute(settings.Muted);
            if (qualityChanged && player != null)
            {
                desiredQuality = changes.Quality;
                qualityAttempts = 0;
                try
                {
                    var playback = player.PlaybackSession;
                    settingsPanel.SetIncomingResolution(playback.NaturalVideoWidth, playback.NaturalVideoHeight);
                }
                catch (Exception error) { Log.Write("resolution display: " + error.Message); }
            }
            if (receiverChanged) worker.Post("apply new settings", () =>
            {
                receiverSettingsPending = true;
                if (connection == null) ApplyPendingReceiverSettings();
                else Ui("receiver settings pending", () => video.SetNotice("سيُطبّق اسم المستقبل وطريقة الاتصال بعد انتهاء البث."));
            });
            return true;
        }

        void OpenSettings()
        {
            if (settingsPanel == null)
            {
                settingsPanel = new SettingsPanel(settings);
                settingsPanel.SaveRequested = ApplyChanges;
                settingsPanel.PreviewBrightness += video.PreviewBrightness;
                settingsPanel.UpdateRequested += UpdateApplication;
                if (player != null)
                {
                    var session = player.PlaybackSession;
                    settingsPanel.SetIncomingResolution(session.NaturalVideoWidth, session.NaturalVideoHeight);
                }
            }
            video.ToggleSettings(settingsPanel);
        }

        async void UpdateApplication()
        {
            bool installing = availableUpdate != null;
            settingsPanel.SetUpdateState(installing ? "جارٍ تنزيل التحديث والتحقق منه…" : "جارٍ التحقق من GitHub…", installing, true);
            try
            {
                if (installing)
                {
                    await availableUpdate.Prepare(Application.ExecutablePath);
                    if (!exiting) ExitApp();
                }
                else
                {
                    availableUpdate = await UpdateClient.Check();
                    if (exiting) return;
                    settingsPanel.SetUpdateState(availableUpdate == null ? "تستخدم أحدث نسخة." : "يتوفر الإصدار " + availableUpdate.Version,
                        availableUpdate != null, false);
                }
            }
            catch (Exception error)
            {
                Log.Write("update: " + error);
                if (exiting) return;
                availableUpdate = null;
                settingsPanel.SetUpdateState(installing ? "تعذّر تثبيت التحديث. تحقّق مجددًا وحاول مرة أخرى."
                    : "تعذّر التحقق من التحديث. تأكّد من اتصال الإنترنت وحاول مجددًا.", false, false);
            }
        }

        void ExitApp()
        {
            if (exiting) return;
            exiting = true;
            if (secondLaunch != null) secondLaunch.Unregister(null);
            StopVideoAndPrompt();
            playbackCheck.Dispose();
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
