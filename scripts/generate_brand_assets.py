"""Generate deterministic raster assets for the PlasmaBuild Compile Core identity."""

from __future__ import annotations

from pathlib import Path
from shutil import copyfile

from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parents[1]
BRAND_DIR = ROOT / "assets" / "branding"
INSTALLER_DIR = ROOT / "installer" / "windows" / "assets"
VSIX_DIR = ROOT / "src" / "PlasmaBuild.VisualStudio" / "Assets"
DASHBOARD_DIR = ROOT / "src" / "PlasmaBuildNet.Dashboard" / "wwwroot" / "brand"

EMBER = "#ff5a36"
SIGNAL = "#ffb000"
DARK = "#07111b"
LIGHT = "#f7f9fc"


LEFT_BRACKET = [(10, 18), (38, 18), (38, 30), (24, 30), (24, 66), (38, 66), (38, 78), (10, 78)]
RIGHT_BRACKET = [(86, 18), (58, 18), (58, 30), (72, 30), (72, 66), (58, 66), (58, 78), (86, 78)]
ACTION_CORE = [(50, 25), (64, 43), (52, 50), (60, 71), (32, 44), (45, 37), (38, 25)]


def scaled_polygon(points: list[tuple[int, int]], box: tuple[float, float, float, float]) -> list[tuple[float, float]]:
    left, top, width, height = box
    return [(left + x / 96 * width, top + y / 96 * height) for x, y in points]


def draw_mark(draw: ImageDraw.ImageDraw, box: tuple[float, float, float, float], color: str = EMBER) -> None:
    for polygon in (LEFT_BRACKET, RIGHT_BRACKET, ACTION_CORE):
        draw.polygon(scaled_polygon(polygon, box), fill=color)


def load_font(size: int, bold: bool = True) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    candidates = [
        Path("C:/Windows/Fonts/arialbi.ttf" if bold else "C:/Windows/Fonts/ariali.ttf"),
        Path("C:/Windows/Fonts/segoeuib.ttf" if bold else "C:/Windows/Fonts/segoeui.ttf"),
    ]
    for candidate in candidates:
        if candidate.exists():
            return ImageFont.truetype(str(candidate), size=size)
    return ImageFont.load_default()


def render_icon(size: int) -> Image.Image:
    scale = 4
    canvas = Image.new("RGBA", (size * scale, size * scale), (0, 0, 0, 0))
    draw = ImageDraw.Draw(canvas)
    radius = round(size * scale * 0.18)
    draw.rounded_rectangle((0, 0, size * scale - 1, size * scale - 1), radius=radius, fill=DARK)
    inset = size * scale * 0.095
    draw_mark(draw, (inset, inset, size * scale - inset * 2, size * scale - inset * 2))
    return canvas.resize((size, size), Image.Resampling.LANCZOS)


def draw_wordmark(draw: ImageDraw.ImageDraw, origin: tuple[int, int], font_size: int) -> None:
    font = load_font(font_size)
    x, y = origin
    draw.text((x, y), "PLASMA", font=font, fill=LIGHT, anchor="lm")
    plasma_box = draw.textbbox((x, y), "PLASMA", font=font, anchor="lm")
    build_x = plasma_box[2] + max(10, font_size // 5)
    draw.text((build_x, y), "BUILD", font=font, fill=EMBER, anchor="lm")


def render_preview() -> Image.Image:
    image = Image.new("RGBA", (200, 200), DARK)
    draw = ImageDraw.Draw(image)
    draw.polygon([(154, 0), (200, 0), (200, 46)], fill=SIGNAL)
    draw_mark(draw, (45, 20, 110, 110))
    draw_wordmark(draw, (21, 159), 21)
    return image


def render_wizard_image() -> Image.Image:
    image = Image.new("RGB", (164, 314), DARK)
    draw = ImageDraw.Draw(image)
    draw.polygon([(112, 0), (164, 0), (164, 52)], fill=SIGNAL)
    draw.polygon([(0, 278), (36, 314), (0, 314)], fill=EMBER)
    draw_mark(draw, (33, 38, 98, 98))
    draw.text((20, 166), "PLASMA", font=load_font(25), fill=LIGHT)
    draw.text((20, 194), "BUILD", font=load_font(25), fill=EMBER)
    draw.text((21, 248), "BUILD FAST.", font=load_font(13), fill=LIGHT)
    draw.text((21, 267), "SHIP SURE.", font=load_font(13), fill=LIGHT)
    return image


def main() -> None:
    for directory in (BRAND_DIR, INSTALLER_DIR, VSIX_DIR, DASHBOARD_DIR):
        directory.mkdir(parents=True, exist_ok=True)

    sizes = (16, 24, 32, 48, 64, 128, 256, 512)
    rendered = {size: render_icon(size) for size in sizes}
    for size, image in rendered.items():
        image.save(BRAND_DIR / f"plasmabuild-icon-{size}.png", optimize=True)
    rendered[256].save(BRAND_DIR / "plasmabuild-icon.png", optimize=True)

    rendered[256].save(
        BRAND_DIR / "plasmabuild.ico",
        format="ICO",
        sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)],
    )

    rendered[32].save(VSIX_DIR / "PlasmaBuild.VisualStudio.png", optimize=True)
    render_preview().save(VSIX_DIR / "PlasmaBuild.VisualStudio.Preview.png", optimize=True)
    render_wizard_image().save(INSTALLER_DIR / "wizard-image.png", optimize=True)
    rendered[64].resize((55, 55), Image.Resampling.LANCZOS).save(INSTALLER_DIR / "wizard-small.png", optimize=True)

    rendered[32].save(ROOT / "src" / "PlasmaBuildNet.Dashboard" / "wwwroot" / "favicon.png", optimize=True)
    copyfile(BRAND_DIR / "plasmabuild-mark.svg", DASHBOARD_DIR / "plasmabuild-mark.svg")
    copyfile(BRAND_DIR / "plasmabuild-logo-on-dark.svg", DASHBOARD_DIR / "plasmabuild-logo.svg")

    print("Generated PlasmaBuild brand assets.")


if __name__ == "__main__":
    main()
