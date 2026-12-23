using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GhAccel
{
    public class MainForm : Form
    {
        readonly TextBox _log;
        readonly TextBox _link;
        readonly Label _status;
        readonly Label _infoMirror;
        readonly Label _infoProxy;
        readonly Label _infoGit;
        Button _btnGo, _btnRestore, _btnMirror, _btnGit, _btnGitClear, _btnProxy;
        bool _busy;
        bool _looping;   // 自动重连进行中
        bool _stop;      // 用户要求停止

        static readonly Color Accent = Color.FromArgb(35, 134, 54);
        static readonly Color Ink = Color.FromArgb(31, 35, 40);
        static readonly Color Muted = Color.FromArgb(101, 109, 118);
        static readonly Color Line = Color.FromArgb(221, 225, 230);

        public MainForm()
        {
            Text = "GitHub 直连工具";
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }
            ClientSize = new Size(820, 640);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(246, 248, 250);
            AutoScaleMode = AutoScaleMode.Dpi;

            var header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 92;
            header.BackColor = Color.White;
            header.Paint += delegate (object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Line))
                    e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };
            Controls.Add(header);

            var title = new Label();
            title.Text = "GitHub 直连工具";
            title.Font = new Font("Microsoft YaHei UI", 17F, FontStyle.Bold);
            title.ForeColor = Ink;
            title.AutoSize = true;
            title.Location = new Point(22, 12);
            header.Controls.Add(title);

            var sub = new Label();
            sub.Text = "智能选点写 hosts 走直连；网络被阻断时用镜像兜底；已有代理可一键接管系统代理。";
            sub.AutoSize = true;
            sub.ForeColor = Muted;
            sub.Location = new Point(25, 50);
            header.Controls.Add(sub);

            _status = new Label();
            _status.Text = "就绪";
            _status.AutoSize = false;
            _status.Location = new Point(25, 70);
            _status.Size = new Size(760, 18);
            _status.ForeColor = Accent;
            header.Controls.Add(_status);

            _btnGo = MakeButton("一键直连加速", 24, 110, 172, 40, true);
            _btnGo.Click += OnGo;
            _btnMirror = MakeButton("镜像通道测速", 208, 110, 140, 40, false);
            _btnMirror.Click += OnMirrorTest;
            _btnGit = MakeButton("Git 走镜像", 360, 110, 128, 40, false);
            _btnGit.Click += OnGitApply;

            _btnRestore = MakeButton("恢复 hosts", 24, 158, 172, 36, false);
            _btnRestore.Click += OnRestore;
            _btnGitClear = MakeButton("还原 Git 配置", 208, 158, 140, 36, false);
            _btnGitClear.Click += OnGitClear;
            _btnProxy = MakeButton("系统代理：开/关", 360, 158, 128, 36, false);
            _btnProxy.Click += OnProxyToggle;

            var info = new Panel();
            info.BackColor = Color.White;
            info.BorderStyle = BorderStyle.FixedSingle;
            info.Location = new Point(504, 110);
            info.Size = new Size(292, 84);
            info.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Controls.Add(info);

            _infoMirror = MakeInfoLabel(info, 8, "镜像：未测试");
            _infoProxy = MakeInfoLabel(info, 30, "代理：未启用");
            _infoGit = MakeInfoLabel(info, 52, "Git：未配置");

            _link = new TextBox();
            _link.Location = new Point(24, 206);
            _link.Size = new Size(560, 26);
            _link.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _link.Font = new Font("Microsoft YaHei UI", 9.5F);
            _link.Text = "粘贴 GitHub 链接，转成镜像加速链接";
            _link.ForeColor = Muted;
            _link.GotFocus += delegate { if (_link.Text.StartsWith("粘贴")) { _link.Text = ""; _link.ForeColor = Ink; } };
            Controls.Add(_link);

            var btnConvert = MakeButton("生成加速链接", 592, 205, 112, 28, false);
            btnConvert.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnConvert.Click += OnConvert;

            var btnCopy = MakeButton("复制", 712, 205, 84, 28, false);
            btnCopy.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnCopy.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnCopy.Click += OnCopy;

            _log = new TextBox();
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.BackColor = Color.White;
            _log.ForeColor = Color.FromArgb(45, 51, 59);
            _log.BorderStyle = BorderStyle.FixedSingle;
            _log.Font = new Font("Consolas", 9F);
            _log.Location = new Point(24, 246);
            _log.Size = new Size(772, 348);
            _log.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            Controls.Add(_log);

            var foot = new Label();
            foot.Text = "只改写 hosts 中带标记的段落；证书校验不合格的节点一律不写入。";
            foot.AutoSize = true;
            foot.ForeColor = Muted;
            foot.Location = new Point(24, 606);
            foot.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            Controls.Add(foot);

            Load += OnLoad;

            var t = new Timer();
            t.Interval = 1500;
            t.Tick += delegate { RefreshInfo(); };
            t.Start();
        }

        Label MakeInfoLabel(Control parent, int top, string text)
        {
            var l = new Label();
            l.Text = text;
            l.AutoSize = false;
            l.Location = new Point(10, top);
            l.Size = new Size(270, 20);
            l.ForeColor = Ink;
            parent.Controls.Add(l);
            return l;
        }

        Button MakeButton(string text, int x, int y, int w, int h, bool primary)
        {
            var b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = Line;
            b.BackColor = primary ? Accent : Color.White;
            b.ForeColor = primary ? Color.White : Ink;
            b.Font = new Font("Microsoft YaHei UI", 9.5F, primary ? FontStyle.Bold : FontStyle.Regular);
            b.Cursor = Cursors.Hand;
            Controls.Add(b);
            return b;
        }

        void OnLoad(object sender, EventArgs e)
        {
            AppendLog("hosts：" + Engine.HostsPath);
            if (!Engine.IsAdmin)
            {
                _status.Text = "未以管理员运行，写入 hosts 会失败";
                _status.ForeColor = Color.FromArgb(207, 34, 46);
                AppendLog("提示：请右键本程序 → 以管理员身份运行。");
            }
            RefreshInfo();
        }

        void RefreshInfo()
        {
            string m = Tools.GetConfig("mirror", "");
            _infoMirror.Text = "镜像：" + (m.Length > 0 ? new Uri(m).Host : "未测试");

            string p = Tools.CurrentSystemProxy();
            _infoProxy.Text = "系统代理：" + (p.Length > 0 ? p : "未启用");

            string g = Tools.GetConfig("git", "");
            _infoGit.Text = "Git 镜像改写：" + (g.Length > 0 ? "已开启" : "未开启");
        }

        void AppendLog(string line)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(AppendLog), line); return; }
            _log.AppendText(line + "\r\n");
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        void SetBusy(bool busy, string status)
        {
            _busy = busy;
            foreach (var b in new Button[] { _btnGo, _btnRestore, _btnMirror, _btnGit, _btnGitClear, _btnProxy })
                b.Enabled = !busy;
            _btnGo.Text = busy ? "正在处理…" : "一键直连加速";
            _status.ForeColor = Accent;
            if (status != null) _status.Text = status;
        }

        // 自动重连期间：只锁其它按钮，主按钮留作“停止”
        void SetOthersEnabled(bool enabled)
        {
            foreach (var b in new Button[] { _btnRestore, _btnMirror, _btnGit, _btnGitClear, _btnProxy })
                b.Enabled = enabled;
        }

        async Task<bool> CountdownAsync(int seconds, string fmt)
        {
            for (int s = seconds; s > 0; s--)
            {
                if (_stop) return false;
                _status.Text = string.Format(fmt, s);
                await Task.Delay(1000);
            }
            return !_stop;
        }

        // ---------- 一键直连 ----------

        async void OnGo(object sender, EventArgs e)
        {
            if (_looping) { _stop = true; AppendLog("已请求停止，当前动作结束后退出。"); return; }
            if (_busy) return;

            _looping = true;
            _stop = false;
            _busy = true;
            _btnGo.Text = "停止自动重连";
            _btnGo.Enabled = true;
            _btnGo.ForeColor = Color.FromArgb(207, 34, 46);
            SetOthersEnabled(false);
            _status.ForeColor = Accent;

            var swAll = Stopwatch.StartNew();
            bool ok = false;
            int round = 0;
            try
            {
                AppendLog("");
                AppendLog("自动重连已开启：连通后自动停止，期间随时可点「停止自动重连」。");

                while (!_stop)
                {
                    round++;
                    AppendLog("");
                    AppendLog("=== 第 " + round + " 轮，" + DateTime.Now.ToString("HH:mm:ss") + " ===");
                    _status.Text = "第 " + round + " 轮：正在扫描节点…";

                    try
                    {
                        var results = await Engine.ScanAsync(AppendLog);
                        if (_stop) break;
                        Engine.Apply(results);
                        AppendLog("hosts 已更新（" + Engine.Describe(results) + "）。开始页面完整性复测…");

                        for (int k = 1; k <= 3 && !_stop; k++)
                        {
                            _status.Text = "第 " + round + " 轮 · 第 " + k + " 次复测…";
                            var pc = await Engine.PageCheckAsync();
                            AppendLog("复测 " + k + "： " + (pc.Ok ? "通过 — " : "未通过 — ") + pc.Detail);
                            if (pc.Ok) { ok = true; break; }
                            if (k < 3)
                            {
                                _status.ForeColor = Color.FromArgb(207, 34, 46);
                                if (!await CountdownAsync(10, "第 " + round + " 轮第 " + k + " 次未连通，%d 秒后复测（可点按钮停止）")) break;
                                _status.ForeColor = Accent;
                            }
                        }
                    }
                    catch (UnauthorizedAccessException) { throw; }
                    catch (Exception ex)
                    {
                        AppendLog("本轮出错：" + ex.Message + "（不退出，换节点重试）");
                    }

                    if (ok || _stop) break;

                    _status.ForeColor = Color.FromArgb(207, 34, 46);
                    if (!await CountdownAsync(20, "本轮未连通，%d 秒后换节点重扫（可点按钮停止）")) break;
                    _status.ForeColor = Accent;
                }

                swAll.Stop();
                string took = "，用时 " + (swAll.ElapsedMilliseconds / 1000).ToString() + " 秒";
                if (ok)
                {
                    EndLoop();
                    _status.ForeColor = Color.FromArgb(26, 127, 55);
                    _status.Text = "已连通（第 " + round + " 轮）" + took;
                    AppendLog("已连通，自动重连结束。可以打开浏览器访问了（必要时按 Ctrl+F5 强刷）。");
                }
                else
                {
                    _busy = false;
                    _btnGo.Text = "一键直连加速";
                    _btnGo.ForeColor = Color.White;
                    SetOthersEnabled(true);
                    _status.ForeColor = Color.FromArgb(207, 34, 46);
                    _status.Text = "已停止自动重连" + took;
                    AppendLog("已停止自动重连。网络恢复后可再点一次。");
                }
                _btnGo.ForeColor = Color.White;
            }
            catch (UnauthorizedAccessException)
            {
                AppendLog("写入 hosts 失败：需要管理员权限。");
                AppendLog("请右键本程序 → 以管理员身份运行。");
                AppendLog("建议：点「镜像通道测速」后使用镜像链接，或先启动代理客户端再点「系统代理」。");
                EndLoop();
                _status.ForeColor = Color.FromArgb(207, 34, 46);
                _status.Text = "失败：缺少管理员权限";
            }
            catch (Exception ex)
            {
                AppendLog("出错：" + ex.Message);
                EndLoop();
                _status.ForeColor = Color.FromArgb(207, 34, 46);
                _status.Text = "出错：" + ex.Message;
            }
        }

        void EndLoop()
        {
            _looping = false;
            _stop = false;
            _busy = false;
            _btnGo.Text = "一键直连加速";
            _btnGo.ForeColor = Color.White;
            _btnGo.Enabled = true;
            SetOthersEnabled(true);
        }

        void OnRestore(object sender, EventArgs e)
        {
            if (_busy) return;
            try
            {
                Engine.Restore();
                AppendLog("已移除加速段并刷新 DNS，hosts 回到原始状态。");
                SetBusy(false, "已恢复原始 hosts");
            }
            catch (Exception ex)
            {
                AppendLog("恢复失败：" + ex.Message);
                SetBusy(false, "恢复失败");
                _status.ForeColor = Color.FromArgb(207, 34, 46);
            }
        }

        // ---------- 镜像 ----------

        async void OnMirrorTest(object sender, EventArgs e)
        {
            if (_busy) return;
            SetBusy(true, "正在测速镜像通道…");
            try
            {
                AppendLog("");
                AppendLog("测速镜像通道（并发 " + Tools.Mirrors.Length + " 个）…");
                var list = await Tools.TestMirrorsAsync();
                foreach (var m in list)
                    AppendLog(string.Format("{0,-28} {1}", new Uri(m.Url).Host, m.Ms >= 0 ? m.Ms + " ms" : "不可用"));

                var best = list.FirstOrDefault(x => x.Ms >= 0);
                if (best == null)
                {
                    SetBusy(false, "所有镜像不可用");
                    _status.ForeColor = Color.FromArgb(207, 34, 46);
                    return;
                }
                Tools.SetConfig("mirror", best.Url);
                RefreshInfo();
                AppendLog("");
                AppendLog("最优通道：" + best.Url);
                AppendLog("克隆示例：git clone " + best.Url + "https://github.com/用户名/仓库.git");
                SetBusy(false, "已选定通道：" + new Uri(best.Url).Host);
            }
            catch (Exception ex)
            {
                AppendLog("测速失败：" + ex.Message);
                SetBusy(false, "测速失败");
                _status.ForeColor = Color.FromArgb(207, 34, 46);
            }
        }

        void OnGitApply(object sender, EventArgs e)
        {
            if (_busy) return;
            string mirror = Tools.GetConfig("mirror", "");
            if (mirror.Length == 0)
            {
                AppendLog("请先点「镜像通道测速」选定通道。");
                return;
            }
            if (!Tools.GitAvailable)
            {
                AppendLog("未检测到 git 命令，跳过（装好 Git 后再点一次即可）。");
                return;
            }
            try
            {
                string outp = Tools.SetGitMirror(mirror);
                if (outp.Length > 0) AppendLog(outp);
                Tools.SetConfig("git", mirror);
                RefreshInfo();
                AppendLog("现在 git clone / pull 会自动走镜像，推送(push)仍建议临时还原配置。");
            }
            catch (Exception ex) { AppendLog("配置失败：" + ex.Message); }
            RefreshInfo();
        }

        void OnGitClear(object sender, EventArgs e)
        {
            if (_busy) return;
            if (!Tools.GitAvailable) { AppendLog("未检测到 git 命令。"); return; }
            try
            {
                Tools.ClearGitMirror();
                Tools.SetConfig("git", "");
                AppendLog("已移除 git 的镜像改写，恢复官方地址。");
            }
            catch (Exception ex) { AppendLog("还原失败：" + ex.Message); }
            RefreshInfo();
        }

        // ---------- 代理 ----------

        void OnProxyToggle(object sender, EventArgs e)
        {
            if (_busy) return;
            try
            {
                string cur = Tools.CurrentSystemProxy();
                if (cur.Length > 0)
                {
                    Tools.DisableSystemProxy();
                    AppendLog("已关闭系统代理（原 " + cur + "）。");
                }
                else
                {
                    int port = Tools.DetectProxyPort();
                    if (port == 0)
                    {
                        AppendLog("没有检测到本机代理客户端（7890 / 10808 / 1080 等端口都未监听）。");
                        AppendLog("先启动 Clash / v2rayN 之类的客户端，再点这个按钮。");
                    }
                    else
                    {
                        string server = "127.0.0.1:" + port;
                        Tools.EnableSystemProxy(server);
                        AppendLog("已把系统代理设为 " + server + "，浏览器重启后生效。");
                    }
                }
            }
            catch (Exception ex) { AppendLog("代理操作失败：" + ex.Message); }
            RefreshInfo();
        }

        // ---------- 链接转换 ----------

        void OnConvert(object sender, EventArgs e)
        {
            string mirror = Tools.GetConfig("mirror", "");
            if (mirror.Length == 0)
            {
                AppendLog("请先点「镜像通道测速」选定通道。");
                return;
            }
            string conv = Tools.ConvertUrl(_link.Text, mirror);
            if (conv == null)
            {
                AppendLog("只支持 github.com / raw.githubusercontent.com 等 GitHub 链接。");
                return;
            }
            try { Clipboard.SetText(conv); } catch { }
            AppendLog("已复制：" + conv);
            _status.Text = "加速链接已复制到剪贴板";
        }

        void OnCopy(object sender, EventArgs e)
        {
            if (_link.Text.Length > 0 && !_link.Text.StartsWith("粘贴"))
            {
                try { Clipboard.SetText(_link.Text); AppendLog("已复制到剪贴板。"); } catch { }
            }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), "GitHub 直连工具 启动失败");
            }
        }
    }
}
