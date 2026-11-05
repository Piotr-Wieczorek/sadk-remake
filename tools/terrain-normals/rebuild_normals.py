"""Demo: rebuild the terrain's normal maps through their height field and write them as a mod that overrides them.
Usage: rebuild_normals.py <decrypted game folder> <mod folder> <strength>

Per map: decode -> integrate to a height (Frankot-Chellappa, periodic) -> FFT upsample (x4, at most 1024) with a light
low-pass against the quantisation steps -> normals from the height times <strength> -> mips -> BC5 (alpha all 255) or
A8R8G8B8 (alpha kept), the headers as the remake's converter writes them."""
import os, re, struct, sys, collections
import numpy as np

game, mod, strength = sys.argv[1], sys.argv[2], float(sys.argv[3])
# with a 4th argument "height": every map is A8R8G8B8 and its blue holds a parallax height (0..1, 1 = top), the height
# field high-passed (features below a 16th of the tile) and spread over its 2nd..98th percentile; Godot's NORMAL_MAP
# rebuilds z from x and y, so the blue is free for the trial shader
HEIGHT = len(sys.argv) > 4 and sys.argv[4] == 'height'
SIGMA = 0.6
DRAWN = {'0', '1', '3'}  # plain, under-water, specular: Godot's NORMAL_MAP with z rebuilt; ice/lava/swamp left alone


def bc1_colour(blk):
    c0 = blk[..., 0].astype(np.int32) | blk[..., 1].astype(np.int32) << 8
    c1 = blk[..., 2].astype(np.int32) | blk[..., 3].astype(np.int32) << 8
    def rgb(c): return np.stack([(c >> 11 & 31) * 255 / 31, (c >> 5 & 63) * 255 / 63, (c & 31) * 255 / 31], -1)
    a, b = rgb(c0), rgb(c1)
    four = (c0 > c1)[..., None]
    pal = np.stack([a, b, np.where(four, (2 * a + b) / 3, (a + b) / 2), np.where(four, (a + 2 * b) / 3, 0)], 2)
    i = blk[..., 4:8].astype(np.int64)
    bits = i[..., 0] | i[..., 1] << 8 | i[..., 2] << 16 | i[..., 3] << 24
    sel = np.stack([(bits >> (2 * k)) & 3 for k in range(16)], -1)
    return np.take_along_axis(pal, sel[..., None].repeat(3, -1), 2)  # bh, bw, 16, 3


