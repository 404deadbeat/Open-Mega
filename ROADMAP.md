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
2. **Playing inside O-Mega** (beta78, a preview, off unless turned on in Settings → Emulators): the picture in
   O-Mega's game screen (CoreScreen, system shape and pixel-perfect), sound through waveOut paced by the sound
   card, controllers read each frame (Xbox pads by position, Remix pads by name), battery saves in RetroArch's
   save files, .zip games, pause / reset / exit from the in-game menu. Not yet: keyboard, patches and cheats,
   rumble, analog sticks, per-game core options. Test runs: OPENMEGA_OFFSCREEN=1 and OPENMEGA_MUTE=1.
3. **Save states, cheats, patches, filters** (beta80): save slots with pictures in RetroArch's states folder under
   RetroArch's names (StateFiles reads RetroArch's compressed RZIP and RASTATE files too); cheats from RetroArch's
   cheat lists (retro_cheat_set); IPS/UPS/BPS patches applied in memory (Patcher; the game file is never changed);
   filters drawn by CoreScreen (Original, Smooth, Crisp, Scanlines, CRT TV, Handheld LCD; HD smoothing and
   Composite need RetroArch); screenshots to RetroArch's screenshots folder. Checked with --core-test
   (OPENMEGA_TEST_CHEATS, OPENMEGA_TEST_PATCH, OPENMEGA_TEST_PEEK, OPENMEGA_TEST_STATE).
   Still to do: analog sticks, rumble, keyboard, rewind, per-game core options.
4. **3D systems** (beta81): OpenGL for cores that draw with the graphics card (GlContext: a hidden window's
   context and a framebuffer; each picture is flipped upright on the card and read back a frame later through
   two pixel buffers). N64 (Mupen64Plus-Next), PS1 (Beetle PSX HW), Saturn (Beetle Saturn), Dreamcast (Flycast),
   GameCube (Dolphin), with analog sticks (stick only for N64, GameCube, Dreamcast, PS2; also the d-pad for
   PS1 and Saturn). New systems are added once to a player list that is already on (player.knownCores).
   Lessons: Dolphin stays in memory after it is unloaded, and a thread ending then hangs in its clean-up, so
   every game runs on one lasting thread (GameThread) and O-Mega ends its own process on exit after a core
   stayed (LibretroCore.CoreStayedLoaded). Flycast sends a frame per picture the game draws (30 a second on
   some screens); pacing by the sound keeps the speed right. N64 at 3x: 128 fps flat out on an RTX 4070, 4x: 64.
   Still to do: PS2 (no game to test), Vulkan.
