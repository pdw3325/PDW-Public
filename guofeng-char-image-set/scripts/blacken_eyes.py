# -*- coding: utf-8 -*-
"""
黑眼 / 换眼色：把插画人物的眼睛（青绿瞳）改成黑色（可调强度）。
适用于 AI 生成的成套人物图，风格统一地换眼。

原理（不重绘、不改脸，只做像素级重映射）：
  1) 定位：HSV 青色连通域，面积最大的两簇 = 左右眼虹膜中心（青色是脸上唯一的蓝绿色）。
  2) 约束：以虹膜簇 bbox 中心为中心的椭圆窗口，只在该窗口内生长——
     否则「冷白脸」的人物（如微笑版）会让中性白条件蔓延到整张脸。
  3) 生长：从虹膜出发 floodFill（青色 ∪ 中性亮白 的并集），得到整只眼球。
  4) 上色：alpha 高斯羽化后，把眼球亮度重映为 黑→深灰：
        Ln = lo + (hi - lo) * L**gamma
     亮度保留靠 gamma：gamma 越大，只有高光点保留亮度。hi 决定"最亮处有多亮"。

用法：
  # 处理一批（自身检测）
  python blacken_eyes.py "诸葛亮机器人-严肃.png" "诸葛亮机器人-严厉.png" --out-dir 黑眼-中 --suffix 黑眼-中 --hi 0.24 --gamma 2.2
  # 调色版（已是青绿/双色调，青色检测会跑到衣服上）→ 用原图坐标
  python blacken_eyes.py "青绿版/*.png" --out-dir 黑眼-中-青绿 --coord-dir . --compare
参数：
  --hi      最亮处亮度上限（0-1）。1.0=不压暗；0.42≈淡；0.24≈中；0.13≈浓（近纯黑）
  --gamma   高光保留强度，2~3 之间；越大越"死黑"，越小越保留眼白层次
  --lo      最暗处亮度 默认 0.03
  --feather 边缘羽化 sigma，默认 1.2（眼睛小，别超 2）
  --coord-dir  从该目录下的同名文件检测眼睛坐标（用于同构图的不同调色版）
  --compare    额外输出 整图对照 / 眼部特写 拼图（需 PIL 字体 msyhbd.ttc）
"""
import os, sys, glob, argparse
import numpy as np
import cv2
from PIL import Image

try:
    from PIL import ImageDraw, ImageFont
except Exception:
    ImageDraw = ImageFont = None


def find_eye_clusters(rgb, min_area=12):
    """返回 (iris_mask, [最大两簇的 dict])"""
    hsv = cv2.cvtColor(rgb, cv2.COLOR_RGB2HSV)
    H, S, V = hsv[..., 0].astype(int), hsv[..., 1].astype(int), hsv[..., 2].astype(int)
    iris = (((H > 78) & (H < 125)) & (S > 30) & (V > 55)).astype(np.uint8)
    n, lab, stats, cent = cv2.connectedComponentsWithStats(iris, 8)
    cand = []
    for i in range(1, n):
        x, y, w, h, area = stats[i]
        if area >= min_area:
            cand.append({'area': int(area), 'cx': int(cent[i][0]), 'cy': int(cent[i][1]),
                         'bx': x + w / 2.0, 'by': y + h / 2.0, 'w': int(w), 'h': int(h)})
    cand.sort(key=lambda d: -d['area'])
    return iris, cand[:2]


def build_eye_mask(rgb, iris, clusters, rx_pad=12, ry_pad=9, rx_min=22, ry_min=11):
    """整只眼球掩膜：椭圆窗口内 青色 ∪ 中性亮白，从虹膜种子生长"""
    R, B_ = rgb[..., 0].astype(np.int16), rgb[..., 2].astype(np.int16)
    mx = rgb.max(2).astype(np.int16)
    mn = rgb.min(2).astype(np.int16)
    S = (mx - mn) * 255 // np.maximum(mx, 1)
    white = (mx > 178) & (S < 70) & ((R - B_) < 26)      # 中性亮白 = 眼白
    union = ((iris > 0) | white).astype(np.uint8)
    H_, W_ = rgb.shape[:2]
    out = np.zeros((H_, W_), np.uint8)
    for c in clusters:
        rx = max(rx_min, int(c['w'] * 0.5 + rx_pad))
        ry = max(ry_min, int(c['h'] * 0.5 + ry_pad))
        cx, cy = int(round(c['bx'])), int(round(c['by']))
        x0, x1 = max(0, cx - rx - 2), min(W_ - 1, cx + rx + 2)
        y0, y1 = max(0, cy - ry - 2), min(H_ - 1, cy + ry + 2)
        win = union[y0:y1 + 1, x0:x1 + 1].copy()
        ell = np.zeros_like(win)
        cv2.ellipse(ell, (cx - x0, cy - y0), (rx, ry), 0, 0, 360, 1, -1)
        win = (win & ell).astype(np.uint8)
        fy, fx = np.nonzero(win)
        if len(fy) == 0:
            continue
        d = (fy - (cy - y0)) ** 2 + (fx - (cx - x0)) ** 2
        j = int(np.argmin(d))
        py, px = int(fy[j]), int(fx[j])
        ff = win.copy()
        m2 = np.zeros((win.shape[0] + 2, win.shape[1] + 2), np.uint8)
        cv2.floodFill(ff, m2, (px, py), 2, flags=4)
        out[y0:y1 + 1, x0:x1 + 1] |= ((ff == 2) & (win == 1)).astype(np.uint8)
    return out


