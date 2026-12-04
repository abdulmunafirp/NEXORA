"""Extracts the client header artwork from the reference page image (page.jpg, 2479 x 3508 px, A4 at ~300 dpi)."""
import sys
from PIL import Image, ImageFilter

src, out = sys.argv[1], sys.argv[2]
page = Image.open(src).convert("RGB")
BAND_H = 585
band = page.crop((0, 0, page.width, BAND_H))


def alpha_mask(region, alpha_of):
    rgba = Image.new("RGBA", region.size)
    px, dst = region.load(), rgba.load()
    for y in range(region.height):
        for x in range(region.width):
            r, g, b = px[x, y]
            a, colour = alpha_of(r, g, b)
            dst[x, y] = (*colour, a)
    return rgba.crop(rgba.getbbox())


def logo_alpha(r, g, b):
    lum = 0.299 * r + 0.587 * g + 0.114 * b
    a = max(0, min(255, int((200 - lum) / 170 * 255)))
    return a, (17, 17, 17)


def leaf_alpha(r, g, b):
    mx, mn = max(r, g, b), min(r, g, b)
    sat = (mx - mn) / mx if mx else 0
    a = max(0, min(255, int((sat - 0.28) / 0.22 * 255)))
    return a, (196, 150, 64)


LOGO = (100, 60, 680, 520)
LEAF = (2180, 60, 2400, 230)
alpha_mask(band.crop(LOGO), logo_alpha).save(f"{out}/logo.png", optimize=True)
alpha_mask(band.crop(LEAF), leaf_alpha).save(f"{out}/header-accent.png", optimize=True)

# Background: cover the logo and the leaf with nearby plain pattern, softened at the edges.
clean = band.copy()
for (x0, y0, x1, y1), sx in ((LOGO, 1300), (LEAF, 1600)):
    patch = band.crop((sx, y0, sx + (x1 - x0), y1))
    mask = Image.new("L", patch.size, 0)
    mask.paste(255, (12, 12, patch.width - 12, patch.height - 12))
    clean.paste(patch, (x0, y0), mask.filter(ImageFilter.GaussianBlur(8)))
clean.resize((clean.width // 2, clean.height // 2), Image.LANCZOS).save(f"{out}/header-background.jpg", quality=82, optimize=True)
print("ok", band.size)
