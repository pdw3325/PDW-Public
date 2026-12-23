---
name: pptx-recolor-qa
description: 对已有 PPTX（尤其 tencent-pptx / slidep DSL 工程）做「全篇换配色 + 配图统一调色 + 真机视觉验收」的流水线。当用户说「这套 PPT 换个色系」「改成青绿/青蓝/莫兰迪色」「配色太传统/不够大气」「PPT 里的图和整体风格不搭」「配图颜色统一一下」时使用。也覆盖「改完看不到效果」时的验收方案——用 PowerPoint COM 把每页导出 PNG 逐页目视检查。
agent_created: true
---

# PPT 全篇配色改造 + 配图调色 + 视觉验收

## 适用场景
- 已有 pptx 需要"换色系 / 提升档次 / 统一风格"，不是从零做。
- 工程形态通常是 slidep DSL：`<项目>/slides/NN.slide` + `assets/*.png` + `slides/NN.slide` 逐页 upsert 回 pptx。
- 客户抱怨"不够大气""色系太传统""图跟页面不搭"。

## 核心结论（先记住这几条，能省几小时）
1. **配色改造 = 确定性文本替换**。slide DSL 里颜色是硬编码 hex / rgba，先统计再批量替换，比逐页手改可靠得多。
2. **"大气"的关键不是换色，是加视觉重音**：给每页加一条深色页眉横幅（渐变到透明），标题改亮色。只换色系通常仍显平淡。
3. **配图统一色调用 duotone（双色调映射），不要抠背景**。详见"配图调色"。
4. **验收必须真的看图**。slidep 自带 `screenshot` 在本机有路径 bug（报 `The argument 'filename' must be a file URL`），改用 PowerPoint COM 导出 PNG。

## 步骤

### 0. 摸清现状
```bash
cd <项目>/slides
grep -ohE "#[0-9A-Fa-f]{6}|rgba\([0-9]+,[0-9]+,[0-9]+,[0-9.]+\)" *.slide | sort | uniq -c | sort -rn
```
颜色种类通常不到 10 个，很容易全部掌控。

### 1. 定新配色并分"深/浅两轨"
单一浅色调很难"大气"。推荐：
- **深色页**（封面、章节衔接页、对比/金句页、结束页）：深色渐变底 + 亮色文字 + 一个高饱和强调色 + 一个金属点缀色。
- **浅色页**（内容/题目页）：浅色底 + 深墨文字 + 同强调色，加深色页眉横幅压住版面。
- 例（青绿版）：深 `#0A2724→#123E38→#17493F`／浅 `#EFF6F2→#D9E9E1`；强调 `#5FD6A8`／`#0E7F5C`；点缀金 `#E3C77E`。

### 2. 批量替换（浅色页）
按"先长串后短串"排序替换，避免把 `rgba(...)` 拆坏：
```python
rules = [
  ("background: '#OLD_ACCENT'", "background: '#NEW_DARK_BLOCK'"),   # 块底
  ("background: '#OLD_PAPER'",  "background: 'linear-gradient(165deg, #NEW1 0%, #NEW2 100%)'"),
  ("rgba(63,74,85,0.06)", "rgba(51,99,91,0.07)"),   # 各种透明度逐一列出
  ("#OLD_INK", "#NEW_INK"), ("#OLD_ACCENT", "#NEW_ACCENT"),
  ("#OLD_PAPER", "#NEW_BRIGHT"),   # 此时剩下的旧纸色必是"深块上的浅字"
]
```
替换后必查残留：
```python
left = [c for c in OLD_COLORS if c in s]   # 常见漏网：其它透明度的 rgba()
```

### 3. 给浅色页加页眉横幅（提升"大气"）
在 DSL 里把标题容器整行换成：
```
<Box style={{ flexDirection: 'row', alignItems: 'center', gap: 18, background: 'linear-gradient(92deg, #0D3B36 0%, #114840 55%, rgba(17,72,64,0) 100%)', borderRadius: 8, padding: '10px 26px', marginTop: 2 }}>
```
并把该容器内标题文字改亮色、小注改青灰。用"状态机"逐行处理：遇到标题行标志（如 `height: 92`）→ 换样式 → 后续标题行换亮色 → 小注行换辅色。
> 容器高度要算准：原 `height: 92` 改成 `padding: '10px 26px'` 后总高约 94，不会挤压内容区。

### 4. 配图调色：duotone（关键）
**不要抠背景**——AI 生成图的背景常是"纸色 + 深色墨块"混合：
- 阈值+边界连通：盖不全角落；
- `cv2.floodFill`：会顺着人物浅色部分（白袍、白瓷身）蔓延，**把人物吃掉**。

改为整体双色调映射，无需分割、100% 稳定：
```python
L = (0.299*R + 0.587*G + 0.114*B)/255        # 亮度
out = (1-keep)*(dark + (light-dark)*L) + keep*src
# 深色页：dark='#0A2724', light='#D5E6DE', keep=0.12
# 浅色页：dark='#123B34', light='#F6FBF8', keep=0.14
```
脚本：`scripts/duotone.py`（支持中文路径）。

**顺序要求**：图上有水印/填充残块时，**先在原图上修好再 duotone**，否则残块会以亮度色块留在成品里。修残块时若用增量偏移，务必记录偏移量——加法可逆，方便回退（本技能作者踩过一次采样采到暗部导致压暗整块的坑）。

### 5. 图片圆角/边框的坑
`borderRadius: 200`（正圆）在本机渲染器下**圆形外会露出浅底方块**。改 `borderRadius: 16~20` + 2~3px 描边，做成"画框"效果最稳。

### 6. 写回与验收
```bash
for n in 01 02 ...; do idx=$((10#$n - 1));
  slidep lint "<file>.pptx" --dsl-file "slides/$n.slide"      # 先 lint（含溢出检测）
  slidep upsert-dsl "<file>.pptx" --dsl-file "slides/$n.slide" --page-index $idx
done
```
> 19 页 upsert 约需 2 分钟，放后台跑（`run_in_background`），别让它撞前台超时。

导出全页 PNG 目视检查：
```bash
python scripts/ppt_export_png.py "<项目>/xxx.pptx" shots
```
然后拼贴缩略图看整体节奏，再放大看关键页（封面/衔接/题页/结束），最后看单页细节（边界断层、色块残留、文字对比度）。

## 常见返工点
| 现象 | 原因 | 修法 |
|------|------|------|
| 深色页图片圆形外露浅方块 | `borderRadius` 过大 + 渲染器不裁切 | 改小圆角 + 金边画框 |
| 封面深底与图片之间出现竖直色带 | 图片左缘颜色 ≠ 页面背景色 | 过渡渐变加宽到 250~300px，起点色用该处页面背景色 |
| 配图人物被"吃掉"只剩线稿 | 用了 floodFill / 大容差阈值抠背景 | 改 duotone |
| 成品里出现规则矩形暗块/亮块 | 原图带填充残块，未先修 | 回原图修残块再 duotone |
| 换色后仍显平淡 | 只换了颜色，没加视觉重音 | 加页眉横幅 / 深色块 / 大字锚点 |

## 交付
- 原文件保持不动，新版另存（如 `<名>-古风版/<名>古风版.pptx`）。
- 改前把 `slides/` 目录整体备份一份，便于回退。
- 配套网页/学案也要同步换色，否则色调割裂。
