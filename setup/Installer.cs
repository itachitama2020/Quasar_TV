using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyTitle("مثبّت Quasar_TV")]
[assembly: AssemblyCompany("فريق كوازار للبرمجة")]
[assembly: AssemblyProduct("Quasar_TV")]
[assembly: AssemblyCopyright("مبني على WinMira © 2026 AldoTN · GPL-3.0-or-later")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

internal static class Installer
{
    const string AppFile = "Quasar_TV.exe";

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool MoveFileEx(string source, string destination, int flags);

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--stage")
        {
            Install(args[1]);
            return 0;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var form = new SetupForm()) Application.Run(form);
        return 0;
    }

    static string Install(string directory)
    {
        var path = Path.GetFullPath(directory);
        Directory.CreateDirectory(path);
        Unpack("License", Path.Combine(path, "LICENSE.txt"));
        string exe = Path.Combine(path, AppFile);
        Unpack("QuasarApp", exe);
        return exe;
    }

    static void Unpack(string resource, string destination)
    {
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (input == null) throw new InvalidDataException(resource);
                using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    input.CopyTo(output);
            }
            const int ReplaceExisting = 1, WriteThrough = 8;
            if (!MoveFileEx(temporary, destination, ReplaceExisting | WriteThrough))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    static void CreateDesktopShortcut(string executable)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var shellType = Type.GetTypeFromProgID("WScript.Shell", true);
        dynamic shell = Activator.CreateInstance(shellType);
        dynamic shortcut = shell.CreateShortcut(Path.Combine(desktop, "Quasar_TV.lnk"));
        shortcut.TargetPath = executable;
        shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
        shortcut.IconLocation = executable + ",0";
        shortcut.Description = "كوازار لعرض شاشة الهاتف لاسلكيًا";
        shortcut.Save();
    }

    sealed class SetupForm : Form
    {
        readonly TextBox destination;
        readonly Label status;
        readonly CheckBox desktop;
        readonly Button install;
        string installedPath;

        public SetupForm()
        {
            Text = "تثبيت Quasar_TV";
            Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(535, 280);
            Font = new Font("Segoe UI", 10);
            RightToLeft = RightToLeft.Yes;
            BackColor = Color.FromArgb(242, 247, 251);
            var rows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(17) };
            Controls.Add(rows);
            rows.Controls.Add(new Label { Text = "Quasar_TV", AutoSize = true, Font = new Font("Segoe UI", 17, FontStyle.Bold) });
            rows.Controls.Add(new Label { Text = "اختر مجلّد التثبيت على الحاسوب أو على فلاشة.", AutoSize = true });
            var pathRow = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2, RightToLeft = RightToLeft.No };
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            destination = new TextBox { Dock = DockStyle.Fill, RightToLeft = RightToLeft.No, AccessibleName = "مجلّد التثبيت",
                Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Quasar_TV") };
            var browse = new Button { Text = "استعراض…", AutoSize = true };
            browse.Click += (_, __) => Browse();
            pathRow.Controls.Add(destination, 0, 0); pathRow.Controls.Add(browse, 1, 0);
            rows.Controls.Add(pathRow);
            desktop = new CheckBox { Text = "إنشاء اختصار على سطح المكتب", AutoSize = true, Checked = true };
            rows.Controls.Add(desktop);
            status = new Label { Text = "فريق كوازار للبرمجة · مبني على WinMira", AutoSize = true, MaximumSize = new Size(480, 0) };
            rows.Controls.Add(status);
            install = new Button { Text = "تثبيت", AutoSize = true };
            install.Click += (_, __) => InstallOrOpen();
            rows.Controls.Add(install);
            AcceptButton = install;
        }

        void Browse()
        {
            using (var dialog = new FolderBrowserDialog { Description = "اختر المجلّد الذي سيحتوي على مجلّد Quasar_TV" })
            {
                if (Directory.Exists(destination.Text)) dialog.SelectedPath = destination.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    destination.Text = Path.Combine(dialog.SelectedPath, "Quasar_TV");
            }
        }

        void InstallOrOpen()
        {
            if (installedPath != null)
            {
                try { Process.Start(installedPath); Close(); }
                catch (Exception error) { ShowError("تعذّر فتح التطبيق", error); }
                return;
            }
            try { installedPath = Install(destination.Text.Trim()); }
            catch (Exception error) { ShowError("تعذّر التثبيت. اختر مجلّدًا قابلًا للكتابة وأغلق النسخة القديمة إذا كانت تعمل", error); return; }
            status.Text = "اكتمل التثبيت.";
            if (desktop.Checked)
            {
                try { CreateDesktopShortcut(installedPath); }
                catch (Exception error) { ShowError("اكتمل التثبيت وتعذّر إنشاء اختصار سطح المكتب", error); }
            }
            install.Text = "افتح Quasar_TV";
        }

        void ShowError(string message, Exception error)
        {
            var systemError = error as System.ComponentModel.Win32Exception;
            int code = systemError == null ? error.HResult : systemError.NativeErrorCode;
            status.Text = message + " (0x" + code.ToString("X8") + ").";
        }
    }
}
