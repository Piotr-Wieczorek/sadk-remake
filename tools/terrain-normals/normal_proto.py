"""Prototype: improve a weak (4-bit, coarse) terrain normal map. Usage: normal_proto.py <normal.dds> <diffuse.dds> <out dir>
<nrmScale> <texScale>"""
import struct, sys, os
import numpy as np
from PIL import Image

nrm_path, dif_path, out, nrm_scale, tex_scale = sys.argv[1], sys.argv[2], sys.argv[3], float(sys.argv[4]), float(sys.argv[5])


def load_a4r4g4b4(p):
    d = open(p, 'rb').read()
    h, w = struct.unpack_from('<II', d, 12)
    v = np.frombuffer(d, '<u2', w * h, 128).reshape(h, w).astype(np.int32)
    r, g, b = (v >> 8) & 15, (v >> 4) & 15, v & 15
    return np.stack([r, g, b], -1) / 15.0 * 2 - 1


def load_dxt1(p):
    d = open(p, 'rb').read()
    h, w = struct.unpack_from('<II', d, 12)
    bw, bh = w // 4, h // 4
    blk = np.frombuffer(d, np.uint8, bw * bh * 8, 128).reshape(bh, bw, 8)
    c0 = blk[..., 0].astype(np.int32) | blk[..., 1].astype(np.int32) << 8
    c1 = blk[..., 2].astype(np.int32) | blk[..., 3].astype(np.int32) << 8
    def rgb(c): return np.stack([(c >> 11 & 31) * 255 / 31, (c >> 5 & 63) * 255 / 63, (c & 31) * 255 / 31], -1)
    a, b = rgb(c0), rgb(c1)
    four = (c0 > c1)[..., None]
    pal = np.stack([a, b, np.where(four, (2 * a + b) / 3, (a + b) / 2), np.where(four, (a + 2 * b) / 3, 0)], 2)
    idx = blk[..., 4:8].astype(np.int64)
    bits = idx[..., 0] | idx[..., 1] << 8 | idx[..., 2] << 16 | idx[..., 3] << 24
    sel = np.stack([(bits >> (2 * i)) & 3 for i in range(16)], -1)  # bh, bw, 16
    px = np.take_along_axis(pal, sel[..., None].repeat(3, -1), 2)  # bh, bw, 16, 3
    return px.reshape(bh, bw, 4, 4, 3).transpose(0, 2, 1, 3, 4).reshape(h, w, 3) / 255.0


def integrate(n, ysign):
    """Frankot-Chellappa: the least-squares height of the gradients (periodic, so exact for a tiling texture)."""
    nz = np.clip(n[..., 2], 0.2, None)
    p, q = -n[..., 0] / nz, -ysign * n[..., 1] / nz
    h, w = p.shape
    u = np.fft.fftfreq(w)[None, :] * 2 * np.pi
    v = np.fft.fftfreq(h)[:, None] * 2 * np.pi
    den = u * u + v * v
    den[0, 0] = 1
    H = (-1j * u * np.fft.fft2(p) - 1j * v * np.fft.fft2(q)) / den
    H[0, 0] = 0
    return H


def fft_resample(H, size, sigma):
    """Upsample a height spectrum by zero padding, with a Gaussian low-pass (sigma in source texels) against the
    quantisation steps."""
    h, w = H.shape
    v = np.fft.fftfreq(h)[:, None]; u = np.fft.fftfreq(w)[None, :]
    H = H * np.exp(-2 * (np.pi * sigma) ** 2 * (u * u + v * v))
    S = np.zeros((size, size), complex)
    hh = h // 2
    S[:hh, :hh] = H[:hh, :hh]; S[:hh, -hh:] = H[:hh, -hh:]; S[-hh:, :hh] = H[-hh:, :hh]; S[-hh:, -hh:] = H[-hh:, -hh:]
    return np.real(np.fft.ifft2(S)) * (size * size) / (h * w), size / w


def normals_from_height(hgt, texel, ysign, strength=1.0):
    dx = (np.roll(hgt, -1, 1) - np.roll(hgt, 1, 1)) / 2 / texel * strength
    dy = (np.roll(hgt, -1, 0) - np.roll(hgt, 1, 0)) / 2 / texel * strength
    n = np.stack([-dx, -ysign * dy, np.ones_like(dx)], -1)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)


def rnm(base, detail):
    """Reoriented normal mapping (Barré-Brisebois & Hill): detail laid onto base."""
    t = base + np.array([0, 0, 1.0]); u = detail * np.array([-1, -1, 1.0])
    r = t * np.sum(t * u, -1, keepdims=True) / t[..., 2:3] - u
    return r / np.linalg.norm(r, axis=-1, keepdims=True)


