# Station test

Run on the accessioning PC with the real camera, scanner and share, before each release.
Use made-up case numbers (for example `TEST-0001`) printed as QR codes, never a real case.

## 1. Self-test

```
AccessionCapture.exe --selftest
```

All checks PASS; keep the report (`%LocalAppData%\AccessionCapture\selftest-report.json`) with the release.

## 2. By hand

| # | Do | Expect |
|---|---|---|
| 1 | Open the app | Live picture, LIVE tag, resolution bottom-left shows the camera's largest mode (3264 x 2448 on the test camera) |
| 2 | Scan `TEST-0001` | File name shows `TEST-0001_Materials.jpg`; the live picture keeps running; banner "Case number scanned" |
| 3 | Press Take picture and save (or F2) | Green SAVED banner, one short high beep, the picture stays up 2 s with a SAVED tag, row goes Copying then On share |
| 4 | Open the file on the share | Sharp, full resolution, the slides as they were when the button was pressed |
| 5 | Scan `TEST-0001`, press F2 again | Amber "same name again", three beeps; on share as `TEST-0001_Materials_2.jpg`; first file unchanged |
| 6 | Scan `TEST-0002`, then scan `TEST-0003` without saving | The box shows only `TEST-0003` (the second scan replaces the first) |
| 7 | Press Esc | Clears, nothing saved |
| 8 | Press F2 with the box empty | Amber "Scan the case number first", nothing saved |
| 9 | Unplug the network cable (or block the share); scan and save `TEST-0005`, `TEST-0006` | Green SAVED each time; top bar "2 waiting" in amber, "Share not reachable"; amber notice |
| 10 | Close the app | Warns that 2 have not reached the share; choose Yes |
| 11 | Reconnect, open the app | The two rows show "From earlier", copy on their own, count goes to 0 |
| 12 | Unplug the camera, plug it back | Black stage, red NO CAMERA tag and Camera problem banner; it never switches to another camera; live again on its own within ~10 s |
| 13 | Scan, F2, scan, F2 as fast as possible | Both saved under their own case numbers |
| Z1 | Zebra set-up B ([zebra-ds9308.md](zebra-ds9308.md)); Settings → Test beep | Note says Connected: DS9308…; the scanner beeps twice and lights green |
| Z2 | Hold `TEST-26-00125` under the DS9308 | The number appears in the box (keyboard emulation) |
| Z3 | Tap MATERIALS; then MATERIALS again; then unplug the network or block the share and save `TEST-26-00124` | Scanner: two beeps + green; then three beeps + amber (scan the case number first: the box empties after a save); the PC still says SAVED while the share is down (no scanner red: nothing failed) |
| Z4 | Unplug the DS9308, tap MATERIALS on a test number | Saves as normal with the PC's beep; the log has a ZEBRA line; plug it back in and Test beep connects again |
| S0 | Open the app (first run of 1.3.0 on a station that had 1.2.x) | One button, MATERIALS (F2); no DOCS. Settings → Endings shows `_MATERIALS` |
| S1 | QR reading off (the default). Scan `TEST-26-00125` with the scanner; tap MATERIALS | `TEST-26-00125_MATERIALS.jpg`; the box empties |
| S1b | Tap MATERIALS again, with the box empty | Amber "Scan the case number first"; nothing saved |
| S2 | Scan `TEST-26-00125` again (a desk scanner re-reading the label) | The number is back with amber ALREADY SAVED |
| S2b | Tap MATERIALS | Amber "same name again", saved as `TEST-26-00125_MATERIALS_2.jpg`; the box empties |
| S3 | Scan `TEST-26-00123` | The box shows only `TEST-26-00123`; banner "Case number scanned" |
| Q0 | Settings: tick "Fill the case number from the folder's QR code" for Q1 to T5, untick it after | |
| Q1 | Lay Folder A from `docs/test-codes.pdf` under the camera, box empty | Within about a second the box says `TEST-26-00123` and a QR tag shows it; banner "Case number read from the folder" |
| Q2 | Press F2 | Saved as `TEST-26-00123_Materials.jpg`. Leave the folder there: the box stays empty |
| Q3 | Take Folder A away for 2 s, put it back | The box fills again |
| Q4 | Esc; with Folder A in view, hand-scan `TEST-26-00124` | Red CASE NUMBERS DON'T MATCH naming both; F2 refuses to save; Esc clears |
| Q5 | Folder A and Folder B in view, box empty | Nothing fills; tag "2 QR codes in view: move one away" |
| Q6 | Only the slide-label card in view | Nothing fills, no tag |
| Q7 | Settings: untick the QR option | No tag, no filling; hand scanning works. Tick it again |
| T1 | Lay the **real-size label** card from `docs/test-codes.pdf` under the camera; run `--selftest` with only it in view | QR step: 1 code, smallest about 80 px or more ("comfortable") |
| T2 | Same label in view, box empty | Box fills with `TEST-26-00125` |
| T3 | Tap MATERIALS | `TEST-26-00125_MATERIALS.jpg`; the box empties and stays empty while that label is in view |
| T4 | Swap to Folder A | The box fills with `TEST-26-00123` by itself |
| T5 | Folder A and Folder B both in view; tap MATERIALS | Amber MORE THAN ONE LABEL IN VIEW; nothing saved |
| 14 | Check the log | One SAVED-LOCAL and one ON-SHARE (or ON-SHARE-RENAMED) line per picture, with sizes |
| 14a | Settings: clear the ending, save; scan `TEST-0004`, F2 | Saved as `TEST-0004.jpg`. Put `_Materials` back |
| 15 | Delete the TEST-* files from the share | |

