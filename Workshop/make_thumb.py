"""Workshop thumbnail drafts for NPC Ignore.

usage: python make_thumb.py <screenshot> <out_dir>
Writes thumb_a_crosshair.png (recommended) and thumb_b_nosign.png (no-sign over the face).
"""
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

SRC, OUT = Path(sys.argv[1]), Path(sys.argv[2])
OUT.mkdir(parents=True, exist_ok=True)

SS = 4  # supersampling for smooth shapes
RED = (226, 38, 38, 255)
FONT = "C:/Windows/Fonts/impact.ttf"

base = Image.open(SRC).convert("RGBA")
W, H = base.size


def overlay():
    return Image.new("RGBA", (W * SS, H * SS), (0, 0, 0, 0))


def finish(img, layer):
    return Image.alpha_composite(img, layer.resize((W, H), Image.LANCZOS))


def shadow(layer, radius=6, offset=(3, 4), alpha=170):
    """A soft dark copy of a layer's shapes, to lift them off the photo."""
    a = layer.split()[3].resize((W, H), Image.LANCZOS)
    sh = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    sh.putalpha(a.point(lambda v: v * alpha // 255))
    sh = sh.filter(ImageFilter.GaussianBlur(radius))
    out = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    out.paste(sh, offset, sh)
    return out


def title(img, text="NPC IGNORE", size=150, y=34):
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    font = ImageFont.truetype(FONT, size)
    w = d.textlength(text, font=font)
    x = (W - w) / 2
    d.text((x, y), text, font=font, fill=(255, 255, 255, 255), stroke_width=9, stroke_fill=(20, 20, 24, 255))
    img = Image.alpha_composite(img, shadow_simple(layer))
    return Image.alpha_composite(img, layer)


def shadow_simple(layer, radius=8, offset=(4, 6), alpha=150):
    a = layer.split()[3]
    sh = Image.new("RGBA", layer.size, (0, 0, 0, 0))
    sh.putalpha(a.point(lambda v: v * alpha // 255))
    sh = sh.filter(ImageFilter.GaussianBlur(radius))
    out = Image.new("RGBA", layer.size, (0, 0, 0, 0))
    out.paste(sh, offset, sh)
    return out


def crossed_crosshair(img, cx, cy, r):
    """A target reticle with a slash through it: 'not a target'."""
    layer = overlay()
    d = ImageDraw.Draw(layer)
    c, R = (cx * SS, cy * SS), r * SS
    ring = int(r * 0.13) * SS
    outline = ring + 6 * SS

    def reticle(colour, extra):
        d.ellipse([c[0] - R - extra / 2, c[1] - R - extra / 2, c[0] + R + extra / 2, c[1] + R + extra / 2], outline=colour, width=int(ring + extra))
        tick = R * 0.55
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            a = (c[0] + dx * (R - tick * 0.6), c[1] + dy * (R - tick * 0.6))
            b = (c[0] + dx * (R + tick * 0.45), c[1] + dy * (R + tick * 0.45))
            d.line([a, b], fill=colour, width=int(ring + extra))
        dot = ring * 0.9 + extra / 2
        d.ellipse([c[0] - dot, c[1] - dot, c[0] + dot, c[1] + dot], fill=colour)

    def slash(colour, extra):
        k = R * 1.05
        d.line([(c[0] - k * 0.72, c[1] - k * 0.72), (c[0] + k * 0.72, c[1] + k * 0.72)], fill=colour, width=int(ring * 1.25 + extra))

    reticle((18, 18, 22, 255), outline - ring)
    slash((18, 18, 22, 255), outline - ring)
    reticle((255, 255, 255, 255), 0)
    slash(RED, 0)
    img = Image.alpha_composite(img, shadow(layer))
    return finish(img, layer)


def no_sign(img, cx, cy, r, alpha=235):
    """The classic prohibition sign: red ring with a diagonal bar."""
    layer = overlay()
    d = ImageDraw.Draw(layer)
    c, R = (cx * SS, cy * SS), r * SS
    ring = int(r * 0.16) * SS
    col = RED[:3] + (alpha,)
    d.ellipse([c[0] - R, c[1] - R, c[0] + R, c[1] + R], outline=(18, 18, 22, alpha), width=ring + 8 * SS)
    d.ellipse([c[0] - R + 4 * SS, c[1] - R + 4 * SS, c[0] + R - 4 * SS, c[1] + R - 4 * SS], outline=col, width=ring)
    k = R - ring / 2
    d.line([(c[0] - k * 0.707, c[1] - k * 0.707), (c[0] + k * 0.707, c[1] + k * 0.707)], fill=col, width=ring)
    img = Image.alpha_composite(img, shadow(layer))
    return finish(img, layer)


def vignette(img, strength=110):
    """Darken the top edge a touch so the white title pops against the sky."""
    grad = Image.new("L", (1, H))
    for y in range(H):
        t = max(0.0, 1 - y / (H * 0.32))
        grad.putpixel((0, y), int(strength * t * t))
    grad = grad.resize((W, H))
    dark = Image.new("RGBA", (W, H), (10, 20, 40, 0))
    dark.putalpha(grad)
    return Image.alpha_composite(img, dark)


# A: crossed-out crosshair in the gap between the two heads; his face stays visible.
a = vignette(base)
a = crossed_crosshair(a, cx=497, cy=292, r=58)
a = title(a)
a.convert("RGB").save(OUT / "thumb_a_crosshair.png")

# B: your idea, a no-sign over the player's face.
b = vignette(base)
b = no_sign(b, cx=318, cy=352, r=150)
b = title(b)
b.convert("RGB").save(OUT / "thumb_b_nosign.png")

print(OUT / "thumb_a_crosshair.png")
print(OUT / "thumb_b_nosign.png")
