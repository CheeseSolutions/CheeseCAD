# Changelog

All notable changes to this project are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). It is generated from `changes/unreleased/` at each
release (`dotnet cheese changes release`).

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