def blacken(rgb, mask, lo=0.030, hi=0.24, gamma=2.2, feather=1.2, tint=(9, 9, 12)):
    a = cv2.GaussianBlur(mask.astype(np.float32), (0, 0), feather)
    a = np.clip(a, 0, 1)[..., None]
    f = rgb.astype(np.float32)
    L = (0.299 * f[..., 0] + 0.587 * f[..., 1] + 0.114 * f[..., 2]) / 255.0
    Ln = lo + (hi - lo) * np.power(np.clip(L, 0, 1), gamma)
    tint_f = np.array(tint, np.float32)[None, None, :]
    new = Ln[..., None] * 255.0 * 0.82 + tint_f * 0.18
    return np.clip(f * (1 - a) + new * a, 0, 255).astype(np.uint8)


def expand_inputs(items):
    out = []
    for it in items:
        hits = sorted(glob.glob(it))
        out.extend(hits if hits else [it])
    return out


def find_ref(coord_dir, target):
    """在 coord_dir 里找目标图的“原始参考图”：文件名（去扩展名）是目标名的最长前缀者。
    例：目标 诸葛亮机器人-严肃-青绿.png -> 参考 诸葛亮机器人-严肃.png"""
    tn = os.path.splitext(os.path.basename(target))[0]
    best, bl = None, -1
    for fn in glob.glob(os.path.join(coord_dir, '*.png')):
        bn = os.path.splitext(os.path.basename(fn))[0]
        if tn.startswith(bn) and len(bn) > bl:
            best, bl = fn, len(bn)
    return best


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('images', nargs='+')
    ap.add_argument('--out-dir', required=True)
    ap.add_argument('--suffix', default='黑眼')
    ap.add_argument('--hi', type=float, default=0.24)
    ap.add_argument('--lo', type=float, default=0.030)
    ap.add_argument('--gamma', type=float, default=2.2)
    ap.add_argument('--feather', type=float, default=1.2)
    ap.add_argument('--coord-dir', default=None, help='从该目录同名文件取眼睛坐标')
    ap.add_argument('--compare', action='store_true')
    a = ap.parse_args()

    os.makedirs(a.out_dir, exist_ok=True)
    results = []
    for p in expand_inputs(a.images):
        if not os.path.exists(p):
            print('skip(缺文件)', p); continue
        rgb = np.asarray(Image.open(p).convert('RGB'))
        ref_rgb = rgb
        if a.coord_dir:
            alt = find_ref(a.coord_dir, p)
            if alt:
                ref_rgb = np.asarray(Image.open(alt).convert('RGB'))
            else:
                print('  (警告) 在 --coord-dir 未找到参考图，改用目标图自身检测:', p)
        # 在【参考图】上定位并构建完整眼球掩膜（同构图 → 可直接套到目标图）
        iris_ref, cl = find_eye_clusters(ref_rgb)
        if not cl:
            print('!! 未定位到眼睛（图里没有青色瞳？试试 --coord-dir 给参考图）:', p)
            continue
        mask = build_eye_mask(ref_rgb, iris_ref, cl)
        out = blacken(rgb, mask, lo=a.lo, hi=a.hi, gamma=a.gamma, feather=a.feather)
        name = os.path.splitext(os.path.basename(p))[0] + '-' + a.suffix + '.png'
        dst = os.path.join(a.out_dir, name)
        Image.fromarray(out).save(dst)
        print(f'ok {os.path.basename(p)}  眼={[(c["cx"],c["cy"]) for c in cl]}  mask_px={int(mask.sum())} -> {name}')
        results.append((name, cl, p))

    if a.compare and results and ImageDraw:
        coords = []
        for name, cl, p in results:
            xs = [c['cx'] for c in cl]; ys = [c['cy'] for c in cl]
            coords.append((max(0, min(xs) - 45), max(0, min(ys) - 38),
                           min(1024, max(xs) + 45), min(1024, max(ys) + 38)))
        try:
            font = ImageFont.truetype('C:/Windows/Fonts/msyhbd.ttc', 26)
        except Exception:
            font = ImageFont.load_default()
        for tag, cw, ch in (('整图', 300, 300), ('眼部特写', 340, 170)):
            canvas = Image.new('RGB', (cw * len(results), ch), (250, 250, 248))
            for i, (name, cl, p) in enumerate(results):
                im = Image.open(os.path.join(a.out_dir, name)).convert('RGB')
                z = im.crop(coords[i]) if tag == '眼部特写' else im
                canvas.paste(z.resize((cw, ch), Image.LANCZOS), (i * cw, 0))
            canvas.save(os.path.join(a.out_dir, f'_对照-{tag}-{a.suffix}.png'))
        print('对照图已输出到', a.out_dir)


if __name__ == '__main__':
    main()
