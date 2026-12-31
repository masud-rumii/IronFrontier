#!/usr/bin/env python3
"""
IronFrontier IF-014 (ENV-001) — Deterministic Original Procedural Textures & Bilingual Signage.

Generates 100% original, zero-cost, repository-owned seamless textures for Purbachal Proving Ground:
  - pg_asphalt_road.png         (512x512 seamless weathered asphalt with aggregate & subtle cracks)
  - pg_tropical_grass.png       (512x512 seamless lush monsoon alluvial grass)
  - pg_laterite_earth.png       (512x512 seamless warm Bangladesh red-clay earth / dirt track)
  - pg_unfinished_concrete.png  (512x512 seamless poured RCC formwork concrete with tie-holes & stain)
  - pg_exposed_brick.png        (512x512 seamless Dhaka red-brick masonry infill with mortar)
  - pg_sign_entrance.png        (1024x512 bilingual Bangla/English entrance gantry sign via macOS CoreText)
  - pg_sign_caution.png         (1024x512 bilingual Bangla/English caution & zone directory sign)
  - pg_sign_zones.png           (1024x512 bilingual Bangla/English proving-ground zone legend)

Zero external downloads, zero proprietary assets, pure Python stdlib + macOS CoreText/AppKit.
"""

from __future__ import annotations

import hashlib
import math
import random
import struct
import subprocess
import tempfile
import zlib
from pathlib import Path
from typing import List, Tuple

REPO_ROOT = Path(__file__).resolve().parents[2]
OUT_DIR = REPO_ROOT / "Game" / "Assets" / "IronFrontier" / "Environments" / "Purbachal" / "Textures"


def write_png_rgb(path: Path, width: int, height: int, rgb_bytes: bytes) -> None:
    def chunk(tag: bytes, data: bytes) -> bytes:
        crc = zlib.crc32(tag + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)

    raw_rows = bytearray()
    stride = width * 3
    for y in range(height):
        raw_rows.append(0)
        raw_rows.extend(rgb_bytes[y * stride : (y + 1) * stride])

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(bytes(raw_rows), 6)) + chunk(b"IEND", b"")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(png)


def tileable_fbm_grid(size: int, seed: int, octaves: List[Tuple[int, float]]) -> List[float]:
    rng = random.Random(seed)
    acc = [0.0] * (size * size)
    norm = 0.0
    for freq, amp in octaves:
        norm += amp
        grid = [[rng.random() for _ in range(freq)] for _ in range(freq)]
        scale = freq / size
        for y in range(size):
            gy = y * scale
            y0 = int(gy) % freq
            y1 = (y0 + 1) % freq
            fy = gy - int(gy)
            sy = fy * fy * (3.0 - 2.0 * fy)
            row = y * size
            for x in range(size):
                gx = x * scale
                x0 = int(gx) % freq
                x1 = (x0 + 1) % freq
                fx = gx - int(gx)
                sx = fx * fx * (3.0 - 2.0 * fx)
                v00 = grid[y0][x0]
                v10 = grid[y0][x1]
                v01 = grid[y1][x0]
                v11 = grid[y1][x1]
                top = v00 + (v10 - v00) * sx
                bot = v01 + (v11 - v01) * sx
                acc[row + x] += (top + (bot - top) * sy) * amp
    return [v / max(norm, 1e-6) for v in acc]


def clamp_u8(v: float) -> int:
    if v < 0.0:
        return 0
    if v > 255.0:
        return 255
    return int(round(v))


def gen_asphalt(size: int = 512) -> bytes:
    n_low = tileable_fbm_grid(size, 1401, [(4, 0.5), (8, 0.3), (16, 0.2)])
    n_hi = tileable_fbm_grid(size, 1402, [(32, 0.45), (64, 0.35), (128, 0.20)])
    rng = random.Random(1403)
    out = bytearray(size * size * 3)
    for y in range(size):
        row = y * size
        for x in range(size):
            i = row + x
            lo = n_low[i]
            hi = n_hi[i]
            grain = (rng.random() - 0.5) * 18.0
            base = 64.0 + (lo - 0.5) * 28.0 + (hi - 0.5) * 32.0 + grain
            # Subtle warm subtropical dust tint in crevices
            dust = max(0.0, 0.52 - lo) * 22.0
            r = base + dust * 1.15
            g = base + dust * 0.90
            b = base + dust * 0.55 - 2.0
            o = i * 3
            out[o] = clamp_u8(r)
            out[o + 1] = clamp_u8(g)
            out[o + 2] = clamp_u8(b)
    return bytes(out)


