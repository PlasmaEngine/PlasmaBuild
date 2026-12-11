# PlasmaBuild Brand Assets

PlasmaBuild uses the **Compile Core** mark and the **Ember** color system. The angular construction and forward-leaning wordmark connect it to the wider Plasma Technology family without reusing PlasmaEngine's symbol or mint palette.

## Core colors

- Ember: `#FF5A36` - primary product accent and mark.
- Signal amber: `#FFB000` - secondary emphasis only.
- Product dark: `#07111B` - application and installer background.
- Product light: `#F7F9FC` - light-background text and surfaces.

Use `plasmabuild-mark.svg` when the mark sits directly on a known background. Use `plasmabuild-icon.svg` for application icons, avatars, and marketplace tiles. The full lockups are supplied in on-dark and on-light variants; do not recolor individual mark elements or separate the brackets from the action core.

Run `python scripts/generate_brand_assets.py` from the repository root after changing the master geometry or colors. It regenerates package PNGs, the Windows ICO, installer artwork, dashboard assets, and Visual Studio extension images.
