# O-Mega: after the beta

Planned for the final product. Agreed on 2026-12-12.

## O-Mega's own player (chosen 2026-12-12)
O-Mega runs the emulator cores (libretro DLLs) itself, inside its own window, instead of starting RetroArch.
RetroArch stays available per system the whole way through, so nothing that works now breaks.

1. **Core host** (done, not yet used by the app): `src/OpenMega.Libretro`. Loads a core, runs frames,
   turns its picture into BGRA, collects its sound, feeds it controller buttons, save states, battery saves,
   core options (plain list and version 1). Checked with `OpenMega.exe --core-test core.dll game frames out.png`
   (no window; `OPENMEGA_CORE_TRACE=1` logs every request): Mesen and FCEUmm (NES), Snes9x (SNES),
   Genesis Plus GX and PicoDrive (Genesis), Gambatte (GBC) and mGBA.
   Lesson: call retro_init straight after retro_set_environment, before the other callbacks (Mesen crashes otherwise).
2. **Playing inside O-Mega**: the picture drawn in O-Mega's game screen, sound (WASAPI), the controllers
   O-Mega already reads, frame pacing from the sound clock, battery saves to the same save folders,
   .zip games, a per-system "O-Mega player" choice next to RetroArch.
3. **Pause menu and save states** through the player: the in-game menu, save slots with pictures, cheats,
   display options (filters, stretch), rewind maybe.
4. **3D systems**: hardware rendering (SET_HW_RENDER with OpenGL, later Vulkan) for N64, PS1 (Beetle HW),
   Saturn, Dreamcast and GameCube; disc images (.cue, .gdi, .chd) and the disc-swap interface.

## Our own emulator build
O-Mega already downloads and manages its own RetroArch and cores (beta70). Building them ourselves is still
worth doing, now mainly for the cores O-Mega's player loads.
- Compile the cores O-Mega uses from their open-source code, at versions we have tested.
  This avoids surprises like YabaSanshiro showing only black with RetroArch 1.22.2.
- Ship that build from our own download, or inside the installer, instead of fetching from libretro.
- Keep "Add an emulator…" and "Find RetroArch", so anyone can still use their own emulators.
- Licences: RetroArch is GPLv3, and several cores are GPL or non-commercial only (Snes9x, Genesis Plus GX,
  Beetle cores, FinalBurn Neo). So O-Mega stays free, and we publish the source of everything we build,
  with each licence included.

## A proper Windows installer
- Installs O-Mega, the emulators and the ViGEmBus controller driver in one go (asks for admin once).
- Adds a Start-menu entry and an uninstaller.
- A signed installer, so Windows doesn't warn "Windows protected your PC".
