using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GhAccel
{
    public class DomainSpec
    {
        public readonly string Host;
        public readonly string[] Seeds;
        public DomainSpec(string host, params string[] seeds)
        {
            Host = host;
            Seeds = seeds;
        }
    }

    public class ProbeResult
    {
        public string Host;
        public string Ip;
        public int Latency = -1;
        public bool TlsOk;
    }

    public static class Engine
    {
        public const string BlockBegin = "# ==== GitHub Accelerator begin (auto generated) ====";
        public const string BlockEnd = "# ==== GitHub Accelerator end ====";

        // 只覆盖真正需要的入口，候选少一点、连接轻一点，避免触发中间网络的风控
        public static readonly DomainSpec[] Domains = new DomainSpec[]
        {
            new DomainSpec("github.com", "140.82.112.3", "140.82.113.3", "140.82.114.3", "140.82.116.3", "140.82.121.3", "20.205.243.166", "20.27.177.113"),
            new DomainSpec("api.github.com", "140.82.112.6", "140.82.113.6", "140.82.114.6", "20.205.243.168"),
            new DomainSpec("gist.github.com", "140.82.112.3", "140.82.113.3", "20.205.243.166"),
            new DomainSpec("raw.githubusercontent.com", "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133"),
            new DomainSpec("codeload.github.com", "140.82.112.9", "140.82.113.9", "185.199.108.133", "185.199.111.133"),
            new DomainSpec("objects.githubusercontent.com", "185.199.108.133", "185.199.109.133", "185.199.110.133"),
            new DomainSpec("github.githubassets.com", "185.199.108.154", "185.199.109.154", "185.199.110.154", "185.199.111.154"),
            new DomainSpec("avatars.githubusercontent.com", "185.199.108.133", "185.199.109.133"),
            new DomainSpec("camo.githubusercontent.com", "185.199.108.133", "185.199.109.133"),
            new DomainSpec("user-images.githubusercontent.com", "185.199.108.133", "185.199.109.133"),
            new DomainSpec("github.io", "185.199.108.153", "185.199.109.153", "185.199.110.153", "185.199.111.153"),
        };

        const int MaxCandidates = 8;   // 每个域名最多测 8 个候选（DNS / 社区表 / 内置各取最多 3 个）
        const int MaxTlsTries = 4;     // 最多对前 4 个候选做证书校验
        static readonly SemaphoreSlim Gate = new SemaphoreSlim(16);

        static readonly string[] DnsJsonEndpoints = new string[]
        {
            "http://223.5.5.5/resolve?name={0}&type=A",
            "https://dns.alidns.com/resolve?name={0}&type=A",
        };

        static readonly string[] CommunityLists = new string[]
        {
            "https://cdn.jsdelivr.net/gh/521xueweihan/GitHub520@main/hosts",
        };

        public static string HostsPath
        {
            get { return Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts"); }
        }

        public static bool IsAdmin
        {
            get
            {
                try
                {
                    var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                    var p = new System.Security.Principal.WindowsPrincipal(id);
                    return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                }
                catch { return false; }
            }
        }

        // ---------- 基础网络 ----------

        static void InitNet()
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768; } catch { }
            ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(delegate { return true; });
            ServicePointManager.DefaultConnectionLimit = 32;
            ServicePointManager.Expect100Continue = false;
        }

        public static string HttpGet(string url, int timeoutMs)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) GhAccel/1.0";
                req.Accept = "application/dns-json, application/json, text/plain, */*";
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch { return null; }
        }

        static bool IsIpv4(string s)
        {
            IPAddress a;
            return IPAddress.TryParse(s, out a) && a.AddressFamily == AddressFamily.InterNetwork;
        }

        static List<string> QueryDns(string host)
        {
            var ips = new List<string>();
            foreach (var tpl in DnsJsonEndpoints)
            {
                string body = HttpGet(string.Format(tpl, host), 2500);
                if (string.IsNullOrEmpty(body)) continue;
                foreach (Match m in Regex.Matches(body, "\"data\"\\s*:\\s*\"([0-9]{1,3}(?:\\.[0-9]{1,3}){3})\""))
                    if (IsIpv4(m.Groups[1].Value)) ips.Add(m.Groups[1].Value);
                if (ips.Count > 0) break;
            }
            return ips;
        }

        static Dictionary<string, List<string>> FetchCommunity(Action<string> log)
        {
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var url in CommunityLists)
            {
                string text = HttpGet(url, 5000);
                if (string.IsNullOrEmpty(text)) continue;
                int n = 0;
                foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    var parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2 || !IsIpv4(parts[0])) continue;
                    string h = parts[1].TrimEnd('.').ToLowerInvariant();
                    List<string> list;
                    if (!map.TryGetValue(h, out list)) { list = new List<string>(); map[h] = list; }
                    if (!list.Contains(parts[0])) list.Add(parts[0]);
                    n++;
                }
                if (n > 0) { log(string.Format("已加载社区节点表 {0} 条", n)); break; }
            }
            return map;
        }

        static async Task<int> PingTcpAsync(string ip)
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            var sw = Stopwatch.StartNew();
            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                var connect = sock.ConnectAsync(IPAddress.Parse(ip), 443);
                if (await Task.WhenAny(connect, Task.Delay(1800)).ConfigureAwait(false) != connect) return -1;
                await connect.ConfigureAwait(false);
                sw.Stop();
                return (int)sw.ElapsedMilliseconds;
            }
            catch { return -1; }
            finally
            {
                try { sock.Dispose(); } catch { }
                Gate.Release();
            }
        }

        // ---------- 证书可信度 ----------

        // 先试 TLS1.3（部分地区只放行 1.3），失败再退回 1.2
        static readonly SslProtocols[] TlsModes = new SslProtocols[] { (SslProtocols)12288, (SslProtocols)3072 };

        static X509Certificate2 As2(X509Certificate cert)
        {
            if (cert == null) return null;
            var c2 = cert as X509Certificate2;
            if (c2 == null)
            {
                try { c2 = new X509Certificate2(cert); } catch { return null; }
            }
            return c2;
        }

        static bool SanMatches(X509Certificate cert, string host)
        {
            var c2 = As2(cert);
            if (c2 == null) return false;
            string all = c2.Subject + "|";
            try
            {
                if (c2.Extensions["2.5.29.17"] != null)
                    all += c2.Extensions["2.5.29.17"].Format(false) + "|";
            }
            catch { }
            if (all.IndexOf(host, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            int idx = host.IndexOf('.');
            if (idx > 0 && all.IndexOf("*" + host.Substring(idx), StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static readonly string[] TrustedIssuers = new string[]
        {
            "DigiCert", "Sectigo", "GlobalSign", "Let's Encrypt", "Amazon", "Google Trust",
            "Entrust", "Certum", "Buypass", "USERTrust", "COMODO", "ZeroSSL", "SSL.com"
        };

        static bool CertTrusted(X509Certificate cert, string host)
        {
            var c2 = As2(cert);
            if (c2 == null) return false;
            if (DateTime.Now > c2.NotAfter || DateTime.Now < c2.NotBefore) return false;
            if (!SanMatches(cert, host)) return false;

            using (var chain = new X509Chain())
            {
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                if (chain.Build(c2)) return true;
                foreach (var st in chain.ChainStatus)
                {
                    if (st.Status != X509ChainStatusFlags.NoError &&
                        st.Status != X509ChainStatusFlags.RevocationStatusUnknown &&
                        st.Status != X509ChainStatusFlags.OfflineRevocation) return false;
                }
                foreach (var ca in TrustedIssuers)
                    if (c2.Issuer.IndexOf(ca, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                return false;
            }
        }

        static async Task<X509Certificate2> TlsConnectAsync(string ip, string host, int connectMs, int handshakeMs)
        {
            foreach (var mode in TlsModes)
            {
                Socket sock = null;
                try
                {
                    sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    var connect = sock.ConnectAsync(IPAddress.Parse(ip), 443);
                    if (await Task.WhenAny(connect, Task.Delay(connectMs)).ConfigureAwait(false) != connect) return null;
                    await connect.ConfigureAwait(false);

                    var ssl = new SslStream(new NetworkStream(sock, false), false,
                        new RemoteCertificateValidationCallback(delegate { return true; }));
                    var at = ssl.AuthenticateAsClientAsync(host, null, mode, false);
                    if (await Task.WhenAny(at, Task.Delay(handshakeMs)).ConfigureAwait(false) != at) { ssl.Dispose(); return null; }
                    await at.ConfigureAwait(false);
                    if (!ssl.IsAuthenticated) { ssl.Dispose(); return null; }
                    var c2 = As2(ssl.RemoteCertificate);
                    ssl.Dispose();
                    if (c2 == null) return null;
                    sock.Dispose();
                    return c2;
                }
                catch { }
                finally { try { if (sock != null) sock.Dispose(); } catch { } }
            }
            return null;
        }

        static async Task<bool> HandshakeAsync(string ip, string host)
        {
            var c2 = await TlsConnectAsync(ip, host, 2500, 3000).ConfigureAwait(false);
            if (c2 == null) return false;
            return CertTrusted(c2, host);
        }

        // 真实 HTTP 验证：走指定 IP + 正确 SNI，拿回状态码
        public static async Task<int> HttpStatusAsync(string ip, string host, string path, int timeoutMs)
        {
            foreach (var mode in TlsModes)
            {
                Socket sock = null;
                try
                {
                    sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    var connect = sock.ConnectAsync(IPAddress.Parse(ip), 443);
                    if (await Task.WhenAny(connect, Task.Delay(timeoutMs)).ConfigureAwait(false) != connect) continue;
                    await connect.ConfigureAwait(false);

                    using (var ssl = new SslStream(new NetworkStream(sock, false), false,
                        new RemoteCertificateValidationCallback(delegate { return true; })))
                    {
                        var at = ssl.AuthenticateAsClientAsync(host, null, mode, false);
                        if (await Task.WhenAny(at, Task.Delay(timeoutMs)).ConfigureAwait(false) != at) continue;
                        await at.ConfigureAwait(false);

                        byte[] req = Encoding.ASCII.GetBytes(
                            "GET " + path + " HTTP/1.1\r\nHost: " + host +
                            "\r\nUser-Agent: GhAccel/1.0\r\nAccept: */*\r\nConnection: close\r\n\r\n");
                        await ssl.WriteAsync(req, 0, req.Length).ConfigureAwait(false);
                        await ssl.FlushAsync().ConfigureAwait(false);

                        var buf = new byte[64];
                        var read = ssl.ReadAsync(buf, 0, buf.Length);
                        if (await Task.WhenAny(read, Task.Delay(timeoutMs)).ConfigureAwait(false) != read) continue;
                        int n = await read.ConfigureAwait(false);
                        if (n <= 0) continue;
                        string line = Encoding.ASCII.GetString(buf, 0, n);
                        var m = Regex.Match(line, "HTTP/1\\.[01] (\\d{3})");
                        if (m.Success) return int.Parse(m.Groups[1].Value);
                    }
                }
                catch { }
                finally { try { if (sock != null) sock.Dispose(); } catch { } }
            }
            return -1;
        }

        // ---------- 官方 IP 段（防中间人） ----------

        static List<uint[]> _ranges;

        static readonly string[] FallbackRanges = new string[]
        {
            "140.82.112.0/20", "143.55.64.0/20", "185.199.108.0/22", "192.30.252.0/22",
            "20.205.243.0/24", "20.27.177.0/24", "20.200.245.0/24", "20.201.28.0/24",
            "20.233.83.0/24", "20.243.69.0/24", "20.175.192.0/18"
        };

        static uint ToUint(string ip)
        {
            var b = IPAddress.Parse(ip).GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        static uint[] ParseCidr(string cidr)
        {
            var parts = cidr.Split('/');
            if (parts.Length != 2) return null;
            var ip = IPAddress.Parse(parts[0]);
            if (ip.AddressFamily != AddressFamily.InterNetwork) return null;
            int bits = int.Parse(parts[1]);
            uint mask = bits == 0 ? 0u : (0xFFFFFFFFu << (32 - bits));
            return new uint[] { ToUint(parts[0]) & mask, mask };
        }

        static List<uint[]> LoadRanges(Action<string> log)
        {
            var list = new List<uint[]>();
            string body = HttpGet("https://api.github.com/meta", 7000);
            if (!string.IsNullOrEmpty(body))
            {
                // 只取 GitHub 自己的前段服务网段，忽略 actions 那几千条 Azure 网段
                foreach (var key in new string[] { "web", "api", "git", "pages", "hooks", "import" })
                {
                    var block = Regex.Match(body, "\"" + key + "\"\\s*:\\s*\\[([^\\]]*)\\]");
                    if (!block.Success) continue;
                    foreach (Match m in Regex.Matches(block.Groups[1].Value, "\"([0-9]{1,3}(?:\\.[0-9]{1,3}){3}/[0-9]{1,2})\""))
                    {
                        var r = ParseCidr(m.Groups[1].Value);
                        if (r != null) list.Add(r);
                    }
                }
            }
            if (list.Count == 0)
            {
                foreach (var c in FallbackRanges)
                {
                    var r = ParseCidr(c);
                    if (r != null) list.Add(r);
                }
                log("未能读取官方网段清单，改用内置网段白名单");
            }
            return list;
        }

        static bool InOfficialRange(string ip)
        {
            if (_ranges == null) return true;
            uint v = ToUint(ip);
            foreach (var r in _ranges)
                if ((v & r[1]) == r[0]) return true;
            return false;
        }

        static async Task<ProbeResult> ScanDomainAsync(DomainSpec d, Dictionary<string, List<string>> community, Action<string> log)
        {
            var sources = new List<IEnumerable<string>>();
            sources.Add(QueryDns(d.Host));
            List<string> extra;
            sources.Add(community.TryGetValue(d.Host, out extra) ? (IEnumerable<string>)extra : new List<string>());
            sources.Add(d.Seeds);

            var cands = new List<string>();
            foreach (var src in sources)
            {
                int added = 0;
                foreach (var ip in src)
                {
                    if (cands.Count >= MaxCandidates || added >= 3) break;
                    if (!IsIpv4(ip) || cands.Contains(ip) || !InOfficialRange(ip)) continue;
                    cands.Add(ip);
                    added++;
                }
            }
            if (cands.Count == 0) { log(string.Format("{0,-32} 无候选节点", d.Host)); return new ProbeResult { Host = d.Host }; }

            var ms = await Task.WhenAll(cands.Select(PingTcpAsync).ToArray());

            var ranked = new List<KeyValuePair<string, int>>();
            for (int i = 0; i < cands.Count; i++)
                if (ms[i] >= 0) ranked.Add(new KeyValuePair<string, int>(cands[i], ms[i]));
            ranked.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return a.Value.CompareTo(b.Value); });

            var r = new ProbeResult { Host = d.Host };
            int tried = 0;
            foreach (var kv in ranked)
            {
                if (tried >= MaxTlsTries) break;
                tried++;
                if (await HandshakeAsync(kv.Key, d.Host))
                {
                    r.Ip = kv.Key;
                    r.Latency = kv.Value;
                    r.TlsOk = true;
                    break;
                }
            }

            if (r.Ip != null) log(string.Format("{0,-32} {1,-16} {2,4} ms", d.Host, r.Ip, r.Latency));
            else if (ranked.Count > 0) log(string.Format("{0,-32} 节点未通过证书校验，跳过", d.Host));
            else log(string.Format("{0,-32} 无可用节点，保留系统 DNS", d.Host));
            return r;
        }

        public static async Task<List<ProbeResult>> ScanAsync(Action<string> log)
        {
            InitNet();
            log("读取节点数据…");
            _ranges = await Task.Run(() => LoadRanges(log));
            log("官方网段白名单 " + _ranges.Count + " 条，非 GitHub 网段的节点会被丢弃");
            var community = await Task.Run(() => FetchCommunity(log));
            log("测速中（每个域名 ≤" + MaxCandidates + " 个候选，并发 " + 16 + "）…");
            var tasks = Domains.Select(d => ScanDomainAsync(d, community, log)).ToArray();
            return (await Task.WhenAll(tasks)).ToList();
        }

        // ---------- hosts ----------

        public static string BuildBlock(IEnumerable<ProbeResult> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine(BlockBegin);
            sb.AppendLine("# 更新时间 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "，删除本段即可恢复系统 DNS");
            foreach (var r in results)
                if (!string.IsNullOrEmpty(r.Ip)) sb.AppendLine(r.Ip + "\t" + r.Host);
            sb.AppendLine(BlockEnd);
            return sb.ToString();
        }

        static string[] SplitLines(string text)
        {
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        public static bool HasManagedBlock()
        {
            try
            {
                if (!File.Exists(HostsPath)) return false;
                foreach (var l in SplitLines(File.ReadAllText(HostsPath)))
                    if (l.Trim() == BlockBegin) return true;
            }
            catch { }
            return false;
        }

        static string StripBlock(string text)
        {
            var kept = new List<string>();
            bool inBlock = false;
            foreach (var l in SplitLines(text))
            {
                string t = l.Trim();
                if (t == BlockBegin) { inBlock = true; continue; }
                if (t == BlockEnd) { inBlock = false; continue; }
                if (!inBlock) kept.Add(l.TrimEnd());
            }
            while (kept.Count > 0 && kept[kept.Count - 1].Length == 0) kept.RemoveAt(kept.Count - 1);
            return string.Join("\r\n", kept.ToArray());
        }

        static void WriteHosts(string body)
        {
            string path = HostsPath;
            if (!File.Exists(path)) throw new FileNotFoundException("找不到 hosts 文件：" + path);
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            string stripped = StripBlock(File.ReadAllText(path));
            // 必须放在最前面：Windows 解析 hosts 时同名记录以靠前的那条为准，
            // 放在文件末尾会被以前手写/别的工具留下的 github.com 记录顶掉。
            string result = stripped.Length == 0 ? body : body + "\r\n" + stripped;
            File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(result));
        }

        public static void Apply(IList<ProbeResult> results)
        {
            WriteHosts(BuildBlock(results));
            FlushDns();
        }

        // ---------- 页面完整性自检 ----------
        // 只看 github.com 主页 200 是不够的：页面的 CSS/JS 全在 github.githubassets.com，
        // 该域名节点一挂，HTML 照样 200，但浏览器里就是白屏。必须连静态资源一起验。

        public class PageCheck
        {
            public bool Ok;
            public string Detail = "";
        }

        public static Task<PageCheck> PageCheckAsync()
        {
            return Task.Run(delegate
            {
                var pc = new PageCheck();
                string html = HttpGet("https://github.com/", 12000);
                if (string.IsNullOrEmpty(html))
                {
                    pc.Detail = "首页取不到内容（github.com 不通，或证书被中间设备拦截）";
                    return pc;
                }

                var assets = new List<string>();
                foreach (Match m in Regex.Matches(html, "https://github\\.githubassets\\.com/[^\"'\\s>]+"))
                {
                    string u = m.Value.Replace("&amp;", "&");
                    if (!assets.Contains(u)) assets.Add(u);
                    if (assets.Count >= 3) break;
                }

                if (assets.Count == 0)
                {
                    pc.Ok = true;
                    pc.Detail = "首页可达（未解析到静态资源引用）";
                    return pc;
                }

                int ok = 0;
                var bad = new List<string>();
                foreach (string u in assets)
                {
                    string body = HttpGet(u, 10000);
                    if (body != null) ok++;
                    else
                    {
                        int slash = u.IndexOf('/', 8);
                        bad.Add(slash > 0 ? u.Substring(0, slash) : u);
                    }
                }

                if (ok == assets.Count)
                {
                    pc.Ok = true;
                    pc.Detail = "首页与 " + assets.Count + " 个静态资源全部可用，页面能正常渲染";
                }
                else
                {
                    pc.Detail = "首页可达，但静态资源 " + (assets.Count - ok) + "/" + assets.Count
                        + " 取不到（浏览器会白屏）。问题出在 github.githubassets.com 的节点，建议再点一次「一键直连加速」换节点";
                }
                return pc;
            });
        }

        public static void Restore()
        {
            string path = HostsPath;
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            string stripped = StripBlock(File.ReadAllText(path));
            File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(stripped + "\r\n"));
            FlushDns();
        }

        [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
        static extern int DnsFlushResolverCache();

        public static void FlushDns()
        {
            try { DnsFlushResolverCache(); } catch { }
            try
            {
                var psi = new ProcessStartInfo("ipconfig", "/flushdns");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                using (var p = Process.Start(psi)) { p.WaitForExit(4000); }
            }
            catch { }
        }

        public static string Describe(IList<ProbeResult> results)
        {
            var ok = results.Where(x => !string.IsNullOrEmpty(x.Ip)).ToList();
            if (ok.Count == 0) return "没有可用节点";
            return string.Format("{0}/{1} 个入口命中，平均 {2:0} ms", ok.Count, results.Count, ok.Average(x => x.Latency));
        }
    }
}