def sample(img, uv):
    """Bilinear, repeating; uv in texels."""
    h, w = img.shape[:2]
    x, y = uv[..., 0] - 0.5, uv[..., 1] - 0.5
    x0, y0 = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = (x - x0)[..., None], (y - y0)[..., None]
    g = lambda yy, xx: img[yy % h, xx % w]
    return (g(y0, x0) * (1 - fx) * (1 - fy) + g(y0, x0 + 1) * fx * (1 - fy) + g(y0 + 1, x0) * (1 - fx) * fy
            + g(y0 + 1, x0 + 1) * fx * fy)


n0 = load_a4r4g4b4(nrm_path)
alb = load_dxt1(dif_path)
N = n0.shape[0]

# which green convention integrates: the one whose re-derived normals match the map best
best = None
for ys in (1, -1):
    H = integrate(n0, ys)
    hgt = np.real(np.fft.ifft2(H))
    nr = normals_from_height(hgt, 1.0, ys)
    c = np.mean([np.corrcoef(nr[..., k].ravel(), n0[..., k].ravel())[0, 1] for k in (0, 1)])
    print(f'green sign {ys:+d}: re-derived vs map correlation {c:.3f}')
    if best is None or c > best[0]: best = (c, ys, H)
_, ys, H = best

# dequantised, at the diffuse's resolution
hgt_up, scale = fft_resample(H, 1024, sigma=0.6)
n_deq = normals_from_height(hgt_up, 1.0 / scale, ys)
n_deq2 = normals_from_height(hgt_up, 1.0 / scale, ys, strength=2.0)
hgt0 = np.real(np.fft.ifft2(H))
print('height range (map texels)', hgt0.min().round(2), hgt0.max().round(2))
Image.fromarray(((hgt0 - hgt0.min()) / np.ptp(hgt0) * 255).astype(np.uint8)).save(os.path.join(out, 'height.png'))

# detail from the albedo: high-passed luminance as height, at the diffuse's own tiling
lum = alb @ np.array([0.299, 0.587, 0.114])
F = np.fft.fft2(lum)
fv = np.fft.fftfreq(lum.shape[0])[:, None]; fu = np.fft.fftfreq(lum.shape[1])[None, :]
blur = np.real(np.fft.ifft2(F * np.exp(-2 * (np.pi * 6) ** 2 * (fu * fu + fv * fv))))
detail_h = (lum - blur)
detail_h /= detail_h.std()
n_det = normals_from_height(detail_h * 1.5, 1.0, ys)

# render a 33 world-unit square (one tile of the normal map) at 1024 px under a low sun, as the terrain would show it
R = 1024
world = 1.0 / nrm_scale
gy, gx = np.mgrid[0:R, 0:R] + 0.5
wx, wz = gx / R * world, gy / R * world
uv_n = np.stack([wx * nrm_scale * N, wz * nrm_scale * N], -1)
uv_d = np.stack([wx * tex_scale * 1024, wz * tex_scale * 1024], -1)
uv_up = uv_n * (1024 / N)
L = np.array([0.55, 0.35, 0.76]); L /= np.linalg.norm(L)
A = sample(alb, uv_d)


def shade(n, albedo=True):
    n = n / np.linalg.norm(n, axis=-1, keepdims=True)
    lit = np.clip(n @ L, 0, 1)[..., None] * 0.75 + 0.35  # light * N.L + ambient, gamma space as the original
    c = lit * (A if albedo else np.full(3, 0.6))
    return (np.clip(c, 0, 1) * 255).astype(np.uint8)


n_orig_s = sample(n0, uv_n)
n_deq_s = sample(n_deq, uv_up)
n_deq2_s = sample(n_deq2, uv_up)
n_comb = rnm(n_deq2_s, sample(n_det, uv_d))
panels = [('1 original', n_orig_s), ('2 dequantised', n_deq_s), ('3 dequantised x2', n_deq2_s), ('4 x2 + albedo detail', n_comb)]
for albedo, name in ((False, 'lit_grey.png'), (True, 'lit_albedo.png')):
    crop = slice(0, 512)  # a quarter of the tile, so the pixels are visible
    row = np.concatenate([np.pad(shade(n, albedo)[crop, crop], ((0, 0), (0, 8), (0, 0))) for _, n in panels], 1)
    Image.fromarray(row).save(os.path.join(out, name))
print('panels:', ', '.join(p for p, _ in panels))
