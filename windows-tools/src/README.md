# 源码与编译说明

两个工具都是**单文件 C# 程序**，用 Windows 自带的 .NET Framework 编译器 `csc.exe` 直接编译，
不需要安装 Visual Studio、不需要 NuGet、不需要 .NET Core。

## 环境

- Windows 10 / 11
- `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（系统自带）
- 编译时必须带 `/langversion:5`：源码刻意只用到 C# 5 语法，保证老编译器能过

## GitHub 直连工具

```
:: 在 GitHubAccelerator 目录下执行
csc /target:winexe /langversion:5 /main:GhAccel.Program /optimize+ ^
    /win32icon:图标.ico /win32manifest:app.manifest ^
    /out:GitHub直连工具.exe Program.cs Core.cs Mirror.cs
```

- `/main:GhAccel.Program` 必须加：工程里 `SelfTest.cs` 另有 `Main`，不加会报"定义了多个入口点"
- `app.manifest` 声明 `requireAdministrator`（要写 hosts）
- 源码文件：
  - `Program.cs` — 界面 + 自动重连主循环（`OnGo`）
  - `Core.cs` — 节点探测、证书校验、hosts 读写、页面完整性复测（`Engine.PageCheckAsync`）
  - `Mirror.cs` — 公共镜像测速、链接改写、git insteadOf、系统代理接管
  - `SelfTest.cs` — 离线自检（不联网，仅校验工具函数）

## 桌面图标管家

```
:: 在 DesktopIconKeeper 目录下执行（命名空间是 DeskIconKeeper，不是 Keeper）
csc /target:winexe /langversion:5 /optimize+ /win32manifest:app.manifest ^
    /out:桌面图标管家.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Program.cs Keeper.cs
```

- `app.manifest` 为 `asInvoker`（只动桌面文件属性，不需要管理员）
- 回归测试（**务必在沙箱里跑，别碰真实桌面**）：
  ```
  set DESKICON_TEST_ROOT=%TEMP%\deskicon-test
  set DESKICON_TEST_REG=1
  csc /target:exe /langversion:5 /main:DeskIconKeeper.Test /out:Test.exe ^
      /r:System.Windows.Forms.dll /r:System.Drawing.dll Program.cs Keeper.cs Test.cs
  Test.exe        :: 期望 42 项全部 PASS
  ```
- 源码文件：
  - `Program.cs` — 界面（固定小窗 800×648，无最大化）
  - `Keeper.cs` — 扫描 / 隐藏 / 恢复 / 系统显示设置快照还原
  - `Test.cs` — 42 项断言的自测

## 已知并用代码规避的坑

| 坑 | 处理方式 |
|---|---|
| 文件带 `H+S` 属性期间，任何"覆盖写入"都会被系统拒绝访问 | 恢复后才允许改写；测试用例要注意前置状态 |
| `Hidden=2`（显示隐藏文件）下，单加 `H` 藏不住 | 隐藏一律用 `H+S` |
| `github.githubassets.com` 根路径 `/` 必卡 30 秒 | 页面复测取真实资源路径，不探根路径 |
| GitHub 同名 hosts 记录以靠前为准 | 加速段写在 hosts 最前面 |
| 高并发探测会触发网络侧风控整片限流 | 并发压到 16，每域名最多 8 个候选 |
