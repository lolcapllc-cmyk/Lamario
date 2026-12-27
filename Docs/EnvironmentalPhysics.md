# Environmental physics

The project starts its physics runtime automatically. It raises the global solver quality, simulates logs and loose rocks as real rigidbodies near the active camera or a registered contact source, gives trees and stumps physical collision, bends GPU-instanced grass, ferns, flowers and litter, and applies buoyancy and river-current drag to movable props. Water impacts send expanding ripples through `Lamario/StreamWater`.

## Connecting a character

Add `PhysicsContactSource` to the character root alongside its `CharacterController` or primary collider. The component estimates footfalls from travel distance, forwards controller impacts into loose props, reports water entry/exit through `WaterStateChanged`, and supplies submersion and current values. Character movement and animation remain in the character controller.

For animation-timed footsteps, turn off `Approximate Footsteps From Movement` and call `SubmitFootstep(position, direction, intensity)` from the character's existing footstep event. Other moving objects can call `PhysicsInteractionField.ReportContact` or `ReportWaterImpact` directly.

`Tools > Physics > Prepare Environmental Prefabs` reapplies collision and response components to the forest prop prefabs. The vegetation pack builder and meadow prop builder also configure new prefabs as they are generated.

## Real-world values (2026-12-22)

Gravity is 9.81 m/s2. Mass comes from size and density (wood 680, stone 2550 kg/m3), and buoyancy is the density of water divided by that, so logs float about 68% submerged and stones sink. Things heavier than 140 kg cannot be pushed by walking. Run `LamarioPhysicsCheck.Run` in batch mode to measure all of it; the result is in `Logs/PhysicsReport.txt`.
