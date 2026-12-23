using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace DeskIconKeeper
{
    public enum HideMode { Attribute = 0, Move = 1 }

    public class DeskItem
    {
        public string Source;          // user / public
        public string Rel;             // 桌面下的相对名（顶层）
        public bool IsDir;
        public long Size;
        public DateTime Modified;
        public bool Visible;           // 当前是否显示在桌面
        public bool Desired;           // UI 勾选状态
        public HideMode Mode;          // 隐藏时采用的方式
        public int OrigAttr = -1;      // 属性模式下的原始属性
        public bool Recorded;

        public string Name
        {
            get
            {
                int i = Rel.LastIndexOf('\\');
                return i < 0 ? Rel : Rel.Substring(i + 1);
            }
        }

        public string Key { get { return Source + "|" + Rel; } }
    }

    public class Rec
    {
        public HideMode Mode;
        public int Attr = -1;
        public string Rel = "";
        public string StashRel = "";
    }

    public class Keeper
    {
        public const int ATTR_HIDDEN = 0x2;
        public const int ATTR_SYSTEM = 0x4;

        readonly string _userRoot;
        readonly string _pubRoot;
        readonly string _stashRoot;
        readonly string _stateFile;
        readonly Dictionary<string, Rec> _recs = new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Rec> _recsByStash = new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase);

        public string LastError = "";

        public string UserDesktopRoot { get { return _userRoot; } }
        public string PublicDesktopRoot { get { return _pubRoot; } }
        public string StashRoot { get { return _stashRoot; } }
        public string BaseDir { get { return Path.GetDirectoryName(_stashRoot); } }
        public string StateFile { get { return _stateFile; } }
        public int RecordCount { get { return _recs.Count; } }

        public Keeper()
        {
            string box = Environment.GetEnvironmentVariable("DESKICON_TEST_ROOT");
            if (!string.IsNullOrEmpty(box))
            {
                _userRoot = Path.Combine(box, "user");
                _pubRoot = Path.Combine(box, "public");
                _stashRoot = Path.Combine(box, "_stash");
            }
            else
            {
                _userRoot = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                _pubRoot = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                _stashRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskIconKeeper\\stash");
            }
            SafeCreateDir(_userRoot);
            SafeCreateDir(_pubRoot);
            SafeCreateDir(_stashRoot);
            _stateFile = Path.Combine(BaseDir, "state.ini");
        }

        // ---------- 记录文件 ----------

        void ReadState()
        {
            _recs.Clear();
            _recsByStash.Clear();
            if (!File.Exists(_stateFile)) return;
            try
            {
                foreach (string line in File.ReadAllLines(_stateFile, Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] p = line.Split('\t');
                    if (p.Length < 3) continue;
                    Rec r = new Rec();
                    r.Mode = p[2] == "M" ? HideMode.Move : HideMode.Attribute;
                    r.Rel = p[1];
                    if (p.Length > 3) { int a; if (int.TryParse(p[3], out a)) r.Attr = a; }
                    if (p.Length > 4) r.StashRel = p[4];
                    _recs[p[0] + "|" + p[1]] = r;
                    if (r.StashRel.Length > 0) _recsByStash[p[0] + "|" + r.StashRel] = r;
                }
            }
            catch (Exception ex) { LastError = "读取记录失败：" + ex.Message; }
        }

        void SaveState()
        {
            try
            {
                SafeCreateDir(BaseDir);
                StringBuilder sb = new StringBuilder();
                sb.Append("# DeskIconKeeper state v2\r\n");
                sb.Append("# src \t rel \t mode(A/M) \t origAttr \t stashRel\r\n");
                foreach (KeyValuePair<string, Rec> kv in _recs)
                {
                    int bar = kv.Key.IndexOf('|');
                    string src = kv.Key.Substring(0, bar);
                    string rel = kv.Key.Substring(bar + 1);
                    sb.Append(src).Append('\t').Append(rel).Append('\t')
                      .Append(kv.Value.Mode == HideMode.Move ? "M" : "A").Append('\t')
                      .Append(kv.Value.Attr).Append('\t').Append(kv.Value.StashRel).Append("\r\n");
                }
                File.WriteAllText(_stateFile, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) { LastError = "写入记录失败：" + ex.Message; }
        }

        Rec GetRec(string key)
        {
            Rec r;
            return _recs.TryGetValue(key, out r) ? r : null;
        }

        // ---------- 枚举 ----------

        public List<DeskItem> Load()
        {
            LastError = "";
            ReadState();
            List<DeskItem> list = new List<DeskItem>();
            Dictionary<string, DeskItem> byKey = new Dictionary<string, DeskItem>(StringComparer.OrdinalIgnoreCase);
            ScanRoot(list, byKey, "user", _userRoot);
            ScanRoot(list, byKey, "public", _pubRoot);
            ScanStash(list, byKey, "user");
            ScanStash(list, byKey, "public");
            return list;
        }

        void ScanRoot(List<DeskItem> list, Dictionary<string, DeskItem> byKey, string source, string root)
        {
            if (!Directory.Exists(root)) return;
            string[] dirs, files;
            try
            {
                dirs = Directory.GetDirectories(root);
                files = Directory.GetFiles(root);
            }
            catch (Exception ex) { LastError = ex.Message; return; }

            foreach (string d in dirs) AddDesktop(list, byKey, source, d, true);
            foreach (string f in files) AddDesktop(list, byKey, source, f, false);
        }

        void AddDesktop(List<DeskItem> list, Dictionary<string, DeskItem> byKey, string source, string path, bool isDir)
        {
            string name = Path.GetFileName(path);
            if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) return;

            DeskItem it = new DeskItem();
            it.Source = source;
            it.Rel = name;
            it.IsDir = isDir;
            it.Modified = SafeTime(path, isDir);
            it.Size = isDir ? 0 : SafeLen(path);

            Rec r = GetRec(it.Key);
            if (r != null)
            {
                it.Recorded = true;
                it.Mode = r.Mode;
                it.OrigAttr = r.Attr;
                it.Visible = false;
            }
            else
            {
                int a = SafeAttr(path);
                bool hs = a > 0 && (a & ATTR_HIDDEN) != 0 && (a & ATTR_SYSTEM) != 0;
                it.Visible = !hs;
                it.Mode = HideMode.Attribute;
            }
            it.Desired = it.Visible;
            list.Add(it);
            byKey[it.Key] = it;
        }

        // 暂存夹里的孤儿（记录丢失也能找回来）
        void ScanStash(List<DeskItem> list, Dictionary<string, DeskItem> byKey, string source)
        {
            string dir = Path.Combine(_stashRoot, source);
            if (!Directory.Exists(dir)) return;
            string[] dirs, files;
            try
            {
                dirs = Directory.GetDirectories(dir);
                files = Directory.GetFiles(dir);
            }
            catch { return; }

            foreach (string d in dirs) AddStash(list, byKey, source, d, true);
            foreach (string f in files) AddStash(list, byKey, source, f, false);
        }

        void AddStash(List<DeskItem> list, Dictionary<string, DeskItem> byKey, string source, string path, bool isDir)
        {
            string name = Path.GetFileName(path);

            DeskItem it = new DeskItem();
            it.Source = source;
            it.IsDir = isDir;
            it.Modified = SafeTime(path, isDir);
            it.Size = isDir ? 0 : SafeLen(path);
            it.Visible = false;
            it.Desired = false;

            Rec r;
            if (_recsByStash.TryGetValue(source + "|" + name, out r) && r.Rel.Length > 0)
            {
                it.Rel = r.Rel;
                it.Mode = r.Mode;
                it.OrigAttr = r.Attr;
                it.Recorded = true;
            }
            else
            {
                it.Rel = name;          // 无记录的孤儿，仍可手工还原
                it.Mode = HideMode.Move;
                it.Recorded = false;
            }

            if (byKey.ContainsKey(it.Key)) return;
            list.Add(it);
            byKey[it.Key] = it;
        }

        // ---------- 隐藏 / 显示 ----------

        string DesktopPath(DeskItem it)
        {
            string root = it.Source == "public" ? _pubRoot : _userRoot;
            return Path.Combine(root, it.Rel);
        }

        public bool SetVisible(DeskItem it, bool visible, HideMode mode)
        {
            LastError = "";
            string path = DesktopPath(it);
            try
            {
                if (visible)
                {
                    bool onDesk = File.Exists(path) || Directory.Exists(path);
                    HideMode used;
                    if (it.Recorded) used = it.Mode;
                    else used = onDesk ? HideMode.Attribute : HideMode.Move;   // 无记录的孤儿优先从暂存夹取回
                    if (used == HideMode.Move) RestoreFromStash(it, path);
                    else ClearHidden(path, it.OrigAttr);

                    _recs.Remove(it.Key);
                    _recsByStash.Remove(it.Source + "|" + it.Rel);
                    it.Visible = true;
                    it.Recorded = false;
                    it.OrigAttr = -1;
                    it.Mode = HideMode.Attribute;
                    SaveState();
                }
                else
                {
                    if (mode == HideMode.Move) MoveToStash(it, path);
                    else HideByAttr(it, path);
                    it.Visible = false;
                    it.Recorded = true;
                }

                string cur = it.Source == "public" ? _pubRoot : _userRoot;
                string now = Path.Combine(cur, it.Rel);
                it.Modified = SafeTime(now, it.IsDir);
                it.Size = it.IsDir ? 0 : SafeLen(now);
                return true;
            }
            catch (Exception ex)
            {
                LastError = it.Name + "：" + Friendly(ex);
                return false;
            }
        }

        void HideByAttr(DeskItem it, string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) throw new IOException("桌面上找不到该项");
            int cur = SafeAttr(path);
            if (cur < 0) throw new IOException("无法读取文件属性");
            File.SetAttributes(path, (FileAttributes)(cur | ATTR_HIDDEN | ATTR_SYSTEM));

            Rec r = new Rec();
            r.Mode = HideMode.Attribute;
            r.Attr = cur;
            r.StashRel = "";
            _recs[it.Key] = r;

            it.OrigAttr = cur;
            it.Mode = HideMode.Attribute;
            SaveState();
        }

        void ClearHidden(string path, int origAttr)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return;
            int cur = SafeAttr(path);
            if (cur < 0) throw new IOException("无法读取文件属性");
            int target = origAttr >= 0 ? origAttr : (cur & ~(ATTR_HIDDEN | ATTR_SYSTEM));
            File.SetAttributes(path, (FileAttributes)target);
        }

        void MoveToStash(DeskItem it, string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) throw new IOException("桌面上找不到该项");
            string destDir = Path.Combine(_stashRoot, it.Source);
            SafeCreateDir(destDir);
            string dest = Path.Combine(destDir, it.Rel);
            string relUsed = it.Rel;
            if (File.Exists(dest) || Directory.Exists(dest))
            {
                dest = UniquePath(dest);
                relUsed = Path.GetFileName(dest);
            }
            Move(path, dest, it.IsDir);

            Rec r = new Rec();
            r.Mode = HideMode.Move;
            r.Attr = SafeAttr(dest);
            r.StashRel = relUsed;
            _recs[it.Key] = r;

            it.Mode = HideMode.Move;
            it.OrigAttr = r.Attr;
            SaveState();
        }

        void RestoreFromStash(DeskItem it, string desktopPath)
        {
            Rec r = GetRec(it.Key);
            string stashRel = (r != null && !string.IsNullOrEmpty(r.StashRel)) ? r.StashRel : it.Rel;
            string src = Path.Combine(_stashRoot, it.Source, stashRel);
            if (!File.Exists(src) && !Directory.Exists(src)) throw new IOException("暂存夹里找不到该项");
            SafeCreateDir(Path.GetDirectoryName(desktopPath));
            string target = UniquePath(desktopPath);
            Move(src, target, it.IsDir);
        }

        public int ApplyDesired(List<DeskItem> list, HideMode mode, out string errors)
        {
            List<string> errs = new List<string>();
            int n = 0;
            foreach (DeskItem it in list)
            {
                if (it.Desired == it.Visible) continue;
                if (SetVisible(it, it.Desired, mode)) n++;
                else errs.Add(LastError);
            }
            if (n > 0) NotifyShell();
            errors = errs.Count == 0 ? "" : string.Join("；", errs.ToArray());
            return n;
        }

        public int SetAll(List<DeskItem> list, bool visible, HideMode mode, out string errors)
        {
            foreach (DeskItem it in list) it.Desired = visible;
            return ApplyDesired(list, mode, out errors);
        }

        // ---------- 工具 ----------

        public static string UniquePath(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path);
            string name = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            if (Directory.Exists(path) && name.Length == 0)
            {
                dir = Path.GetDirectoryName(path);
                name = Path.GetFileName(path);
                ext = "";
            }
            for (int i = 2; i < 10000; i++)
            {
                string cand = Path.Combine(dir, name + " (" + i + ")" + ext);
                if (!File.Exists(cand) && !Directory.Exists(cand)) return cand;
            }
            return Path.Combine(dir, name + " (" + Guid.NewGuid().ToString("N").Substring(0, 6) + ")" + ext);
        }

        static void Move(string src, string dst, bool isDir)
        {
            if (isDir) Directory.Move(src, dst);
            else File.Move(src, dst);
        }

        static void SafeCreateDir(string p)
        {
            try { if (!string.IsNullOrEmpty(p) && !Directory.Exists(p)) Directory.CreateDirectory(p); }
            catch { }
        }

        static int SafeAttr(string path)
        {
            try { return (int)File.GetAttributes(path); }
            catch { return -1; }
        }

        static long SafeLen(string path)
        {
            try { FileInfo fi = new FileInfo(path); return fi.Exists ? fi.Length : 0; }
            catch { return 0; }
        }

        static DateTime SafeTime(string path, bool isDir)
        {
            try
            {
                if (isDir) return Directory.GetLastWriteTime(path);
                return File.GetLastWriteTime(path);
            }
            catch { return DateTime.MinValue; }
        }

        public static string Friendly(Exception ex)
        {
            if (ex is UnauthorizedAccessException) return "权限不足，请点“以管理员重启”";
            if (ex is DirectoryNotFoundException) return "路径不存在";
            if (ex is IOException) return ex.Message;
            return ex.Message;
        }

        public static string HumanSize(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1024L * 1024) return (n / 1024.0).ToString("0.0") + " KB";
            if (n < 1024L * 1024 * 1024) return (n / 1048576.0).ToString("0.0") + " MB";
            return (n / 1073741824.0).ToString("0.00") + " GB";
        }

        public void OpenStash()
        {
            try
            {
                SafeCreateDir(_stashRoot);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + _stashRoot + "\"");
            }
            catch (Exception ex) { LastError = ex.Message; }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);

        public static void NotifyShell()
        {
            try { SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero); }
            catch { }
            try
            {
                SHChangeNotify(0x00001000, 0x0005, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), IntPtr.Zero);
                string pub = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                if (!string.IsNullOrEmpty(pub)) SHChangeNotify(0x00001000, 0x0005, pub, IntPtr.Zero);
            }
            catch { }
        }
    }

    // ---------- 系统“显示类型”记录的读取 / 付写 / 还原 ----------

    public class DisplaySettings
    {
        public const string SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        public int Hidden = -1;          // 1=不显示隐藏文件  2=显示隐藏文件
        public int ShowSuperHidden = -1; // 0=不显示受保护的操作系统文件  1=显示
        public string Source = "";

        public static string TestStore()
        {
            string s = Environment.GetEnvironmentVariable("DESKICON_TEST_REG");
            return string.IsNullOrEmpty(s) ? null : s;
        }

        public static DisplaySettings Capture()
        {
            DisplaySettings s = new DisplaySettings();
            string test = TestStore();
            if (test != null)
            {
                s.Source = "测试存储";
                try
                {
                    if (File.Exists(test))
                    {
                        foreach (string line in File.ReadAllLines(test))
                        {
                            int i = line.IndexOf('=');
                            if (i <= 0) continue;
                            string k = line.Substring(0, i).Trim();
                            int n;
                            if (!int.TryParse(line.Substring(i + 1).Trim(), out n)) continue;
                            if (k == "Hidden") s.Hidden = n;
                            else if (k == "ShowSuperHidden") s.ShowSuperHidden = n;
                        }
                    }
                }
                catch { }
                return s;
            }

            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(SubKey))
                {
                    if (k != null)
                    {
                        s.Hidden = AsInt(k.GetValue("Hidden"), 1);
                        s.ShowSuperHidden = AsInt(k.GetValue("ShowSuperHidden"), 0);
                    }
                }
                s.Source = "注册表";
            }
            catch { s.Source = "读取失败"; }
            return s;
        }

        public static void Apply(int hidden, int superHidden)
        {
            string test = TestStore();
            if (test != null)
            {
                File.WriteAllText(test, "Hidden=" + hidden + "\r\nShowSuperHidden=" + superHidden + "\r\n");
                return;
            }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(SubKey))
            {
                if (k != null)
                {
                    k.SetValue("Hidden", hidden, RegistryValueKind.DWord);
                    k.SetValue("ShowSuperHidden", superHidden, RegistryValueKind.DWord);
                }
            }
        }

        static int AsInt(object o, int def)
        {
            if (o == null) return def;
            try { return Convert.ToInt32(o); } catch { return def; }
        }

        public string Describe()
        {
            string h = Hidden == 2 ? "显示隐藏文件" : (Hidden == 1 ? "不显示隐藏文件" : "未知(" + Hidden + ")");
            string sh = ShowSuperHidden == 1 ? "显示受保护的操作系统文件" : "不显示受保护的操作系统文件";
            return h + "、" + sh;
        }
    }

    // 会话守卫：进入时记录，退出时还原（含崩溃后下次启动补救）
    public class SessionGuard
    {
        public string FilePath = "";
        public DisplaySettings Before;
        public bool Changed;
        public string Message = "";

        public static SessionGuard Begin(string dir)
        {
            SessionGuard g = new SessionGuard();
            g.FilePath = Path.Combine(dir, "displaystate.ini");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch { }

            // 上次没正常退出：先把当时的设置还原回去
            if (File.Exists(g.FilePath))
            {
                int h, sh, ch;
                if (g.ReadSnapshot(out h, out sh, out ch) && ch == 1)
                {
                    try
                    {
                        DisplaySettings.Apply(h, sh);
                        g.Message = "发现上次未正常退出，已还原系统显示设置";
                    }
                    catch { }
                    Keeper.NotifyShell();
                }
                try { File.Delete(g.FilePath); } catch { }
            }

            g.Before = DisplaySettings.Capture();
            g.Changed = false;
            g.SaveSnapshot();
            if (g.Message.Length == 0)
                g.Message = "已记录系统显示设置：" + g.Before.Describe() + "（退出时自动还原）";
            return g;
        }

        // 仅在“显示受保护的操作系统文件”被打开时才需要临时关闭，保证 H+S 一定隐藏
        public bool EnsureSafeHiding()
        {
            if (Before == null) return false;
            if (Before.ShowSuperHidden != 1) return false;
            try
            {
                DisplaySettings.Apply(Before.Hidden, 0);
                Changed = true;
                SaveSnapshot();
                Keeper.NotifyShell();
                return true;
            }
            catch { return false; }
        }

        void SaveSnapshot()
        {
            if (Before == null) return;
            try
            {
                File.WriteAllText(FilePath,
                    "Hidden=" + Before.Hidden + "\r\nShowSuperHidden=" + Before.ShowSuperHidden + "\r\nChanged=" + (Changed ? 1 : 0) + "\r\n",
                    Encoding.UTF8);
            }
            catch { }
        }

        bool ReadSnapshot(out int hidden, out int super, out int changed)
        {
            hidden = -1; super = -1; changed = 0;
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim();
                    int n;
                    if (!int.TryParse(line.Substring(i + 1).Trim(), out n)) continue;
                    if (k == "Hidden") hidden = n;
                    else if (k == "ShowSuperHidden") super = n;
                    else if (k == "Changed") changed = n;
                }
                return hidden >= 0 && super >= 0;
            }
            catch { return false; }
        }

        public string Restore()
        {
            if (Before == null) return "";
            string msg = "";
            try
            {
                if (Changed)
                {
                    DisplaySettings.Apply(Before.Hidden, Before.ShowSuperHidden);
                    Keeper.NotifyShell();
                    msg = "已还原系统显示设置：" + Before.Describe();
                }
                else
                {
                    msg = "系统显示设置未被改动，无需还原";
                }
            }
            catch (Exception ex) { msg = "还原失败：" + ex.Message; }

            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
            Changed = false;
            return msg;
        }
    }
}
