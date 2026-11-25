# Changelog

All notable changes to Accession Capture. Format follows
[Keep a Changelog](https://keepachangelog.com); versions follow
[Semantic Versioning](https://semver.org). Each version is a git tag (`vX.Y.Z`).

## [Unreleased]

## [1.0.0] — not yet released (waiting for the station test)

### Added
- **Accession Capture as a Windows app** (#1), replacing the browser prototype. One .exe, no
  installer. Scan the case number (the picture is taken on that scan), scan the ending, and the
  picture saves as `<case><ending>.jpg`. F2 takes the picture early, Esc clears.
- **Saves to the share without losing a picture.** Each picture is saved on this PC first, then
  copied to `\\nhv-fileserver\Cases` in the background, checked on the share, and only then removed
  from this PC. If the share is down, pictures wait and copy on their own; the top bar shows how
  many are waiting.
- **Never overwrites.** A name already on the share is saved as `_2` with a loud warning.
- Big green SAVED / red NOT SAVED banner with distinct beeps, a list of pictures saved this
  session, and a log of every save on this PC.
- Remembers the camera, the save folder and "keep this ending". Light, Dark or System appearance.
- `--selftest` checks the camera and the share from the command line.
