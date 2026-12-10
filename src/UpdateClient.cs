using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WinMira
{
    internal sealed class UpdateClient
    {
        const string BaseUrl = "https://raw.githubusercontent.com/itachitama2020/Quasar_TV/main/downloads/";
        const int MaxPackageSize = 20 * 1024 * 1024;
        const string HelperName = "Quasar_TV.Updater.exe";
        static readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        static string HelperPath { get { return Path.Combine(Settings.DataDirectory, "Updater", HelperName); } }

        public Version Version { get; private set; }
        public string Hash { get; private set; }
        public int Length { get; private set; }

        public static Version InstalledVersion { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        public static async Task<UpdateClient> Check()
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
            using (var data = new MemoryStream())
            {
                await Download(BaseUrl + "update.txt", data, 1024, timeout.Token).ConfigureAwait(false);
                var info = Parse(Encoding.UTF8.GetString(data.ToArray()));
                return info.Version > InstalledVersion ? info : null;
            }
        }

        internal static UpdateClient Parse(string text)
        {
            var lines = text.Trim().Split('\n');
            Version version;
            int length;
            if (lines.Length != 3 || !Version.TryParse(lines[0].Trim(), out version) || version.Revision < 0
                || !int.TryParse(lines[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out length)
                || length <= 0 || length > MaxPackageSize || !IsHash(lines[2].Trim()))
                throw new InvalidDataException("Invalid update manifest");
            return new UpdateClient { Version = version, Length = length, Hash = lines[2].Trim() };
        }

        public async Task Prepare(string executable)
        {
            string nonce = Guid.NewGuid().ToString("N");
            string stage = StagePath(executable, nonce);
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40)))
                using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                    await Download(BaseUrl + "Quasar_TV.exe", output, Length, timeout.Token).ConfigureAwait(false);
                if (new FileInfo(stage).Length != Length || !MatchesHash(stage, Hash)
                    || FileVersionInfo.GetVersionInfo(stage).FileVersion != Version.ToString())
                    throw new InvalidDataException("Downloaded executable differs from the update manifest");
                await Task.Run(() => StartHelper(executable, nonce, Hash)).ConfigureAwait(false);
            }
            catch
            {
                TryDelete(stage);
                throw;
            }
        }

        static async Task Download(string url, Stream output, int limit, CancellationToken token)
        {
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Response exceeds size limit");
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                {
                    var buffer = new byte[32768];
                    int count, total = 0;
                    while ((count = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                    {
                        total += count;
                        if (total > limit) throw new InvalidDataException("Response exceeds size limit");
                        await output.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                    }
                }
            }
        }

        static string StagePath(string path, string nonce) { return path + "." + nonce + ".update"; }
        static string ReadyName(string nonce) { return "Local\\Quasar_TV.Update." + nonce; }

        static void StartHelper(string executable, string nonce, string hash)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HelperPath));
            File.Copy(executable, HelperPath, true);
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyName(nonce)))
            using (var parent = Process.GetCurrentProcess())
            using (var helper = Process.Start(new ProcessStartInfo(HelperPath, "--apply-update " + parent.Id + " " + nonce + " " + hash)
                { UseShellExecute = false, CreateNoWindow = true }))
            {
                if (helper == null || !ready.WaitOne(6000)) throw new IOException("Updater could not prepare the replacement");
            }
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool MoveFileEx(string source, string destination, int flags);

        public static int Apply(string[] args)
        {
            int parentId;
            Guid nonce;
            if (args.Length != 4 || !int.TryParse(args[1], out parentId) || !Guid.TryParseExact(args[2], "N", out nonce)
                || !IsHash(args[3]) || !string.Equals(Assembly.GetExecutingAssembly().Location, HelperPath, StringComparison.OrdinalIgnoreCase)) return 1;

            string executable = null, stage = null, backup = null;
            bool replaced = false, readyToSwap = false;
            try
            {
                using (var parent = Process.GetProcessById(parentId))
                using (var ready = EventWaitHandle.OpenExisting(ReadyName(args[2])))
                {
                    executable = parent.MainModule.FileName;
                    stage = StagePath(executable, args[2]);
                    backup = stage + ".bak";
                    if (!MatchesHash(executable, FileHash(HelperPath)) || !MatchesHash(stage, args[3])) return 2;
                    File.Copy(executable, backup, false);
                    ready.Set();
                    readyToSwap = true;
                    if (!parent.WaitForExit(20000)) return 3;
                }

                const int ReplaceExistingAndWriteThrough = 1 | 8;
                if (!MoveFileEx(stage, executable, ReplaceExistingAndWriteThrough))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                replaced = true;
                Relaunch(executable);
                return 0;
            }
            catch (Exception error)
            {
                Log.Write("update install: " + error);
                if (replaced && !MoveFileEx(backup, executable, 1 | 8))
                {
                    Log.Write("update restore failed; previous executable preserved as " + backup);
                    backup = null;
                }
                if (readyToSwap && executable != null) try { Relaunch(executable); } catch (Exception launch) { Log.Write("update relaunch: " + launch.Message); }
                return 4;
            }
            finally
            {
                TryDelete(stage);
                TryDelete(backup);
            }
        }

        static void Relaunch(string executable)
        {
            using (var process = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false }))
                if (process == null) throw new IOException("Could not reopen Quasar_TV");
        }

        static bool IsHash(string text)
        {
            if (text.Length != 64) return false;
            foreach (char c in text) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        static bool MatchesHash(string file, string expected)
        {
            return string.Equals(FileHash(file), expected, StringComparison.OrdinalIgnoreCase);
        }

        static string FileHash(string file)
        {
            using (var sha = SHA256.Create())
            using (var input = File.OpenRead(file)) return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        static void TryDelete(string path)
        {
            if (path != null) try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
