# Accession Capture: guide for accessioning techs

Accession Capture takes a picture of the slides under the document camera and saves it to the
case folder share, named after the case number. Lay the samples or folder under the camera with the
label showing: the camera reads the case number. Then tap **MATERIALS** or **DOCS**: the picture is
taken and saved in one touch. Upload in CaseVu as before.

A one-page version to keep at the station is in [station-card.html](station-card.html) (open it
and print).

## Start of the shift

Open **Accession Capture** from the taskbar (or `C:\Tools\AccessionCapture\AccessionCapture.exe`).
Before the first case, check three things on the screen:

![The main screen, ready for a case](images/1-ready.jpg)

| Where | Should show |
|---|---|
| Top left of the picture | A green **LIVE** tag, and the slides moving if you move them |
| Top right | **Share connected** with a check mark, and **0 waiting** |
| Bottom left of the picture | The camera's name and size (for example `USB Camera · 3264 x 2448`) |

If any of these is wrong, see [When something is wrong](#when-something-is-wrong).

## Each case

1. **Lay the samples (or the folder) under the camera with a label facing up.** The case number
   fills in by itself within a second, and a **QR** tag with the number appears at the top right of
   the picture. Or **scan the label** with the handheld scanner, as before. Under the box, **Saves
   as** shows both file names (for example `S26-1234_MATERIALS.jpg` and `S26-1234_DOCS.jpg`). No
   picture is taken yet.

   ![The case number is in, ready to tap](images/2-case-scanned.jpg)

2. **Check the picture on the screen,** then **tap MATERIALS** (or press **F2**). The picture is
   taken at that moment and saved as `<case>_MATERIALS.jpg`.
3. **For the paperwork,** put it under the camera and **tap DOCS** (or **F3**). The case number is
   still there: no scanning again.
4. **Look for the green SAVED banner** and listen for one short high beep after each tap.

   ![Both saved for one case](images/3-saved.jpg)

5. **Next case:** put its samples or folder (with its label) under the camera. Its number
   **replaces** the old one by itself. Then upload the pictures in CaseVu as before.

That is all: label under the camera, tap, tap, check for green.

- **Scanned the wrong case number?** Scan the right one: it replaces the first. Or press **Esc** to
  clear it.
- **Two different labels in view** (two cases on the desk): nothing fills, the tag says to move one
  away, and the buttons refuse to save until only one case is in view. This stops one case's
  samples being saved under another's number.
- **A number scanned or typed by hand** is never changed by the camera. If a different label is in
  view, the red **CASE NUMBERS DON'T MATCH** banner appears and nothing saves until they agree.
- The camera only reads **QR codes**. Slide labels with small square (DataMatrix) or striped codes
  are ignored.
- You can also place the slides first and scan second: the picture is only taken when you press the
  button.
- The list **Saved this session** shows each file. **On share** with a check mark means it is
  safely in the case folder.

## What the colours and sounds mean

| You see | You hear | It means | What to do |
|---|---|---|---|
| Green **SAVED** | One short high beep | Saved | Next case |
| Amber **SAVED · same name again** | Three rising beeps | This case number was already saved this session. The new picture is kept as `_2` (nothing is overwritten) | Check whether you scanned the same case twice. If it was a mistake, tell your supervisor |
| Amber **ALREADY ON THE SHARE** | Three rising beeps | A file with this name was already in the case folder, so this one was saved as `_2`, `_3`... | Same as above |
| Amber **Scan the case number first** | Three rising beeps | You pressed the button with no case number | Scan the case number, then press again |
| Red **CASE NUMBERS DON'T MATCH** | A long low buzz | The number in the box is not the number on the folder under the camera | Check which is right. Fix the box (scan again) or the folder, or press **Esc**. Nothing saves until they match |
| Amber **MORE THAN ONE LABEL IN VIEW** | (buzz if you tap) | Two different cases' labels are under the camera | Move the other case's things away. Nothing saves until one label is in view |
| Red **NOT SAVED** | A long low buzz | The picture was **not** saved | Read the message, then tap the button again. If it keeps happening, call IT |
| Red **NO CAMERA** / **Camera problem** | (buzz if you press the button) | The camera is unplugged or not answering | See below |

## When something is wrong

**NO CAMERA, or the picture is black.** Check the camera's USB cable at both ends. When the camera
is back, the picture returns on its own within a few seconds. Do not open the camera maker's own
program (for example the Visualizer app) at the same time: only one program can use the camera.
The app never switches to a different camera by itself.

![No camera](images/5-no-camera.jpg)

**Share not reachable, and the waiting number goes up (amber).** The network or the file server is
down. **Keep working:** every picture is saved on this PC first, so nothing is lost, and the green
SAVED still means saved. The waiting pictures copy to the case folder by themselves when the share is
back, and the number drops to 0. If it stays amber for more than about 15 minutes, call IT.

**Closing the app while pictures are waiting.** The app asks first. Choose **No** and wait for
**0 waiting** if you can. If the share is down at the end of the shift, choosing **Yes** is safe:
the pictures stay on this PC and copy the next time Accession Capture is opened **by the same
Windows user on this PC**.

**"Accession Capture is already open".** It is already running: look for it on the taskbar.

## Leave to a supervisor or IT

**Settings** (top right) holds the station's set-up. Techs should not need to change it.

![Settings](images/6-settings.jpg)

| Setting | What it is |
|---|---|
| Camera | Which camera to use: the document camera |
| Save to (the share) | The case folder, `\\nhv-fileserver\Cases`. **Test** checks this PC can write there |
| Fill the case number from the folder's QR code | On: the camera reads the folder's QR code. Off: scan by hand only |
| Endings | One button each, in order (F2, F3, ...): `_MATERIALS` and `_DOCS`. Up to four. Left empty, those two come back |
| Appearance | System, Light or Dark |
| Open the log folder | Every save is logged (time, file name, size, result), for checking what happened |

Saved pictures are never deleted or renamed by the app. To remove or rename a wrong picture in the
case folder, ask a supervisor.

## Patient information

The pictures and case numbers are patient information. The app sends them only to the case folder
share; nothing goes to the internet. Do not copy pictures to other places, email them, or put them
in tickets. When reporting a problem, describe it by time ("the case scanned at 10:42"), not by case
number.
