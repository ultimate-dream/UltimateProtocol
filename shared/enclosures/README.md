# Room boxes and local geometry

`shared/enclosures/` is the canonical C# 7.3 implementation for ClassicUO,
ServUO and ModernUO. `task shared:sync` installs its source and the adapters in
`scripts/enclosures/integration/` into the ignored checkouts. Room peeling consumes the packed topology together with reconstructed local geometry.
Optical air links remain separate from room ownership and exterior walking access.

## Geometry versus topology

Geometry is reconstructed locally from land, statics, multi components and
`shapes.jsonl` by `ColumnBuilder`. Land corners, classified intervals, apertures,
barriers, roofs and air links remain calculation structures. **None of that
geometry is in the archive or the wire payload.**

The primary shape adapter uses finite XY geometry, including pieces owned by
neighboring tiles. All map and multi adapters gather owners using bounds derived
from the shape library. Detailed geometry is sampled before legacy footprint
clipping; legacy masks remain a fallback for shapes without finite geometry.
Floor and roof support/cap heights retain their authored gameplay Z bands, so
room membership agrees with character walking heights. `GetDetailed` exposes raw
physical-profile heights for diagnostics; `GetLegacy` preserves the old mask lane.

Room ownership, optical reach and walking access are distinct graphs. Overlapping
air above a high ledge may carry light and join an atrium, but it does not create
a walkable exit. Exterior access follows directed supported steps using the shared
knee-height limit; a downward exit is allowed. Land and explicitly supporting
shape surfaces provide walking support; wall tops alone do not. A room's base storey must reach
that exterior before the volume is classified as an open porch.

Architectural `Locate` queries the feet point and retains stable room identity.
`EnclosureQueries.CanOccupy` separately checks a requested body's full height,
including glazed/nonpassable intervals. The differential probe uses that body
clearance result when comparing occupant status with the reference.

An open-sky floor over a known enclosed lower storey is a roof deck even when
the art class is Floor. Its supporting lower-room owner cannot become a doorway
preview from that deck; a distinct upper room can still preview through a real
opening with full body clearance. Preview routes use the shared body radius,
so a point-sized gap between finite wall pieces cannot grant interior peeling.
An open-sided porch beneath a stoop does not establish a roof deck.

Exterior roof verges also retain distinct peeling ownership: a thin covered
footprint sharing a continuous floor/roof ceiling with a neighboring room does
not grant permission to reveal that room. Fine-cell coverage distinguishes a
sliver of overhang from a broad covered hall.

### Rooms, porches and doorways

`VolumeBuilder` calls covered air a porch (`ArcadeOrPorch`) only when its base storey
walks out to exterior sky through a side with no wall. The rules, each with the building
that showed the need for it:

- **Exterior sky spreads by knee-height steps** (`ExteriorStepUp`). With a looser limit,
  "exterior" climbed a sloping eave cell by cell, ran along the wall tops and dropped
  into a slit between a wall and its roof inside the Britain tavern
  (1607–1631, 1575–1591), so the whole hall became a porch.
- **Slivers don't join spaces.** A node is pinched when none of its cells has open air
  at its height `PassageClearance` (3) fine cells all round, in its own tile or the next
  ones. Pinched nodes don't spread ownership or exterior access. Typical slivers: the
  gaps between a wall's model and its tile's edge, or between a railing's pickets.
- **Rooms start from walkable air.** A room is seeded only by air with a supported floor
  (land or a walking surface) that is not a sliver. Other covered air (a sliver, air over
  a wall top or a block, a ledge under an eave beam) joins the room whose air it
  touches; air that touches none belongs to no room. Before this, the slits in the inn's
  walls (1491–1507, 1601–1625) were hundreds of one-tile rooms across the map, and
  peeling, which keeps a wall that holds another room's air, left those wall pieces
  standing.
