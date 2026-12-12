# O-Mega: after the beta

Planned for the final product. Agreed on 2026-12-12.

## Our own emulator build
O-Mega already downloads and manages its own RetroArch and cores (beta70). The next step is to build them ourselves.
- Compile RetroArch and the cores O-Mega uses from their open-source code, at versions we have tested.
  This avoids surprises like YabaSanshiro showing only black with RetroArch 1.22.2.
- Ship that build from our own download, or inside the installer, instead of fetching from libretro.
- Trim it for O-Mega: no RetroArch menus, pop-ups or branding, and only the settings O-Mega uses.
- Keep "Add an emulator…" and "Find RetroArch", so anyone can still use their own emulators.
- Licences: RetroArch is GPLv3, and several cores are GPL or non-commercial only (Snes9x, Genesis Plus GX,
  Beetle cores, FinalBurn Neo). So O-Mega stays free, and we publish the source of everything we build,
  with each licence included.

## A proper Windows installer
- Installs O-Mega, the emulators and the ViGEmBus controller driver in one go (asks for admin once).
- Adds a Start-menu entry and an uninstaller.
- A signed installer, so Windows doesn't warn "Windows protected your PC".
