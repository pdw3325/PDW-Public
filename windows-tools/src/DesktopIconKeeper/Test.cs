using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeskIconKeeper
{
    static class Test
    {
        static int pass, fail;
        static List<string> fails = new List<string>();

        static void Check(string name, bool ok, string extra)
        {
            if (ok) { pass++; Console.WriteLine("PASS  " + name); }
            else { fail++; fails.Add(name); Console.WriteLine("FAIL  " + name + "   " + (extra == null ? "" : extra)); }
        }

        static int Attr(string p) { return (int)File.GetAttributes(p); }

        static void Main()
        {
            string box = Path.Combine(Path.GetTempPath(), "deskitest");
            if (Directory.Exists(box)) Directory.Delete(box, true);
            Directory.CreateDirectory(Path.Combine(box, "user"));
            Directory.CreateDirectory(Path.Combine(box, "public"));
            Environment.SetEnvironmentVariable("DESKICON_TEST_ROOT", box);

            string user = Path.Combine(box, "user");
            string pub = Path.Combine(box, "public");
            string stash = Path.Combine(box, "_stash");

            File.WriteAllText(Path.Combine(user, "a.lnk"), "x");
            File.WriteAllText(Path.Combine(user, "b.txt"), "y");
            File.WriteAllText(Path.Combine(user, "desktop.ini"), "[.ShellClassInfo]");
            Directory.CreateDirectory(Path.Combine(user, "folderC"));
            File.WriteAllText(Path.Combine(user, "folderC", "inner.txt"), "z");
            File.WriteAllText(Path.Combine(pub, "p.lnk"), "w");

            // ---- 1. 枚举 ----
            Keeper k = new Keeper();
            List<DeskItem> items = k.Load();
            Check("枚举到 4 项且排除 desktop.ini", items.Count == 4, "count=" + items.Count);
            int visible = 0;
            foreach (DeskItem it in items) if (it.Visible) visible++;
            Check("初始全部可见", visible == 4, "visible=" + visible);

            // ---- 2. 属性模式：全部隐藏 ----
            int a0 = Attr(Path.Combine(user, "a.lnk"));
            string errs;
            int n = k.SetAll(items, false, HideMode.Attribute, out errs);
            Check("属性模式收起 4 项", n == 4, "n=" + n + " err=" + errs);
            Check("文件仍在桌面目录（未移动）", File.Exists(Path.Combine(user, "a.lnk")), null);
            int a1 = Attr(Path.Combine(user, "a.lnk"));
            Check("已设置 隐藏+系统 双属性", (a1 & 0x2) != 0 && (a1 & 0x4) != 0, "attr=0x" + a1.ToString("X"));
            Check("记录里保存了原始属性", a0 == (a0 & ~0x6), "orig=0x" + a0.ToString("X"));

            items = new Keeper().Load();
            visible = 0;
            int hidden = 0;
            foreach (DeskItem it in items) { if (it.Visible) visible++; else hidden++; }
            Check("重新加载后 4 项均为已收起", hidden == 4 && visible == 0, "v=" + visible + " h=" + hidden);
            bool allAttr = true;
            foreach (DeskItem it in items) if (!it.Recorded || it.Mode != HideMode.Attribute) allAttr = false;
            Check("记录标记为属性模式", allAttr, null);

            // ---- 3. 恢复单项，属性精确还原 ----
            DeskItem target = null;
            foreach (DeskItem it in items) if (it.Rel == "a.lnk") target = it;
            k = new Keeper();
            items = k.Load();
            foreach (DeskItem it in items) if (it.Rel == "a.lnk") target = it;
            Check("恢复 a.lnk 成功", k.SetVisible(target, true, HideMode.Attribute), k.LastError);
            Check("属性精确还原到原值", Attr(Path.Combine(user, "a.lnk")) == a0,
                "now=0x" + Attr(Path.Combine(user, "a.lnk")).ToString("X") + " orig=0x" + a0.ToString("X"));

            // ---- 4. 已用属性隐藏的项目，即使界面选了“移动”，也按记录还原 ----
            k = new Keeper();
            items = k.Load();
            foreach (DeskItem it in items) if (it.Rel == "a.lnk") target = it;
            k.SetVisible(target, false, HideMode.Attribute);
            k = new Keeper();
            items = k.Load();
            foreach (DeskItem it in items) if (it.Rel == "a.lnk") target = it;
            k.SetVisible(target, true, HideMode.Move);
            Check("属性隐藏的项目不会被误判为移动项", File.Exists(Path.Combine(user, "a.lnk")), k.LastError);
            Check("且属性已还原", (Attr(Path.Combine(user, "a.lnk")) & 0x6) == 0, null);

            // 清理：其余仍处于属性隐藏的项目全部恢复，后续用例从“可见”状态开始
            k = new Keeper();
            items = k.Load();
            k.SetAll(items, true, HideMode.Attribute, out errs);
            items = k.Load();
            int stillHidden = 0;
            foreach (DeskItem it in items) if (!it.Visible) stillHidden++;
            Check("其余项目可批量恢复", stillHidden == 0, "hidden=" + stillHidden);

            // ---- 5. 移动模式 ----
            k = new Keeper();
            items = k.Load();
            foreach (DeskItem it in items) if (it.Rel == "b.txt") target = it;
            Check("移动模式收起 b.txt", k.SetVisible(target, false, HideMode.Move), k.LastError);
            Check("桌面已不存在 b.txt", !File.Exists(Path.Combine(user, "b.txt")), null);
            Check("暂存夹有 b.txt", File.Exists(Path.Combine(stash, "user", "b.txt")), null);
            items = new Keeper().Load();
            bool moveRec = false;
            foreach (DeskItem it in items) if (it.Rel == "b.txt" && it.Mode == HideMode.Move && !it.Visible) moveRec = true;
            Check("记录标记为移动模式", moveRec, null);

            // ---- 6. 移动模式还原 ----
            k = new Keeper();
            items = k.Load();
            foreach (DeskItem it in items) if (it.Rel == "b.txt") target = it;
            Check("从暂存夹还原 b.txt", k.SetVisible(target, true, HideMode.Attribute), k.LastError);
            Check("b.txt 回到桌面", File.Exists(Path.Combine(user, "b.txt")), null);
            Check("暂存夹已空", !File.Exists(Path.Combine(stash, "user", "b.txt")), null);

// ---- 7. 暂存夹同名冲突 ----
            Directory.CreateDirectory(Path.Combine(stash, "user"));
            File.WriteAllText(Path.Combine(stash, "user", "b.txt"), "old");
            File.WriteAllText(Path.Combine(user, "b.txt"), "new");
            k = new Keeper();
            items = k.Load();
            foreach (DeskItem it in items) if (it.Rel == "b.txt") target = it;
            Check("暂存夹同名时自动改名", k.SetVisible(target, false, HideMode.Move), k.LastError);
            Check("冲突副本为 b (2).txt", File.Exists(Path.Combine(stash, "user", "b (2).txt")), null);
            Check("原副本未被覆盖", File.ReadAllText(Path.Combine(stash, "user", "b.txt")) == "old", null);

// ---- 8. 文件夹 ----
            k = new Keeper();
            items = k.Load();
            foreach (DeskItem it in items) if (it.Rel == "folderC") target = it;
            k.SetVisible(target, false, HideMode.Attribute);
            Check("文件夹可加 隐藏+系统 属性", (Attr(Path.Combine(user, "folderC")) & 0x6) == 0x6, null);
            Check("文件夹内子文件仍在", File.Exists(Path.Combine(user, "folderC", "inner.txt")), null);
            k = new Keeper();
            items = k.Load();
            foreach (DeskItem it in items) if (it.Rel == "folderC") target = it;
            k.SetVisible(target, true, HideMode.Attribute);
            Check("文件夹属性已还原", (Attr(Path.Combine(user, "folderC")) & 0x6) == 0, null);

            // ---- 9. 孤儿暂存项（记录丢失也能找回）----
            File.WriteAllText(Path.Combine(stash, "user", "orphan.txt"), "o");
            items = new Keeper().Load();
            bool orphan = false;
            foreach (DeskItem it in items) if (it.Rel == "orphan.txt" && !it.Visible && it.Mode == HideMode.Move) orphan = true;
            Check("暂存夹孤儿项可被列出并还原", orphan, null);

            // ---- 10. 状态文件 ----
            Check("记录文件已生成", File.Exists(Path.Combine(box, "state.ini")), null);

// ---- 11. 系统显示设置 读取/写入/还原（测试存储）----
            string reg = Path.Combine(box, "fake_reg.ini");
            Environment.SetEnvironmentVariable("DESKICON_TEST_REG", reg);
            DisplaySettings.Apply(2, 1);
            DisplaySettings s1 = DisplaySettings.Capture();
            Check("读取到 显示隐藏文件+显示受保护系统文件", s1.Hidden == 2 && s1.ShowSuperHidden == 1, s1.Hidden + "/" + s1.ShowSuperHidden);
            DisplaySettings.Apply(1, 0);
            DisplaySettings s2 = DisplaySettings.Capture();
            Check("改写后读回正确", s2.Hidden == 1 && s2.ShowSuperHidden == 0, s2.Hidden + "/" + s2.ShowSuperHidden);
            Check("Describe 文案可读", s2.Describe().Contains("不显示隐藏文件"), s2.Describe());

// ---- 12. 会话守卫：临时关闭受保护文件显示，并在退出时还原 ----
            DisplaySettings.Apply(2, 1);
            SessionGuard g = SessionGuard.Begin(box);
            Check("进入时已记录原始设置", g.Before.Hidden == 2 && g.Before.ShowSuperHidden == 1, g.Message);
            Check("需要时临时关闭受保护系统文件", g.EnsureSafeHiding(), null);
            DisplaySettings mid = DisplaySettings.Capture();
            Check("运行期间确实已关闭", mid.ShowSuperHidden == 0 && mid.Hidden == 2, mid.Hidden + "/" + mid.ShowSuperHidden);
            string rmsg = g.Restore();
            DisplaySettings back = DisplaySettings.Capture();
            Check("退出时还原为原始设置", back.Hidden == 2 && back.ShowSuperHidden == 1, rmsg + " -> " + back.Hidden + "/" + back.ShowSuperHidden);
            Check("快照文件已清除", !File.Exists(Path.Combine(box, "displaystate.ini")), null);

            // ---- 13. 崩溃后下次启动补救 ----
            File.WriteAllText(Path.Combine(box, "displaystate.ini"), "Hidden=1\r\nShowSuperHidden=1\r\nChanged=1\r\n");
            DisplaySettings.Apply(1, 1);
            g = SessionGuard.Begin(box);
            Check("上次异常退出会在启动时还原", g.Message.Contains("已还原"), g.Message);
            DisplaySettings afterFix = DisplaySettings.Capture();
            Check("还原值正确", afterFix.Hidden == 1 && afterFix.ShowSuperHidden == 1, afterFix.Hidden + "/" + afterFix.ShowSuperHidden);

            // ---- 14. 无需改动时不乱动系统设置 ----
            DisplaySettings.Apply(1, 0);
            SessionGuard g2 = SessionGuard.Begin(box);
            Check("默认设置下不动系统", !g2.EnsureSafeHiding() && !g2.Changed, null);
            Check("还原为空操作", g2.Restore() != null, null);
            DisplaySettings same = DisplaySettings.Capture();
            Check("系统设置保持原样", same.Hidden == 1 && same.ShowSuperHidden == 0, same.Hidden + "/" + same.ShowSuperHidden);
            Environment.SetEnvironmentVariable("DESKICON_TEST_REG", null);

            // ---- 15. UniquePath ----
            string u = Path.Combine(user, "b.txt");
            File.WriteAllText(u, "q");
            Check("重名自动加后缀", Keeper.UniquePath(u).EndsWith("b (2).txt"), Keeper.UniquePath(u));

            Console.WriteLine();
            Console.WriteLine("---- 结果：通过 " + pass + " 项，失败 " + fail + " 项 ----");
            if (fail > 0)
            {
                foreach (string f in fails) Console.WriteLine("未通过：" + f);
                Environment.Exit(1);
            }
            try { Directory.Delete(box, true); } catch { }
        }
    }
}

