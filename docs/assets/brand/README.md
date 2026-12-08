---
tags:
  - type/folder
  - type/docs
aliases:
  - brand
  - icon
---

# brand

The project icon: a coffee cup seen from above, with a hub and six dots in the coffee for the modular monolith whose modules talk through events. Back to [[docs/assets/README|assets]].

| File | Size | Use |
|---|---|---|
| `icon.svg` | vector, 512×512 viewBox | source; edit this one and re-export the PNGs |
| `icon-400.png` | 400×400 | LinkedIn logo or profile picture |
| `icon-1024.png` | 1024×1024 | larger uses, app icons, slides |

![[docs/assets/brand/icon-400.png]]

Colors: caramel `#c98a52`, cream `#f5ece3`, espresso `#2b1d15`, foam `#f3d3ae`, crema ring `#e8b07a`. The design stays inside a centered circle, so a circular crop keeps it intact.

To re-export the PNGs, render `icon.svg` at the target size with any SVG renderer (for example a headless browser screenshot or `rsvg-convert -w 400 -h 400 icon.svg -o icon-400.png`).
