---
name: guofeng-char-image-set
description: 用 AI 生图做「古风人物成套图」的完整流水线——同一角色多情绪/多场景成套出图（保持一致设计）、冠冕铭牌刻字（如「2NK2026」「二南开」）、云端去水印、duotone 调色成指定色系、眼睛换色（把青绿瞳改成黑眼/换瞳色）。当用户说「做几个版本的XX人物，一个严肃一个微笑」「冠上写着XXX」「把这几张图调成青绿色系」「把眼睛都换成黑的」时使用。
agent_created: true
---

# 古风人物成套图流水线

## 何时用

- 要同一角色的**成套**形象（不同表情 / 不同姿态 / 不同场景），而非单张图。
- 要在人物**冠冕、匾额、衣襟**上加指定文字（如 `2NK2026`、`二南开`）。
- 生成的图带「AI生成 / WORKBUDDY」水印需要去掉。
- 图要与既有课件的色系（青绿、暖米、朱砂…）统一。

## 一、生图：成套一致性的提示词要点

1. **成套的图必须在提示词里复述同一设计**，否则同批出图会跑偏（实测：同一批里出现「黑袍黑须」的异类，与另两张的「灰白袍白须」不成套）。
   固定段建议写成：
   `white porcelain face and bronze mechanical arms, wearing flowing hanfu robe in light grey fabric with cinnabar red trim, long white beard made of fine white metal wires, tall black-and-gold scholar crown (liangguan)`
   情绪段单独替换：`SERIOUS calm expression` / `STERN AUTHORITATIVE expression (frowning brows, sharp intense gaze)` / `WARM SMILING expression` / `GRINNING BROADLY WITH TEETH SHOWING` / `CUTE PLAYFUL 'acting cute / meng' EXPRESSION (head tilted, one eye winking, rosy blush, both hands near cheeks)`。
   固定段还应追加 `No earrings, no dark robe`——否则会出「另一套设计」（黑袍、戴耳环）。
2. **构图必须显式约束**：`half-body portrait, head and shoulders occupy most of the frame, front-facing 3/4 view`。
   不写的话会出全身小头（且铭牌字会小到看不清）。
3. **冠冕写死要贴合头部**：`the crown sits SNUGGLY AND PROPERLY ON his head, no gap between crown and scalp, NOT bald, no floating hat`。
   否则会出现「冠悬空」这种一眼假缺陷。
   若出图是**头顶露一大片白瓷脑壳**（冠戴得靠后），改成更硬的约束：
   `a tall black-and-gold scholar crown worn LOW AND FORWARD, sitting directly on the top of the head and covering the skull and forehead completely with NO bare white porcelain scalp showing, black hair visible at the temples under the crown`。
   同批还要排除耳侧装饰件：`NO headphone-like discs or earpieces on the sides of the head`（实测会莫名长出耳机圆盘）。
4. **铭牌留空**：`a BLANK golden rectangular plaque at the front center of the crown`，并追加 `No text, no letters, no watermark anywhere`。
   ⚠️ 生图模型写不好指定文字，**文字一律后期刻**，不要指望提示词。
5. 负面约束对「孙悟空脸」问题有效：`Face must be graceful and scholarly, absolutely NOT monkey-like`。

## 二、定位冠上金匾（先测后刻，别盲信）

```bash
python scripts/find_plaque.py <图片目录> <文件名1> [文件名2 ...]
```

判定：`R-B>55 & R>130 & G>95 & B<140 & R>=G` → 形态学开运算 → 取最大连通域 → 输出 bbox 与中心。
脚本会同时输出带红框的调试图 `_dbg_<名>.png`，**务必看图确认框住的确实是冠前金匾**。
⚠️ 实测自动框常只咬住金匾的**亮部**：严厉版自动给 `(493, 215)`，目视实际中心是 `(517.5, 212)`，**横向偏差约 25px**；
新版卖萌/龇牙/微笑的自动框更是只框到 `7×17`、`33×35` 的小块，完全不能用。
所以：自动值只当参考。

### 精确做法（推荐，实测最稳）：坐标网格目视读数

```bash
python scripts/plaque_grid.py "<图片路径>" --box 330 110 700 300 --scale 2
```

输出一张带坐标网格的冠部放大图：蓝竖线 = X 坐标（每 50px）、橙横线 = Y 坐标（每 25px）。
看金匾左右边缘落在哪两条蓝线之间 → 取中值即 `cx`；上下边缘同理得 `cy`。
一次读数即可直接用于刻字，比反复调自动阈值快得多。

## 三、刻字

```bash
python scripts/plaque_stamp.py --src <原始图> --out <输出图> --cx 517.5 --cy 212 --text "2NK2026"
```

- 默认匾尺寸 **152×56**：够大才能把原空白匾**整个盖住**（否则上下会露金边）。
- 匾底 = 该处金色采样均值 + 竖向渐变 + 轻噪声；三层描边（深褐 3px / 亮金 2px / 暗金 1px）。
- 文字 Times New Roman Bold 24px + 4px 字距，深褐 `(46,30,12)` 叠 `+1px` 浅金偏移造浮雕。
- 四周 12px 环境光遮蔽投影（`falloff**1.4 * 0.55`），金匾才"贴"得住。
- 中文字符串同理可用（换楷体/隶书字体，字号按字数量减）。

## 四、去水印（可选，但是推荐的收尾）

用内置 `buddy-image-processing` 技能的云端 `erase`：

