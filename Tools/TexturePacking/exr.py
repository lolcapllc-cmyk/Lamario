"""Reads scanline OpenEXR images with half-float channels and none, RLE or ZIP compression."""
import struct, zlib, numpy as np
def header(d):
    p = 8; h = {}
    while d[p]:
        e = d.index(b"\0", p); n = d[p:e].decode(); p = e + 1; e = d.index(b"\0", p); p = e + 1
        s, = struct.unpack_from("<i", d, p); p += 4; h[n] = d[p:p + s]; p += s
    return h, p + 1
def channels(b):
    p = 0; o = []
    while b[p]:
        e = b.index(b"\0", p); o.append((b[p:e].decode(), struct.unpack_from("<i", b, e + 1)[0])); p = e + 17
    return o
def rle(b):
    o = bytearray(); p = 0
    while p < len(b):
        c = b[p]; c = c - 256 if c > 127 else c; p += 1
        if c < 0: o += b[p:p - c]; p -= c
        else: o += bytes([b[p]]) * (c + 1); p += 1
    return bytes(o)
def read(path):
    d = open(path, "rb").read(); h, p = header(d); ch = channels(h["channels"]); c = h["compression"][0]
    x0, y0, x1, y1 = struct.unpack("<4i", h["dataWindow"]); w, H = x1 - x0 + 1, y1 - y0 + 1; lines = {0: 1, 1: 1, 2: 1, 3: 16}[c]
    out = np.zeros((H, len(ch), w), np.float32); sizes = [2 if t == 1 else 4 for _, t in ch]; row = sum(sizes) * w
    for off in struct.unpack_from("<%dQ" % ((H + lines - 1) // lines), d, p):
        y, n = struct.unpack_from("<ii", d, off); b = d[off + 8:off + 8 + n]; k = min(lines, H - (y - y0)); want = row * k
        if n < want:
            b = np.frombuffer(rle(b) if c == 1 else zlib.decompress(b), np.uint8).astype(np.int64)
            b = b.copy(); b[1:] -= 128; b = (np.cumsum(b) & 255).astype(np.uint8); m = (len(b) + 1) // 2; q = np.empty_like(b); q[0::2] = b[:m]; q[1::2] = b[m:]; b = q.tobytes()
        a = 0
        for l in range(k):
            for i, s in enumerate(sizes): out[y - y0 + l, i] = np.frombuffer(b, "<f2" if s == 2 else "<f4", w, a); a += s * w
    return {n: out[:, i] for i, (n, _) in enumerate(ch)}
