#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""用 PowerPoint COM 把 PPTX 每页导出 PNG（本机 slidep screenshot 不可用时的验收方案）。
用法：
    python ppt_export_png.py <file.pptx> [out_dir] [width] [height]
导出后可按页号顺序拼贴缩略图检查整体节奏，再放大看关键页。
依赖：comtypes（受管 venv 已装）、本机安装 Office PowerPoint。
"""
import os
import sys


def export(pptx, out_dir, width=1280, height=720):
    import comtypes.client as cc
    pptx = os.path.abspath(pptx)
    out_dir = os.path.abspath(out_dir)
    os.makedirs(out_dir, exist_ok=True)
    app = cc.CreateObject("PowerPoint.Application")
    try:
        pres = app.Presentations.Open(pptx, WithWindow=False)
        pres.Export(out_dir, "PNG", width, height)
        pres.Close()
    finally:
        try:
            app.Quit()
        except Exception:
            pass
    files = sorted(os.listdir(out_dir))
    print("exported", len(files), "->", out_dir)
    return out_dir


if __name__ == "__main__":
    pptx = sys.argv[1]
    out = sys.argv[2] if len(sys.argv) > 2 else "shots"
    w = int(sys.argv[3]) if len(sys.argv) > 3 else 1280
    h = int(sys.argv[4]) if len(sys.argv) > 4 else 720
    export(pptx, out, w, h)
