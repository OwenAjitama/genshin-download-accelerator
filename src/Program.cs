using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GenshinAccelerator
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Contains("--self-test")) { HostsRule.SelfTest(); Console.WriteLine("Hosts self-test passed."); return; }
            if (args.Contains("--probe-test"))
            {
                var result = SpeedTester.Test(Console.WriteLine);
                Console.WriteLine("Baseline: " + (result.Baseline == null ? "timeout" : result.Baseline.ToString()));
                Console.WriteLine("Fastest: " + result.Best.Address + " " + result.Best);
                return;
            }
            bool created;
            using (var instance = new Mutex(true, @"Local\GenshinCDNAccelerator.Native", out created))
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GenshinCDNAccelerator.Show"))
            {
                if (!created) { activate.Set(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var window = new MainWindow(activate)) Application.Run(window);
                instance.ReleaseMutex();
            }
        }

    }

    static class HostsRule
    {
        public const string Domain = "autopatchhk.yuanshen.com";
        const string Marker = "GenshinCDN-Accelerator";
        static readonly string PathName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
        static readonly Encoding Bytes = Encoding.GetEncoding(28591);
        static readonly Regex Own = new Regex(@"(?m)^[ \t]*([0-9.]+)[ \t]+" + Regex.Escape(Domain) + @"[ \t]+#[ \t]*" + Marker + @"[ \t]*\r?$", RegexOptions.IgnoreCase);
        static readonly Regex Foreign = new Regex(@"(?im)^[ \t]*[^#\s]+[ \t]+(?:[^#\r\n]*[ \t]+)?" + Regex.Escape(Domain) + @"(?=[ \t#\r\n]|$)");

        public static string ActiveAddress()
        {
            var match = Own.Match(Bytes.GetString(File.ReadAllBytes(PathName)));
            return match.Success ? match.Groups[1].Value : null;
        }

        public static void Set(string address)
        {
            ChangeFile(PathName, address);
            ProcessRunner.Run("ipconfig.exe", "/flushdns", 5000);
        }

        static void ChangeFile(string path, string address)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var original = new byte[checked((int)file.Length)];
                int position = 0;
                while (position < original.Length)
                {
                    int read = file.Read(original, position, original.Length - position);
                    if (read == 0) throw new IOException("无法完整读取 hosts 文件。");
                    position += read;
                }
                if (original.Length >= 2 && ((original[0] == 255 && original[1] == 254) || (original[0] == 254 && original[1] == 255)))
                    throw new IOException("hosts 文件使用了 UTF-16 编码，无法安全修改。");
                string before = Bytes.GetString(original);
                string after = before;
                foreach (Match match in Own.Matches(before))
                {
                    string line = match.Value.TrimEnd('\r');
                    after = after.Replace("\r\n" + line + "\r\n", "");
                    after = Regex.Replace(after, "(?m)^" + Regex.Escape(line) + @"\r?\n?", "");
                }
                if (!String.IsNullOrEmpty(address))
                {
                    if (Foreign.IsMatch(after)) throw new IOException("hosts 中已有其他原神域名规则，请先检查该规则。");
                    after += "\r\n" + address + " " + Domain + " # " + Marker + "\r\n";
                }
                if (before == after) return;
                try { Write(file, Bytes.GetBytes(after)); }
                catch { Write(file, original); throw; }
            }
        }

        static void Write(FileStream stream, byte[] bytes)
        {
            stream.Position = 0;
            stream.Write(bytes, 0, bytes.Length);
            stream.SetLength(bytes.Length);
            stream.Flush();
        }

        public static void SelfTest()
        {
            string path = Path.GetTempFileName();
            try
            {
                byte[] original = new byte[] {239,187,191,35,32,195,169,13,10,49,50,55,46,48,46,48,46,49,13,10};
                File.WriteAllBytes(path, original);
                ChangeFile(path, "36.131.205.83");
                if (!Own.IsMatch(Bytes.GetString(File.ReadAllBytes(path)))) throw new Exception("Add test failed.");
                ChangeFile(path, "13.35.217.144");
                ChangeFile(path, null);
                if (!original.SequenceEqual(File.ReadAllBytes(path))) throw new Exception("Restore test failed.");
                File.WriteAllText(path, "1.2.3.4 " + Domain);
                bool conflict = false;
                try { ChangeFile(path, "36.131.205.83"); } catch (IOException) { conflict = true; }
                if (!conflict) throw new Exception("Existing rule protection failed.");
            }
            finally { File.Delete(path); }
        }
    }

    static class ProcessRunner
    {
        public static string Run(string executable, string arguments, int timeout)
        {
            using (var process = new Process())
            {
                process.StartInfo = new ProcessStartInfo(executable, arguments) {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                var stdout = new StringBuilder();
                process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) stdout.AppendLine(e.Data); };
                process.ErrorDataReceived += delegate {};
                process.Start();
                process.BeginOutputReadLine(); process.BeginErrorReadLine();
                if (!process.WaitForExit(timeout)) { try { process.Kill(); } catch { } }
                process.WaitForExit();
                return stdout.ToString().Trim();
            }
        }

        public static string Quote(string value) { return "\"" + value.Replace("\"", "\\\"") + "\""; }
    }

    sealed class SpeedResult
    {
        public string Address;
        public double Speed;
        public override string ToString() { return Speed >= 1000000 ? (Speed / 1000000).ToString("F1") + " MB/s" : (Speed / 1000).ToString("F0") + " KB/s"; }
    }

    sealed class TestResult
    {
        public SpeedResult Baseline;
        public SpeedResult Best;
        public string Url;
    }

    static class SpeedTester
    {
        static readonly string ProbeFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "probe-url.txt");
        static readonly string LogFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\miHoYo\Genshin Impact");
        static readonly Regex UrlPattern = new Regex(@"https://" + Regex.Escape(HostsRule.Domain) + @"/[^\s""<>]+", RegexOptions.IgnoreCase);

        static bool IsResourceUrl(string value)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == "https" &&
                   uri.Host.Equals(HostsRule.Domain, StringComparison.OrdinalIgnoreCase) && String.IsNullOrEmpty(uri.Query) && String.IsNullOrEmpty(uri.UserInfo);
        }

        static IEnumerable<string> ProbeUrls()
        {
            var urls = new List<string>();
            if (Directory.Exists(LogFolder))
            {
                foreach (var log in new DirectoryInfo(LogFolder).GetFiles("output_log*" ).OrderByDescending(f => f.LastWriteTime))
                {
                    try
                    {
                        using (var stream = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var reader = new StreamReader(stream))
                            urls.AddRange(UrlPattern.Matches(reader.ReadToEnd()).Cast<Match>().Reverse().Select(m => m.Value.TrimEnd(',')));
                    }
                    catch (IOException) { }
                }
            }
            if (File.Exists(ProbeFile)) urls.Add(File.ReadAllText(ProbeFile).Trim());
            return urls.Where(IsResourceUrl).Distinct().Take(3);
        }

        static bool PublicIPv4(string value)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(value, out ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] != 0 && b[0] != 10 && b[0] != 127 && b[0] < 224 &&
                   !(b[0] == 169 && b[1] == 254) && !(b[0] == 192 && b[1] == 168) && !(b[0] == 172 && b[1] >= 16 && b[1] <= 31);
        }

        static List<string> Candidates()
        {
            var addresses = new List<string> { "36.131.205.83", "13.35.217.144" };
            try { addresses.AddRange(Dns.GetHostAddresses(HostsRule.Domain).Select(ip => ip.ToString())); } catch (SocketException) { }
            // Try domestic DNS resolvers without altering the computer's DNS settings.
            foreach (string server in new [] { "223.5.5.5", "119.29.29.29" })
            {
                try
                {
                    string answer = ProcessRunner.Run("nslookup.exe", "-timeout=2 -retry=1 " + HostsRule.Domain + " " + server, 5000);
                    var matches = Regex.Matches(answer, @"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])");
                    addresses.AddRange(matches.Cast<Match>().Select(m => m.Value).Where(s => s != server));
                }
                catch { }
            }
            return addresses.Where(PublicIPv4).Distinct().Take(8).ToList();
        }

        static SpeedResult Measure(string address, string url)
        {
            string args = "--ipv4 --noproxy * --connect-timeout 4 --max-time 9 --range 0-2097151 --max-filesize 2097152 --silent --output NUL --write-out \"%{http_code}|%{size_download}|%{speed_download}\"";
            if (address != null) args += " --resolve " + ProcessRunner.Quote(HostsRule.Domain + ":443:" + address);
            args += " " + ProcessRunner.Quote(url);
            string output = ProcessRunner.Run("curl.exe", args, 12000);
            var match = Regex.Match(output, @"^(200|206)\|([0-9.]+)\|([0-9.]+)$");
            if (!match.Success) return null;
            double bytes, speed;
            if (!Double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out bytes) ||
                !Double.TryParse(match.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out speed) || bytes < 262144 || speed <= 0) return null;
            return new SpeedResult { Address = address, Speed = speed };
        }

        public static TestResult Test(Action<string> report)
        {
            var urls = ProbeUrls().ToList();
            if (urls.Count == 0) throw new InvalidOperationException("没有找到官方资源测速链接。请在原神开始下载后再试。若旧资源已下线，需要等待游戏产生新的资源下载日志。");
            report("正在查询可用 CDN…");
            var addresses = Candidates();
            foreach (string url in urls)
            {
                report("正在测量当前直连线路…");
                var baseline = Measure(null, url);
                SpeedResult best = null;
                for (int i = 0; i < addresses.Count; i++)
                {
                    string address = addresses[i];
                    report(String.Format("测速 {0}/{1}：{2}", i + 1, addresses.Count, address));
                    var measured = Measure(address, url);
                    if (measured != null && (best == null || measured.Speed > best.Speed)) best = measured;
                }
                if (best != null) { try { File.WriteAllText(ProbeFile, url); } catch { } return new TestResult { Baseline = baseline, Best = best, Url = url }; }
            }
            throw new InvalidOperationException("没有候选 CDN 通过官方资源的 HTTPS 测速。可能是旧版本文件已经下线，请重新进入原神下载页面后再试。");
        }
    }

    sealed class MainWindow : Form
    {
        readonly Color Green = Color.FromArgb(28, 109, 91);
        readonly Color Ink = Color.FromArgb(31, 39, 46);
        readonly Color Muted = Color.FromArgb(95, 106, 113);
        readonly Label status = new Label(), explanation = new Label(), originalSpeed = new Label(), fastSpeed = new Label(), address = new Label(), task = new Label();
        readonly Button on = new Button(), off = new Button();
        readonly CheckBox restart = new CheckBox(), trayMinimize = new CheckBox();
        readonly ProgressBar progress = new ProgressBar();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolStripMenuItem trayOff = new ToolStripMenuItem("关闭加速");
        readonly System.Windows.Forms.Timer activationTimer = new System.Windows.Forms.Timer();
        readonly EventWaitHandle activateEvent;
        readonly string settingsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini");
        readonly Icon appIcon;
        bool busy;

        public MainWindow(EventWaitHandle activate)
        {
            activateEvent = activate;
            Text = "原神下载加速器";
            ClientSize = new Size(650, 555); MinimumSize = new Size(666, 594);
            StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false; ShowInTaskbar = true; BackColor = Color.FromArgb(247, 249, 250);
            Font = new Font("Microsoft YaHei UI", 10F); AutoScaleMode = AutoScaleMode.Dpi;
            appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            Icon = appIcon;

            AddLabel("原神下载加速器", 30, 23, 580, 40, 22, true, Ink);
            AddLabel("官方 CDN 直连测速与加速", 32, 69, 580, 26, 11, false, Muted);

            var card = new Panel { Location = new Point(30, 111), Size = new Size(590, 189), BackColor = Color.White };
            Controls.Add(card);
            Place(card, status, 20, 17, 545, 31, 15, true, Green);
            Place(card, explanation, 20, 53, 545, 44, 10, false, Muted);
            Place(card, originalSpeed, 20, 110, 265, 27, 11, true, Ink);
            Place(card, fastSpeed, 300, 110, 270, 27, 11, true, Green);
            Place(card, address, 20, 147, 545, 25, 10, false, Muted);
            originalSpeed.Text = "原线路  —"; fastSpeed.Text = "最快线路  —";

            StyleButton(on, "开启加速", 30, 321, 285, 55, true);
            StyleButton(off, "关闭加速", 335, 321, 285, 55, false);
            on.Click += StartAcceleration; off.Click += delegate { StopAcceleration(); };

            Place(this, task, 31, 390, 587, 30, 10, false, Muted);
            progress.Location = new Point(30, 421); progress.Size = new Size(590, 8);
            progress.Style = ProgressBarStyle.Marquee; progress.MarqueeAnimationSpeed = 25; progress.Visible = false; Controls.Add(progress);

            AddLabel("设置", 30, 449, 100, 26, 12, true, Ink);
            restart.Text = "开启加速后询问是否重启原神"; restart.Location = new Point(30, 481); restart.Size = new Size(330, 27); restart.Checked = true;
            trayMinimize.Text = "最小化时隐藏到托盘"; trayMinimize.Location = new Point(345, 481); trayMinimize.Size = new Size(275, 27);
            LoadSettings(); restart.CheckedChanged += delegate { SaveSettings(); }; trayMinimize.CheckedChanged += delegate { SaveSettings(); };
            Controls.Add(restart); Controls.Add(trayMinimize);
            AddLabel("仅影响原神香港资源域名。关闭加速或退出程序会恢复原设置。", 30, 520, 590, 25, 9, false, Muted);

            var menu = new ContextMenuStrip();
            menu.Items.Add("打开加速器", null, delegate { ShowWindow(); });
            trayOff.Click += delegate { StopAcceleration(); }; menu.Items.Add(trayOff);
            menu.Items.Add(new ToolStripSeparator()); menu.Items.Add("退出", null, delegate { Close(); });
            tray.Icon = appIcon; tray.Text = "原神下载加速器"; tray.ContextMenuStrip = menu; tray.Visible = true;
            tray.DoubleClick += delegate { ShowWindow(); };
            Resize += delegate { if (WindowState == FormWindowState.Minimized && trayMinimize.Checked) Hide(); };
            activationTimer.Interval = 300; activationTimer.Tick += delegate { if (activateEvent.WaitOne(0)) ShowWindow(); };
            activationTimer.Start();
            FormClosing += BeforeClose;
            Shown += delegate { ShowWindow(); };
            RefreshState();
        }

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(settingsPath)) return;
                foreach (string line in File.ReadAllLines(settingsPath))
                {
                    if (line == "restart=0") restart.Checked = false;
                    if (line == "tray=1") trayMinimize.Checked = true;
                }
            }
            catch { }
        }

        void SaveSettings()
        {
            try { File.WriteAllLines(settingsPath, new [] { "restart=" + (restart.Checked ? "1" : "0"), "tray=" + (trayMinimize.Checked ? "1" : "0") }); } catch { }
        }

        void AddLabel(string text, int x, int y, int width, int height, float size, bool bold, Color color)
        {
            var label = new Label { Text = text }; Place(this, label, x, y, width, height, size, bold, color);
        }

        void Place(Control parent, Label label, int x, int y, int width, int height, float size, bool bold, Color color)
        {
            label.Location = new Point(x, y); label.Size = new Size(width, height);
            label.Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
            label.ForeColor = color; parent.Controls.Add(label);
        }

        void StyleButton(Button button, string text, int x, int y, int width, int height, bool primary)
        {
            button.Text = text; button.Location = new Point(x, y); button.Size = new Size(width, height);
            button.Font = new Font("Microsoft YaHei UI", 13, FontStyle.Bold); button.FlatStyle = FlatStyle.Flat;
            button.BackColor = primary ? Green : Color.White; button.ForeColor = primary ? Color.White : Ink;
            button.FlatAppearance.BorderColor = primary ? Green : Color.FromArgb(183, 194, 192);
            button.FlatAppearance.BorderSize = primary ? 0 : 1; Controls.Add(button);
        }

        void ShowWindow()
        {
            if (!Visible) Show(); WindowState = FormWindowState.Normal; ShowInTaskbar = true;
            BringToFront(); Activate();
        }

        void RefreshState()
        {
            string current = HostsRule.ActiveAddress();
            bool active = current != null;
            status.Text = active ? "●  加速已开启" : "○  加速已关闭";
            status.ForeColor = active ? Green : Muted;
            explanation.Text = active ? "重新进入原神后使用新的资源线路；下载完成请关闭加速。" : "开启后自动测试官方 CDN，只有找到更快的线路才会修改域名解析。";
            address.Text = active ? "当前加速 CDN：" + current : "当前线路：系统自动选择";
            on.Enabled = !busy && !active; off.Enabled = !busy && active; trayOff.Enabled = !busy && active;
            tray.Text = active ? "原神下载加速器 · 加速中" : "原神下载加速器 · 已关闭";
        }

        void SetBusy(bool value)
        {
            busy = value; progress.Visible = value; restart.Enabled = !value; trayMinimize.Enabled = !value;
            RefreshState();
        }

        async void StartAcceleration(object sender, EventArgs e)
        {
            SetBusy(true); status.Text = "正在测速…"; task.Text = "准备测试官方资源线路";
            try
            {
                var info = new Progress<string>(line => { task.Text = line; });
                var test = await Task.Run(() => SpeedTester.Test(line => ((IProgress<string>)info).Report(line)));
                originalSpeed.Text = "原线路  " + (test.Baseline == null ? "超时" : test.Baseline.ToString());
                fastSpeed.Text = "最快线路  " + test.Best.ToString();
                if (test.Baseline != null && test.Best.Speed < test.Baseline.Speed * 1.15)
                {
                    task.Text = "当前线路已足够快，未修改设置。"; return;
                }
                await Task.Run(() => HostsRule.Set(test.Best.Address));
                task.Text = "加速已开启，测速完成。";
                if (restart.Checked) await RestartGameIfRequested();
            }
            catch (Exception ex) { task.Text = "操作未完成，请查看提示。"; MessageBox.Show(this, ex.Message, "原神下载加速器", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            finally { SetBusy(false); }
        }

        async Task RestartGameIfRequested()
        {
            var games = Process.GetProcessesByName("GenshinImpact");
            if (games.Length == 0) return;
            using (var game = games[0])
            {
                if (MessageBox.Show(this, "原神正在运行。现在重启以应用新线路？正在下载的小块资源可能需要重新下载。", "重启原神", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                task.Text = "正在重新启动原神…";
                string exe;
                try { exe = game.MainModule.FileName; }
                catch { task.Text = "无法读取原神程序路径，请通过 HoYoPlay 重新启动。"; return; }
                if (!File.Exists(exe)) { task.Text = "找不到原神程序，请通过 HoYoPlay 重新启动。"; return; }
                await Task.Run(delegate {
                    game.CloseMainWindow();
                    if (!game.WaitForExit(4000)) { game.Kill(); game.WaitForExit(10000); }
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true });
                });
                task.Text = "原神已重新启动，加速已开启。";
            }
        }

        void StopAcceleration()
        {
            if (busy) return;
            try { HostsRule.Set(null); RefreshState(); task.Text = "已恢复原来的自动域名解析。"; }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "关闭加速失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void BeforeClose(object sender, FormClosingEventArgs e)
        {
            if (busy) { e.Cancel = true; ShowWindow(); return; }
            try { if (HostsRule.ActiveAddress() != null) HostsRule.Set(null); }
            catch (Exception ex) { e.Cancel = true; MessageBox.Show(this, ex.Message, "恢复网络设置失败", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            activationTimer.Stop(); tray.Visible = false; tray.Dispose(); appIcon.Dispose();
        }
    }
}
