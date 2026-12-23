#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""把一批配图统一成双色调（duotone），用于 PPT 配图与页面配色统一。
用法：
    python duotone.py <src_dir> <out_suffix> <dark> <light> <keep> [文件名...]
示例：
    python duotone.py assets _dk "#0A2724" "#D5E6DE" 0.12 robot_kongzi.png cover.png
"""
import os, sys
import numpy as np
from PIL import Image


def hx(h):
    h = h.lstrip("#")
    return np.array([int(h[i:i + 2], 16) for i in (0, 2, 4)], float)


def duotone(src_path, dst_path, dark, light, keep=0.12, gamma=1.0):
    img = np.asarray(Image.open(src_path).convert("RGB")).astype(float)
    L = (0.299 * img[..., 0] + 0.587 * img[..., 1] + 0.114 * img[..., 2]) / 255.0
    L = np.clip(L, 0, 1) ** gamma
    d, l = hx(dark), hx(light)
    tint = d[None, None, :] + (l - d)[None, None, :] * L[..., None]
    out = (1 - keep) * tint + keep * img
    Image.fromarray(np.clip(out, 0, 255).astype(np.uint8)).save(dst_path)
    return dst_path


def main():
    if len(sys.argv) < 7:
        print(__doc__)
        return
    src_dir, suffix, dark, light, keep = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4], float(sys.argv[5])
    names = sys.argv[6:]
    for n in names:
        stem = os.path.splitext(os.path.basename(n))[0]
        src = os.path.join(src_dir, n if n.endswith(".png") else n + ".png")
        dst = os.path.join(src_dir, f"{stem}{suffix}.png")
        duotone(src, dst, dark, light, keep)
        print("ok", dst)


if __name__ == "__main__":
    main()
