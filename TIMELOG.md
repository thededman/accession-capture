# Time log

One line per working day. Hours are measured from Claude session timestamps where they
can be (`python3 ~/.claude/scripts/claude-hours.py Accession-Camera`), plus time
outside sessions (testing at the station, meetings).

| Date | Hours | What was done |
|---|---|---|
| 2026-11-25 | 0.8 | The project, the GitHub repo and issue #1; the stack (C# / .NET 10 WPF, approved as an exception); the spool and verified background upload; the Windows app; `--selftest`; the single .exe. Tested on the Parallels Windows 11 VM against the test camera and the real share: self-test 11/11, the scan flow by hand. Fixed four problems the test found (camera switch on unplug, kept ending lost on restart, stale frame shown as LIVE, list clipped). 30 tests. #3: one button takes the picture and saves, the ending set in Settings; tested in the VM. NinjaOne self-test script written for the lab PC (not run yet: needs a library script). |
| 2026-11-26 | 0.7 | #7: the camera reads the folder's QR code and fills the case number (ZXing.Net, QR only), blocks saving when the box and folder disagree, ignores two codes in view and the folder just saved; 21 new tests (51); self-test QR timing step; printable test codes; guide, card and station test updated. Not yet tested with the real camera (VM suspended, camera unplugged). |
| 2026-11-27 | 1.2 | #7 tested in the VM with the MacBook camera (fill, mismatch, two codes, no refill; fixed the two-codes case). #9 planned and built: MATERIALS/DOCS buttons, case stays for both, next label replaces, two labels block, touch-first, endings in Settings, QR size in the self-test, real-size test label; 61 tests; checked in the VM by typed number and buttons. Label reading on the document camera not yet tested. |
| 2026-11-28 | 0.5 | T1-T5 run on the document camera (all pass; a real label's QR about 67 px); #9 and #7 merged, v1.1.0 and v1.2.0 tagged, v1.2.0 released with the exe. How the app is built on a Mac; Visual Studio set up in the VM to open the solution. |
| 2026-11-29 | 0.3 | Visual Studio in the VM: the XAML designer's zoom, AccessionCapture set as the startup project, Hot Reload. |
| 2026-12-01 | 0.6 | #11: the camera 20 in above the table reads the labels poorly, so the scan gun comes first: camera QR reading off by default, a desk scanner re-reading the same label keeps the SAVED banner; guide, card, README and station test lead with the scanner; tested in the VM. |
| 2026-12-15 | 0.5 | App missing in the VM: it was there but had no shortcut; v1.2.1 put back with a Start menu shortcut. #13: specimens only, one MATERIALS button (old two-button settings move over by themselves); guide, card, README, station test. #14 opened for the Zebra desk scanner (beep on save), waiting on the model. |
