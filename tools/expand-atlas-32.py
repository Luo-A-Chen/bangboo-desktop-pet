"""把现有 8 列图集扩展为 32 列测试图集（每行只循环已有可见帧）。"""
import importlib.util
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
s = importlib.util.spec_from_file_location("ss", ROOT / "tools" / "slice-strip.py")
m = importlib.util.module_from_spec(s)
s.loader.exec_module(m)

src = ROOT / "build" / "spritesheet.png"
w, h, p = m.read_png(src)
assert h == 2288 and w in (1536, 6144), (w, h)

# 原图集已被扩展过一次时，先取前 8 列作为原始源
if w == 6144:
    W, H = 6144, 2288
    orig = bytearray(w * h * 4)
    for row in range(11):
        for col in range(8):
            sx, sy = col * 192, row * 208
            for y in range(208):
                so = ((sy + y) * w + sx) * 4
                do = ((sy + y) * 1536 + col * 192) * 4
                orig[do:do + 192 * 4] = p[so:so + 192 * 4]
    p = bytes(orig)
    w = 1536

visible_counts = []
for row in range(11):
    count = 0
    for col in range(8):
        sx, sy = col * 192, row * 208
        if any(p[((sy + y) * w + sx + x) * 4 + 3] for y in range(208) for x in range(192)):
            count += 1
        else:
            break
    visible_counts.append(max(count, 1))
print("VISIBLE_COUNTS", visible_counts)

W, H = 6144, 2288
out = bytearray(W * H * 4)
for row in range(11):
    n = visible_counts[row]
    for col in range(32):
        sc = col % n
        sx, sy = sc * 192, row * 208
        for y in range(208):
            so = ((sy + y) * w + sx) * 4
            do = ((row * 208 + y) * W + col * 192) * 4
            out[do:do + 192 * 4] = p[so:so + 192 * 4]
dst = ROOT / "assets" / "atlas" / "spritesheet.png"
m.write_png(dst, W, H, bytes(out))
print("EXPANDED_ATLAS_OK", W, H)
