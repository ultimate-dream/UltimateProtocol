# UltimateProtocol

Shared code, schemas and data used by ClassicUO, Godot Ultima Online, ServUO and ModernUO.

`shared/` contains the movement, physics, shapes, enclosures and prop contracts. See `PROTOCOL.md` for the wire protocol and `SHAPES.md` for shape data.

Run `dotnet test tests/MovementPolicy/MovementPolicy.Tests.csproj` to verify
both movement policies across the full range of step and heading bytes.

The repositories are sibling checkouts. From `../UltimateOrchestration`, use `task shared:sync` to copy shared sources into their consumers and `task shared:check` to check those copies. Generator, adapter and validation tools live in `../UltimateOrchestration/scripts/`.

Generated enclosure archives under `shared/enclosures/data/` remain local and ignored. This repository was initialized during the workspace split; no initial commit or remote has been created.
