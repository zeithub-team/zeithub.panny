# zeithub.panny

A dock for Windows 10/11 in the spirit of RocketDock. C#, WPF, .NET 8.

![Styles in the settings](docs/styles.png)

## Download

Take `zeithub.panny-setup-*.exe` from the [latest release](https://github.com/zeithub-team/zeithub.panny/releases/latest) (installs for the current user and can fill the dock with your desktop shortcuts and programs), or `zeithub.panny.exe` to run it without installing. No .NET needed, 64-bit Windows. The files are not signed, so SmartScreen may warn on the first start. The interface is in English and Russian.

## What it does

- Click starts a program, switches to its window or minimizes it. Middle click or Shift+click opens a new window.
- Drag items to reorder, drag them out to remove. Drop programs, files, folders and links on the dock to add them.
- Files dropped on a program's icon open in it; dropped on the bin, they go to the bin.
- Several docks at once, each with its own items, edge, style and hiding; items can be dragged between them.
- Hides under windows (default), always, or never; can also live on the desktop below the windows, or take its own strip of the screen like the taskbar. Optional hotkey. Leaves full-screen games alone.
- Folders open as tiles, a fan, a list or an accordion inside the dock.
- 29 styles, each dark and light, following the Windows theme; RocketDock skins (`background.ini`, zip or folder).
- A Desktop menu: everything from the desktop in sections with search, and the desktop icons themselves can be hidden. No file is moved.
- Right click on a folder or a file shows the real Windows menu; "This PC", Control Panel, Settings, Network and others can be added in one click.
- All installed programs by category (games, internet, development…), kept up to date; a program can be moved to another category or pinned with a right click, or dragged into the dock.
- Things inside a folder window can be arranged by dragging.
- Open programs stand out on a lit plate, the active one brighter; or all of them in one folder with a counter, or in a dock of their own.
- Optional buttons: sound (volume, output device, volume of each program, microphone; the wheel over the icon changes the volume), programs running in the background, and power (lock, sleep, sign out, restart, shut down, with a question first).
- Uniform icon tiles, and icon packs: a folder or zip of PNG/ICO named after programs.

## Settings and building

Settings and shortcuts live in `%APPDATA%\zeithub.panny` (`config.json` is the first dock, `dock-N.json` the others). `--config DIR` uses another folder, `--organize` adds This PC, Control Panel and the program folders, `--show` brings hidden docks back, `--quit` closes a running dock.

    dotnet build                                       # debug build
    powershell -ExecutionPolicy Bypass -File publish.ps1   # dist\zeithub.panny.exe and the setup

Debug builds: `--render DIR` draws styles and settings into pictures without opening a window;
`--folders DIR FOLDER` shows the folder windows (run it on a separate desktop);
`PANNY_CURSOR=FILE` reads the cursor from a file holding `x,y`.
