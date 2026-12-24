# Client room peeling

These are the shared sources for ClassicUO and GUO. Edit them here and run
`task shared:sync` in the workspace. `task shared:check` compares the copies.
The client policy lives outside `shared/enclosures` so a visibility-only
change does not change the geometry fingerprint or require a server rebake.

- `EnclosureManager` verifies the installed map archive and handles server
  replacements. `LocalEnclosureGeometry` reads the client's live tile chains.
  `GeometryColumnCache` reuses columns while nearby structure stamps match.
- `BuildingGraph` groups connected rooms and stacked floors within a table.
  `RoomPeeling.Update` builds a complete storey snapshot incrementally. Call
  it after updating enclosure data. Never expose the pending dictionaries.
- `ShouldPeel` covers both column caps and individual roof and wall exceptions.
  Use the same decision for drawing, picking, lights and attached geometry.
  Include `Revision` in caches that can outlive a change of floor.
- `UseLocalCut` selects the local policy or the classic height cut.
  `RoofCutaway` limits perspective cuts to the building or cellar and its
  attached walls. Check land separately with `HidesLand`.

GUO supplies embedded assets through `EnclosureAssets`. The opt-in control
requires the UOHD launch gate. Missing or incompatible archives keep GUO
on its normal height cut. No server or wire format changes are required.

Run the ClassicUO occlusion unit tests, `task enclosures:test` and the GUO
room scenarios in `tools/scenarios/client/uohd_world.md`. The scenario
checks accept the per-column `roof_probes` from ClassicUO's shot runner.