def unblock(px, h, w):
    c = px.shape[-1]
    return px.reshape(h // 4, w // 4, 4, 4, c).transpose(0, 2, 1, 3, 4).reshape(h, w, c)


def decode(path):
    """RGBA in 0..1 of the top level."""
    d = open(path, 'rb').read()
    h, w = struct.unpack_from('<II', d, 12)
    pf = struct.unpack_from('<8I', d, 76)
    if pf[1] & 4:
        cc = d[84:88]
        bs = 8 if cc == b'DXT1' else 16
        blk = np.frombuffer(d, np.uint8, (h // 4) * (w // 4) * bs, 128).reshape(h // 4, w // 4, bs)
        if cc == b'DXT1':
            rgb = bc1_colour(blk); a = np.full(rgb.shape[:-1] + (1,), 255.0)
        elif cc == b'DXT3':
            rgb = bc1_colour(blk[..., 8:])
            ab = blk[..., :8].astype(np.int64)
            a = np.stack([(ab[..., k // 2] >> (4 * (k % 2))) & 15 for k in range(16)], -1)[..., None] * 17.0
        else:
            raise ValueError(cc)
        return unblock(np.concatenate([rgb, a], -1), h, w) / 255.0
    bits, masks = pf[3], pf[4:8]
    v = np.frombuffer(d, '<u2' if bits == 16 else '<u4', w * h, 128).reshape(h, w).astype(np.int64)
    out = []
    for m in masks:
        if m == 0: out.append(np.ones((h, w))); continue
        sh = (m & -m).bit_length() - 1
        out.append(((v & m) >> sh) / (m >> sh))
    return np.stack(out, -1)


def integrate(n, ys):
    nz = np.clip(n[..., 2], 0.2, None)
    p, q = -n[..., 0] / nz, -ys * n[..., 1] / nz
    h, w = p.shape
    u = np.fft.fftfreq(w)[None, :] * 2 * np.pi; v = np.fft.fftfreq(h)[:, None] * 2 * np.pi
    den = u * u + v * v; den[0, 0] = 1
    H = (-1j * u * np.fft.fft2(p) - 1j * v * np.fft.fft2(q)) / den; H[0, 0] = 0
    return H


def normals(hgt, texel, ys, s):
    dx = (np.roll(hgt, -1, 1) - np.roll(hgt, 1, 1)) / 2 / texel * s
    dy = (np.roll(hgt, -1, 0) - np.roll(hgt, 1, 0)) / 2 / texel * s
    n = np.stack([-dx, -ys * dy, np.ones_like(dx)], -1)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)


def upsample(H, size):
    h, w = H.shape
    v = np.fft.fftfreq(h)[:, None]; u = np.fft.fftfreq(w)[None, :]
    H = H * np.exp(-2 * (np.pi * SIGMA) ** 2 * (u * u + v * v))
    if size == w:
        return np.real(np.fft.ifft2(H)), 1.0
    S = np.zeros((size, size), complex); k = h // 2
    S[:k, :k] = H[:k, :k]; S[:k, -k:] = H[:k, -k:]; S[-k:, :k] = H[-k:, :k]; S[-k:, -k:] = H[-k:, -k:]
    return np.real(np.fft.ifft2(S)) * (size * size) / (h * w), size / w


def parallax_height(hgt):
    size = hgt.shape[0]
    F = np.fft.fft2(hgt)
    v = np.fft.fftfreq(size)[:, None]; u = np.fft.fftfreq(size)[None, :]
    s = size / 16
    hp = hgt - np.real(np.fft.ifft2(F * np.exp(-2 * (np.pi * s) ** 2 * (u * u + v * v))))
    lo, hi = np.percentile(hp, [2, 98])
    return np.clip((hp - lo) / (hi - lo), 0, 1)


def mips(n, a, hb=None):
    levels = [(n, a, hb)]
    while n.shape[0] > 1:
        h, w = n.shape[0] // 2, n.shape[1] // 2
        n = n.reshape(h, 2, w, 2, 3).mean((1, 3)); n = n / np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-6)
        a = a.reshape(h, 2, w, 2).mean((1, 3))
        if hb is not None: hb = hb.reshape(h, 2, w, 2).mean((1, 3))
        levels.append((n, a, hb))
    return levels


def bc4(ch):
    """One BC5 channel: 8-level blocks, endpoints = block max/min."""
    h, w = ch.shape
    ph, pw = max(h, 4), max(w, 4)
    c = np.pad(ch, ((0, ph - h), (0, pw - w)), mode='edge')
    b = c.reshape(ph // 4, 4, pw // 4, 4).transpose(0, 2, 1, 3).reshape(ph // 4, pw // 4, 16)
    hi = b.max(-1); lo = b.min(-1)
    lo = np.where(hi == lo, np.maximum(hi - 1, 0), lo); hi = np.where(hi == lo, lo + 1, hi)
    pal = np.stack([hi, lo] + [((6 - k) * hi + (k + 1) * lo) / 7 for k in range(6)], -1)  # a0 > a1: 8 levels
    idx = np.abs(b[..., None] - pal[..., None, :]).argmin(-1).astype(np.int64)
    bits = np.zeros(idx.shape[:2], np.int64)
    for k in range(16): bits |= idx[..., k] << (3 * k)
    out = np.zeros(idx.shape[:2] + (8,), np.uint8)
    out[..., 0] = hi; out[..., 1] = lo
    for k in range(6): out[..., 2 + k] = (bits >> (8 * k)) & 255
    return out


def write(path, levels, bc5):
    w = levels[0][0].shape[1]; h = levels[0][0].shape[0]
    body = bytearray()
    for n, a, hb in levels:
        if bc5:
            r = np.clip(np.rint((n[..., 0] * 0.5 + 0.5) * 255), 0, 255); g = np.clip(np.rint((n[..., 1] * 0.5 + 0.5) * 255), 0, 255)
            body += np.concatenate([bc4(r), bc4(g)], -1).tobytes()
        else:
            q = lambda x: np.clip(np.rint(x * 255), 0, 255).astype(np.uint32)
            px = q(a) << 24 | q(n[..., 0] * 0.5 + 0.5) << 16 | q(n[..., 1] * 0.5 + 0.5) << 8 | q(n[..., 2] * 0.5 + 0.5 if hb is None else hb)
            body += px.astype('<u4').tobytes()
    if bc5:
        pf = struct.pack('<8I', 32, 4, 0x30315844, 0, 0, 0, 0, 0)
        hdr = struct.pack('<7I', 124, 0xa1007, h, w, (w // 4) * (h // 4) * 16, 0, len(levels)) + bytes(44) + pf
        hdr += struct.pack('<4I', 0x401008, 0, 0, 0) + bytes(4) + struct.pack('<5I', 83, 3, 0, 1, 0)
    else:
        pf = struct.pack('<8I', 32, 0x41, 0, 32, 0xff0000, 0xff00, 0xff, 0xff000000)
        hdr = struct.pack('<7I', 124, 0x2100f, h, w, w * 4, 0, len(levels)) + bytes(44) + pf
        hdr += struct.pack('<4I', 0x401008, 0, 0, 0) + bytes(4)
    open(path, 'wb').write(b'DDS ' + hdr + bytes(body))


t = open(os.path.join(game, 'settings/terrain_static_data.xml'), encoding='latin-1').read()
t = re.sub(r'<!--.*?-->', '', t, flags=re.S)
use = collections.defaultdict(set)
for m in re.finditer(r'<Pattern\b(.*?)/>', t, re.S):
    a = dict(re.findall(r'(\w+)\s*=\s*"([^"]*)"', m.group(1)))
    if a.get('normal'): use[a['normal'].split('\\')[-1]].add(a['type'])
texdir = os.path.join(game, 'map/textures')
names = {f.lower(): f for f in os.listdir(texdir)}
outdir = os.path.join(mod, 'assets/game/map/textures'); os.makedirs(outdir, exist_ok=True)
for ref, types in sorted(use.items()):
    if not types <= DRAWN or ref.lower() == 'z_no_normal.dds':
        print(f'{ref}: skipped ({",".join(sorted(types))})'); continue
    src = decode(os.path.join(texdir, names[ref.lower()]))
    n = src[..., :3] * 2 - 1
    best = None
    for ys in (1, -1):
        H = integrate(n, ys)
        r = normals(np.real(np.fft.ifft2(H)), 1.0, ys, 1.0)
        c = np.mean([np.corrcoef(r[..., k].ravel(), n[..., k].ravel())[0, 1] for k in (0, 1)])
        if best is None or c > best[0]: best = (c, ys, H)
    c, ys, H = best
    size = min(src.shape[1] * 4, max(1024, src.shape[1]))
    hgt, scale = upsample(H, size)
    nn = normals(hgt, 1.0 / scale, ys, strength)
    alpha = src[..., 3]
    if scale != 1:
        k = int(scale); alpha = np.repeat(np.repeat(alpha, k, 0), k, 1)
    bc5 = bool(np.all(alpha >= 1.0 - 1e-6)) and not HEIGHT
    write(os.path.join(outdir, names[ref.lower()]), mips(nn, alpha, parallax_height(hgt) if HEIGHT else None), bc5)
    print(f'{ref}: {src.shape[1]} -> {size}, green {ys:+d}, integrable {c:.3f}, {"BC5" if bc5 else "A8R8G8B8"}')
mid = os.path.basename(os.path.normpath(mod))
open(os.path.join(mod, 'mod.xml'), 'w').write(
    f'<Mod id="{mid}" version="0.0.1">\n  <Title>Rebuilt terrain normal maps (demo)</Title>\n'
    f'  <Description>The terrain normal maps rebuilt through their height field, smoothed and at strength {strength}.</Description>\n</Mod>\n')