- **A room has space for a body under a ceiling.** At least one walkable cell needs a
  square of covered air `ShelterClearance` (4) fine cells all round it, under a ceiling:
  a floor or a roof (a slab whose height range holds the cap), or the land over a cellar
  or cave. Without one, the space is an eave strip along a wall (the street under the
  inn's overhang at 1494–1497, 1601), a niche, or the street under a wall top that
  overhangs it (hundreds of one-tile "rooms" along Britain's city wall, e.g. 1320,1571),
  and is no room: it stays outdoors, or unlabeled covered air. Nor is a space with less
  than `MinRoomTiles` (2) tiles of walkable floor under a ceiling: the street under the
  plank wall-walk that juts over Trinsic's walls (1922, 2744–2760), or a void in a wall's
  base under its walkway (a small enclosed space onto which a door opens, a closet, is
  still a room). As rooms they made peeling lift a strip of the wall-walk as
  the player passed.
- **Doorways don't open a room.** A threshold is air in an opening (an arch, a window),
  or air in a tile that holds a door or arch frame. It is also a tile with no wall at
  walking height between two walls of one wall line (door or arch frames on either
  side), at most `DoorwayTiles` (3) apart.
  - Exterior access never passes through a threshold, and a threshold next to the sky
    doesn't seed a porch.
  - Porch air and the sheltered air behind a threshold are separate volumes. A hall with
    a doorless archway onto a covered walk is a room, with the walk a porch outside it:
    the guildhall at 1575–1599, 1583–1600, and the tavern at 1488–1501, 1676–1700.
  - Without a threshold between them they stay one volume: a gallery open to the sky
    over a closed orchestra is one atrium.
- **The base storey is a band:** floors within a knee step of the lowest. A railing's
  foot on a stone base at 18 is not a storey below a porch at 20 (the inn,
  1492–1498, 1621–1625).
- **Cellars under land.** Land is solid ground down to the world's bottom, except over a
  supporting floor at least a room's height below the land in the same tile. There the
  land is a one-unit slab (`LandSlab`), and the cellar below it is air: the tavern's
  cellar at −20, caves under mountains.

`scripts/enclosures/cases.json` holds manually annotated points in real buildings. It
covers basements, courtyards, porches, arcades, an atrium, split levels, platform huts,
large and small buildings, and buildings close together. Each point records what a
player would call it, and which points must or must not share a room. `task
enclosures:cases` checks the baked archive against it, through `RoomStore.Locate` as
the client does.

The cases came from real buildings. `survey` shows the bake's answer over an area as
text, and `scripts/enclosures/survey_map.py` draws it as a PNG. `rooms` lists rooms by
type, for finding candidates (`Enclosures.dll` with no arguments prints usage). A case
marked `known_bad` records an open defect. One does today: a doorless corner doorway
between the ends of two perpendicular walls is not yet a threshold, so the small
Nujel'm tower at 3696–3703, 1176–1183 reads as a porch.

The server needs the whole building to determine topology. `VolumeBuilder` labels
capped air, and `RoomTopology` converts that membership into room records:

- 16-bit local volume and wing indices, room type and boundary certainty;
- boxes with XY bounds and `[floor,cap)` Z ranges;
- a compact coverage envelope for replacing an affected topology region.

Ordinary boxes have tile-aligned bounds. A box takes 13 bytes before compression:
a flags byte, four signed 16-bit tile offsets and two signed 16-bit heights.
When two rooms occupy different parts of one tile at the same heights, four
additional fine-cell offsets preserve their exact boundary. A room is a list of
boxes, not a bounding box approximation. Two wings of a cut mega-canopy sharing
a tile at the same heights keep fine-cell offsets too, so every point belongs to
at most one room record. `RoomTable` indexes its boxes by tile on first use.
`RoomStore` caches each index chunk's static tables. Solids need not carve holes in boxes:
`RoomTable.Locate` checks local air and its floor/cap before accepting membership.
No open-sky spans, `SkyDist`, 64-bit membership hashes, interval stacks, roofs or
barrier geometry are serialized. Runtime stamp identities are derived from the
table scope and its local indices.

`RoomTopology.Merge` joins matching box faces deterministically. Ordinary
rectangular rooms collapse to one box. Atriums retain their different floor
bands while sharing a volume. Normal buildings retain one wing across storage
borders; only canopies larger than 1,024 tiles, or wider/longer than 64 tiles, use
16×16 wing cuts. Courtyard gaps still separate canopy connectivity.

## Bake, test and measure

```
task shapes
task enclosures MAP=0               # full Felucca; repeat for other shard maps
task enclosures:test                # pure algorithms, box codec, overlays and wire
task enclosures:fixtures            # real map / lighting-case neighborhoods
task shared:check
```

The full bake scans potential capped tiles, builds each connected canopy with a
geometry-derived exterior margin, calculates its topology, and releases its geometry.
A canopy grows into any margin tile that still holds labeled room air, absorbing
earlier canopies it reaches, until no room touches its margin. Every room
therefore lies in exactly one table. The bake fails if a table has same-height
overlapping boxes from different rooms or wings, or if a room cell is in two
tables. It prints the remaining boundary (uncertain) room count; on Felucca the
only one touches the map edge.
Flat homogeneous columns use a single profile rather than 484 equivalent profile
allocations. The bake records room/box counts, serialized bytes and elapsed time
in `manifest.json`. `scripts/enclosures/measure.py` produces a size/timing report.
Use a fresh output for a direct CLI bake:

```
dotnet run -c Release --project scripts/enclosures -- bake assets /tmp/room-review --map 0
```

A bounded bake is also supported:

```
task enclosures MAP=0 -- --bounds 1408 1680 32 32
```

This replaces that map's archive; it is not an incremental addition to a full
bake. Bounds remain explicit in the manifest and truncated topology is marked
uncertain. The full Felucca map and neighborhoods of every case in
`scripts/shots/lighting_tests.json` are covered by the validation workflow.

Each generated map directory contains:

- `topology.uoma`: the single client map archive, including content ID, input
  contract, table directory, chunk-to-table index and independently compressed
  room tables. `RoomStore` caches the index and loads tables on demand.
- `rebuild.uori`: a compressed **server-only** dependency index and closed-door
  baseline. Shared sync never copies this file to the client.
- `inputs.json`, `manifest.json`, `geometry.contract`, and `content.id`: bake
  provenance and measurements. These development sidecars are not deployed;
  the runtime archive embeds the identity and contract.

The UOMA container is version 1, little-endian. Its header is magic `UOMA`,
int32 version/map, uint64 content ID, int32 UTF-8 contract byte length and text,
int32 table count and table entries `(int32 X/Y, int64 offset, int32 length)`,
then int32 spatial chunk count and entries `(int32 X/Y, int32 count, int32 table
indices...)`. Contiguous table payloads follow. Bounds, keys, offsets and exact
file length are checked before tables are used. UORI version 1 is a DEFLATE
stream of little-endian magic/version/map, closed `(X,Y,Z,graphic)` records and
connected rebuild chunk groups. It contains no column geometry.

The UORB format is version 2 and uses bounded DEFLATE compression. Both packed
and expanded lengths are bounded; expanded data is checksummed and validated.
The standard archives for maps 0–5 are tracked under `shared/enclosures/data/`.
Additional maps are ignored by default. Baking uses a fresh staging directory
and replaces the prior map only after success.

## Agreement and lookup

Both peers verify the contract embedded in `topology.uoma` against their local files and the shared
code hash compiled into `GeometryBuild`. File hashing runs off the game loop;
server verification yields during saves. A mismatch leaves enclosure data
unavailable, while existing gameplay continues normally. Rebuild the archive
when its inputs or shared implementation change. All deployments must use the
same effective map/diff configuration; custom shard map mutations need a rebuild
or a corresponding dynamic topology update.

`EnclosureManager.Locate` reconstructs nearby geometry and queries `RoomStore`.
It is an inactive data API. It does not call lighting or visibility code. Exact
fine offsets distinguish rooms sharing a wall tile. Missing membership in capped
air is unknown rather than falsely classified as outdoors. Local roof tops are
open sky. Ten units remain sufficient to calculate a light ceiling; room ownership
requires **16 units of clearance and shared-edge overlap**. Geometric air links
and sky distance keep the original inclusive 10-unit overlap. Glazed apertures pass
light locally without merging room ownership. A horizontal exterior-sky flood
excludes roof holes surrounded by walls from porch classification. Very short
or inaccessible sub-floor gaps can still supply geometry without a room label. Roof normals and sky distance
can be calculated locally when a future consumer needs them.

## Doors, multis and boats

The offline bake reads the same map-specific decoration folders as ServUO's
`Decorate` command, resolves `Facing` through the door constructors, and includes
closed placements. Ordinary town doors also come from `DoorGenerator`, not those
cfg files: the bake reads its frame lists/regions and reproduces the frame-pair,
16-unit static fit, paired-door and exclusion rules. Their source hashes and
placement count are recorded in provenance and the content identity.

The servers include live door **items** at their closed position/graphic in runtime
room calculations, including doors whose live state is open. Matching baseline
doors need no rebuild during world load. Startup audits saved door anchors;
missing/different doors and later placements, removals or moves invalidate the
actual changed topology. Door placement,
removal and relocation invalidate affected room topology; an ordinary open/close
whose closed anchor is unchanged does not rebake the building. This keeps an
ordinary house classified as a room instead of a porch.

No closed door geometry is sent to or permanently seeded into the client. Its
local geometry uses actual door graphics and offset positions, so opening a door
clears its closed edge while preserving the server's room identities. An open
door is a possible portal between labeled rooms, not permission to join their
identities. Local closed doors/addons can further split or block room air.

House enter/leave/move and custom-house visible design replacement rebuild the
affected connected region. Column collection is cooperative (32 columns per timer
tick), and graph traversal yields in roughly two-millisecond slices. A completed
**room table**, rather than per-chunk geometry tables, is sent atomically. Attached
static rooms may be included when a multi changes their connectivity. Room-table
packing and serialization still complete on the loop; very large shard compounds
need workload-specific profiling before enabling latency-sensitive consumers.

Boat hulls are baked into local-coordinate room boxes once per hull/definition.
Motion sends only a placement record. A future lookup supplies locally computed
hull geometry; no boat intervals or roofs are transmitted and neighboring world
volumes are not reflooded. Heading changes use the existing rotated hull graphics.

## Shape measurements and retained calculation APIs

Window flags classify windows even when glass is opaque. Art holes supply
apertures where measurable; opaque glass uses a conservative central glazed
aperture. For mullioned windows, an image flood identifies bounded transparent
panes and measures their combined bounds before using a fallback. The reviewed
plaster windows `0x013A/B` use cells 5–12 / 6–13 and relative Z 9–14. Structural jamb strips extend across the few terminal pixels
trimmed by art, closing seams between wall and door pieces. Zero-height window flags use their visible art height. Exceptional art
can use reviewed structural overrides before aperture projection is enabled.
See-through classification requires a lattice family and opacity over the whole
extruded base; ordinary walls, ovens and fireplaces stay solid. Fire on the art's
right faces east. Arch holes may extend to a partner edge, and movement
passability comes from tiledata rather than a guessed hole height.

Existing collide/light/sort records are unchanged. `EnclosureOverlay.Refine`,
`EnclosureQueries` and `PeelCalculator` remain calculation-only APIs. There are no
new visual options and no change to current roof walking or Circle of Transparency.

## Real-map semantic fixtures

The fixtures assert enclosed types, equal IDs within rooms, distinct IDs between
the bakery and neighboring house, separate inn storeys and porch, and no room
under the inn's floorboards. They check closed door anchors against the packed
server baseline, reviewed plaster apertures and the stairwell's z35 solid stack.
The scratch point `(1495,1642,24)` lies in continuous capped air leading east to
the unclosed sewer mouth `(1512,1647)`; it is explicitly checked as a porch/passage,
rather than asserting an enclosed room at an open site. Castle hall floor heights
are about 50–55, so z0 is not a valid occupied-interior fixture there. The keep
fixture uses `(1464,1566,30)` inside the actual capped keep room.

Room-table construction also preserves architectural ownership over low furniture
that leaves 10–15 Z below an existing ceiling. An unowned short-air region may
inherit the support plane of exactly one immediately adjacent baked room with
the same ceiling and a floor at most 8 Z lower. This adds membership boxes only:
it does not create a walkable corridor, merge rooms, alter local air or invent
standalone crawlspace rooms. Conflicting owners and glazed openings remain
unassigned. The donor set is fixed before completion, so coverage is independent
of column iteration order. Logical roof-policy membership can use these boxes;
physical/local geometry still rejects occupied positions.
