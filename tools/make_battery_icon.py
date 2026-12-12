"""Render battery-tray/app.svg into the application's PNG and multi-size ICO.

Install dependencies: python -m pip install -r tools/requirements-icons.txt
Generate resources:   python tools/make_battery_icon.py

The supplied SVG is the source of truth, including its clipping and transparency.
resvg renders at four times the target size before Lanczos downsampling.
"""
import io
import os
from pathlib import Path
import struct

from PIL import Image
import resvg_py

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_PNG = os.path.join(REPO, "battery-tray", "app.png")
OUT_ICO = os.path.join(REPO, "battery-tray", "app.ico")
SOURCE_SVG = Path(REPO) / "battery-tray" / "app.svg"
README_LOGO = Path(REPO) / "assets" / "logo.png"
PREVIEW = os.path.join(REPO, "_shots", "icon_sizes.png")

SS = 4                       # 超采样倍数，用于平滑边缘
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def render(size):
    """按 SVG 的原始几何与配色渲染，保留画布外缘透明区域。"""
    png = resvg_py.svg_to_bytes(
        svg_string=SOURCE_SVG.read_text(encoding="utf-8"),
        width=size * SS,
        height=size * SS,
        skip_system_fonts=True,
    )
    with Image.open(io.BytesIO(png)) as image:
        return image.convert("RGBA").resize((size, size), Image.Resampling.LANCZOS)


def write_ico(path, images):
    """手写 ICO 容器：6 字节头 + 每尺寸 16 字节目录项 + PNG 负载。

    不用 PIL 的 save(format='ICO')：实测传了 9 个尺寸却只写出 16x16 一帧，
    Windows 在任务栏与 Alt-Tab 只能放大糊图。手写才能保证每个尺寸都在。
    """
    count = len(images)
    header = struct.pack("<HHH", 0, 1, count)

    entries = b""
    payloads = b""
    offset = 6 + 16 * count

    for img in images:
        buf = io.BytesIO()
        img.save(buf, format="PNG", optimize=True)
        blob = buf.getvalue()

        w, h = img.size
        entries += struct.pack(
            "<BBBBHHII",
            w if w < 256 else 0,   # 256 在 ICO 目录里以 0 表示
            h if h < 256 else 0,
            0, 0, 1, 32,
            len(blob), offset)
        payloads += blob
        offset += len(blob)

    with open(path, "wb") as f:
        f.write(header + entries + payloads)


def main():
    master = render(512)
    master.save(OUT_PNG)
    master.save(README_LOGO)
    print(f"wrote {OUT_PNG}  {master.size}")

    frames = [render(s) for s in SIZES]
    write_ico(OUT_ICO, frames)
    print(f"wrote {OUT_ICO}  {os.path.getsize(OUT_ICO):,} bytes  sizes={SIZES}")

    # 放大预览：托盘里 16/20px 是否可辨，只能放大后肉眼核对
    tiles = [render(s).resize((s * 12, s * 12), Image.NEAREST)
             for s in (16, 20, 24, 32)]
    pad = 14
    W = sum(t.width for t in tiles) + pad * (len(tiles) + 1)
    H = max(t.height for t in tiles) + pad * 2
    sheet = Image.new("RGBA", (W, H), (245, 246, 248, 255))
    x = pad
    for t in tiles:
        sheet.paste(t, (x, pad), t)
        x += t.width + pad

    os.makedirs(os.path.dirname(PREVIEW), exist_ok=True)
    sheet.save(PREVIEW)
    render(192).save(os.path.join(REPO, "_shots", "app_icon_preview.png"))
    print(f"wrote {PREVIEW}  {sheet.size}")


if __name__ == "__main__":
    main()
