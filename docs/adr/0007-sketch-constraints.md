# ADR 0007: How sketches are constrained and solved

Date: 2026-12-03 · Status: accepted

## Context

M2 adds Fusion-style constraints and dimensions to sketches. M1 sketches were placed
entirely by expressions, and scripts written against M1 must keep working.

## Decision

- **Entities keep expression positions; constraints are optional.** Without constraints
  the expressions fix the geometry (M1 behaviour, no solver call). With constraints the
  expressions are the solver's *starting position*: what the constraints don't determine
  stays where the expressions put it. So expression-driven and constraint-driven
  sketching mix freely, and the parametric loop works either way.
- **Dimensions are expressions** (`Value = "pcb_w + 2 * wall"`) and take part in the
  regeneration cache key like every other feature expression.
- **References are strings**, readable in the JSON: points `e3.start`, `e3.end`,
  `e3.center`, `e7` (sketch point), `origin`; curves `e3`, `x-axis`, `y-axis`.
- **Coincident/concentric merge points** before the system is built (union-find), so a
  rectangle has 4 solver points, not 8. Fewer equations, better conditioning; the
  origin stays the representative of its group so it remains fixed.
- **Tangency between curves that share an end point uses PlaneGCS's angle-via-point**
  (as FreeCAD does) instead of plain line–circle tangency, which only touches the
  circle and converges poorly (quadratic) when the end point is also on it.
- **Unsigned dimensions** (horizontal/vertical distance, angle) keep the side the
  geometry is on when solving starts, like a drawn dimension in Fusion.
- **Failures:** conflicting constraints fail the sketch feature, naming the constraint
  ids; redundant ones are a feature *warning* (new `FeatureState.Warning`); a sketch
  that is only under-constrained is fine and reports its degrees of freedom.
- **Shape helpers add the constraints a sketch tool would** (connected corners,
  horizontal/vertical sides, tangent and equal arcs), so later constraints can move
  them without tearing them apart.
- **Dragging** is a solve with some points' start positions replaced; PlaneGCS settles
  near them. `SketchFeature.ApplySolution` stores the result as plain numbers.

## PlaneGCS quirk

`System::solve` checks redundant constraints against the parameter values from before
the solve, so a satisfiable redundant constraint reports `Converged` when the sketch
starts far from its solution. `cc_gcs_solve` then solves once more from the solved
state, which reports the true status (test:
`Satisfiable_redundant_constraint_still_succeeds_from_a_sloppy_start`).

## Consequences

Per-entity constraint status (for colouring under/fully constrained geometry in M4)
isn't exposed yet; PlaneGCS can provide it through dependent-parameter queries.
Driven (reference) dimensions are not supported yet.
