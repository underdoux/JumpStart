# Jump Start Brand Guidelines

## 1. Concept

The mark combines **three ordered bars** (a tidy, organized library) with a **forward chevron** (start, momentum, "jump"). The middle bar is the longest, so the bars themselves lean forward toward the chevron.

The mark deliberately avoids triangles, purple and gradients, so it cannot be mistaken for Jellyfin's logo. Jump Start is an independent plugin _for_ Jellyfin; nothing in its branding may suggest endorsement by the Jellyfin project.

## 2. Logo files

All files live in [`branding/`](../branding). SVG is the master format; PNG and ICO are exports.

| File                                                                   | Use                                                                                             |
| ---------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------- |
| `logo/jumpstart-primary.svg`                                           | **Default logo** on white or light backgrounds: navy tile + wordmark                            |
| `logo/jumpstart-horizontal.svg` (+ `.png`)                             | Light backgrounds where the tile feels too heavy (documentation headers, README on light theme) |
| `logo/jumpstart-horizontal-dark.svg` (+ `.png`)                        | **Dark backgrounds** (README on dark theme, slides)                                             |
| `logo/jumpstart-vertical.svg` / `-vertical-dark.svg`                   | Square or narrow spaces (light / dark backgrounds)                                              |
| `logo/jumpstart-monochrome.svg` / `-monochrome-white.svg`              | One-colour printing, embossing, watermarks                                                      |
| `logo/jumpstart-icon.svg`                                              | App and plugin icon: mark on the navy tile; works on any background                             |
| `logo/jumpstart-icon-16.svg`                                           | Pixel-grid version of the icon for 16 px only                                                   |
| `logo/jumpstart-mark.svg` / `-mark-dark.svg`                           | Mark without tile (light / dark backgrounds)                                                    |
| `logo/jumpstart-mark-currentcolor.svg`                                 | Mark in a single inherited colour, for UI that sets `color`                                     |
| `logo/jumpstart-dashboard.svg`                                         | Jellyfin dashboard header: blue bars, chevron in the theme's text colour                        |
| `icons/jumpstart-icon-{16…1024}.png`, `icons/jumpstart-icon.png` (512) | Raster icons; `jumpstart-icon-1024.png` is the high-resolution master                           |
| `icons/favicon.ico`                                                    | 16, 32 and 48 px favicon (16 px uses the pixel-grid version)                                    |
| `social/github-social-preview.png` (+ `.svg`)                          | 1280 × 640 repository social preview                                                            |

## 3. Colour

| Role         | Name          | Hex       | RGB           |
| ------------ | ------------- | --------- | ------------- |
| Primary dark | Deep Navy     | `#0B1B33` | 11, 27, 51    |
| Primary      | Electric Blue | `#1E6BFF` | 30, 107, 255  |
| Accent       | Cyan          | `#22D3EE` | 34, 211, 238  |
| Light        | White         | `#FFFFFF` | 255, 255, 255 |
| Neutral      | Slate Gray    | `#8A94A6` | 138, 148, 166 |

### Measured contrast (WCAG 2.1)

| Foreground on background      | Ratio    | Allowed for                                               |
| ----------------------------- | -------- | --------------------------------------------------------- |
| Navy on White / White on Navy | 17.23    | Everything                                                |
| Cyan on Navy / Navy on Cyan   | 9.53     | Everything                                                |
| Slate on Navy                 | 5.63     | Body text and above                                       |
| Electric Blue on White        | 4.56     | Text (AA) and graphics                                    |
| Electric Blue on Navy         | 3.78     | Graphics and large text (≥ 24 px, or ≥ 18.5 px bold) only |
| Slate on White                | 3.06     | Graphics and large text only                              |
| **Cyan on White**             | **1.81** | **Never.** Cyan is a dark-background colour               |

This is why the light variants use a **navy** chevron and the dark variants use a **cyan** chevron and cyan "Start".

## 4. Typography

- **Wordmark:** Inter Bold, tracking −1.5 %, "Jump" in the text colour and "Start" in the accent colour. The wordmark is converted to outlines, so no font file ships with the assets. Inter is licensed under the SIL Open Font License 1.1.
- **Supporting text** (social preview, slides): Inter SemiBold in Slate Gray on navy.
- **Inside Jellyfin:** always Jellyfin's own fonts and styles. The plugin never loads a webfont or overrides global styles.

## 5. Clear space and minimum size

- **Clear space:** keep a margin of at least **2 × the chevron stroke width** (about 22 % of the mark's height) free on every side of the mark or lockup.
- **Minimum sizes:**

| Asset             | Minimum                                                               |
| ----------------- | --------------------------------------------------------------------- |
| Icon (tile)       | 16 px. At 16 px use `jumpstart-icon-16.svg` / `jumpstart-icon-16.png` |
| Mark without tile | 20 px tall                                                            |
| Horizontal lockup | 120 px wide (24 px tall)                                              |
| Vertical lockup   | 64 px wide                                                            |

## 6. Background rules

| Background            | Use                                                     |
| --------------------- | ------------------------------------------------------- |
| White / light         | `primary`, `horizontal`, `vertical`, `mark`             |
| Navy / dark           | `horizontal-dark`, `vertical-dark`, `mark-dark`, `icon` |
| Photos or busy images | `icon` (tile) only                                      |

**The primary (tile) logo must not be placed on navy or near-navy backgrounds**: the tile disappears and the navy "Jump" becomes unreadable. Use the `-dark` variants instead.

## 7. Don'ts

- Don't recolour the mark outside the palette, add gradients, glows or shadows, or use purple.
- Don't use Cyan on white or light backgrounds.
- Don't stretch, rotate, outline or re-space the mark or wordmark.
- Don't rebuild the wordmark in another typeface.
- Don't place the Jump Start logo next to the Jellyfin logo in a way that implies an official product. "for Jellyfin" in text is fine.

## 8. Dashboard

- **Sidebar entry:** Jellyfin menu entries take a Material icon _name_ (`PluginPageInfo.MenuIcon`), not an image, so the sidebar uses `auto_fix_high`.
- **Page header:** the Jump Start page shows the dashboard mark inline (blue bars, chevron in `currentColor`) next to the plugin name, so it adapts to Jellyfin's light and dark themes.
- **Status indicators** (Phase 9) will use Jellyfin's own status styles. Where colour carries meaning, it is always paired with text or an icon.

## 9. Regenerating the assets

Every asset is generated from one geometry definition in [`scripts/branding/build-assets.mjs`](../scripts/branding/build-assets.mjs). Edit the geometry there, never the exported files by hand. The rendering tools are not project dependencies:

```bash
npm install --prefix /tmp/brandtools @resvg/resvg-js opentype.js
# Inter 4.1: https://github.com/rsms/inter/releases/tag/v4.1 (unzip; use extras/ttf)
BRAND_TOOLS=/tmp/brandtools INTER_FONT_DIR=/path/to/Inter-4.1/extras/ttf \
  node scripts/branding/build-assets.mjs
```

After regenerating, check the results visually on light and dark backgrounds and at 16, 32 and 48 px before committing.
