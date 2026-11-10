# UltimateProtocol

Shared code, schemas and data used by ClassicUO, ServUO and ModernUO.

`shared/` contains the movement, physics, shapes, enclosures and prop contracts. See `PROTOCOL.md` for the wire protocol and `SHAPES.md` for shape data.

The repositories are sibling checkouts. From `../UltimateOrchestration`, use `task shared:sync` to copy shared sources into all three engines and `task shared:check` to check those copies. Generator, adapter and validation tools live in `../UltimateOrchestration/scripts/`.

Generated enclosure archives under `shared/enclosures/data/` remain local and ignored. This repository was initialized during the workspace split; no initial commit or remote has been created.
