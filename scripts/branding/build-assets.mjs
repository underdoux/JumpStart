// Generates every Jump Start brand asset from one geometry definition.
//
// Usage (tools are NOT project dependencies; install them in a throwaway folder):
//   npm install --prefix /tmp/brandtools @resvg/resvg-js opentype.js
//   BRAND_TOOLS=/tmp/brandtools INTER_FONT_DIR=/path/to/Inter-4.1/extras/ttf \
//     node scripts/branding/build-assets.mjs
//
// Inter is licensed under the SIL Open Font License 1.1. The wordmark is converted to outlines,
// so no font is embedded or needed to display the SVGs.

import { createRequire } from 'node:module';
import { mkdirSync, writeFileSync, readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const tools = process.env.BRAND_TOOLS;
const fontDir = process.env.INTER_FONT_DIR;
if (!tools || !fontDir) {
  console.error('Set BRAND_TOOLS and INTER_FONT_DIR (see header comment).');
  process.exit(2);
}
const require = createRequire(join(tools, 'package.json'));
const { Resvg } = require('@resvg/resvg-js');
const opentype = require('opentype.js');

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const out = (...p) => join(root, 'branding', ...p);
for (const d of ['logo', 'icons', 'social']) mkdirSync(out(d), { recursive: true });

// ---------------------------------------------------------------- palette
export const COLORS = {
  navy: '#0B1B33',     // Deep Navy: primary dark
  blue: '#1E6BFF',     // Electric Blue: primary
  cyan: '#22D3EE',     // Cyan: accent
  white: '#FFFFFF',
  slate: '#8A94A6',    // Slate Gray: neutral
};

// ---------------------------------------------------------------- mark geometry
// Designed on a 256-unit grid. Three ordered bars (an organized library) and a forward
// chevron (start, momentum). The middle bar is longest, echoing the chevron's point.
const BAR_H = 26;
const GAP = 18;
const BARS = [
  { y: 71, w: 66 },
  { y: 71 + BAR_H + GAP, w: 90 },
  { y: 71 + 2 * (BAR_H + GAP), w: 66 },
];
const BAR_X = 42;
const CHEVRON = { stroke: 28, points: [[150, 78], [204, 128], [150, 178]] };

function markShapes({ bars, chevron }) {
  const r = BAR_H / 2;
  const barPaths = BARS.map(b => `<rect x="${BAR_X}" y="${b.y}" width="${b.w}" height="${BAR_H}" rx="${r}" fill="${bars}"/>`).join('');
  const [a, b, c] = CHEVRON.points;
  const chev = `<path d="M${a[0]} ${a[1]}L${b[0]} ${b[1]}L${c[0]} ${c[1]}" fill="none" stroke="${chevron}" stroke-width="${CHEVRON.stroke}" stroke-linecap="round" stroke-linejoin="round"/>`;
  return barPaths + chev;
}

// Bounding box of the mark (for centering): bars from BAR_X, chevron to apex + half stroke.
const MARK_BOX = { x: BAR_X, y: 78 - CHEVRON.stroke / 2, x2: 204 + CHEVRON.stroke / 2, y2: 178 + CHEVRON.stroke / 2 };
const markCenterOffset = () => {
  const cx = (MARK_BOX.x + MARK_BOX.x2) / 2;
  const cy = (Math.min(MARK_BOX.y, BARS[0].y) + Math.max(MARK_BOX.y2, BARS[2].y + BAR_H)) / 2;
  return { dx: 128 - cx, dy: 128 - cy };
};

const VARIANTS = {
  light: { bars: COLORS.blue, chevron: COLORS.navy, text: COLORS.navy, accent: COLORS.blue },
  dark: { bars: COLORS.blue, chevron: COLORS.cyan, text: COLORS.white, accent: COLORS.cyan },
  tile: { bars: COLORS.blue, chevron: COLORS.cyan, text: COLORS.navy, accent: COLORS.blue },
  mono: { bars: '#000000', chevron: '#000000', text: '#000000', accent: '#000000' },
  monoWhite: { bars: COLORS.white, chevron: COLORS.white, text: COLORS.white, accent: COLORS.white },
  current: { bars: 'currentColor', chevron: 'currentColor', text: 'currentColor', accent: 'currentColor' },
  // Jellyfin dashboard: brand-blue bars (>= 3:1 on Jellyfin's light and dark themes), chevron follows the theme text colour.
  dashboard: { bars: COLORS.blue, chevron: 'currentColor', text: 'currentColor', accent: COLORS.blue },
};

/** The mark inside a 256 box, optionally on the rounded navy tile. Returns inner SVG markup. */
function mark256(variant, tile) {
  const { dx, dy } = markCenterOffset();
  const bg = tile ? `<rect width="256" height="256" rx="56" fill="${COLORS.navy}"/>` : '';
  // On the tile the mark is scaled down to leave breathing room.
  const s = tile ? 0.92 : 1;
  const t = `translate(${128 - 128 * s + dx * s} ${128 - 128 * s + dy * s}) scale(${s})`;
  return `${bg}<g transform="${t}">${markShapes(VARIANTS[variant])}</g>`;
}

// ---------------------------------------------------------------- wordmark
const bold = opentype.parse(readFileSync(join(fontDir, 'Inter-Bold.ttf')).buffer);
const semibold = opentype.parse(readFileSync(join(fontDir, 'Inter-SemiBold.ttf')).buffer);
const CAP = bold.tables.os2.sCapHeight / bold.unitsPerEm;

/**
 * Lays out text glyph by glyph with kerning. Characters are mapped directly with charToGlyph:
 * opentype.js cannot apply some of Inter's GSUB lookups, and the wordmark needs no substitutions.
 */
function layout(font, text, x, baseline, size, tracking = 0) {
  const glyphs = [...text].map(ch => font.charToGlyph(ch));
  const scale = size / font.unitsPerEm;
  let gx = x;
  const d = [];
  glyphs.forEach((g, i) => {
    d.push(g.getPath(gx, baseline, size).toPathData(2));
    const kern = i < glyphs.length - 1 ? font.getKerningValue(g, glyphs[i + 1]) : 0;
    gx += (g.advanceWidth + kern) * scale + tracking;
  });
  return { d: d.join(''), end: gx };
}

/** "Jump Start" as outlined paths. "Jump" in text colour, "Start" in accent colour. */
function wordmark(x, baseline, size, variant) {
  const v = VARIANTS[variant];
  const tracking = -0.015 * size;
  const jump = layout(bold, 'Jump', x, baseline, size, tracking);
  const space = bold.charToGlyph(' ').advanceWidth * size / bold.unitsPerEm + tracking;
  const start = layout(bold, 'Start', jump.end + space, baseline, size, tracking);
  return {
    svg: `<path d="${jump.d}" fill="${v.text}"/><path d="${start.d}" fill="${v.accent}"/>`,
    width: start.end - x - tracking,
  };
}

function textPath(font, text, x, baseline, size, color) {
  return `<path d="${layout(font, text, x, baseline, size).d}" fill="${color}"/>`;
}

// ---------------------------------------------------------------- compositions
const svgDoc = (w, h, body, title) =>
  `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}" role="img" aria-label="${title}"><title>${title}</title>${body}</svg>\n`;

/** Horizontal lockup: mark (or tile) + wordmark, 120 units tall. */
function horizontal(variant, { tile = false } = {}) {
  const H = 120;
  const iconSize = H;
  const icon = `<g transform="scale(${iconSize / 256})">${mark256(tile ? 'tile' : variant, tile)}</g>`;
  const size = 64;
  const capH = CAP * size;
  const baseline = H / 2 + capH / 2;
  const gap = tile ? 30 : 18;
  const wm = wordmark(iconSize + gap, baseline, size, variant);
  const w = Math.ceil(iconSize + gap + wm.width + 4);
  return svgDoc(w, H, icon + wm.svg, 'Jump Start');
}

/** Vertical lockup: tile above wordmark. */
function vertical(variant) {
  const size = 56;
  const probe = wordmark(0, 0, size, variant);
  const W = Math.ceil(Math.max(probe.width, 160) + 16);
  const icon = `<g transform="translate(${(W - 160) / 2} 0) scale(${160 / 256})">${mark256('tile', true)}</g>`;
  const baseline = 160 + 28 + CAP * size;
  const wm = wordmark((W - probe.width) / 2, baseline, size, variant);
  return svgDoc(W, Math.ceil(baseline + 12), icon + wm.svg, 'Jump Start');
}

const iconSvg = (variant, tile) => svgDoc(256, 256, mark256(variant, tile), 'Jump Start');

function socialPreview() {
  const W = 1280, H = 640;
  const iconSize = 220;
  // The mark's visible content spans 42..218 of its 256 box; use that, not the box, for spacing.
  const k = iconSize / 256;
  const markLeft = MARK_BOX.x * k, markRight = MARK_BOX.x2 * k;
  const gap = 36;
  const wmSize = 112, tagSize = 38;
  const wmProbe = wordmark(0, 0, wmSize, 'dark');
  const contentW = (markRight - markLeft) + gap + wmProbe.width;
  const left = (W - contentW) / 2;
  const iconX = left - markLeft;
  const tx = left + (markRight - markLeft) + gap;
  // Block: cap height of wordmark + two tagline lines; centre it vertically.
  const capH = CAP * wmSize;
  const blockH = capH + 74 + 48 + 10;
  const top = (H - blockH) / 2;
  const baseline = top + capH;
  const iconY = top + capH / 2 - iconSize / 2;
  const icon = `<g transform="translate(${iconX} ${iconY}) scale(${k})">${mark256('dark', false)}</g>`;
  const wm = wordmark(tx, baseline, wmSize, 'dark');
  const tag1 = textPath(semibold, 'Metadata enricher & intelligent', tx + 4, baseline + 74, tagSize, COLORS.slate);
  const tag2 = textPath(semibold, 'media organizer for Jellyfin', tx + 4, baseline + 122, tagSize, COLORS.slate);
  const bars = `<rect x="0" y="${H - 10}" width="${W}" height="10" fill="${COLORS.blue}"/><rect x="${W * 0.62}" y="${H - 10}" width="${W * 0.38}" height="10" fill="${COLORS.cyan}"/>`;
  return svgDoc(W, H, `<rect width="${W}" height="${H}" fill="${COLORS.navy}"/>${icon}${wm.svg}${tag1}${tag2}${bars}`, 'Jump Start: metadata enricher and intelligent media organizer for Jellyfin');
}

/**
 * Pixel-grid version for 16 px, where the regular mark's 1 px gaps blur together.
 * Same idea, fewer units: 2 px bars with 1 px gaps and a 2 px chevron, edges on whole pixels.
 */
function smallIconSvg() {
  const bars = [[4, 3], [7, 4], [10, 3]]
    .map(([y, w]) => `<rect x="3" y="${y}" width="${w}" height="2" rx="1" fill="${COLORS.blue}"/>`).join('');
  const chev = `<path d="M9 5L12 8L9 11" fill="none" stroke="${COLORS.cyan}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>`;
  return svgDoc(16, 16, `<rect width="16" height="16" rx="3.5" fill="${COLORS.navy}"/>${bars}${chev}`, 'Jump Start');
}

// ---------------------------------------------------------------- render helpers
function png(svg, width) {
  return new Resvg(svg, { fitTo: { mode: 'width', value: width }, background: 'rgba(0,0,0,0)' }).render().asPng();
}

/** ICO containing PNG-compressed images (supported by every current browser and Windows Vista+). */
function ico(images) {
  const header = Buffer.alloc(6 + 16 * images.length);
  header.writeUInt16LE(0, 0); header.writeUInt16LE(1, 2); header.writeUInt16LE(images.length, 4);
  let offset = header.length;
  images.forEach(({ size, data }, i) => {
    const e = 6 + 16 * i;
    header.writeUInt8(size >= 256 ? 0 : size, e);
    header.writeUInt8(size >= 256 ? 0 : size, e + 1);
    header.writeUInt8(0, e + 2); header.writeUInt8(0, e + 3);
    header.writeUInt16LE(1, e + 4); header.writeUInt16LE(32, e + 6);
    header.writeUInt32LE(data.length, e + 8); header.writeUInt32LE(offset, e + 12);
    offset += data.length;
  });
  return Buffer.concat([header, ...images.map(i => i.data)]);
}

// ---------------------------------------------------------------- write everything
const files = {
  'logo/jumpstart-primary.svg': horizontal('light', { tile: true }),
  'logo/jumpstart-horizontal.svg': horizontal('light'),
  'logo/jumpstart-horizontal-dark.svg': horizontal('dark'),
  'logo/jumpstart-vertical.svg': vertical('light'),
  'logo/jumpstart-vertical-dark.svg': vertical('dark'),
  'logo/jumpstart-monochrome.svg': horizontal('mono'),
  'logo/jumpstart-monochrome-white.svg': horizontal('monoWhite'),
  'logo/jumpstart-icon.svg': iconSvg('tile', true),
  'logo/jumpstart-mark.svg': iconSvg('light', false),
  'logo/jumpstart-mark-dark.svg': iconSvg('dark', false),
  'logo/jumpstart-mark-currentcolor.svg': iconSvg('current', false),
  'logo/jumpstart-dashboard.svg': iconSvg('dashboard', false),
  'social/github-social-preview.svg': socialPreview(),
};
for (const [name, svg] of Object.entries(files)) writeFileSync(out(name), svg);

const tile = files['logo/jumpstart-icon.svg'];
const small = smallIconSvg();
writeFileSync(out('logo', 'jumpstart-icon-16.svg'), small);
for (const size of [16, 32, 48, 64, 128, 256, 512, 1024]) {
  writeFileSync(out('icons', `jumpstart-icon-${size}.png`), png(size === 16 ? small : tile, size));
}
writeFileSync(out('icons', 'jumpstart-icon.png'), png(tile, 512));
writeFileSync(out('icons', 'favicon.ico'), ico([16, 32, 48].map(size => ({ size, data: png(size === 16 ? small : tile, size) }))));
writeFileSync(out('social', 'github-social-preview.png'), png(files['social/github-social-preview.svg'], 1280));
writeFileSync(out('logo', 'jumpstart-horizontal.png'), png(files['logo/jumpstart-horizontal.svg'], 1200));
writeFileSync(out('logo', 'jumpstart-horizontal-dark.png'), png(files['logo/jumpstart-horizontal-dark.svg'], 1200));

console.log('Wrote', Object.keys(files).length, 'SVGs and PNG/ICO exports to branding/');
