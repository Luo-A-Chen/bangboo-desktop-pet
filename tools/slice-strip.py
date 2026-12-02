# 将 AI 生成的横向帧条带切分为 192x208 单元帧
# 用法: python slice-strip.py <strip.png> <输出前缀> <帧数> [pad-last|pad-first|none]
import struct, sys, zlib
from pathlib import Path
from collections import deque


def read_png(path):
    data = Path(path).read_bytes()
    assert data[:8] == b"\x89PNG\r\n\x1a\n"
    off = 8
    w = h = None
    idat = b""
    ctype = None
    while off < len(data):
        ln, typ = struct.unpack(">I4s", data[off:off + 8])
        chunk = data[off + 8:off + 8 + ln]
        if typ == b"IHDR":
            w, h, bd, ctype, comp, filt, inter = struct.unpack(">IIBBBBB", chunk)
            assert bd == 8 and inter == 0
        elif typ == b"IDAT":
            idat += chunk
        elif typ == b"IEND":
            break
        off += 12 + ln
    ch = 4 if ctype == 6 else 3
    raw = zlib.decompress(idat)
    stride = w * ch
    px = bytearray(w * h * ch)
    pos = 0
    prev = bytearray(stride)
    for y in range(h):
        f = raw[pos]
        pos += 1
        line = bytearray(raw[pos:pos + stride])
        pos += stride
        if f == 1:
            for i in range(ch, stride):
                line[i] = (line[i] + line[i - ch]) & 255
        elif f == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 255
        elif f == 3:
            for i in range(stride):
                a = line[i - ch] if i >= ch else 0
                line[i] = (line[i] + ((a + prev[i]) >> 1)) & 255
        elif f == 4:
            for i in range(stride):
                a = line[i - ch] if i >= ch else 0
                b = prev[i]
                c = prev[i - ch] if i >= ch else 0
                pp = a + b - c
                pa, pb, pc = abs(pp - a), abs(pp - b), abs(pp - c)
                line[i] = (line[i] + (a if (pa <= pb and pa <= pc) else (b if pb <= pc else c))) & 255
        px[y * stride:(y + 1) * stride] = line
        prev = line
    if ch == 3:
        rgba = bytearray(w * h * 4)
        for i in range(w * h):
            rgba[i * 4:i * 4 + 3] = px[i * 3:i * 3 + 3]
            rgba[i * 4 + 3] = 255
        px = rgba
    return w, h, bytes(px)


def write_png(path, w, h, rgba):
    raw = b"".join(b"\x00" + rgba[y * w * 4:(y + 1) * w * 4] for y in range(h))

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)

    Path(path).write_bytes(
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(raw, 6))
        + chunk(b"IEND", b""))


def flood_clear_white(w, h, px, threshold=228):
    """从画布边缘洪泛清除近白背景（角色内部白色不连通边界则保留）。
    threshold 可调低以清除浅灰噪块（噪点与背景连通时一并带走）"""
    W, H = w, h
    white = bytearray(W * H)
    for i in range(W * H):
        r, g, b, a = px[i * 4:i * 4 + 4]
        if r > threshold and g > threshold and b > threshold:
            white[i] = 1
    visited = bytearray(W * H)
    dq = deque()
    for x in range(W):
        dq += [(x, 0), (x, H - 1)]
    for y in range(H):
        dq += [(0, y), (W - 1, y)]
    out = bytearray(px)
    while dq:
        x, y = dq.popleft()
        i = y * W + x
        if visited[i] or not white[i]:
            continue
        visited[i] = 1
        out[i * 4 + 3] = 0
        if x > 0:
            dq.append((x - 1, y))
        if x < W - 1:
            dq.append((x + 1, y))
        if y > 0:
            dq.append((x, y - 1))
        if y < H - 1:
            dq.append((x, y + 1))
    return bytes(out)


