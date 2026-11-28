"""Makes a hub room surface's tiling images from one colour image: an optional seamless pass
(cross-fades the colour image with its half-offset copy so it tiles without a seam), a size
cap, and a tangent-space normal map derived from the colour's luminance (the image's own
shading read as height), with wrap-around gradients so the normal map tiles too.

    python Tools/hubart/make_surface_maps.py <colour.png> <out_colour.png> <out_normal.png>
        [--size 1024] [--strength 2.0] [--blur 1.0] [--detail 0.6] [--seamless]

strength scales the height slope (higher = deeper relief); blur (pixels) softens the height
before the gradient so speckle does not become noise; detail mixes the fine-scale height
(the colour minus a wide blur, i.e. fibres, grain) over the broad one (seams, plank joints).
Needs numpy and Pillow (the Windows box's system python has both).
"""

import argparse

import numpy as np
from PIL import Image


def seamless(img):
    """Cross-fade with the half-offset copy: the result's edges are the source's middle."""
    a = np.asarray(img, dtype=np.float32)
    h, w = a.shape[:2]
    b = np.roll(np.roll(a, h // 2, axis=0), w // 2, axis=1)
    y = np.abs(np.linspace(-1.0, 1.0, h))[:, None]
    x = np.abs(np.linspace(-1.0, 1.0, w))[None, :]
    # weight of the offset copy: 1 at the edges, 0 in the middle
    m = np.clip(np.maximum(x, y) ** 3, 0.0, 1.0)[..., None]
    return Image.fromarray(np.clip(a * (1 - m) + b * m, 0, 255).astype(np.uint8))


def wrap_blur(gray, radius):
    """Separable Gaussian blur that wraps around the edges (so the result still tiles)."""
    if radius <= 0:
        return gray
    r = int(radius * 3) + 1
    k = np.exp(-0.5 * (np.arange(-r, r + 1) / float(radius)) ** 2)
    k /= k.sum()
    out = np.zeros_like(gray)
    for i, w in enumerate(k):
        out += w * np.roll(gray, i - r, axis=1)
    res = np.zeros_like(out)
    for i, w in enumerate(k):
        res += w * np.roll(out, i - r, axis=0)
    return res


def normal_map(rgb, strength, blur, detail):
    a = np.asarray(rgb.convert("RGB"), dtype=np.float32) / 255.0
    lum = 0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]
    broad = wrap_blur(lum, max(blur, 0.0))
    wide = wrap_blur(lum, 24.0)
    height = broad + detail * (broad - wide)
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5 * strength
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5 * strength
    # Unity / OpenGL convention: +Y up (green up); image rows go down, so flip dy.
    n = np.stack([-dx, dy, np.ones_like(dx)], axis=-1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return Image.fromarray(np.clip((n * 0.5 + 0.5) * 255.0 + 0.5, 0, 255).astype(np.uint8))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("colour")
    ap.add_argument("out_colour")
    ap.add_argument("out_normal")
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--strength", type=float, default=2.0)
    ap.add_argument("--blur", type=float, default=1.0)
    ap.add_argument("--detail", type=float, default=0.6)
    ap.add_argument("--seamless", action="store_true")
    a = ap.parse_args()
    img = Image.open(a.colour).convert("RGB")
    if img.size != (a.size, a.size):
        img = img.resize((a.size, a.size), Image.LANCZOS)
    if a.seamless:
        img = seamless(img)
    img.save(a.out_colour)
    normal_map(img, a.strength, a.blur, a.detail).save(a.out_normal)
    print("[surface] %s -> %s + %s" % (a.colour, a.out_colour, a.out_normal))


if __name__ == "__main__":
    main()
