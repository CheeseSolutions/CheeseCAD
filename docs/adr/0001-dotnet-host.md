# ADR-0001: .NET 10 and C# as the host

Status: accepted (2026-12-03)

## Decision
CheeseCAD is written in C# on .NET 10 (LTS). Native libraries are reached through
source-generated P/Invoke (`[LibraryImport]`), which stays compatible with NativeAOT.

## Why
- The scripting story is the main differentiator: with the host in C#, the public
  API *is* the scripting API, typed, with IDE and Roslyn autocomplete.
- Mature cross-platform UI (Avalonia), good performance, good tooling on Linux.