def strip_outer_gray(cw, h, sub, rounds=3):
    """去掉角色深色轮廓之外的灰色抗锯齿残留，不处理角色内部白色区域。"""
    for _ in range(rounds):
        kill = []
        for y in range(h):
            for x in range(cw):
                i = y * cw + x
                off = i * 4
                r, g, b, a = sub[off:off + 4]
                if a <= 10 or max(r, g, b) - min(r, g, b) > 30 or (r + g + b) / 3 <= 52:
                    continue
                exposed = False
                for dx, dy in ((-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1)):
                    nx, ny = x + dx, y + dy
                    if nx < 0 or nx >= cw or ny < 0 or ny >= h or sub[(ny * cw + nx) * 4 + 3] <= 10:
                        exposed = True
                        break
                if exposed:
                    kill.append(i)
        if not kill:
            break
        for i in kill:
            sub[i * 4:i * 4 + 4] = b"\x00\x00\x00\x00"


def despeckle(cw, h, sub, rounds=3):
    """清除孤立噪点（不透明但邻居几乎全透明的像素）"""
    for _ in range(rounds):
        kill = []
        for y in range(h):
            for x in range(cw):
                i = y * cw + x
                if sub[i * 4 + 3] <= 10:
                    continue
                cnt = 0
                for dx, dy in ((-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1)):
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < cw and 0 <= ny < h and sub[(ny * cw + nx) * 4 + 3] > 10:
                        cnt += 1
                if cnt < 2:
                    kill.append(i)
        if not kill:
            break
        for i in kill:
            sub[i * 4 + 3] = 0


def label_components(cw, h, sub):
    """4 连通标记不透明区域，返回 (label_of, sizes)"""
    label_of = [0] * (cw * h)
    seen = bytearray(cw * h)
    sizes = {}
    nxt = 0
    for y in range(h):
        for x in range(cw):
            i = y * cw + x
            if seen[i] or sub[i * 4 + 3] <= 10:
                continue
            nxt += 1
            size = 0
            stack = [(x, y)]
            while stack:
                cx, cy = stack.pop()
                ci = cy * cw + cx
                if seen[ci] or sub[ci * 4 + 3] <= 10:
                    continue
                seen[ci] = 1
                label_of[ci] = nxt
                size += 1
                for nx, ny in ((cx - 1, cy), (cx + 1, cy), (cx, cy - 1), (cx, cy + 1)):
                    if 0 <= nx < cw and 0 <= ny < h:
                        stack.append((nx, ny))
            sizes[nxt] = size
    return label_of, sizes


def bbox_of(label_of, cw, h, lab):
    minx, maxx, miny, maxy = cw, -1, h, -1
    for y in range(h):
        for x in range(cw):
            if label_of[y * cw + x] == lab:
                if x < minx:
                    minx = x
                if x > maxx:
                    maxx = x
                if y < miny:
                    miny = y
                if y > maxy:
                    maxy = y
    return minx, maxx, miny, maxy


def remove_generated_mouth(cell, box, sample_y):
    """邦布没有嘴：用同列面部像素覆盖 AI 多画的中央嘴部弧线。"""
    x0, y0, x1, y1 = box
    source_row = bytes(cell[sample_y * 192 * 4:(sample_y + 1) * 192 * 4])
    for y in range(y0, y1):
        for x in range(x0, x1):
            di = (y * 192 + x) * 4
            si = x * 4
            cell[di:di + 4] = source_row[si:si + 4]


