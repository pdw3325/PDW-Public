using System;
using System.Linq;
using GhAccel;

class SelfTest
{
    static int Main(string[] args)
    {
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
        string mode = args.Length > 0 ? args[0] : "scan";

        if (mode == "restore")
        {
            Engine.Restore();
            Console.WriteLine("hosts 已恢复，仍含加速段: " + Engine.HasManagedBlock());
            return 0;
        }

        if (mode == "mirror")
        {
            Console.WriteLine("--- 镜像测速 ---");
            var t = Tools.TestMirrorsAsync();
            t.Wait();
            foreach (var m in t.Result)
                Console.WriteLine(string.Format("{0,-26} {1} {2}", new Uri(m.Url).Host, m.Ms >= 0 ? m.Ms + " ms" : "不可用", m.Note));
            Console.WriteLine();
            string best = t.Result.Where(x => x.Ms >= 0).Select(x => x.Url).FirstOrDefault();
            Console.WriteLine("最优: " + best);
            Console.WriteLine("转换: " + Tools.ConvertUrl("https://github.com/521xueweihan/GitHub520", best));
            Console.WriteLine("转换(raw): " + Tools.ConvertUrl("https://raw.githubusercontent.com/octocat/Hello-World/master/README", best));
            Console.WriteLine("转换(非法): " + (Tools.ConvertUrl("https://www.baidu.com", best) ?? "null(已拒绝)"));
            Console.WriteLine("git可用: " + Tools.GitAvailable);
            Console.WriteLine("本机代理端口: " + Tools.DetectProxyPort());
            Console.WriteLine("当前系统代理: '" + Tools.CurrentSystemProxy() + "'");
            return 0;
        }

        Console.WriteLine("--- 直连选点 ---");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var scan = Engine.ScanAsync(delegate (string s) { Console.WriteLine(s); });
        scan.Wait();
        sw.Stop();
        var res = scan.Result;
        Console.WriteLine();
        Console.WriteLine(Engine.BuildBlock(res));
        Console.WriteLine(Engine.Describe(res) + "，耗时 " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + "s");

        var gh = res.FirstOrDefault(x => x.Host == "github.com" && !string.IsNullOrEmpty(x.Ip));
        if (gh != null)
        {
            var hs = Engine.HttpStatusAsync(gh.Ip, "github.com", "/", 8000);
            hs.Wait();
            Console.WriteLine("github.com 真实请求状态码: " + hs.Result);
        }
        if (args.Length > 1 && args[1] == "--write")
        {
            Engine.Apply(res);
            Console.WriteLine("hosts 已写入");
        }
        return 0;
    }
}
