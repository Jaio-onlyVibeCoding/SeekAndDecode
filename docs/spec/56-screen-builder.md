# 56 - Screen Builder (projection pixel maps and blends)

The second tool of the Pixelmap Builder page (sidebar sub-item, spec/20), next to Display Builder (spec/55); focused on multi-projector setups with edge-blend overlaps.
Uses the shared pattern engine described in spec/55 (areas = projector images). It plans the canvas and produces test content;
it does NOT calibrate, warp or correct keystone (that is the job of media servers / calibration tools).

## Inputs (v1)
- **Projector**: native resolution (presets 1920x1080, 1920x1200, 3840x2160, or custom), orientation landscape / portrait (portrait swaps width and height).
  User presets (at most 100) are saved in settings with "Save preset" / "Remove preset" next to the preset list. No manufacturer database.
- **Array**: columns x rows, 1 to 16 each (all projectors identical in v1). Projectors are numbered `P1`, `P2`, ... row by row from the top-left.
- **Overlap**: horizontal and vertical, entered in pixels or in % of the projector image (one unit for both); a % is rounded to whole pixels and the pixels are always shown.
  Switching the unit converts the typed values (also on an axis with one projector, in Fit to target and when in error); px to % gives the shortest %
  (at most 3 decimals) that gives the same pixels back, so px -> % -> px never changes the canvas.
  Allowed: 0 to half the projector image (whole pixels), otherwise an error.
- **Mode**:
  - *From projectors*: canvas = `cols * pw - (cols - 1) * overlapH` (same vertically).
  - *Fit to target canvas*: the user enters the desired canvas size; the overlap is solved per axis: `(n * p - target) / (n - 1)`, rounded to the nearest
    whole pixel and kept between 0 and half the projector image. When the exact solution is not possible the nearest valid value is used and the residual
    (target minus canvas: pixels missing, or in excess when negative) is shown - this is the "best fit". With one projector on an axis the overlap is 0.
- Optional physical screen width (m) for the pixel-density statistic.
- Warnings: overlap below 10% or above 25% of the projector image on an axis with more than one projector (tooltip explains: too little = visible seams,
  too much = lost brightness and resolution).
- Limits: projector 16 to 16384 px per side; canvas 16 to 16384 px per side. Inputs outside the limits are flagged in the UI, never an exception.

## Visualisation and pattern layers
- Background, one list (decision M5c-1): **Zones** (default: single = dark grey, double = blue, quadruple = red), **Projector colours** (each zone in the average
  of the colours of the projectors that cover it), then the backgrounds of spec/55 (Colour, Rainbow, Checker, RGB, CMY by grid cell; hue and grey ramps;
  solid colour; black). Zones, Projector colours and the cell colours also at 50% and 25%.
- Overlays, each on/off: projector IDs (`P1`, white, in the top-left of the projector's own part, outside the overlaps), projector outlines (1 px in the projector's colour),
  blend centre lines (yellow, the middle pixel of each overlap band, two pixels when the band is even, across the whole canvas), alignment crosses (white `+` in
  each double and quadruple zone: one at the centre, or several spaced along a long band), grid (1 px white lines every "cell" px from the top-left, plus the
  last column and row), circles (one on the canvas, one in each projector image), diagonals (of the canvas), name (large, as spec/55), stats (bottom-left).
- Projector colours: a fixed palette of 8 colours, `(column + 3 * row) mod 8`, so neighbours (also diagonal) differ.
- Text colour and drop shadow as spec/55.

## Statistics
Canvas resolution, projectors, overlap, pixels per metre if the screen width is known (the redundant pixels are no longer shown, user 2026-12-08).
Text: `3648x1080 - 2x1 Projectors 1920x1080 - Overlap 192x0 px - 1000 px/m`.

## Export
- PNG of the full canvas (8-bit RGB): Save Canvas As..., `<name>_<W>x<H>.png` proposed.
- One PNG per projector: the crop that projector must show, at its native resolution, overlap included. Name `<name>_P01.png`.
- Blend masks: one PNG per projector (8-bit greyscale, white = full, ramp in the overlaps, outer canvas edges stay white), curve linear or gamma
  (default gamma 2.2, editable 1.0 to 3.0). Name `<name>_P01_mask.png`. For media servers or players that cannot soft-edge by themselves.
  Ramp (decision M5c-1): across an overlap band of width `o` the pixel `i` (0 at the band start) has `t = (i + 0.5) / o`; the projector entering the band gets the
  light weight `t`, the one leaving it `1 - t`, so the two sum to 1; where a horizontal and a vertical band cross the weights multiply. The mask value is
  `round(255 * weight ^ (1 / gamma))` (linear curve: gamma 1).
- Save Projectors... and Save Masks... ask for a folder; conflict rules as Save All Displays (spec/55, spec/60).

## Full-screen output
Not in v1 (decision M5c-1, as Display Builder M5b-4): PNG only. Kept for M7.

## Persistence
As spec/55: the layout is remembered as it was left (settings), with the user projector presets. No named layouts, no compatibility check with the file list
(decision M5c-1, as M5b-4 and M5b-9).

## Page layout
As the Display Builder: preview on top (Fit, 1:1, zoom text, wheel zoom, drag pan) with the problems and the data text under it, then compact rows of
fields (Projector, Array, Overlap, Mode, Screen, Background and overlays, Masks) and the export buttons at the bottom. 11 px text.

## Not in v1 (decided)
Throw distance / lens calculations, brightness estimates, curved or cylindrical screens, Resolume / media-server output files,
mixed projector models, moving test patterns, camera-based calibration and warping, full-screen output, named layouts.