def gen_tropical_grass(size: int = 512) -> bytes:
    n_macro = tileable_fbm_grid(size, 1411, [(4, 0.55), (8, 0.30), (16, 0.15)])
    n_blade = tileable_fbm_grid(size, 1412, [(32, 0.40), (64, 0.35), (128, 0.25)])
    rng = random.Random(1413)
    out = bytearray(size * size * 3)
    for i in range(size * size):
        m = n_macro[i]
        b = n_blade[i]
        gr = (rng.random() - 0.5) * 14.0
        dry = max(0.0, m - 0.58) * 1.9
        r = 58.0 + b * 44.0 + dry * 52.0 + gr * 0.6
        g = 86.0 + b * 54.0 + dry * 22.0 + gr * 0.9
        bl = 38.0 + b * 22.0 + dry * 12.0 + gr * 0.4
        o = i * 3
        out[o] = clamp_u8(r)
        out[o + 1] = clamp_u8(g)
        out[o + 2] = clamp_u8(bl)
    return bytes(out)


def gen_laterite_earth(size: int = 512) -> bytes:
    n_macro = tileable_fbm_grid(size, 1421, [(4, 0.50), (8, 0.32), (16, 0.18)])
    n_grit = tileable_fbm_grid(size, 1422, [(32, 0.42), (64, 0.35), (128, 0.23)])
    rng = random.Random(1423)
    out = bytearray(size * size * 3)
    for i in range(size * size):
        m = n_macro[i]
        g = n_grit[i]
        peb = (rng.random() - 0.5) * 20.0
        r = 112.0 + (m - 0.5) * 38.0 + (g - 0.5) * 34.0 + peb
        gr = 82.0 + (m - 0.5) * 28.0 + (g - 0.5) * 26.0 + peb * 0.78
        b = 58.0 + (m - 0.5) * 22.0 + (g - 0.5) * 20.0 + peb * 0.55
        o = i * 3
        out[o] = clamp_u8(r)
        out[o + 1] = clamp_u8(gr)
        out[o + 2] = clamp_u8(b)
    return bytes(out)


def gen_unfinished_concrete(size: int = 512) -> bytes:
    n_stain = tileable_fbm_grid(size, 1431, [(4, 0.55), (8, 0.28), (16, 0.17)])
    n_fine = tileable_fbm_grid(size, 1432, [(32, 0.45), (64, 0.35), (128, 0.20)])
    out = bytearray(size * size * 3)
    for y in range(size):
        row = y * size
        # Horizontal formwork pour seam every 128 px
        seam_y = min(y % 128, 128 - (y % 128))
        seam_dark = 18.0 if seam_y <= 1 else (7.0 if seam_y == 2 else 0.0)
        # Subtle vertical monsoon weathering streak
        for x in range(size):
            i = row + x
            seam_x = min(x % 256, 256 - (x % 256))
            sd = max(seam_dark, 14.0 if seam_x <= 1 else 0.0)
            # Formwork tie holes
            dx = (x % 128) - 64
            dy = (y % 128) - 64
            hole = 34.0 if (dx * dx + dy * dy) <= 18 else 0.0
            st = n_stain[i]
            fn = n_fine[i]
            damp = max(0.0, 0.44 - st) * 42.0 * (0.4 + 0.6 * (y / size))
            base = 152.0 + (st - 0.5) * 38.0 + (fn - 0.5) * 26.0 - sd - hole - damp
            o = i * 3
            out[o] = clamp_u8(base + 3.0)
            out[o + 1] = clamp_u8(base + 1.0 + damp * 0.10)
            out[o + 2] = clamp_u8(base - 4.0)
    return bytes(out)