## Results

| Date | Where | Build | Self-test | By hand | Notes |
|---|---|---|---|---|---|
| 2026-11-25 | Parallels VM (Windows 11, NHV4-DAVE-VM), test camera through Parallels' virtual camera, real `\\nhv-fileserver\Cases` | 98216ab8e10d | 11/11 pass | 1-12, 13 (scans sent as keystrokes), 14-15 | 15 frames/s through Parallels. Found and fixed: switching to another camera when the saved one vanished; the kept ending lost on restart; the last frame left on screen as LIVE with no camera; list clipped at 1080p. Not checked: a real scanner, the beeps (not audible from the test), native USB on the lab PC. |
| 2026-11-25 | Same VM | a6a0b2742702 (#3, one-button capture) | not rerun (camera and save code unchanged) | 2, 3, 6, 7, 8, button by click and by F2, Settings shows the ending and the save path | 2 test files verified on the share (3264 x 2448, sizes match the log) and deleted. |
| 2026-11-27 | Same VM, **MacBook camera** (1760 x 1328; the document camera was not available), saving to a local test folder | 29c0ce21a3af (#7, QR) | not rerun | Q1, Q2, Q3, Q4, Q5 pass; Q6 by the whole-sheet run (the DataMatrix was not counted); Q7 on-state only | Found and fixed: with two codes in view the reader decoded only one in most frames, and it filled the box. Now any code read in the last 1.5 s counts as in view, and every other read is full size. A real specimen label's QR code (about 35 px on this camera) was too small to read; under the document camera it is expected to be about 80 px. Not checked: Q7 off with a code in view; the document camera; NHV3-ACCESS6. |
| 2026-11-27 | Same VM, MacBook camera, local test folder | 9e781eb8eff2 (#9, two-touch) | not rerun | MATERIALS then DOCS on one typed number (no re-entry, both saved); buttons by click and F2/F3; same-name warning | The laptop camera looking down at a sheet lying flat could not read the codes (too oblique; the station camera looks straight down). Next-label replacement and 0.87" label reading: unit tests only; T1 to T5 still to run on the document camera. |
| 2026-11-27 | Same VM, **document camera** (USB Camera, 3264 x 2448), real `\\nhv-fileserver\Cases` | 9e781eb8eff2 (#9) | 12/12 pass; QR read 51-112 ms | **T1-T5 pass.** T1: a real CaseVu label read and filled the box; its QR measured about **67 px** ("readable, little margin"; the camera covers about 9 in across). T2/T3: the real-size test label filled the box, MATERIALS then DOCS saved under it with no rescan. T4: the next label replaced the number (a real case number, then TEST-26-00123, then TEST-26-00125). T5: three labels in view refused both buttons (amber MORE THAN ONE LABEL IN VIEW); DataMatrix ignored. | For headroom (80 px or more): lower or zoom the camera about 15-20% (about 7.5 in across), or a slightly larger QR on the CaseVu label. One unintended save of a real case (MATERIALS tapped with the real label in view) went in as `_2` and was deleted with David's OK; the original was untouched. Test files deleted. |

