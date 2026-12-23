using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DeskIconKeeper
{
    public class MainForm : Form
    {
        static readonly Color Bg = Color.FromArgb(255, 255, 255);
        static readonly Color Page = Color.FromArgb(246, 248, 250);
        static readonly Color Line = Color.FromArgb(208, 215, 222);
        static readonly Color Ink = Color.FromArgb(31, 35, 40);
        static readonly Color Muted = Color.FromArgb(101, 109, 118);
        static readonly Color Green = Color.FromArgb(35, 134, 54);
        static readonly Color GreenText = Color.FromArgb(26, 127, 55);

        readonly Keeper _k = new Keeper();
        SessionGuard _guard;
        List<DeskItem> _items = new List<DeskItem>();

        readonly ListView _list = new ListView();
        readonly Label _status = new Label();
        readonly Label _sysInfo = new Label();
        readonly Label _modeHint = new Label();
        readonly ComboBox _mode = new ComboBox();
        readonly TextBox _log = new TextBox();
        Button _btnHide, _btnShow, _btnApply, _btnRefresh, _btnStash, _btnAdmin;

        bool _busy;

        public MainForm()
        {
            Text = "桌面图标管家 2.0";
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }
            ClientSize = new Size(800, 648);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Page;
            Font = new Font("Microsoft YaHei UI", 9F);

            BuildHeader();
            BuildModeRow();
            BuildButtons();
            BuildList();
            BuildLog();

            Load += delegate
            {
                _guard = SessionGuard.Begin(_k.BaseDir);
                AppendLog(_guard.Message);
                string box = Environment.GetEnvironmentVariable("DESKICON_TEST_ROOT");
                if (!string.IsNullOrEmpty(box)) AppendLog("[测试模式] 沙箱根目录：" + box);
                AppendLog("用户桌面：" + _k.UserDesktopRoot);
                AppendLog("公共桌面：" + _k.PublicDesktopRoot);
                AppendLog("当前隐藏方式：" + ModeName(CurrentMode()) + "（勾选=显示，取消勾选=收起）");
                RefreshList(null);
            };
            FormClosing += delegate
            {
                if (_guard != null)
                {
                    string msg = _guard.Restore();
                    if (msg.Length > 0) AppendLog(msg);
                }
            };
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                AppendLog("异常：" + e.Exception.Message);
            };
        }

        void BuildHeader()
        {
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 120;
            header.BackColor = Bg;
            Controls.Add(header);

            Label t = new Label();
            t.Text = "桌面图标管家";
            t.Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold);
            t.ForeColor = Ink;
            t.AutoSize = true;
            t.Location = new Point(18, 12);
            header.Controls.Add(t);

            Label sub = new Label();
            sub.Text = "一键清空桌面多余图标，勾选列表精确恢复；此电脑、回收站、网络不受影响。";
            sub.ForeColor = Muted;
            sub.AutoSize = true;
            sub.Location = new Point(20, 48);
            header.Controls.Add(sub);

            _status.AutoSize = true;
            _status.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            _status.ForeColor = GreenText;
            _status.Location = new Point(20, 70);
            header.Controls.Add(_status);

            _sysInfo.AutoSize = true;
            _sysInfo.Font = new Font("Microsoft YaHei UI", 8.5F);
            _sysInfo.ForeColor = Muted;
            _sysInfo.Location = new Point(20, 94);
            header.Controls.Add(_sysInfo);

            Panel line = new Panel();
            line.Height = 1;
            line.Dock = DockStyle.Bottom;
            line.BackColor = Line;
            header.Controls.Add(line);
        }

        void BuildModeRow()
        {
            Panel row = new Panel();
            row.Location = new Point(0, 120);
            row.Size = new Size(800, 40);
            row.BackColor = Page;
            Controls.Add(row);

            Label lb = new Label();
            lb.Text = "隐藏方式";
            lb.AutoSize = true;
            lb.ForeColor = Ink;
            lb.Location = new Point(24, 12);
            row.Controls.Add(lb);

            _mode.DropDownStyle = ComboBoxStyle.DropDownList;
            _mode.Location = new Point(96, 8);
            _mode.Size = new Size(268, 26);
            _mode.Items.Add("属性隐藏 H+S（推荐，瞬时完成）");
            _mode.Items.Add("移动到暂存夹（桌面目录真正清空）");
            _mode.SelectedIndex = 0;
            _mode.SelectedIndexChanged += delegate { UpdateModeHint(); };
            row.Controls.Add(_mode);

            _modeHint.AutoSize = true;
            _modeHint.ForeColor = Muted;
            _modeHint.Font = new Font("Microsoft YaHei UI", 8.5F);
            _modeHint.Location = new Point(374, 12);
            row.Controls.Add(_modeHint);
            UpdateModeHint();
        }

        void UpdateModeHint()
        {
            _modeHint.Text = CurrentMode() == HideMode.Attribute
                ? "文件位置不动，仅加“隐藏+系统”双属性，几万个文件也是瞬间"
                : "把文件整体挪到暂存夹（同盘为秒级），桌面目录里不留痕迹";
        }

        HideMode CurrentMode()
        {
            return _mode.SelectedIndex == 1 ? HideMode.Move : HideMode.Attribute;
        }

        static string ModeName(HideMode m)
        {
            return m == HideMode.Move ? "移动到暂存夹" : "属性隐藏 H+S";
        }

        Button MakeButton(string text, int x, int y, int w, int h, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.Cursor = Cursors.Hand;
            b.Font = new Font("Microsoft YaHei UI", 9F, primary ? FontStyle.Bold : FontStyle.Regular);
            if (primary)
            {
                b.BackColor = Green;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderColor = Green;
            }
            else
            {
                b.BackColor = Bg;
                b.ForeColor = Ink;
                b.FlatAppearance.BorderColor = Line;
            }
            Controls.Add(b);
            return b;
        }

        void BuildButtons()
        {
            _btnHide = MakeButton("全部隐藏", 24, 164, 120, 38, true);
            _btnHide.Click += delegate { SetAll(false); };

            _btnShow = MakeButton("全部显示", 154, 164, 120, 38, false);
            _btnShow.Click += delegate { SetAll(true); };

            _btnApply = MakeButton("应用勾选", 284, 164, 120, 38, false);
            _btnApply.Click += delegate { ApplyChecked(); };

            _btnRefresh = MakeButton("刷新列表", 414, 164, 100, 38, false);
            _btnRefresh.Click += delegate { RefreshList("已刷新"); };

            _btnStash = MakeButton("打开暂存夹", 524, 164, 110, 38, false);
            _btnStash.Click += delegate { _k.OpenStash(); };

            _btnAdmin = MakeButton("以管理员重启", 644, 164, 132, 38, false);
            _btnAdmin.Font = new Font("Microsoft YaHei UI", 8.5F);
            _btnAdmin.Click += delegate { RestartElevated(); };
        }

        void BuildList()
        {
            _list.Location = new Point(24, 212);
            _list.Size = new Size(752, 300);
            _list.View = View.Details;
            _list.CheckBoxes = true;
            _list.FullRowSelect = true;
            _list.GridLines = false;
            _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.BackColor = Bg;
            _list.HideSelection = false;
            _list.Columns.Add("名称", 286);
            _list.Columns.Add("类型", 82);
            _list.Columns.Add("来源", 86);
            _list.Columns.Add("隐藏方式", 108);
            _list.Columns.Add("大小", 64);
            _list.Columns.Add("修改时间", 122);
            _list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _list.ItemCheck += delegate(object s, ItemCheckEventArgs e)
            {
                if (_busy) return;
                DeskItem it = _list.Items[e.Index].Tag as DeskItem;
                if (it != null) it.Desired = e.NewValue == CheckState.Checked;
            };

            Controls.Add(_list);
        }

        void BuildLog()
        {
            _log.Location = new Point(24, 520);
            _log.Size = new Size(752, 108);
            _log.Multiline = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.ReadOnly = true;
            _log.BackColor = Bg;
            _log.ForeColor = Muted;
            _log.BorderStyle = BorderStyle.FixedSingle;
            _log.Font = new Font("Consolas", 8.5F);
            _log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(_log);
        }

        void AppendLog(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
            _log.AppendText((_log.TextLength > 0 ? "\r\n" : "") + line);
        }

        void RefreshList(string note)
        {
            _busy = true;
            int idx = _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : 0;
            _list.BeginUpdate();
            _list.Items.Clear();
            _items = _k.Load();
            if (_k.LastError.Length > 0) AppendLog("加载提示：" + _k.LastError);

            int visible = 0;
            foreach (DeskItem it in _items)
            {
                if (it.Visible) visible++;

                ListViewItem lvi = new ListViewItem(it.Name);
                lvi.SubItems.Add(it.IsDir ? "文件夹" : KindOf(it.Name));
                lvi.SubItems.Add(it.Source == "public" ? "公共桌面" : "用户桌面");
                lvi.SubItems.Add(it.Visible ? "—" : ModeName(it.Mode));
                lvi.SubItems.Add(it.IsDir ? "—" : Keeper.HumanSize(it.Size));
                lvi.SubItems.Add(it.Modified > DateTime.MinValue ? it.Modified.ToString("yyyy-MM-dd HH:mm") : "—");
                lvi.Checked = it.Visible;
                lvi.Tag = it;
                if (!it.Visible) lvi.ForeColor = Muted;
                _list.Items.Add(lvi);
            }
            _list.EndUpdate();
            if (idx > 0 && idx < _list.Items.Count) _list.Items[idx].Selected = true;
            _busy = false;

            _status.Text = string.Format("{0}可见 {1} 项，已收起 {2} 项（勾选=显示，取消勾选=收起）",
                (note == null ? "" : note + " · "), visible, _items.Count - visible);

            string sys = "系统当前：" + (_guard != null ? _guard.Before.Describe() : "未知");
            if (_guard != null && _guard.Before.ShowSuperHidden == 1)
                sys += "  → 运行期间已临时关闭“显示受保护的操作系统文件”，退出时还原（届时可能重新显示，建议在文件夹选项里关掉）";
            _sysInfo.Text = sys;
        }

        void SetAll(bool visible)
        {
            HideMode mode = CurrentMode();
            if (!visible)
            {
                int n = 0;
                foreach (DeskItem it in _items) if (it.Visible) n++;
                if (n == 0)
                {
                    AppendLog("桌面本来就是干净的，没有可收起的项目");
                    return;
                }
                DialogResult r = MessageBox.Show(this,
                    string.Format("将收起桌面上的 {0} 项（此电脑 / 回收站 / 网络 不受影响），确定？", n),
                    "确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
                if (r != DialogResult.OK) return;
            }

            string errs = "";
            int done = _k.SetAll(_items, visible, mode, out errs);
            if (_guard != null && !visible) _guard.EnsureSafeHiding();
            AppendLog(string.Format("{0}：成功 {1} 项{2}",
                visible ? "全部显示" : "全部隐藏", done, errs.Length > 0 ? "；未完成：" + errs : ""));
            RefreshList(visible ? "已全部恢复" : "已全部收起");
        }

        void ApplyChecked()
        {
            HideMode mode = CurrentMode();
            int toHide = 0, toShow = 0;
            foreach (DeskItem it in _items)
            {
                if (it.Desired == it.Visible) continue;
                if (it.Desired) toShow++; else toHide++;
            }
            if (toHide == 0 && toShow == 0)
            {
                AppendLog("勾选状态没有变化");
                return;
            }

            string errs = "";
            int done = _k.ApplyDesired(_items, mode, out errs);
            if (_guard != null && toHide > 0) _guard.EnsureSafeHiding();
            AppendLog(string.Format("应用勾选：显示 {0} 项、收起 {1} 项，成功 {2} 项{3}",
                toShow, toHide, done, errs.Length > 0 ? "；未完成：" + errs : ""));
            RefreshList("已应用");
        }

        static string KindOf(string name)
        {
            string e = System.IO.Path.GetExtension(name).ToLowerInvariant();
            if (e == ".lnk") return "快捷方式";
            if (e == ".url") return "网址快捷方式";
            return "文件";
        }

        void RestartElevated()
        {
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                System.Diagnostics.Process.Start(psi);
                Close();
            }
            catch (Exception ex) { AppendLog("提权失败或被取消：" + ex.Message); }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
