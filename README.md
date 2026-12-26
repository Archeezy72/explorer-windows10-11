# explorer-windows10-11

 ExplorerPanel

A docked folder tree for Windows 10 and 11. It works like the left side of File Explorer, without the right side.

ExplorerPanel sits at the left or right edge of your screen and reserves its own space, just like the taskbar, so maximized windows do not cover it. Folders open in ordinary File Explorer windows.

## Features

- **Folder tree** of your personal folders and drives, on any monitor, with adjustable width and height
- **Favorites** pinned above the tree
- **Drag a folder to the desktop** to open it in a File Explorer window right there
- **Move or copy by dragging:** hold Shift to move, Ctrl to copy
- **Folder search** across personal folders and drives
- **Remembers** its position, size, favorites and expanded folders
- **Keeps desktop icons in place:** only icons under the panel move, and they return when it closes
- **Matches Windows:** light or dark theme, English or Russian interface

## Installation

Requires 64-bit Windows 10 or 11. You do not need to install .NET.

1. Download `ExplorerPanel.exe` from the [latest release](../../releases/latest).
2. Put it in a permanent folder, for example `C:\Programs\ExplorerPanel`.
3. Run it. The panel appears on the right edge of the main screen.
4. Optional: open the **⋯** menu and turn on **Start with Windows**.

> The file is not digitally signed, so Windows SmartScreen may show a warning. Choose **More info**, then **Run anyway**.

## Usage

| Action | Result |
|---|---|
| Double-click a folder or file | Opens it |
| Drag a folder to the desktop | Opens it where you dropped it |
| Drag a folder to Favorites | Pins it |
| Drag an item onto a folder with Shift | Moves it |
| Drag an item onto a folder with Ctrl | Copies it |
| Drag the panel header | Docks the panel to another edge or screen |
| Drag the inner or bottom edge | Changes the width or height |
| Click the icon near the clock | Hides or shows the panel |

Drives and personal Windows folders, such as Documents, can only be copied, so they cannot be moved by accident.

## Build from source

Requires the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

1. Download or clone this repository and open a terminal in its folder.
2. Run:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
```

The finished program is `dist\ExplorerPanel.exe`.

## Uninstall

1. In the **⋯** menu, turn off **Start with Windows**, then choose **Exit**.
2. Delete `ExplorerPanel.exe`.
3. Optional: delete the settings folder `%LOCALAPPDATA%\ExplorerPanel`.
