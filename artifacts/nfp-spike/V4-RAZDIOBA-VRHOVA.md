# V4 — razdioba broja vrhova tesseliranog obrisa (podloga za prag A; mjerenje)

Generirano: 2026-10-03 20:34. DXF-ovi u `tests/TestData` osim `Invalid/` (93) + katalog oblika (10). Vanjski obris pod 0°, tesselacija 0,05; DP t = 0.1; A = Inflate(DP, S/2 + t); produkcija = Inflate(tess, S/2); razmak 5. Prag se računa na **tesseliranom** broju vrhova. Ništa se ne odlučuje.

Obrisa: 94; okvirnih / bez obrisa: 9.

## Razdioba (tesselirani vrhovi)

| razred | dijelova | A / produkcija (medijan) | najmanji udio u razredu |
|---|---|---|---|
| 0–100 | 72 | 100.0 % | 64.2 % |
| 100–300 | 17 | 99.7 % | 21.6 % |
| 300–600 | 1 | 98.1 % | 98.1 % |
| 600–1000 | 1 | 39.6 % | 39.6 % |
| 1000–1500 | 0 | — | — |
| 1500–5000 | 0 | — | — |
| 5000–∞ | 3 | 100.0 % | 100.0 % |

## Svi obrisi, silazno po tesseliranim vrhovima

