#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""在人物图冠冕正中刻一块金匾并写字（覆盖原有空白金匾）。

用法：
    python plaque_stamp.py --src 原图.png --out 成品.png --cx 517.5 --cy 212 --text "2NK2026"
    # 中文字串（可用楷体/隶书）
    python plaque_stamp.py --src a.png --out b.png --cx 510 --cy 146 --text "二南开" \
        --font C:/Windows/Fonts/STLITI.TTF --size 30 --plaque 90x46

要点：
- 匾尺寸默认 152x56，必须**足够盖住原空白匾**，否则上下会露出原匾的金边。
- 匾底颜色从原匾附近**采样**，保证与画面金色一致。
- 文字深褐 + 右下 1px 浅金偏移 = 浮雕感；四周 12px 环境光遮蔽投影 = "贴"在冠上。
"""
import argparse

import numpy as np
from PIL import Image, ImageDraw, ImageFont

LATIN_FONTS = ["C:/Windows/Fonts/timesbd.ttf", "C:/Windows/Fonts/georgiab.ttf",
               "C:/Windows/Fonts/arialbd.ttf"]


def pick_font(text, size, explicit=None):
    if explicit:
        return ImageFont.truetype(explicit, size)
    latin = all(ord(c) < 128 for c in text)
    cands = LATIN_FONTS if latin else ["C:/Windows/Fonts/simkai.ttf", "C:/Windows/Fonts/STLITI.TTF"]
    for p in cands:
        try:
            return ImageFont.truetype(p, size)
        except OSError:
            continue
    return ImageFont.load_default()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--cx", type=float, required=True)
    ap.add_argument("--cy", type=float, required=True)
    ap.add_argument("--text", required=True)
    ap.add_argument("--plaque", default="152x56", help="匾尺寸 宽x高，默认 152x56")
    ap.add_argument("--font", default=None)
    ap.add_argument("--size", type=int, default=24)
    ap.add_argument("--tracking", type=int, default=4)
    ap.add_argument("--seed", type=int, default=11)
    a_ = ap.parse_args()

    PW, PH = (int(v) for v in a_.plaque.lower().split("x"))
    cx, cy = a_.cx, a_.cy
    rng = np.random.default_rng(a_.seed)

    im = Image.open(a_.src).convert("RGB")
    a = np.asarray(im).astype(float)
    x0 = int(round(cx - PW / 2))
    y0 = int(round(cy - PH / 2))

    # 1) 采样原匾金色
    patch = a[int(cy - 30):int(cy + 30), int(cx - 30):int(cx + 30)].reshape(-1, 3)
    sel = (patch[:, 0] - patch[:, 2] > 40) & (patch[:, 0] > 120)
    gold = patch[sel].mean(axis=0) if sel.sum() > 50 else np.array([196., 158., 86.])
    print("金色采样", gold.round(0).tolist(), "样本", int(sel.sum()))

    # 2) 四周环境光遮蔽投影
    S = 12
    ys = slice(max(0, y0 - S), y0 + PH + S)
    xs = slice(max(0, x0 - S), x0 + PW + S)
    reg = a[ys, xs].copy()
    ry = np.arange(reg.shape[0])[:, None]
    rx = np.arange(reg.shape[1])[None, :]
    dy = np.maximum(np.maximum(y0 - ys.start - ry, ry - (PH - 1 + y0 - ys.start)), 0)
    dx = np.maximum(np.maximum(x0 - xs.start - rx, rx - (PW - 1 + x0 - xs.start)), 0)
    fall = np.clip(1 - np.maximum(dy, dx).astype(float) / S, 0, 1) ** 1.4 * 0.55
    a[ys, xs] = reg * (1 - fall[..., None])

    # 3) 金匾底：竖向渐变 + 轻噪声
    yy = np.linspace(-1, 1, PH)[:, None, None]
    a[y0:y0 + PH, x0:x0 + PW] = np.clip(
        gold[None, None, :] * (1 - 0.16 * yy) + rng.normal(0, 5.5, (PH, PW, 1)), 0, 255)

    im = Image.fromarray(a.astype(np.uint8))
    d = ImageDraw.Draw(im)
    d.rectangle([x0, y0, x0 + PW - 1, y0 + PH - 1], outline=(58, 41, 20), width=3)
    d.rectangle([x0 + 5, y0 + 5, x0 + PW - 6, y0 + PH - 6], outline=(232, 205, 138), width=2)
    d.rectangle([x0 + 9, y0 + 9, x0 + PW - 10, y0 + PH - 10], outline=(120, 89, 38), width=1)

    # 4) 刻字（深褐 + 浅金偏移）
    f = pick_font(a_.text, a_.size, a_.font)
    ws = [d.textbbox((0, 0), ch, font=f)[2] - d.textbbox((0, 0), ch, font=f)[0] for ch in a_.text]
    tx = cx - (sum(ws) + a_.tracking * (len(a_.text) - 1)) / 2
    bb = d.textbbox((0, 0), a_.text, font=f)
    ty = cy - (bb[3] - bb[1]) / 2 - bb[1]
    for ch, w in zip(a_.text, ws):
        d.text((tx + 1, ty + 1), ch, font=f, fill=(238, 216, 158))
        d.text((tx, ty), ch, font=f, fill=(46, 30, 12))
        tx += w + a_.tracking

    im.save(a_.out)
    print("saved", a_.out)


if __name__ == "__main__":
    main()
