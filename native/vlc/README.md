# AMPLE VLC plugin (experimental)

A VLC 3.x demux module for `.amplet`, `.ampletx` and `.ampletx.zip`. It does not decode anything: it starts `ample-vlc-host` (see `src/Ample.Playback.HostApp`) and moves float32 stereo frames from it into VLC.

- `src/amplet_protocol.*`: frame codec (`plan/vlc/PROTOCOL.md`).
- `src/amplet_client.*`: the player side over any byte transport.
- `src/amplet_time.*`: frame and time arithmetic.
- `src/host_link.*`: named pipe and host process (Windows).
- `src/amplet_demux.c`: the VLC module.
- `tests/native_test.c`: tests that need no VLC.

Status: alpha. Run in VLC 3.0.24 (x64 and x86) and in one VLC 4.0 nightly on Windows, with `.amplet` songs and without a sound card (`plan/vlc/PLAN.md`).
Packages: a Full package with its samples in the project and a Derived package with WAV stems play. The master in a package, FLAC stems and the packs inside a
package are not used yet (`plan/vlc/TX-INTEGRATION-REVIEW-2026-12-27.md`).

Only local files are opened: the module uses the file path VLC gives it and hands it to the host in an OPEN message. The host program is taken from the folder of the plugin DLL.

## Alpha in AMPLE 0.3

Install it with the MSI feature "VLC plugin (alpha)" (off by default) or, for every user of a VLC, from the Tune-up page "VLC plugin". Settings (mode,
prebuffer, cache, how long the host stays) are on that page. Build the folder with `install/msi/build-vlc.ps1`, check it with `tools/vlc/vlc-check.ps1`.
The protocol is in `plan/vlc/PROTOCOL.md` (level 3), the plan and the decisions in `plan/vlc/PLAN.md`.
