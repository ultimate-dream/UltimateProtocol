# UltimateProtocol

Shared code, schemas and data used by ClassicUO, Godot Ultima Online, ServUO and ModernUO.

`shared/` contains the movement, physics, worldmodels, shapes, enclosures and prop contracts. See `PROTOCOL.md` for the wire protocol and `SHAPES.md` for shape data.

Run `dotnet test tests/MovementPolicy/MovementPolicy.Tests.csproj` to verify
both movement policies across the full range of step and heading bytes, and
`dotnet test tests/WorldPhysics/WorldPhysics.Tests.csproj` to verify shared 3D
world/prop model loading, subtile collision, and projectile/rigid-body sweeps.

The repositories are sibling checkouts. From `../UltimateOrchestration`, use `task shared:sync` to copy shared sources into their consumers and `task shared:check` to check those copies. Generator, adapter and validation tools live in `../UltimateOrchestration/scripts/`.

The standard enclosure archives and bake metadata for maps 0–5 are tracked under `shared/enclosures/data/`. New map directories remain ignored. Server sync applies any configured map repair overlay before installing the archives.