5. **Playing comforts** (beta82): Remix controllers send their sticks and C buttons to the player (as RetroArch
   games get them); Swap Disc in the game menu for games on several discs (DiscSet finds "(Disc 2)" files in the
   same folder or a folder beside it; the core's disc interface, tray opened while adding a disc); rumble on PC
   controllers (XInputSetState; the Remix's pads can't, no observed command); Fast Forward (3x, sound of every
   third frame) and Rewind (a snapshot every second by the clock, up to 60 or 256 MB; off when a snapshot is over
   40 MB or three in a row take over 12 ms: on for SNES, N64, PS1, Saturn, about 7 s on Dreamcast, off on GameCube).
   Checked with --player-test core game system out.txt, OPENMEGA_TEST_DISC with --core-test, and
   OPENMEGA_PLAYER_STATS=file (frames, pictures, sound buffer, gaps, slow frames every 5 s).
. **Standing on its own** (beta84): O-Mega keeps its own emulator cores (Data\Emulators\Cores) and BIOS folder
   (Data\Emulators\System), copied once from RetroArch's (which stays as it is; later starts copy files O-Mega
   doesn't have yet, never replacing its own). RetroArch started by O-Mega gets system_directory = O-Mega's folder,
   so both share one set of BIOS files and memory cards (Dreamcast VMUs and Dolphin's data live there). Without
   RetroArch, saves and states go to Data\Saves and Data\States (per player). Setup on a new PC downloads only the
   player's cores (about 43 MB; not Dolphin or PCSX2, which need data files) and turns the player on. New in the
   player: Sega CD, TurboGrafx-CD, Neo Geo (FinalBurn Neo), PS2 (LRPS2), untested: no games or BIOS here. A missing
   BIOS is reported before the game starts (GameLauncher.MissingBios). player.knownCores now holds core:system pairs.
   RetroArch is still used for: cheat lists (its cheats folder), HD smoothing and Composite filters, and saves while
. **More systems** (beta85): Atari Lynx (Handy) and 3DO (Opera; needs panafz10.bin, panafz1.bin or goldstar.bin).
   .7z games: the scanner reads what's inside, and the player unpacks them once into Data\Unpacked\<name> (a marker
   file notes the archive's size and date, so a replaced .7z unpacks again). Disc images (.cue, .chd, .iso, .pbp,
   .cdi) take their system from the folder they're in ("PS2", "Sega Saturn", "Gcube Games"…; "Xbox 360" isn't the
   Xbox). Sideways games: a picture taller than wide, or a core's rotation request (SET_ROTATION, turned in
   LibretroCore.Turn), gets a tall screen (DisplayOptions.Viewport turned). Tested: Lynx Gauntlet (tall) and
   Ninja Gaiden, 32X Mortal Kombat II, 2600 Warlords; 3DO and PS2 stop at the missing-BIOS message (no BIOS here).
   Jaguar CD has no libretro core (BigPEmu would run as a separate program, like xemu).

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
8. **Controllers screen** (beta86): a dashboard entry between USB Hardware and Settings. Lists every controller
   plugged in (PC controllers by XInput slot, Remix pads by module port) with its player position (P1–P4), lights
   the row while one of its buttons is held, and keeps per controller: a button layout (Standard, Buttons by letter,
   Left-handed, Inverted camera; ControllerProfiles.Apply, used by O-Mega's player only) and the O-Mega player it
   belongs to. A game is played as the owner of the Player 1 controller (beta87: GameLauncher.ChoosePlayer switches
   the dashboard to them, so their saves are used; logged as "Controllers: …"). "Player 1 is" chooses the order.
   OPENMEGA_TEST_PADS=1 lists two pretend controllers for screenshots.
   beta88: the button layouts were dropped at the user's request (A now picks the owner); each row shows a drawn
   controller in the circle with a small P1–P4 beside it.
9. **On-screen keyboard** (beta88): naming a player opens a keyboard driven by the controller (d-pad, A types,
   B deletes, X space, LB shift, Start done; mouse works; a real keyboard types into it too). A new player opens it
   straight away with an empty name (✕ keeps "Player N"). OnScreenKeyboardViewModel, drawn in ProfilesView.
10. **Controller pictures** (beta89): each controller's circle shows what it is: an Xbox-style pad (a PC controller
   Windows reports as a gamepad: XInputGetCapabilities subtype 1), an N64 or SNES pad (Remix), or the plain picture
   for anything else (wheels, arcade sticks…). All drawn in ControllersView, no picture files or logos.
11. **Controller setup** (beta90): A on a controller opens its page: owner, and what each button does in games
   (ButtonMaps: per controller id and kind, "controllers.map.<id>.<kind>"; any of its own buttons or nothing;
   applied in GamePadsInOrder / RemixPadSource.ForGameByPort, not in menus or RetroArch). Holding a button lights
   its row. Only B goes back on the Controllers, Settings and Controls screens (Left used to as well).
12. **Emulators come with O-Mega** (beta91): all 17 cores plus Dolphin's Sys and PCSX2's GameIndex ship in the
   package (F:\OpenMega\Bundle, out of git, packed to Bundled\ by the csproj, with NOTICE.txt: licences and sources;
   several are non-commercial, so O-Mega stays free). PlayerFiles.FromBundle copies what's missing into Data on
   start and adds player entries for cores it installs (all of them on a fresh install), so nothing is downloaded
   and the setup offer doesn't appear. Tested on two empty data folders: SNES and GameCube play on the first run.