```bash
python <skills>/buddy-image-processing/scripts/buddy-image-processing.py image-edit \
  --operation erase --image-file "<绝对路径>" \
  --prompt "Remove the semi-transparent watermark text (AI生成 / WORKBUDDY) in the lower-right corner and naturally reconstruct the background behind it; keep everything else unchanged" \
  --token "<clientTempToken>"
```

- 前置：先调 `connect_cloud_service` 拿 `clientTempToken`。单张约 50s，多张可并行提交。
- ⚠️ **顺序：先擦水印、再刻字**。erase 是重绘式编辑，已刻的字有被改糊的风险。
- 擦完可做差异校验：`abs(raw - erased).mean()` 在非水印区应只有 ~1.5 的数值噪声，证明主体未动、**原有坐标可继续沿用**。

## 五、调色统一（可选）

用 `pptx-recolor-qa` 技能的 `scripts/duotone.py`：

- 深色底：`dark="#0A2724" light="#D5E6DE"`；浅色底：`dark="#123B34" light="#F6FBF8"`。
- ⚠️ **保留比例别太低**：`keep=0.14` 会得到近乎单色的灰绿版，缺血色；这种水墨人物图用 `keep=0.42, gamma=0.85` 更耐看。
- 不要试图「抠背景」（阈值连通 / floodFill）——会把白袍白瓷身一起吃掉，见 `pptx-recolor-qa` 的教训记录。

## 六、眼睛换色（黑眼 / 换瞳色）

AI 生成的古风人物常带**发光的青绿色眼珠**（看着像外星/机械眼）。改成黑色人瞳用 `scripts/blacken_eyes.py`：
**纯像素亮度重映射，不重绘、不动脸**，眼睛形状与原高光原样保留。

```bash
python scripts/blacken_eyes.py "诸葛亮机器人-*.png" --out-dir 黑眼三档/中 \
    --suffix 黑眼-中 --hi 0.24 --gamma 2.2 --compare
```

原理三步（全自动）：

1. **定位**：青色是脸上唯一的蓝绿色 → HSV `(H 78-125 & S>30 & V>55)` 连通域，面积最大的两簇 = 左右眼虹膜。
2. **椭圆约束 + 区域生长**：以虹膜簇为中心开椭圆窗口（`rx=max(22, w/2+12)`、`ry=max(11, h/2+9)`），
   窗口内「青色 ∪ 中性亮白（`R-B<26 & S<70 & V>178`）」从虹膜 floodFill → 得到整只眼球。
   ⚠️ **椭圆约束是必需的**：冷白脸的人物（微笑版）不加约束时中性白条件会蔓延到整张脸——
   实测从 747px 涨到 5939px 的黑色大块。加了椭圆才收敛。
3. **上色**：`Ln = lo + (hi-lo) * L**gamma`，把眼球亮度重映为黑→深灰。`gamma` 控高光保留程度，`hi` 控"最亮处有多亮"。
   略偏冷的 tint `(9,9,12)` 避免死黑发闷。

强度档（实测，按需三档一起出给用户挑）：

| 档 | hi | gamma | 观感 |
|---|---|---|---|
| 淡 | 0.42 | 2.6 | 深灰蓝黑，保留眼白层次 |
| 中 | 0.24 | 2.2 | 明确的黑眼珠（推荐） |
| 浓 | 0.13 | 2.2 | 近纯黑，机械感 |

⚠️ **调色版（青绿/双色调）不能自行检测**：整图都是青绿色，青色簇会跑到衣服和背景上（实测五张全部定位错误）。
用 `--coord-dir <原图目录>`：脚本按「文件名是目标名的最长前缀」找到同构图原图，
在**原图上**构建完整眼球掩膜再套到调色版上（几何一致可直接套）。`XX-青绿.png` ↔ `XX.png` 能被前缀匹配正确处理。

⚠️ **验收必须出「眼部特写」**：整图缩略图上眼睛只有几个像素，三档在小图里几乎看不出差别，别拿整图判断。
`--compare` 会同时输出 `_对照-整图-*.png` 与 `_对照-眼部特写-*.png`。

## 七、成套一致性终检（**必做**）

全部成品做完后，**必须并排拼一张「多态对照图」肉眼过一遍**。这一步不是美观需要，而是质检：
本次就是靠对照图发现已有的「微笑」版其实穿着深墨黑袍、短山羊胡、白琉璃冠、还戴耳环，与另四张
（灰白袍 + 红襟 + 黑金梁冠 + 长白须 + 青铜机械臂）**根本不是同一套设计**——单看每张都"还行"，并排一眼就露。

对照图生成要点：统一缩放到同尺寸（如 300×300）、等间距、下方标注情绪名（楷体）。原色与调色版各出一张。

也正因如此，**追加新表情时要连同旧图一起复检**：老图可能是早期批次遗留的异类。

## 八、交付目录约定

```
<项目名>/
  诸葛亮机器人-严肃.png / -严厉.png / -微笑.png / -龇牙.png / -卖萌.png   # 成品：已刻字、已去水印
  诸葛亮机器人-五态对照.png                                              # 一眼看整体（质检 + 交付）
  黑眼三档/{淡,中,浓}/                                                   # 眼睛换色调色试验（多强度对比用）
  素材-无水印底图/                                                       # 未刻字的干净底图（换字可直接复用）
  素材-原始生成-带水印/                                                  # 原始生成图（备查/重做）
  青绿版/                                                                # 按课件色系调过色的版本 + 对照图
  备选-<情绪>-旧版-<原因>/                                               # 跑偏或不合用的旧版，别删，留退路
```

调试用的 `_*.png`（含 `_dbg_*`、`_grid_*`）全部清理干净再交付。