| dio | tesselirano | DP (t = 0,1) | A | produkcija | A / produkcija | DP / tesselirano |
|---|---|---|---|---|---|---|
| ByVendor/grunf_hajduk_800x1000.dxf | 16,641 | 1,372 | 2,656 | 2,656 | 100.0 % | 8.2 % |
| ByVendor/grunf_boljenesto_700x850.dxf | 16,640 | 1,275 | 2,499 | 2,499 | 100.0 % | 7.7 % |
| ByVendor/grunf_hajduk_800x1000_greske_popravljeno_2.dxf | 16,638 | 1,371 | 2,652 | 2,652 | 100.0 % | 8.2 % |
| **ByVendor/LUBANJA_VW_200x190.dxf** | 720 | 208 | 351 | 886 | 39.6 % | 28.9 % |
| ByVendor/DXF/DXFPAR0101.dxf | 352 | 342 | 616 | 628 | 98.1 % | 97.2 % |
| Decorative/spline_closed.dxf | 256 | 42 | 111 | 515 | 21.6 % | 16.4 % |
| ByVendor/DXF/DXFPAR0103.dxf | 255 | 253 | 600 | 622 | 96.5 % | 99.2 % |
| ByVendor/DXF/DXFPAR0123.dxf | 250 | 248 | 432 | 432 | 100.0 % | 99.2 % |
| ByVendor/DXF/DXFPAR0102.dxf | 225 | 215 | 543 | 558 | 97.3 % | 95.6 % |
| ByVendor/DXF/DXFPAR0111.dxf | 210 | 209 | 374 | 375 | 99.7 % | 99.5 % |
| ByVendor/DXF/DXFPAR0113.dxf | 209 | 185 | 462 | 487 | 94.9 % | 88.5 % |
| ByVendor/DXF/DXFPAR0100.dxf | 189 | 189 | 351 | 351 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPART3.dxf | 140 | 140 | 311 | 311 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPART1.dxf | 129 | 129 | 254 | 254 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0117.dxf | 122 | 122 | 292 | 292 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0107.dxf | 113 | 111 | 219 | 222 | 98.6 % | 98.2 % |
| ByVendor/DXF/DXFPART7.dxf | 109 | 109 | 322 | 322 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0105.dxf | 108 | 106 | 224 | 226 | 99.1 % | 98.1 % |
| ByVendor/DXF/DXFPAR0109.dxf | 108 | 107 | 194 | 194 | 100.0 % | 99.1 % |
| ByVendor/DXF/DXFPAR0119.dxf | 107 | 105 | 156 | 159 | 98.1 % | 98.1 % |
| ByVendor/DXF/DXFPART2.dxf | 105 | 105 | 201 | 202 | 99.5 % | 100.0 % |
| ByVendor/hajduk_210x210_plasma.dxf | 103 | 103 | 206 | 206 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPART4.dxf | 96 | 96 | 323 | 323 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0112.dxf | 92 | 90 | 216 | 219 | 98.6 % | 97.8 % |
| ByVendor/DXF/DXFPART8.dxf | 92 | 92 | 210 | 210 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0120.dxf | 89 | 89 | 176 | 176 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0108.dxf | 83 | 79 | 170 | 177 | 96.0 % | 95.2 % |
| ByVendor/DXF/DXFPAR0124.dxf | 77 | 77 | 223 | 223 | 100.0 % | 100.0 % |
| Holes/flange_6_bolts.dxf | 77 | 77 | 154 | 154 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0122.dxf | 76 | 74 | 153 | 156 | 98.1 % | 97.4 % |
| ByVendor/DXF/DXFPAR0118.dxf | 72 | 72 | 202 | 202 | 100.0 % | 100.0 % |
| Nested/insert_nonuniform_scale.dxf | 71 | 36 | 102 | 159 | 64.2 % | 50.7 % |
| katalog #3 | 71 | 71 | 142 | 142 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0110.dxf | 69 | 69 | 171 | 171 | 100.0 % | 100.0 % |
| katalog #2 | 63 | 63 | 126 | 126 | 100.0 % | 100.0 % |
| Decorative/ellipse_full.dxf | 61 | 46 | 114 | 140 | 81.4 % | 75.4 % |
| ByVendor/DXF/DXFPART6.dxf | 60 | 60 | 140 | 141 | 99.3 % | 100.0 % |
| ByVendor/DXF/DXFSHEA1.dxf | 58 | 58 | 318 | 318 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0104.dxf | 57 | 57 | 114 | 114 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPART5.dxf | 54 | 54 | 195 | 195 | 100.0 % | 100.0 % |
| ByVendor/fi55.dxf | 53 | 53 | 106 | 106 | 100.0 % | 100.0 % |
| Simple/circle.dxf | 50 | 50 | 100 | 100 | 100.0 % | 100.0 % |
| katalog #1 | 50 | 50 | 100 | 100 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0106.dxf | 48 | 48 | 480 | 480 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPUNC1.dxf | 48 | 48 | 264 | 264 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0115.dxf | 46 | 46 | 131 | 131 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPART9.dxf | 46 | 46 | 153 | 152 | 100.7 % | 100.0 % |
| ByVendor/DXF/DXFPUNC4.dxf | 46 | 42 | 220 | 228 | 96.5 % | 91.3 % |
| ByVendor/DXF/DXFPUNC0.dxf | 42 | 42 | 316 | 316 | 100.0 % | 100.0 % |
| katalog #10 | 36 | 36 | 100 | 100 | 100.0 % | 100.0 % |
| Simple/slot_lwpolyline_bulge.dxf | 34 | 34 | 98 | 98 | 100.0 % | 100.0 % |
| katalog #8 | 34 | 34 | 98 | 98 | 100.0 % | 100.0 % |
| Nested/insert_scale2_rot90.dxf | 32 | 32 | 96 | 96 | 100.0 % | 100.0 % |
| katalog #9 | 30 | 30 | 86 | 86 | 100.0 % | 100.0 % |
| ByVendor/sub_93x51.dxf | 28 | 28 | 100 | 100 | 100.0 % | 100.0 % |
| katalog #6 | 28 | 28 | 100 | 100 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPART0.dxf | 26 | 26 | 95 | 95 | 100.0 % | 100.0 % |
| Nested/insert_layer0_inherit.dxf | 23 | 23 | 92 | 91 | 101.1 % | 100.0 % |
| ByVendor/DXF/DXFPAR0116.dxf | 22 | 22 | 157 | 157 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFSHEA2.dxf | 20 | 20 | 176 | 176 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFSHEA3.dxf | 20 | 20 | 176 | 176 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFSHEA4.dxf | 20 | 20 | 176 | 176 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0121.dxf | 17 | 17 | 83 | 83 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPUNC3.dxf | 16 | 16 | 120 | 120 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR11.dxf | 15 | 15 | 79 | 79 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPUNC2.dxf | 12 | 12 | 116 | 116 | 100.0 % | 100.0 % |
| ByVendor/DXF/F-757-LB.dxf | 12 | 12 | 116 | 116 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR0114.dxf | 10 | 10 | 110 | 110 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPAR10.dxf | 8 | 8 | 64 | 64 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPUNC6.dxf | 7 | 7 | 72 | 72 | 100.0 % | 100.0 % |
| Simple/l_profile.dxf | 6 | 6 | 71 | 71 | 100.0 % | 100.0 % |
| katalog #4 | 6 | 6 | 60 | 60 | 100.0 % | 100.0 % |
| OpenContours/large_gap_05.dxf | 5 | 5 | 56 | 56 | 100.0 % | 100.0 % |
| ByVendor/1.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| ByVendor/100x100_20xHF.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFPUNC5.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFSHEA5.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFSHEA6.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| ByVendor/DXF/DXFSHEA7.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| ByVendor/test1.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Holes/plate_two_holes.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| LargeFiles/grid_2000_circles.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| OpenContours/small_gap_002.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Regression/kerf_removes_tiny_hole.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Regression/kerf_split_dumbbell.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Regression/leads_small_holes.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Simple/rectangle_lines_R2000.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Simple/rectangle_lines_R2004.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Simple/rectangle_lines_R2010.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Simple/rectangle_lines_R2013.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Simple/rectangle_lines_R2018.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| Simple/rect_lwpolyline_closed.dxf | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| katalog #5 | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |
| katalog #7 | 4 | 4 | 56 | 56 | 100.0 % | 100.0 % |

Podebljano: razred 600–1500 tesseliranih vrhova (rupa u dosadašnjim podacima).

Preskočeno (DXF bez $ACADVER ili stariji od AC1015 — uvoz ga namjerno odbija): 54 — ByVendor: 2, ByVendor/DXF/inch: 52.

## Bez obrisa (okvir / Unresolved)

- ByVendor/LUBANJA_sub_200x190.dxf: 2 tijela (okvir)
- Decorative/ellipse_arc.dxf: bez vanjske konture (Unresolved)
- Decorative/spline_wave.dxf: bez vanjske konture (Unresolved)
- Nested/blocks_3_levels.dxf: 2 tijela (okvir)
- Nested/insert_mirrored.dxf: bez vanjske konture (Unresolved)
- OpenContours/open_polyline.dxf: bez vanjske konture (Unresolved)
- Simple/arc_ccw.dxf: bez vanjske konture (Unresolved)
- Simple/units_inches_line4in.dxf: bez vanjske konture (Unresolved)
- Simple/units_unitless.dxf: bez vanjske konture (Unresolved)
