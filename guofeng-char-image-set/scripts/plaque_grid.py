#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""冠部放大 + 坐标网格：用于目视精确读出冠前金匾的中心坐标（cx, cy）。

用法：
    python plaque_grid.py <图片路径> [--box 330 110 700 300] [--scale 2] [--out _grid.png]

输出图里：
    蓝色竖线 = 原图 X 坐标（每 50px 一条，线上方标注数值）
    橙色横线 = 原图 Y 坐标（每 25px 一条，线左侧标注数值）
    读法：看金匾的左右边缘落在哪两条蓝线之间 → 取中值得 cx；
          上下边缘落在哪两条橙线之间 → 取中值得 cy。

为什么需要它：`find_plaque.py` 的金色阈值常只咬住金匾的亮部（实测横向偏差可达 25px），
直接拿来自动值刻字会偏。目视网格读数最稳。
"""
import argparse
import os
import sys

from PIL import Image, ImageDraw, ImageFont


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("image", help="图片路径（可用中文路径）")
    ap.add_argument("--box", nargs=4, type=int, default=[330, 110, 700, 300],
                    metavar=("X0", "Y0", "X1", "Y1"), help="裁剪区域，默认 330 110 700 300")
    ap.add_argument("--scale", type=int, default=2, help="放大倍数，默认 2")
    ap.add_argument("--out", default=None, help="输出路径，默认与源图同目录 _grid_<名>.png")
    args = ap.parse_args()

    if not os.path.exists(args.image):
        sys.exit(f"找不到图片：{args.image}")

    X0, Y0, X1, Y1 = args.box
    SC = args.scale
    im = Image.open(args.image).convert("RGB")
    im = im.crop((X0, Y0, X1, Y1)).resize(((X1 - X0) * SC, (Y1 - Y0) * SC), Image.LANCZOS)
    d = ImageDraw.Draw(im)

    try:
        fnt = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 13)
    except Exception:
        fnt = ImageFont.load_default()

    for gx in range(X0, X1 + 1, 50):
        X = (gx - X0) * SC
        d.line([(X, 0), (X, im.height)], fill=(0, 140, 255), width=1)
        d.text((X + 3, 3), str(gx), fill=(0, 90, 200), font=fnt)
    for gy in range(Y0, Y1 + 1, 25):
        Y = (gy - Y0) * SC
        d.line([(0, Y), (im.width, Y)], fill=(255, 120, 0), width=1)
        d.text((3, Y + 3), str(gy), fill=(200, 80, 0), font=fnt)

    out = args.out or os.path.join(
        os.path.dirname(os.path.abspath(args.image)),
        "_grid_" + os.path.splitext(os.path.basename(args.image))[0] + ".png")
    im.save(out)
    print(f"网格图已输出：{out}  ({im.width}x{im.height})")
    print("读法：金匾左右边缘落在哪两条蓝线之间取中值 = cx；上下边缘落在哪两条橙线之间取中值 = cy。")


if __name__ == "__main__":
    main()