def slice_strip(strip_path, prefix, n, pad, outdir):
    w, h, px = read_png(strip_path)
    # 先清除近白底纹，再单独处理外圈灰色残留；不让灰色洪泛进入角色白色区域。
    px = flood_clear_white(w, h, px, 228)
    px = flood_clear_white(w, h, px, 200)
    cw = w // n
    outdir = Path(outdir)
    outdir.mkdir(parents=True, exist_ok=True)
    cells = []
    for k in range(n):
        x0, x1 = k * cw, (k + 1) * cw
        sub = bytearray(cw * h * 4)
        for y in range(h):
            sub[y * cw * 4:(y + 1) * cw * 4] = px[(y * w + x0) * 4:(y * w + x1) * 4]
        strip_outer_gray(cw, h, sub)
        despeckle(cw, h, sub)
        label_of, sizes = label_components(cw, h, sub)
        if not sizes:
            print(f"  {prefix}{k}: EMPTY")
            cells.append(None)
            continue
        main = max(sizes, key=sizes.get)
        mminx, mmaxx, mminy, mmaxy = bbox_of(label_of, cw, h, main)
        # 保留：距主块近的小部件（爱心/Z 字母），但排除白底上不可见的装饰杂散与边缘角标/水印
        keep = {main}
        for lab in sizes:
            if lab == main:
                continue
            lminx, lmaxx, lminy, lmaxy = bbox_of(label_of, cw, h, lab)
            dxgap = max(lminx - mmaxx, mminx - lmaxx, 0)
            dygap = max(lminy - mmaxy, mminy - lmaxy, 0)
            if not (dxgap <= 18 and dygap <= 18 and sizes[lab] >= 30):
                continue
            # 贴着单元格边缘的组件一律丢弃（角标、圆形水印头像等）
            if lminx <= 6 or lmaxx >= cw - 7 or lminy <= 6 or lmaxy >= h - 7:
                continue
            # 以近白色像素为主的组件丢弃（白底生成图里不可见的闪光/括号，透明化后暴露）
            whiteish = 0
            total = sizes[lab]
            for yy in range(lminy, lmaxy + 1):
                for xx in range(lminx, lmaxx + 1):
                    if label_of[yy * cw + xx] == lab:
                        ii = (yy * cw + xx) * 4
                        r, g, b, a = sub[ii:ii + 4]
                        if r > 225 and g > 225 and b > 225:
                            whiteish += 1
            if total > 0 and whiteish / total > 0.6:
                continue
            keep.add(lab)
        for i in range(cw * h):
            if sub[i * 4 + 3] > 10 and label_of[i] not in keep:
                sub[i * 4 + 3] = 0
        # 主块窗口（顶部留飘浮物空间），缩放进 192x208，底部锚定
        wx0 = max(0, mminx - 28)
        wx1 = min(cw, mmaxx + 29)
        wy0 = max(0, mminy - 52)
        wy1 = min(h, mmaxy + 9)
        ww, wh = wx1 - wx0, wy1 - wy0
        scale = min(176 / ww, 198 / wh)
        nw, nh = max(1, round(ww * scale)), max(1, round(wh * scale))
        cell = bytearray(192 * 208 * 4)
        ox = (192 - nw) // 2
        oy = 204 - nh
        for dy in range(nh):
            sy = wy0 + int(dy / scale)
            for dx in range(nw):
                sx = wx0 + int(dx / scale)
                si = (sy * cw + sx) * 4
                di = ((oy + dy) * 192 + ox + dx) * 4
                cell[di:di + 4] = sub[si:si + 4]
        if prefix == "happy" and k == 1:
            remove_generated_mouth(cell, (93, 116, 109, 124), 116)
        elif prefix == "happy" and k == 4:
            remove_generated_mouth(cell, (94, 118, 109, 124), 117)
        cells.append(bytes(cell))
        print(f"  {prefix}{k}: char {mmaxx - mminx + 1}x{mmaxy - mminy + 1}, kept {len(keep)} comps")
    # 补齐到 6 帧
    while len(cells) < 6:
        src = cells[-1] if pad == "pad-last" else cells[0]
        cells.append(src)
        print(f"  {prefix}{len(cells) - 1}: padded ({pad})")
    for k, cell in enumerate(cells[:6]):
        if cell is not None:
            write_png(outdir / f"{prefix}-{k}.png", 192, 208, cell)


if __name__ == "__main__":
    strip, prefix, n = sys.argv[1], sys.argv[2], int(sys.argv[3])
    pad = sys.argv[4] if len(sys.argv) > 4 else "pad-last"
    outdir = sys.argv[5] if len(sys.argv) > 5 else r"E:/Tool/bangbu/桌面宠物/app/assets/extra-frames"
    print(Path(strip).name)
    slice_strip(strip, prefix, n, pad, outdir)
