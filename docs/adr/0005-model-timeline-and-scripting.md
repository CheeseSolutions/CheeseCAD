# ADR-0005: Feature timeline as the model, C# API on top

Status: accepted (2026-12-03)

## Decision
The source of truth is a Fusion-style feature timeline per component. The public
`CheeseCAD.Api` builds and edits that same timeline. Scripts can:

- run from any IDE as a normal C# project referencing `CheeseCAD.Api` (full
  autocomplete, debugging), or headless via `CheeseCAD.Cli`;
- run inside the app, with an editor backed by Roslyn (completion, diagnostics);
- live inside the timeline as a *script feature* whose parameters appear in the UI.

## Why
Combines the approachability of a GUI timeline with the power of typed code-CAD.
Every UI action is a command on the model, so anything the UI does, a script can do.
