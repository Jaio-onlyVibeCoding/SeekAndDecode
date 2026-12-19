# 55 - Display Builder (LED wall pixel maps)

The first tool of the Pixelmap Builder page (sidebar sub-item, inside the main window; see spec/20). It builds test grids / pixel maps for LED walls and exports them as PNG.
While it is open, the other pages are not visible (no need to see them side by side). Controls and grid follow pixl Grid closely (decision M5b-4),
without its canvas part, live output and product types; no flags, manufacturer logos or product names of our own.

## Shared pattern engine (also used by spec/56 Screen Builder)
- Lives in Core (pure logic, no UI, no I/O): a canvas (width x height in pixels), a list of **areas** (rectangles in canvas pixels:
  LED tiles here, projector images in spec/56) and pattern shapes drawn over them. Rendering produces RGBA pixel rows.
- Rendering is band-based (a few rows at a time) and the PNG encoder is a small streaming writer in Core (System.IO.Compression.ZLibStream,
  writes to a `Stream`), so a 16384 x 16384 map never needs the whole image in memory. No new dependency.
- Shapes: filled rectangles, horizontal or vertical colour ramps, lines, circle lines, images (logos, bilinear when scaled) and glyph runs (text).
  Lines and circles are drawn on whole pixels, sharp on an LED wall; text and images are blended by their alpha.
- Text uses a real font (Arial, bold for the display name), rasterised glyph by glyph by the App behind a Core interface (`IGlyphSource`), so Core stays without I/O
  and tests use a fake. Unit tests check exact pixel values for rectangles, borders, tile positions and logo placement; text by placement, not pixel by pixel.
- The on-screen preview renders a scaled-down version (zoom and pan); export always renders at native resolution.
- Limits: 16..16384 px per side. Inputs outside the limits are flagged in the UI, never an exception.

## Displays
- A list of displays (at least 1, at most 64), one row each in the displays table, like the grid list of pixl Grid. Each display has:
  - tile width x height in pixels, columns x rows (whole tiles only), name;
  - optional tile width x height in mm (for metres and pixel pitch);
  - background; overlay switches; corner and centre logo with their scale.
- The canvas is hidden (decision M5b-4): it exists only for "Save Canvas As..." and for Screen Builder later. Its displays are placed side by side, left to right
  in table order, top-aligned; its size is the smallest that holds them.

## Backgrounds (per display, one list as in pixl: brightness is part of the choice)
Colour, 50% Colour, 25% Colour (varied saturated colours, never the same next to each other), Rainbow, 50% Rainbow, 25% Rainbow, RGB, CMY, Checker,
Hue sweep H / V, Grey ramp H / V, Solid colour (chosen with the colour dialog in the row), Black.

## Overlays (per display, each on/off; table columns)
Grid (tile borders), IDs (tile numbers), Name (the display name, large), Circle, Cross (diagonals), Corner logo, Centre logo, Stats (the data text).

## Text
- Tile numbers: white, top-left of the tile, about a fifth of the tile's short side high (as in the pixl example), never wider than the tile.
- Display name: bold, in the text colour, centred, its baseline at 40 % of the display height, about 17 % of the height, at most 80 % of the width.
  Drawn last: on top of everything.
- Data text ("Stats"): bottom-left, small, in the text colour: `<W>x<H> - <columns>x<rows> Tiles - <metres W>x<metres H> m - <pitch> PP` (PP = pixel pitch in mm)
  (e.g. `1260x672 - 15x4 Tiles - 7.5x4 m - 5.95 PP`); the metres only when both tile mm are entered; the pitch is the tile width in mm / tileX and appears when the tile width in mm is entered (decision M5b-8).
- Text colour (default amber) and Drop shadow are shared by all displays.

## Logos (per display)
- Two independent logos: corner and centre, each with its own image file and a scale in % (default 100; 100 % = one image pixel per display pixel, aspect kept).
- The check box turns a logo on: checking it always opens the Windows open dialog (image files only); Cancel leaves it off. The path is in the check box tooltip.
  A file that is missing or cannot be read turns the logo off (also at start).
- Corner logo: drawn at the top-left and bottom-right corners, half a tile from the two edges; it scales from its corner (pivot at the corner).
- Centre logo: horizontally centred, its top under the descenders of the display name at its full size (g, p, y) plus 2 % of the height; it scales from its top centre,
  so it never covers the name, also in lower case.
- Formats: whatever the App's image decoder reads (PNG, JPEG, BMP, GIF, WebP); transparency kept.