13. **BIOS folder** (beta92): Data\BIOS has a folder per system that uses a BIOS (named after the system, with a note
   listing the files). BiosFiles.Sync, on start, before each game and when Settings opens the folder, copies what
   players drop in to where the emulators look (by name, else by size plus a region word), and copies BIOS files
   O-Mega already had into it. Missing-BIOS messages point at the system's BIOS folder; Settings shows "N of 7 ready".
14. **Own game lists** (1.1.9.5): src/OpenMega.Core/GameLists has a list per system (name, year, game code, CRC; 1.6 MB
   in all, built into the app) made by tools/MakeGameLists.cs from libretro-database. Cartridge names, saved-cart names
   and years no longer need RetroArch. Game codes from an unlisted region find the same game from another region, and
   an N64 cart whose code is unknown is found by its label words.
15. **Better description search** (1.1.9.6): words match without accents ("Pokémon") and with "&" as "and"; when the
   full name finds nothing, the name without a list number or version, then the name before its subtitle, is tried
   (those only count when the article mentions the system or year). Wikipedia's "too many requests" is waited out and
   retried; a failed lookup is tried again when the player stops on the game again. Once, games where nothing was
   found are looked up again; renamed cartridges are too.
16. **Descriptions in the background** (1.1.9.7): 20 s after start, DashboardViewModel.StartDescriptionSweep looks up
   every game without a description, one a second, while Game pictures is on and no game is playing (hacks, "ZZZ_UNK",
   PD, demos, multi-carts and bad dumps are skipped). Offline or rate-limited: waits a minute and moves on. Logged as
   "Descriptions: …" in remix.log. 1.1.9.8: one Wikipedia request per game (search with the articles' openings), 0.3 s
   apart; N64 cart headers are logged ("N64 cart header: …") to learn flash carts.
17. **Flash carts** (1.1.9.9): a SummerCart64 in the N64 module doesn't answer with a game header but with its loader
   (3C0AB000 3C09A400 …, read with the same observed header read). N64Rom.FlashCartName recognises it; the dashboard
   shows "SummerCart64", and Play / Save say its games are on its SD card. Nothing is sent to or written to the cart.
18. **Own names for the USB devices** (1.1.9.10): the Remix shows as "Module Loader", an SN/GB Operator as "Operator
   Loader"; on-screen texts no longer name Polymega or Epilogue. The Module Loader's card has a second panel, "CARTRIDGE
   IN MODULE", under the disc one (Dashboard.CartGameChanged → HardwareCenterViewModel.SetCartGame).
19. **SummerCart64 box art** (1.1.9.11): an original cover (Assets/Boxart/SummerCart64.png, drawn by
   tools/art/SummerCart64.ps1; no Nintendo marks) shown behind the dashboard hero when one is in the slot. 1.1.9.12: redrawn
   as an N64-era box (black left band, blocky 3D SC logo with 64 box, the purple cart in the art).
20. **No company names on screen** (1.1.9.13): the Settings, Add Games, Controllers, Controls, USB Hardware, Library and
   cartridge texts say "Module Loader", "cart module" and "the drive" instead of the maker's product names. Code names
   (RemixLink, RemixExtension) and the check for the maker's own app (by process name) are unchanged.

## Waiting on hardware

- **Controller Pak backups** (not built: no Pak to test with). The Remix reads a Controller Pak with 17 40..43 + 2 address
  bytes (port 1..4) → 19 21 + 32 bytes + CRC + status; 17 50..53 writes (never use without the user's OK). Still to learn
  with a real Pak: whether the Remix adds the 5-bit address CRC itself, and how pak presence shows in 17 08..0B. Then a
  "Back up Controller Pak" button per port on the Module Loader card, saving a 32 KB .mpk (read only). Probe tool:
  tools/remix/ProbeRemix.cs; findings in F:\OpenMega\Backups\probe.
- **N64 cart saves through the Remix: not possible.** Battery saves read with 192 garbled bytes in 32 KB; EEPROM saves
  aren't reachable; there is no write command (full command scan, 2026-12-13). Use an OSCR or Epilogue's N64 Operator.
