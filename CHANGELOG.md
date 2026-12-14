# Changelog

All notable changes to this project are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). It is generated from `changes/unreleased/` at each
release (`dotnet cheese changes release`).

## [0.6.0] - 2026-12-14

### Changed
- Timeline: the roll-back marker and dragged features snap between features while dragging, showing where they will land

### Fixed
- Browser: renaming fits the row, double-clicking a sketch's name renames it (its icon edits it); redundant constraints are named and drawn in orange in the sketch

## [0.5.0] - 2026-12-14

### Added
- Parameters can be renamed (double-click the name; every expression that uses it follows) and deleted when nothing uses them.

### Changed
- Browser: an eye icon shows and hides bodies and sketches (hidden ones are dimmed), and a sketch's degrees of freedom are shown faint and italic, apart from its name.

### Fixed
- Extrude and revolve offer the profiles of a sketch another feature already uses, when it's shown: one sketch can feed several features again.
- Ribbon: the INSPECT tab no longer draws over SOLID (and takes its clicks) after start-up.
- Sketches solve the same way every time: an under-constrained sketch could come out slightly different depending on what was solved before it, changing the model between rebuilds.

## [0.4.0] - 2026-12-14

### Added
- The AppImage can add CheeseCAD to your applications menu: Help ▸ Add to applications menu.

  The AppImage has no installer, so until now it only started from a file manager. The first start says where to find the option, once; the entry uses the CheeseCAD icon and groups the windows under it.

- Sketch drawing snaps to the X and Y axes and to where two curves or a curve and an axis cross, and constrains the point onto both.

### Fixed
- Changing an offset's distance in a sketch moves only the offset copy; before, the solver could reshape the original curves and flip the copy to the other side.
- The Flatpak now shows when a new version is out: it can reach GitHub to check.
- The ribbon keeps its height when switching tabs and when entering or leaving a sketch, so the viewport no longer jumps.

## [0.3.0] - 2026-12-11

### Added
- Installs from the .deb, .rpm or .tar.gz package now tell you when a new version is out; your package manager (or a new download) does the update.

### Changed
- The app icon is larger: it now fills its square like the other CheeseSolutions apps' icons, instead of looking smaller next to them.

### Fixed
- The .deb package installs on Ubuntu 26.04 and 25.10 (it asked for an older ICU library than they ship).

## [0.2.0] - 2026-12-10

### Added
- **Light and High contrast themes**, chosen under Settings → Theme, which previews while you choose. The default, **System**, follows your desktop's light or dark setting and its high-contrast mode. The colours follow the shared CheeseSolutions palette: selected items are yellow, hovered ones a lighter yellow, and the X / Y / Z axes are red, green and blue everywhere, sketches and the measuring tool included.
- **Nightly builds** in Settings: an installed copy can switch to the daily pre-releases, or back to regular releases (from the next start).
- The update bar sits above the status bar and looks as in the other CheeseSolutions apps: **When I quit**, **Restart now** and **Skip** (a skipped version is not offered at start again). From the next update on, CheeseCAD shows **What's new** with the release notes afterwards. **Restart now** first asks to save unsaved changes; Cancel keeps working and the update installs when you quit.

  Settings → Updates also has **Check now**, next to Check for updates at start and Nightly builds.

- CheeseCAD reopens where you left it: the window keeps its size, position and maximized state between starts.

### Changed
- Settings and crash-recovery files moved to the CheeseHub folders (`~/.config/CheeseHub/CheeseCAD` and `~/.local/share/CheeseHub/CheeseCAD` on Linux, `%APPDATA%\CheeseHub\CheeseCAD` and `%LOCALAPPDATA%\CheeseHub\CheeseCAD` on Windows); the first start moves them there. CheeseCAD now keeps a log of each day next to the recovery files.
- New title bar and icons, shared with the other CheeseSolutions apps: the title bar shows the CheeseCAD icon and its own minimize, maximize and close buttons (on macOS the system's window buttons stay at the top left), and the file, edit, settings, measure, delete and finish icons come from the Lucide set. The CAD tool and constraint icons are unchanged.

## [0.1.0] - 2026-12-08

### Added
- CheeseCAD has its own icon, a cheese hexagon with a cube cut out, in the window, the title bar, the taskbar and the Linux desktop menu.
- CheeseCAD updates itself: the AppImage and the Windows and macOS installs look for a new release at start, download it, and offer to restart into it or to install it when you quit. Help ▸ Check for updates looks right away, and Settings can turn the check at start off.
- Downloads for Linux, Windows and macOS on the releases page: an AppImage, `.deb`, `.rpm` and a tar.gz for Linux, an installer and a portable zip for Windows, and a `.pkg`, `.dmg` and portable zip for macOS, each for x64 and ARM. Every day that `main` changed, a nightly build is published as a pre-release.

  The AppImage and the installed apps also run the command line: `CheeseCAD.AppImage export part.cheesecad -o
  part.step`. The `.deb` and `.rpm` install it as `cheesecad`, and register `.cheesecad` files.

### Changed
- CheeseCAD now runs on .NET 11 (previously .NET 10). Design scripts (`dotnet run script.cs`) need the .NET 11 SDK. On Windows, `CheeseCAD.App.exe` now shows the CheeseCAD icon in Explorer.
- CheeseCAD is now licensed under the GNU General Public License v3.0 or later (previously LGPL-2.1-or-later).

  Every build now includes CheeseCAD's licence and a list of the bundled third-party components with their licences
  (`THIRD-PARTY-NOTICES.md`).
