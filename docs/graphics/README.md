# Graphics (NARC backgrounds and sprites)

Many labels are pictures, not text. Examples:
- the top screen of MISSION SELECT: ■ 情勢変化予想 ■, ユニオン / 人革連, 影響度, ミッション 内容;
- the pilot stats;
- the button config panels;
- the result screen.

They live in the 2D/*.narc archives (300 archives in the ROM). The ROM browser shows them under **Graphics**. Each archive opens with a list of its backgrounds and sprite cells, with preview, Export PNG, Import PNG, text labels (see below) and Apply to ROM.

## Formats

| File | Chunk | Content |
|---|---|---|
| NARC | `BTAF` / `BTNF` / `GMIF` | file offsets / file names (folder `dst/`) / file data |
| NCLR | `TTLP` | palette, BGR555 (5 bits per channel) |
| NCGR | `RAHC` | 8×8 tiles, 4 bpp (16 colors, map chooses one of 16 palettes) or 8 bpp (256 colors) |
| NSCR | `NRCS` | screen map, one u16 per 8×8 cell: tile (bits 0–9), h-flip (10), v-flip (11), palette (12–15) |
| NCER | `KBEC` | sprite cells: cell count, bank type (1 = 16-byte entries), data offset, mapping shift; each cell = list of OAMs (3 × u16, DS OAM attributes) |
| NANR | `KNBA` | animations (which cell when), not edited |

- **Backgrounds:** a background is the NSCR + NCGR + NCLR with the same name. The maps are 256 × 256 px; the DS shows the top 256 × 192.
- **Sprites:** a sprite set is an NCER with the NCGR of the same name, and the NCLR of the same name (or the first one in the archive).
  - OAM tile number × 2^mapping × 32 = byte offset in the NCGR (1D mapping).
  - 8-bit OAMs use 256-color (extended) palettes.

## Export / import (`Features/Graphics`)

### Backgrounds

- **Export:** renders the map to a PNG. Color index 0 is transparent; the game shows the backdrop there.
- **Import:** every 8×8 cell is matched to the **nearest colors of the palette** (measured with the "redmean" weighted RGB distance). 4-bit backgrounds pick the best of their 16 palettes per cell. Identical and mirrored tiles are shared.
  - NCGR, NSCR and NCLR keep their sizes and are patched in place inside the NARC.
  - **New palette (8-bit backgrounds only):** on import the editor asks whether to make a new palette from the image (`BackgroundPalette.Create`).
    - **No:** the current palette is kept.
    - **Yes:** colors 1 up to the last color the map shows are replaced. They come from a median cut on the visible pixels (top 192 rows) in DS colors (5 bits per channel), refined with k-means. Color 0 (transparent/backdrop) stays.
    - **Colors after the last one the map shows stay** (`BackgroundImage.OwnColors`), and imports never draw with them. The game keeps the font colors of the screen there: 253–255 (white, red, orange) on the TacticalSupport cards `Card_A00`–`L00`, 240–255 on `Briefing2_2B_BG` / `SELECT_BG`, 252–255 on `Briefing_2_3BG` / `Mission_BG`. Before this rule, a new palette for `Card_A00` turned the white text of the TACTICAL SUPPORT screen blue. Sprites follow the same rule (`SpriteImage.OwnColors`).
    - The writer only writes colors that changed.
    - Risk: the DS has one BG palette per screen. Other layers of the same screen (text, windows) may still use colors of it and would change color too, so check the result in the game.
    - 4-bit backgrounds (16 sub-palettes chosen per tile) always keep their palette.
  - **Rows below the screen:** the map is usually 256 × 256, but the DS shows only the top 192 rows. Visible cells get their tiles first. When the NCGR is full, a cell below the screen that needs a new tile shows the most similar existing tile instead.
  - An image that needs more different tiles on the screen than the NCGR holds is refused with a message.

### Sprite cells

- **Export:** renders the cell (its bounding box). The first OAM of a cell is drawn on top.
- **Import:** only **changed** pixels are written. Each one goes into the tiles of the **front-most OAM** covering it, as the nearest color of that OAM's palette.
  - A pixel made transparent is cleared in every OAM covering it.
  - Unchanged pixels keep their bytes, so tiles shown with other palettes stay as they were (e.g. a selected button is the same tiles with an orange palette).
- **New palette (8-bit sprites with an NCLR of their own):** on import the editor asks whether to make a new palette (`SpritePalette`).
  - All cells of a set use the same colors. So the new colors (median cut + k-means, as for backgrounds) come from the imported image together with every other cell as it is shown now. Pixels in tiles the import overwrites are left out.
  - Every tile drawn with the palette then gets the nearest new color, and the image is imported as above. Color 0 stays.
  - Extended palettes (more than 256 colors): only the 256-color palettes the imported cell uses are made new. If a tile of the cell is also shown with another palette, the import is refused.
  - Not offered for 4-bit sprites (16-color sub-palettes, tiles often shown with several of them) or when another sprite set or a background of the archive uses the same NCLR.
  - Risk: other sprites of the same screen may use colors of the OBJ palette, so check the result in the game.
  - Example: the title logo `ZZZ_TITLE` / `Trial_TITLE_Font` (one 256-color palette for all 13 frames of the logo animation).
- **Shared tiles:**
  - Cells share tiles: animation frames, selected states. Changing one cell changes all of them, which is wanted.
  - Plates and frames are often a few tiles used many times. Text usually is an OAM of its own in front of them. New text must stay inside the area of the old text's OAMs; otherwise it lands in the shared plate tiles and appears on every plate.
  - Examples: the button config panels (`KEY_OBJ`), where words like ロックオン are separate OAMs and the blue plates are shared; the pilot select buttons.

### Checked on the original ROM

All of these come back byte-identical when unchanged and pixel-identical after export → import:
- 336 backgrounds;
- 67 sprite sets with 4779 cells.

## Text labels (`LabelPainter`, `TextLabel`)

Instead of editing a PNG, text can be put on a background or sprite cell in the editor itself. A label is an area plus:
- how the old text is removed (**Remove old text**): `col:X` copies a clean column into every row of the area, `row:Y` a clean row into every column, `rect:X,Y` the same-size area from X,Y, `color:#RRGGBB` fills, `lerp:X0,X1` blends a horizontal gradient between two clean columns, `clear` makes it transparent, `reconstruct:#RRGGBB,…,tolerance` recalculates only the pixels of the old text (see below), `none` keeps it;
- the new text (Enter starts a new line), font, size in pixels, bold/italic, color (`auto` = brightest frequent color of the old text), outline, shadow, alignment (or a fixed start x), vertical offset and letter spacing.

Labels are painted in order, each on the result of the ones before.

**Editing:**
- Drag on an empty spot of the preview to add a label (it takes the style of the selected or last label); drag inside a label to move it, drag its yellow corner to resize it.
- Ctrl+Z undoes these mouse edits (move, resize, drawn label) one by one per picture, Ctrl+Y or Ctrl+Shift+Z does them again. The keys follow the keyboard layout (on QWERTZ the keys marked Z and Y). Edits in the label panel are not part of it; text boxes have their own Ctrl+Z.
- **Remove old text (fill color)** works like the color picker in Paint: click **Pick**, then a pixel in the picture; the area of the selected label is filled with that color (`color:#RRGGBB`) and the tool switches off (Esc cancels, Ctrl+click picks without the button). **None** keeps the old text. **Reconstruct** (see below) removes only the letters. The other fills (`col`, `row`, `rect`, `lerp`, `clear`) come from Auto or a label file; the panel says what they do, and picking a color replaces them.
- The dotted line on backgrounds marks the end of the screen (row 192).
- **Auto** loads the label boxes shipped with the tool (`Features/Graphics/LabelPresets.json`, the layouts of the translated screens below): areas, fills, fonts, sizes and colors, with the placeholder `TEXT` instead of a text (one per line; symbols around a text stay, e.g. `■  TEXT  ■` for the MISSION SELECT title; boxes without text stay empty). The translation is typed in by the user.
- **Apply to ROM** first paints the changed labels of all pictures and imports them like an edited PNG, then writes the archive into the opened ROM. The new-palette question only appears when a picture has colors its palette lacks (a text color or smooth edges not in the palette); a PNG import always asks. The labels are always painted on the picture as it was when the first label was added; after an Import PNG they are painted on the imported picture (e.g. a background cleaned in an image editor).
- **Show labels** off shows the picture as it is in the archive now: before Apply to ROM without them, after it the imported result.

**Reconstruct** (`LabelPainter.Reconstruct`): click **Reconstruct**, then a pixel of the old text. Only the pixels of the old text are replaced, the background between and around the letters stays:
- Old text = pixels in the box whose color is within the **tolerance** (largest difference of R, G or B, default 48) of the picked color. Without a picked color, the brightest frequent color of the box is used.
- Further colors (Reconstruct again, e.g. a black shadow) only count within 2 px of pixels of the first color, so the same color in the background is not taken for text.
- The letters and the 1 px around them are filled from their surroundings (`Inpainting.Smooth`: each pixel the average of its four neighbors, filled from the edge inward, then smoothed until nothing changes visibly). Gradients, plates and plate edges go on through the letters.
- The pixels around the letters are then checked against that result. Background stays: pixels that differ by at most 64. The letters' edge is replaced: pixels that differ more, and pixels in a direction where at least 60% of the letter pixels have a noticeably different neighbor, i.e. a shadow or outline even only slightly darker than the background. Noticeably means by at least 16 and at least 3 × the busyness of the background, the 75th percentile of the differences of neighboring background pixels. The letters and their edge are then filled again.
- Each filled pixel takes the nearest color found within 6 px (`Inpainting.Snap`, when at most 32 away). DS backgrounds are made of few palette colors, so plates, gradients and fine two-color patterns (the emblem texture behind "Mission Details") get their exact colors instead of colors in between.
- A texture behind the letters is continued with its colors but not redrawn; on detailed art the letter shapes can stay faintly visible.
- Raise the tolerance when parts of the old text remain, lower it when background pixels around the text change too. Shadows that lie 2 px or more from the letters (the black block under ミ in "ミッション 内容") need their color picked with Reconstruct.
- The editor repaints the labels on every change; a box whose surroundings and settings did not change takes its last result (cache), so dragging another box stays fast.

**How it was measured:** text ("Mission Details", white on dark, dark with a light edge on light backgrounds) was painted onto 12 text-free areas of real backgrounds of the ROM (plates, panels, metal, gradients, character art) in 6 styles (plain, black/white shadow with and without picking it, anti-aliased, outline, soft shadow), reconstructed, and compared with the clean original. Compared with the first version (smooth fill of the letters and the 1 px around them):

| | first version | now |
|---|---|---|
| average error per text pixel (0–255) | 27.3 | 16.5 |
| visible errors (pixels off by more than 2 × the background's busyness, at least 16) | 7122 | 3846 |
| text pixels restored exactly | 6.9% | 43.7% |

Tried and left out: copying patches of the surroundings (exemplar-based inpainting; wrong brightness in gradients, 47 instead of 28), interpolating along lines (good at plate edges, bad on soft backgrounds) and thresholds that depend on the busyness alone (they also repaint texture).

**Text rendering:** SkiaSharp, crisp pixels (no anti-aliasing) unless **Smooth** is ticked. Letters are placed one by one at whole pixels with their hinted widths, which are made for the pixel size, so letters do not touch. Hinted text is wider than the font's nominal width (what GDI+ and image editors keep). To stay about as wide, whole pixels are taken from the widest gaps between the letters' ink, with at least 1 px between letters and a word gap as wide as one space (rounded). Regular Tahoma comes out like the GDI+ test images; bold text can be 1–2 px wider. Because the letters are placed one by one there are no ligatures (Tahoma's "fl" ligature looks like "A"). Characters a font does not have come from a fallback font.

**Sprites:**
- **Shared tiles are hidden in the pictures** (`SpriteImage.WithoutSharedTiles`): OAMs whose tiles are used more than once in the cell (plates, frames, repeated icons) are left out of the preview, the export and the import, so an exported picture shows only what belongs to the cell (e.g. the words of the `KEY_OBJ` panels, without the blue plates). The picture keeps the size and position of the whole cell. Those tile blocks are listed apart under **Shared tiles** (`SpritePart`, e.g. `KEY_OBJ tiles 832 (32×16, 48×)`); export and import them there like a picture. A change there shows at every place that shows them, in every cell. Cells made of shared tiles only are not listed under Pictures.
- Changed pixels outside the cell's own parts (on hidden shared tiles) are set back before the import (labels and PNG import alike), otherwise the change would show on every copy as stray spots; Apply to ROM and Import report how many. Tick **Show and change shared tiles** to show the shared tiles in the picture and let labels and imports change them, when the other copies are hidden (`allowShared` in the JSON, e.g. the Pilot_Select captions).
- The import never clears pixels of plates whose tiles are used several times in the cell, so a `clear` fill over such a plate still shows the plate afterwards; Apply to ROM reports these pixels too. Example: the Auto labels of `KEY_OBJ` #1 (TYPE B panel).

## Translated screens (test ROM, October 2026)

| Archive | Item | Screen / text |
|---|---|---|
| Briefing, Common, LogueCommon | `Briefing2_2B_BG` | MISSION SELECT top: SITUATION FORECAST, UNION, HRL, IMPACT, Mission Details |
| Briefing | `Briefing2_4_BG` | pilot select top: BATTLE INFO, TAC. SUPPORT |
| Briefing | `Briefing_2_3BG` | pilot stats: SHOOTING, MELEE, DEFENSE, MOBILITY, TYPE, STRONG VS. (the values 格闘 / ＡＥＵ are program texts, see [arm9](../arm9/README.md)) |
| Briefing | `KEY_OBJ` #0–#3, `KEY_CONFIG_A` #120 | button config: LOCK ON DEF. TARGET, LOCK ON, GUARD, UP, DOWN, MELEE, FIRE, MOVE, TRANSFORM (KYRIOS), TYPE A–D |
| Briefing, Common | `Briefing_2_3OBJ` #0, `Brifing_A00`/`Brifing_B00` #8 | R BUTTON (map switch) |
| Briefing | `SELECT_MOBJ00` #88 | A: CONFIRM |
| Briefing | `Mission_Obj01` #163 | LEVEL (under "Difficulty") |
| Briefing | `Pilot_Select01`–`04` #113, #120, #121, #128, #130 | CAN'T LAUNCH, LAUNCH, SUPPORT, pilot / Gundam captions |
| Result | `Result_B_OBJ` #36, `Result_Plate00` #9 | BATTLE REPORT, UNION, HRL, STRENGTH, MATCHUP, DIFFICULTY, MORALE, TOTAL pts, A: NEXT |
| TacticalSupport | `Card_A00`–`L00` | card name banners |
| TacticalSupport | `Card_Obj_00` #0/#2, `GN_Card_Obj_00` #108/#114/#149/#150/#151 | AVAILABLE, READY IN … DAYS, SET, UNAVAILABLE, B: BACK, A: SELECT/REMOVE, Tactical supports usable per mission |
| ZZZ_TITLE | `Trial_TITLE_Button` #0 | PRESS A TO START (trial build title) |
| MAIN_MENU | `MAIN_MENU_00` #0, #19–#26, `MAIN_MENU_BG00` | trial build menu: STORY MODE, WIRELESS, GUNPLA NAVI, OPTIONS, notice |

**Left as they are:**
- The 機動戦士ガンダム00 logo art and © line.
- Photographed product boxes in the Gunpla photos (ET/FG/HG/HCM/GUN_*).
- The Gunpla Navi archives (GPN_Common, GunplaNavi, GUN_LV*), excluded on request.

**Pictures without Japanese:** the staff roll, epilogue and prologue images.

**Layout limits on the mission details screen:** the faction icons and influence dashes are sprites drawn over `Briefing2_2B_BG`.
- Faction names are centred right of the icons (x ≈ 74).
- The 影響度 label must end before x 163: "IMPACT" or "Influence" fit, "INFLUENCE" does not. The test image used "Influence" with a hair space (U+200A) between f and l, because Tahoma's f touches the l at 10 px in GDI+.

## How the English images were made

The test pictures were painted by a harness (GDI+) from a JSON spec in the same format as the label JSON; its boxes are shipped for the **Auto** button (`Features/Graphics/LabelPresets.json`; the editor replaces its English texts by placeholders).