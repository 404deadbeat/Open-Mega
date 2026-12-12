O-Mega 0.1.0 beta — tester notes
================================

O-Mega is a free, offline game launcher for your own retro games, made for the TV and a
controller. It also works with the Polymega Remix and Epilogue's GB and SN Operators.
Thank you for testing it!

This is a beta: expect rough edges, and please report anything odd (see "Reporting a problem").


WHAT YOU NEED
- Windows 10 or 11, 64-bit.
- An internet connection the first time, so O-Mega can download RetroArch (see below).
- Your own games and, for systems that need them, your own BIOS files. O-Mega doesn't
  include or download any games or BIOS files.


GETTING STARTED
1. Unzip this folder anywhere (for example Documents\O-Mega) and run OpenMega.exe.
   Nothing is installed; delete the folder to remove the app.
2. If RetroArch isn't on your PC, O-Mega asks "Set up the emulators?". Choose "Download and set up": it downloads
   RetroArch and an emulator core for each system (about 235 MB, from libretro, RetroArch's
   official site) into its own folder. It takes a few minutes; B stops it.
   Already have RetroArch? Choose "Use my own RetroArch" → "Find RetroArch" instead.
   Later: Settings → Emulators → "Download RetroArch".
3. Add Games → pick the folders your games are in.
4. The beta starts with a few sample titles. Settings → "Remove demo games" clears them.
5. Systems that need a BIOS: press Y on a system tile → "BIOS files" shows what's
   missing and where it goes.


CONTROLS
Xbox-style controller: A select · B back · Y options · X favorite · LB / RB sections.
In a game: Right + Start opens O-Mega's game menu (save states, display, reset, exit).
Keyboard: arrow keys, Enter and Esc always work; more keys in Settings → Controller & keyboard.


POLYMEGA REMIX (optional)
- Close the Polymega app first: only one program can use the Remix at a time.
- Settings → "Module loader" must be On.
- Cartridges: put a cartridge in an Element Module (EM02 SNES or EM05 N64) and press A
  to play it. O-Mega only reads cartridges, never writes to them.
- Controller ports: SNES and N64 controllers in the module work in menus and in games.
  The Polymega button on Polymega's SNES controller opens O-Mega's game menu.
- Discs: PlayStation, Saturn and other discs in the Remix drive show up on the dashboard.
- Controller driver: the first time a module with controller ports is found, O-Mega
  offers to install ViGEmBus, a free, open-source driver that lets Remix controllers
  reach games as Xbox controllers (no lag; your PC controller takes over when they're
  unplugged). Windows asks for permission once. Without it, the built-in way is used.
  It's in the ThirdParty\ViGEmBus folder, with its own license.


EPILOGUE GB / SN OPERATOR (optional)
Plug one in with a cartridge: O-Mega shows the cartridge and plays it with A.
Close Epilogue's Playback app first. O-Mega only reads cartridges, never writes to them.


WHERE YOUR STUFF IS
Library, settings, profiles, saves and the downloaded RetroArch: %LOCALAPPDATA%\OpenMega
(paste that into File Explorer's address bar). Settings → "Data folder" opens it too.
Deleting that folder resets O-Mega.


REPORTING A PROBLEM
Please say what you did, what you expected and what happened, plus the version shown at
the bottom right of the dashboard. If it's about the Remix or an Operator, also send:
  %LOCALAPPDATA%\OpenMega\Logs\remix.log
(it only lists hardware messages and button presses; no personal information).


GOOD TO KNOW
- O-Mega is not made by, or affiliated with, Polymega, Playmaji, Epilogue, RetroArch or
  any console maker. Names are used only to say what it works with.
- It works offline. The only time it goes online is to fetch game pictures and details,
  which you can turn off in Settings → "Game pictures".