## Shared settings (one toolbar, as in pixl)
Add display, Duplicate display (a copy after it), Delete display (asks first; at least one stays), Text colour (colour swatch), Drop shadow,
border style (alternating colours, white, one colour with its swatch), numbering style (`C3R2`, `row,column`, `column,row`, column letters, row letters, sequential, serpentine)
with start corner and direction for sequential and serpentine. Borders, circle and diagonals are 1 px; diagonals and circle white (decision M5b-7).

## Colours
Every colour of the Pixelmap Builder is chosen with the Windows colour dialog (the one pixl uses), opened from a colour swatch; its 16 custom colours are remembered in settings.

## Preview
The selected display alone, at its own size. Fit, 1:1, zoom text, wheel zoom, drag pan. Under it the data text of the selected display and the problems.
With no display selected (a click on the empty part of the table clears the selection) the preview is empty, Save Display As, Duplicate and Delete are off.

## Export (buttons at the bottom)
- PNG at native resolution, 8-bit RGB.
- Save Display As...: the Windows save dialog with `<display name>_<W>x<H>.png` proposed (Windows asks before replacing a file).
- Save All Displays...: a folder; one PNG per display; existing names ask Rename automatically / Skip with Apply to all, plus Overwrite with Settings > Storage > "Allow overwriting files" on (spec/60, decision R2-3).
- Allow overwriting files off (default): the Windows save window does not ask "replace?"; a taken name gets a free numbered name (name_2.png) and a yellow panel above the preview lists each taken name with the name used, the folder and the setting (it stays until Close or the next save; decision R3-1). On: the Windows save window asks before replacing, listed files included (a replaced listed file is analysed again). A file the Render Queue reads or writes is never replaced.
- Save Canvas As...: the Windows save dialog with `Canvas_<W>x<H>.png` proposed; the displays side by side.
- The last folder is remembered. Never touches source media.

## Compatibility check with imported files (postponed, decision M5b-9)
Not built in M5b; the user may ask for it later. The idea kept for then:
- The selected display's resolution is the **active resolution** (decision M5b-4); with no display selected there is none and no row is marked.
- The file list highlights rows whose resolution differs from it (amber icon in the Resolution cell; tooltip shows both sizes). Uses the probed resolution from spec/40.

## Page layout
- Preview on top (full width), a splitter, then: the toolbar row, the displays table, the export buttons. Compact, flat fields (no outlines), alternating table rows.
- Table columns: tileX, tileY, cols, rows, Name, Background (+ swatch for Solid), Grid, IDs, Name, Circle, Cross, Logo Corner (check box + size %), Logo Centre (check box + size %), Stats, mm W, mm H (decision M5b-6).
- Small text (11 px) and small check boxes, as in pixl. No summary next to the page title.
- Selection: a click on a row selects it; a second click on a value of the selected row edits it. Check boxes change at the first click on any row.
- Tab moves the focus to the next field (left to right, then the next row); Shift+Tab goes back. A field reached in another row selects that row. Fields never grow wider than their column.
- Zoom (Fit, 1:1, zoom %) at the right of the toolbar row.

## Persistence
The displays and shared settings are remembered in settings as they were left; logo paths with them.

## Not in v1 (decided)
Half columns and rows, panel types and presets, weight and power, named layouts, canvas editing and canvas view, display offsets, full-screen / live output
(removed in M5b-4), turning off single tiles (M5b-3), colour bars, grey ramp strip and corner circles (M5b-4), Resolume / media-server output files,
anamorphic panels, video export of the pixel map (PNG only), manufacturer panel library.

## Details decided while building it (M5b, decisions M5b-1 .. M5b-4)
- Numbering counts columns and rows from the top-left. Sequential and serpentine start from a chosen corner and run along rows or columns.
- Export: written as name.png.part and renamed; at least 64 MB free required. Measured (checkpoint 1): 16384 x 16384 in about 4 s, 11.6 MB, managed memory growth about 13 MB.
- ffmpeg (and so ffprobe) refuses pictures above about 268 million pixels, so a 16384 x 16384 PNG cannot be opened by ffmpeg-based tools; the tests check it with
  their own PNG reader, and 16384 x 8192 with ffprobe. Said in the Guide.
- Displays with more than 2000 tiles build their pattern off the UI thread ("Updating the pattern..."), and export waits for it.
- After the M5b review (decision M5b-10, replaced by R2-3 "Allow overwriting files", see Save above): a PNG saved by the Display Builder never replaced a file listed in the Files page. Tiles are made only when a scene is built (a display with an error has none), so typing in a 1000 x 1000 grid stays fast; one background scene build and one preview render at a time, the latest request waiting. Tile mm above 10000 in settings count as not entered. Logos: at most 16384 px per side and 64 million pixels, checked from the file header before decoding; logos no display uses leave memory.
