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
| 2 | Scan `TEST-0001` | Picture freezes, tag PICTURE TAKEN, cursor moves to the ending |
| 3 | Scan `_Materials` | Green SAVED banner, one short high beep, row "TEST-0001_Materials.jpg" goes Copying then On share |
| 4 | Open the file on the share | Sharp, full resolution, the slides as they were at step 2 |
| 5 | Scan `TEST-0001` then `_Materials` again | Amber "same name again", three beeps; on share as `TEST-0001_Materials_2.jpg`; first file unchanged |
| 6 | F2, then scan `TEST-0002`, `_Materials` | Picture taken at F2 is the one saved |
| 7 | Scan `TEST-0003`, press Esc | Clears, live again, nothing saved |
| 8 | Tick Keep this ending; scan `TEST-0004` | Saves on the one scan |
| 9 | Unplug the network cable (or block the share); scan `TEST-0005`, `TEST-0006` | Green SAVED each time; top bar "2 waiting" in amber, "Share not reachable"; amber notice |
| 10 | Close the app | Warns that 2 have not reached the share; choose Yes |
| 11 | Reconnect, open the app | The two rows show "From earlier", copy on their own, count goes to 0; with Keep ticked, the ending is still filled in |
| 12 | Unplug the camera, plug it back | Black stage, red NO CAMERA tag and Camera problem banner; it never switches to another camera; live again on its own within ~10 s |
| 13 | Scan two cases back to back as fast as possible | Both saved, nothing typed into the wrong box |
| 14 | Check the log | One SAVED-LOCAL and one ON-SHARE (or ON-SHARE-RENAMED) line per picture, with sizes |
| 15 | Delete the TEST-* files from the share | |

## Results

| Date | Where | Build | Self-test | By hand | Notes |
|---|---|---|---|---|---|
| 2026-11-25 | Parallels VM (Windows 11, NHV4-DAVE-VM), test camera through Parallels' virtual camera, real `\\nhv-fileserver\Cases` | 98216ab8e10d | 11/11 pass | 1-12, 13 (scans sent as keystrokes), 14-15 | 15 frames/s through Parallels. Found and fixed: switching to another camera when the saved one vanished; the kept ending lost on restart; the last frame left on screen as LIVE with no camera; list clipped at 1080p. Not checked: a real scanner, the beeps (not audible from the test), native USB on the lab PC. |
