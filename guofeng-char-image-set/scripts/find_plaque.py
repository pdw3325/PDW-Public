#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""定位人物图冠冕上的金色匾额：输出 bbox / 中心，并生成带红框的调试图。

用法：
    python find_plaque.py <图片目录> <文件名1> [文件名2 ...]
输出：
    <名>: plaque bbox x ..-.. y ..-.. center=(cx,cy)   # 供 plaque_stamp.py 使用
    _dbg_<名>.png                                       # 红框调试图（务必目视确认）
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage


def find(path, x_frac=(0.30, 0.75), y_frac=0.35):
    a = np.asarray(Image.open(path).convert("RGB")).astype(int)
    h, w, _ = a.shape
    R, G, B = a[..., 0], a[..., 1], a[..., 2]
    reg = np.zeros((h, w), bool)
    reg[: int(h * y_frac), int(w * x_frac[0]): int(w * x_frac[1])] = True
    gold = reg & (R - B > 55) & (R > 130) & (G > 95) & (B < 140) & (R >= G)
    lab, n = ndimage.label(ndimage.binary_opening(gold, np.ones((5, 5))))
    if n == 0:
        return None
    sizes = ndimage.sum(gold, lab, range(1, n + 1))
    i = int(np.argmax(sizes)) + 1
    ys, xs = np.where(lab == i)
    return (xs.min(), ys.min(), xs.max(), ys.max())


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return
    d = sys.argv[1]
    for name in sys.argv[2:]:
        p = name if os.path.isabs(name) else os.path.join(d, name)
        box = find(p)
        if not box:
            print(f"{os.path.basename(name)}: 未找到金色区域，请改 x_frac/y_frac 或手工给坐标")
            continue
        x0, y0, x1, y1 = box
        cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
        print(f"{os.path.basename(name)}: bbox x {x0}-{x1} y {y0}-{y1} "
              f"w={x1-x0} h={y1-y0} center=({cx},{cy})")
        im = Image.open(p).convert("RGB")
        ImageDraw.Draw(im).rectangle(box, outline=(255, 0, 0), width=4)
        pad = 180
        im.crop((max(0, int(cx - pad)), max(0, int(cy - pad)),
                 min(im.width, int(cx + pad)), min(im.height, int(cy + pad)))) \
          .resize((640, 640)).save(os.path.join(os.path.dirname(p), f"_dbg_{os.path.splitext(os.path.basename(name))[0]}.png"))
    print("\n提示：打开 _dbg_*.png 目视确认红框确实框住冠前金匾；"
          "若只框住亮部一半，请按图像实际位置手工微调 center。")


if __name__ == "__main__":
    main()
