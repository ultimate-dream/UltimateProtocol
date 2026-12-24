# Roof and gable geometry

Edit the C# files here and run `task shared:sync` in UltimateOrchestration.
The task copies them into ClassicUO and GUO. Both clients compile the same
placement, clipping, support and material selection code. The Godot build
selects System.Numerics vectors and the GUO game types with `GODOT`.

* `RoofRegistration` groups connected roof tiles by material, chooses the
  horizontal offset from the bearing walls and corrects small pitch errors.
  Offsets use tiles. Lifts use UO Z units.
* `WorldGableFill` supplies placed tiles to the physical `GableFill` solver.
  That solver also runs on the servers. Camera corrections never move the
  physical tiles.
* `WorldModelRoofSupport` clips walls and courses to visible roof undersides
  and supplies any extra faces with their own texture page. Model space uses
  22 units per tile in X and Y and UO height units in Z.
* Each client supplies its map, visibility rules, model lookup, texture
  creation and mesh submission. Invalidate cached support when a nearby
  structure or the visibility cut changes. Query the support after fitting
  the wall so both meshes describe the same draw.

Run the ClassicUO roof and gable unit tests and the GUO offline cases in
`tools/scenarios/client/uohd_world.md`. The shared screenshot fixture
`scripts/shots/roof_gables.json` in UltimateOrchestration covers Trinsic.