def gen_exposed_brick(size: int = 512) -> bytes:
    n_var = tileable_fbm_grid(size, 1441, [(8, 0.5), (16, 0.3), (32, 0.2)])
    n_fine = tileable_fbm_grid(size, 1442, [(64, 0.55), (128, 0.45)])
    out = bytearray(size * size * 3)
    brick_h = 32
    brick_w = 64
    mortar = 3
    for y in range(size):
        course = y // brick_h
        ly = y % brick_h
        x_off = (brick_w // 2) if (course % 2 == 1) else 0
        row = y * size
        for x in range(size):
            i = row + x
            lx = (x + x_off) % brick_w
            is_mortar = (ly < mortar) or (lx < mortar)
            o = i * 3
            if is_mortar:
                base = 138.0 + (n_fine[i] - 0.5) * 26.0
                out[o] = clamp_u8(base + 2.0)
                out[o + 1] = clamp_u8(base - 2.0)
                out[o + 2] = clamp_u8(base - 9.0)
            else:
                bx = ((x + x_off) // brick_w) % (size // brick_w)
                b_hash = ((course * 73856093) ^ (bx * 19349663) ^ 1449) & 0xFF
                hue_shift = (b_hash / 255.0 - 0.5) * 32.0
                v = (n_var[i] - 0.5) * 28.0 + (n_fine[i] - 0.5) * 24.0
                r = 148.0 + hue_shift + v
                g = 76.0 + hue_shift * 0.45 + v * 0.72
                b = 54.0 + hue_shift * 0.28 + v * 0.55
                out[o] = clamp_u8(r)
                out[o + 1] = clamp_u8(g)
                out[o + 2] = clamp_u8(b)
    return bytes(out)


OBJC_SIGN_RENDERER = r"""
#import <AppKit/AppKit.h>
#import <Foundation/Foundation.h>

static void renderSign(NSString *outPath, NSColor *bg, NSColor *border, NSColor *accent,
                       NSString *bnTitle, NSString *enTitle, NSString *bnSub, NSString *enSub) {
    NSInteger w = 1024, h = 512;
    NSBitmapImageRep *rep = [[NSBitmapImageRep alloc]
        initWithBitmapDataPlanes:NULL pixelsWide:w pixelsHigh:h
        bitsPerSample:8 samplesPerPixel:4 hasAlpha:YES isPlanar:NO
        colorSpaceName:NSDeviceRGBColorSpace bytesPerRow:0 bitsPerPixel:0];
    [NSGraphicsContext saveGraphicsState];
    NSGraphicsContext *ctx = [NSGraphicsContext graphicsContextWithBitmapImageRep:rep];
    [NSGraphicsContext setCurrentContext:ctx];

    // Background + weathering border
    [bg setFill];
    NSRectFill(NSMakeRect(0, 0, w, h));
    [accent setFill];
    NSRectFill(NSMakeRect(0, h - 22, w, 22));
    NSRectFill(NSMakeRect(0, 0, w, 18));

    [border setStroke];
    NSBezierPath *frame = [NSBezierPath bezierPathWithRoundedRect:NSMakeRect(22, 30, w - 44, h - 68) xRadius:18 yRadius:18];
    [frame setLineWidth:10.0];
    [frame stroke];

    NSFont *bnLarge = [NSFont fontWithName:@"KohinoorBangla-Bold" size:68] ?: [NSFont boldSystemFontOfSize:64];
    NSFont *enLarge = [NSFont fontWithName:@"HelveticaNeue-Bold" size:44] ?: [NSFont boldSystemFontOfSize:44];
    NSFont *bnSmall = [NSFont fontWithName:@"KohinoorBangla-Regular" size:38] ?: [NSFont systemFontOfSize:34];
    NSFont *enSmall = [NSFont fontWithName:@"HelveticaNeue-Medium" size:28] ?: [NSFont systemFontOfSize:28];

    NSMutableParagraphStyle *ps = [[NSMutableParagraphStyle alloc] init];
    ps.alignment = NSTextAlignmentCenter;

    NSDictionary *aBnL = @{NSFontAttributeName: bnLarge, NSForegroundColorAttributeName: NSColor.whiteColor, NSParagraphStyleAttributeName: ps};
    NSDictionary *aEnL = @{NSFontAttributeName: enLarge, NSForegroundColorAttributeName: accent, NSParagraphStyleAttributeName: ps};
    NSDictionary *aBnS = @{NSFontAttributeName: bnSmall, NSForegroundColorAttributeName: [NSColor colorWithWhite:0.93 alpha:1.0], NSParagraphStyleAttributeName: ps};
    NSDictionary *aEnS = @{NSFontAttributeName: enSmall, NSForegroundColorAttributeName: [NSColor colorWithWhite:0.86 alpha:1.0], NSParagraphStyleAttributeName: ps};

    [bnTitle drawInRect:NSMakeRect(48, 326, w - 96, 108) withAttributes:aBnL];
    [enTitle drawInRect:NSMakeRect(48, 248, w - 96, 68) withAttributes:aEnL];
    [bnSub drawInRect:NSMakeRect(48, 146, w - 96, 68) withAttributes:aBnS];
    [enSub drawInRect:NSMakeRect(48, 72, w - 96, 54) withAttributes:aEnS];

    [NSGraphicsContext restoreGraphicsState];
    NSData *png = [rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
    [png writeToFile:outPath atomically:YES];
}

int main(int argc, const char *argv[]) {
    @autoreleasepool {
        if (argc < 2) return 2;
        NSString *dir = [NSString stringWithUTF8String:argv[1]];
        NSColor *greenBg = [NSColor colorWithCalibratedRed:0.06 green:0.32 blue:0.21 alpha:1.0];
        NSColor *amberBg = [NSColor colorWithCalibratedRed:0.15 green:0.16 blue:0.17 alpha:1.0];
        NSColor *slateBg = [NSColor colorWithCalibratedRed:0.11 green:0.18 blue:0.25 alpha:1.0];
        NSColor *gold = [NSColor colorWithCalibratedRed:0.96 green:0.78 blue:0.22 alpha:1.0];
        NSColor *offWhite = [NSColor colorWithCalibratedWhite:0.94 alpha:1.0];
        NSColor *cautionYel = [NSColor colorWithCalibratedRed:0.95 green:0.68 blue:0.12 alpha:1.0];

        renderSign([dir stringByAppendingPathComponent:@"pg_sign_entrance.png"],
                   greenBg, offWhite, gold,
                   @"পূর্বাচল প্রুভিং গ্রাউন্ড",
                   @"PURBACHAL PROVING GROUND",
                   @"সেক্টর-এ · কাল্পনিক প্রশিক্ষণ এলাকা",
                   @"SECTOR A · FICTIONAL VEHICLE TEST SITE");

        renderSign([dir stringByAppendingPathComponent:@"pg_sign_caution.png"],
                   amberBg, cautionYel, cautionYel,
                   @"সাবধান — প্রশিক্ষণ এলাকা",
                   @"CAUTION — LIVE TEST LANE",
                   @"অননুমোদিত প্রবেশ নিষেধ · গতিসীমা ৪০ কি.মি.",
                   @"AUTHORIZED TEST UNITS ONLY · MAX 40 KM/H");

        renderSign([dir stringByAppendingPathComponent:@"pg_sign_zones.png"],
                   slateBg, offWhite, gold,
                   @"পরীক্ষা অঞ্চল নির্দেশিকা",
                   @"PG-A ROAD · PG-B SLOPES · PG-C DIRT",
                   @"পশ্চিমে ঢালু ভূমি · উত্তরে নির্মাণ জোন ও রেঞ্জ",
                   @"PG-D RCC SITE · PG-E TARGET RANGE · PG-F PLAZA");
    }
    return 0;
}
"""


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    textures = {
        "pg_asphalt_road.png": gen_asphalt(512),
        "pg_tropical_grass.png": gen_tropical_grass(512),
        "pg_laterite_earth.png": gen_laterite_earth(512),
        "pg_unfinished_concrete.png": gen_unfinished_concrete(512),
        "pg_exposed_brick.png": gen_exposed_brick(512),
    }
    for name, rgb in textures.items():
        write_png_rgb(OUT_DIR / name, 512, 512, rgb)

    # Render bilingual Bangla + English signage via macOS CoreText/AppKit (clang ObjC)
    with tempfile.TemporaryDirectory() as td:
        src = Path(td) / "render_signs.m"
        exe = Path(td) / "render_signs"
        src.write_text(OBJC_SIGN_RENDERER, encoding="utf-8")
        subprocess.run(
            ["clang", "-fobjc-arc", "-framework", "AppKit", "-framework", "Foundation", str(src), "-o", str(exe)],
            check=True,
        )
        subprocess.run([str(exe), str(OUT_DIR)], check=True)

    print(f"Generated {len(textures) + 3} original textures in {OUT_DIR}:")
    for p in sorted(OUT_DIR.glob("*.png")):
        print(f"  {p.name:30s} {p.stat().st_size:8d} B  sha256={sha256_file(p)}")


if __name__ == "__main__":
    main()
