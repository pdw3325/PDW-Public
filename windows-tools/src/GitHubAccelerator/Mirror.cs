using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace GhAccel
{
    public class MirrorResult
    {
        public string Url;
        public int Ms = -1;
        public int Status = -1;
        public string Note = "";
    }

    public static class Tools
    {
        // 公共加速通道：前缀式，用法为  镜像 + 原始 GitHub 链接
        public static readonly string[] Mirrors = new string[]
        {
            "https://gh-proxy.com/",
            "https://gitproxy.mrhjx.cn/",
            "https://ghproxy.imciel.com/",
            "https://gh-proxy.net/",
            "https://ghproxy.cfd/",
            "https://ghproxy.net/",
        };

        public static readonly int[] ProxyPorts = new int[]
        { 7890, 7897, 7891, 10808, 10809, 1080, 8888, 8080, 20171, 1087, 7899 };

        // ---------- 配置 ----------

        static string ConfigDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GhAccel");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        static string ConfigPath { get { return Path.Combine(ConfigDir, "config.ini"); } }

        public static string GetConfig(string key, string def)
        {
            try
            {
                if (!File.Exists(ConfigPath)) return def;
                foreach (var line in File.ReadAllLines(ConfigPath))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    if (line.Substring(0, i).Trim() == key) return line.Substring(i + 1).Trim();
                }
            }
            catch { }
            return def;
        }

        public static void SetConfig(string key, string val)
        {
            try
            {
                var dict = new Dictionary<string, string>();
                if (File.Exists(ConfigPath))
                {
                    foreach (var line in File.ReadAllLines(ConfigPath))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) dict[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
                }
                dict[key] = val;
                var sb = new StringBuilder();
                foreach (var kv in dict) sb.AppendLine(kv.Key + "=" + kv.Value);
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // ---------- 镜像测速 ----------

        const string ProbeFile = "https://raw.githubusercontent.com/octocat/Hello-World/master/README";

        public static string LastMirrorError = "";

        static void ProbeInto(MirrorResult r)
        {
            // 先 TLS1.3，失败再单独试 1.2（部分地区只放行 1.3）
            foreach (var proto in new SecurityProtocolType[]
            {
                (SecurityProtocolType)3072 | (SecurityProtocolType)12288,
                (SecurityProtocolType)3072
            })
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    ServicePointManager.SecurityProtocol = proto;
                    ServicePointManager.Expect100Continue = false;
                    var req = (HttpWebRequest)WebRequest.Create(r.Url + ProbeFile);
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 8000;
                    req.UserAgent = "Mozilla/5.0 GhAccel/1.0";
                    req.AddRange(0, 255);
                    req.KeepAlive = false;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        int code = (int)resp.StatusCode;
                        int n = 0;
                        using (var s = resp.GetResponseStream())
                        {
                            var buf = new byte[256];
                            try { n = s.Read(buf, 0, buf.Length); } catch { }
                        }
                        sw.Stop();
                        if (code != 200 && code != 206) { r.Note = "HTTP " + code; continue; }
                        if (n <= 0) { r.Note = "无内容"; continue; }
                        r.Ms = (int)sw.ElapsedMilliseconds;
                        r.Status = code;
                        r.Note = "";
                        return;
                    }
                }
                catch (Exception ex) { r.Note = ex.GetType().Name + ": " + ex.Message; }
            }
        }

        public static async Task<List<MirrorResult>> TestMirrorsAsync()
        {
            var items = Mirrors.Select(m => new MirrorResult { Url = m }).ToList();
            var tasks = items.Select(r => Task.Run(() => ProbeInto(r))).ToArray();
            await Task.WhenAll(tasks);
            items.Sort(delegate (MirrorResult a, MirrorResult b)
            {
                bool oa = a.Ms >= 0, ob = b.Ms >= 0;
                if (oa != ob) return oa ? -1 : 1;
                if (a.Ms != b.Ms) return a.Ms.CompareTo(b.Ms);
                return Array.IndexOf(Mirrors, a.Url).CompareTo(Array.IndexOf(Mirrors, b.Url));
            });
            return items;
        }

        public static string ConvertUrl(string url, string mirror)
        {
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(mirror)) return null;
            url = url.Trim();
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
            string lower = url.ToLowerInvariant();
            if (lower.StartsWith("https://gh-proxy.com/") || lower.StartsWith("https://ghfast.top/")) return null;
            if (!lower.StartsWith("https://github.com/") && !lower.StartsWith("http://github.com/") &&
                !lower.Contains("raw.githubusercontent.com") && !lower.Contains("gist.githubusercontent.com") &&
                !lower.Contains("objects.githubusercontent.com")) return null;
            if (lower.StartsWith("http://")) url = "https://" + url.Substring(7);
            return mirror + url;
        }

        // ---------- Git ----------

        public static bool GitAvailable
        {
            get
            {
                try { return RunProcess("git", "--version", 5000).Trim().Length > 0; }
                catch { return false; }
            }
        }

        static string RunProcess(string file, string args, int timeoutMs)
        {
            var psi = new ProcessStartInfo(file, args);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            using (var p = Process.Start(psi))
            {
                string outp = p.StandardOutput.ReadToEnd();
                string err = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                return (outp + err).Trim();
            }
        }

        public static string SetGitMirror(string mirror)
        {
            var sb = new StringBuilder();
            foreach (var m in Mirrors)
                RunProcess("git", "config --global --unset-all url.\"" + m + "https://github.com/\".insteadOf", 8000);
            sb.AppendLine(RunProcess("git", "config --global url.\"" + mirror + "https://github.com/\".insteadOf \"https://github.com/\"", 8000));
            sb.AppendLine("已把 git 的 github.com 地址指向 " + mirror);
            return sb.ToString().Trim();
        }

        public static string ClearGitMirror()
        {
            var sb = new StringBuilder();
            foreach (var m in Mirrors)
            {
                RunProcess("git", "config --global --unset-all url.\"" + m + "https://github.com/\".insteadOf", 8000);
                sb.AppendLine("已移除 " + m);
            }
            return sb.ToString().Trim();
        }

        public static string GitMirrorStatus()
        {
            try { return RunProcess("git", "config --global --get-regexp url\\..*insteadof", 8000); }
            catch { return ""; }
        }

        // ---------- 系统代理 ----------

        const string RegPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

        [System.Runtime.InteropServices.DllImport("wininet.dll", SetLastError = true)]
        static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        static void RefreshWinInet()
        {
            try
            {
                InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); // SETTINGS_CHANGED
                InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); // REFRESH
            }
            catch { }
        }

        public static int DetectProxyPort()
        {
            foreach (var port in ProxyPorts)
            {
                var c = new TcpClient();
                try
                {
                    var t = c.ConnectAsync("127.0.0.1", port);
                    if (t.Wait(350) && c.Connected) return port;
                }
                catch { }
                finally { try { c.Dispose(); } catch { } }
            }
            return 0;
        }

        public static string CurrentSystemProxy()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k == null) return "";
                    object on = k.GetValue("ProxyEnable");
                    object srv = k.GetValue("ProxyServer");
                    if (on != null && Convert.ToInt32(on) == 1 && srv != null) return srv.ToString();
                }
            }
            catch { }
            return "";
        }

        public static void EnableSystemProxy(string server)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RegPath, true))
            {
                if (k == null) throw new Exception("无法写入 Internet Settings");
                k.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
                k.SetValue("ProxyServer", server, RegistryValueKind.String);
                k.SetValue("ProxyOverride", "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.2*;172.30.*;172.31.*;192.168.*;<local>", RegistryValueKind.String);
            }
            RefreshWinInet();
        }

        public static void DisableSystemProxy()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RegPath, true))
            {
                if (k == null) throw new Exception("无法写入 Internet Settings");
                k.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            }
            RefreshWinInet();
        }
    }
}
