"""从 8 列图集提取每行动作参考条带，供 AI 生成时作为风格参考。"""
import importlib.util
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
s = importlib.util.spec_from_file_location("ss", ROOT / "tools" / "slice-strip.py")
m = importlib.util.module_from_spec(s)
s.loader.exec_module(m)

src = ROOT / "build" / "spritesheet.png"
w, h, p = m.read_png(src)
# 图集已是 32 列，取前 8 列还原成 1536 宽参考
out8 = bytearray(1536 * 2288 * 4)
for row in range(11):
    for col in range(8):
        sx, sy = col * 192, row * 208
        for y in range(208):
            so = ((sy + y) * w + sx) * 4
            do = ((sy + y) * 1536 + col * 192) * 4
            out8[do:do + 192 * 4] = p[so:so + 192 * 4]

names = ["idle", "right", "left", "wave", "jump", "failed", "waiting", "thinking", "review", "sleep", "happy"]
dst_dir = ROOT.parent / ".ref" / "action-strips"
dst_dir.mkdir(parents=True, exist_ok=True)
for row, name in enumerate(names):
    strip = bytearray(1536 * 208 * 4)
    for col in range(8):
        sx, sy = col * 192, row * 208
        for y in range(208):
            so = ((sy + y) * 1536 + sx) * 4
            do = (y * 1536 + col * 192) * 4
            strip[do:do + 192 * 4] = out8[so:so + 192 * 4]
    m.write_png(dst_dir / (name + ".png"), 1536, 208, bytes(strip))
print("ACTION_STRIPS_OK", len(names))
