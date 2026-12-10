# SHAPES.md — The Shapes of the Art

A **shape** is what one piece of classic art (a static item graphic) is in the world, beyond its tiledata flags:
* where its base stands within its tile;
* what it blocks, and for whom;
* where its surfaces can receive light or support a body;
* where you can sit on it or, in future, place a foot on a step.

The shapes are generated once, offline, from the art and tiledata. One file, `shapes.jsonl`, is shared by the client and both servers. Movement, lighting and draw order all read the same data, so they agree about where a wall is.

Today a shape has purpose-specific **footprints**, a seat, and independent
structural metadata (§6). Most structural pieces still have one footprint
extruded to one height, with rectangular apertures. "Footprint" keeps its plain
meaning: the ground cells of a shape.

**Sections 1–6 describe the legacy format and consumers. Sections 7–13 define
the target geometry contract and staged adoption. Section 14 documents the
implemented version-1 subset, its APIs and generated coverage; section 15 adds
version-2 polygon sheets and material backlighting; section 18 adds exact convex
roof solids and placed wall/eave joints; section 23 adds version-4 art/rigid-leaf
calibration and measured door/header attachments.** This supplies shared local 3D geometry to the
[enclosure model](ENCLOSURE_AND_OCCLUSION.md), lighting and, later, authoritative
physics and movement. It follows the current enclosure-based lighting rebuild;
that rebuild must remain usable with today's records.

---

## 1. Files and workflow

| File | What it is |
|---|---|
| `shared/shapes/shapes.jsonl` | Generated from the art by `scripts/shapes`. Never edited by hand. |
| `shared/shapes/shapes.overrides.jsonl` | Hand fixes, read after the generated file. Every fix has a reason in a comment. |
| `shared/shapes/Shapes.cs` | The reader and the rules (body discs, overlap, sweep, draw order, seats). C# 7.3 (ServUO's language version), no dependencies. |
| `shared/shapes/ShapeGeometry.cs` | Local solid/sheet geometry, surfaces, optical transmission and support/sweep queries. |
| `shared/shapes/ShapeGeometryReader.cs` | Versioned reader, structural compatibility compiler and per-graphic geometry cache. |
| `shared/shapes/RoofJointCache.cs` | Cached finite wall/roof attachments; legacy and actual-cap overloads. |
| `shared/shapes/WallCourseJointCache.cs` | Cached finite attachments between actual opaque wall caps and upper courses. |
| `scripts/shapes/` | The generator. It reads the art through ClassicUO's asset loaders. |

* **Canonical copies:** the originals are in `shared/shapes/`. `task shared:sync` copies the code and data files into:
  * the client: `src/ClassicUO.Client/Game/Shapes/`;
  * ServUO: code in `server/Server/Shapes/`, data in `server/Data/`;
  * ModernUO: code in `serverv2/Projects/Server/Shapes/`, data in `serverv2/Distribution/Data/`.

  `task shared:check` fails if a copy differs, and builds check it. Edit the originals only.
* **Regenerating:** `task shapes` runs the generator and syncs the result.
* **Review sheet:** the generator also writes a sheet with each sampled item's cells drawn red over its art.
  * `REVIEW=random:32:7` draws a random sample (32 items, seed 7).
  * `REVIEW=0x00C8,0x0136` draws chosen items.
* **Probes:**
  * `DUMP=0x0007` prints an item's art silhouette.
  * `OPACITY=0x0821,…` (or `all`) prints the opacity measured over a base.
* **After a change:**
  * look at the review sheet;
  * run `task shapes:test` and `task shapes:fixtures` for richer geometry;
  * run the client's `ShapesTests` and ModernUO's `FootprintMovementTests`;
  * run `task shots:test`, because the lighting reads `light` volumes.

---

## 2. Record format

JSON Lines with `//` and `/* */` comments: one record per item, and a record may span lines. `Shapes.cs` reads it with its own small JSON reader, the same way in all three codebases.

```json
{ "id": "0x00C8", "name": "stone wall", "rule": "extruded",
  "volumes": [ { "for": ["collide", "light", "sort"], "cells": ["…22 hex rows…"] } ],
  "seat": { "z": 5, "path": [[-9, 0], [9, 0]], "width": 1, "facings": [2, 6] } }
```

* **`id`:** the item graphic. `name`, `rule` (`extruded` or `edge`, §3) and `kind` are informational.
* **`volumes`:** each volume has:
  * **`for`:** any of `collide`, `light` and `sort`; all three when absent.
  * **Cells, in one of three forms:**
    * `cells`: 22 hex rows, `subY` −11..+10 from north to south, with bit `subX + 11` set where the cell is blocked;
    * `box`: `[x0, y0, x1, y1]` in signed sub-positions, inclusive;
    * `circle`: `[x, y, r]`, the cells within radius `r` of sub-position `(x, y)` (`d² ≤ r(r + 1)`, as a body's disc).
  * **Height limitation:** `volumes.z` was previously documented as an optional
    `[low, high]` range, but the current reader does not retain it. It unions the
    cells for each purpose into a 2D mask; consumers determine height separately
    from tiledata and their own rules. Adding `z` to a volume does not create a
    height-dependent footprint. The planned interval model is in §7.

  Several volumes for one purpose add up. An empty volume (`"cells": []`) means the item doesn't count for that purpose at all: see-through bars have an empty `light` volume.
* **`seat`:** where a sitter may be: within `width` cells of `path` (a polyline of signed sub-positions; one point for a chair), `z` above the item, facing one of `facings`. `Shapes.Seat` reads and clamps it; movement doesn't use it yet.
* **Overrides:** a record in `shapes.overrides.jsonl` replaces only the purposes (and the seat) it gives. `"drop": true` removes the item's shape, so it fills its tile again.
* **Missing footprints:** an item with no record, or no volume for a purpose, fills its whole tile for that purpose, as classic UO does. Purpose footprints cover impassable items whose bases can be narrowed; whole-tile bases are left out on purpose. Independent structural records also cover other items (§6).

Coordinates are the fine grid of PROTOCOL.md §1: 22 × 22 cells per tile, signed sub-positions −11..+10, 0 at the tile's centre.

---

## 3. How the generator reads the art

A static's art is drawn with its bottom centre on the tile's front (south) corner. A ground point `(fx, fy)` of the tile (in tiles, −0.5..0.5 from the centre) appears in the image at:

`x = width / 2 + (fx − fy) × 22`, `y = height − 22 + (fx + fy) × 22`.

* **Extruded (`rule: extruded`):** the item is taken to be a prism of its tiledata height standing on its base. A ground cell is blocked when the art covers both the cell and the point `4 × height` pixels above it, where the item's top is.
  * **Solids:** for walls of any thickness, corners, posts and crates, that is exactly the base.
  * **Impassable surfaces** (tables, counters): they are see-through under their tops, so only the top counts, moved down to the ground.
* **Front edge (`rule: edge`):** used where the extruded base covers less than half of what this rule finds, such as a statue on thin legs, or a wall a cell thick whose base sits a pixel off the tile's edge. The lowest opaque pixel of each column inside the tile's diamond is the front edge of the base. Behind that edge:
  * **Walls, doors, windows, fences and railings:** a strip as deep as the piece is thick. That depth is `(content width − 22) / 22` tiles, or 44 px of length for corner pieces, within 1/16..1/2.
  * **Anything else:** the front edge mirrored about the base's middle (a post or trunk is a circle, a crate a diamond).
* **Round things** (trees, stumps, lamp and sign posts, barrels, pillars): they collide as a **circle** where the art meets the ground, so a body slips around them. Their `light` and `sort` volumes stay the cells above. A tree's extruded footprint is its whole crown, which is why the lighting draws trees by their art instead (LIGHTING.md).
* **See-through bars** (iron fences and gates, railings, portcullises): lattice names whose art over their base is under 70% opaque. They get an empty `light` volume, so light passes them; they still collide.
* **Whole-tile items** (bases covering at least 15/16 of the tile), and items whose base can't be found, are left out.

**Name lists:** the round and lattice name lists are a stopgap. §6 replaces name matching with measurements from the art wherever it can.

---

## 4. Who reads which part

| Part | Reader | Rules |
|---|---|---|
| `collide` | Movement on the client (`Pathfinder`, `PlayerMobile`) and both servers (`Movement`, `Mobile`) | PROTOCOL.md §6: body discs, overlap, sweep, escape, tile steps. **Protocol-relevant:** client and servers must agree. |
| `light` | The client's 3D lighting occupancy grid, for art without a model | LIGHTING_3D.md: what blocks light. |
| `sort` | The client's draw order (`Shapes.IsBehind`, `View`) | PROTOCOL.md §6, draw order. |
| `seat` | Not yet used by movement | — |
| `structure` | Shared enclosure calculation through `ShapeAdapter`; client lighting (§6) | Structural intervals, aperture spans and emitter facing. Does not replace movement footprints. |
| `geometry` | Explicit shared geometry queries; the surface-lighting consumer | Solids, panes and receivers (§14), plus version-2 material sheets (§15). `ShapeAdapter.GetDetailed` opts into richer enclosure columns; the default adapter retains existing structure. |

**Changing `collide` or the rules in `Shapes.cs`** changes the protocol. Update PROTOCOL.md §6 and keep the three copies in sync. The client predicts steps, so a mismatch shows up as rubber-banding.

The rigid-body solver in `shared/physics/SpherePhysics.cs` has a separate terrain
interface. Ordinary bodies use tile-wide static support heights and blocking;
projectiles also consult shape collision footprints. Neither path yet consumes
the richer geometry proposed below. Sharing the data file alone does not make
these queries agree.

---

## 5. Constants

| Constant | Value | Where | Meaning |
|---|---|---|---|
| Fine cells per tile | 22 × 22 | `Shapes.Cells` | The fine grid (PROTOCOL.md §1). |
| `BodyRadius` / `MountedBodyRadius` | 6 / 8 | `Shapes.cs` | A player's body disc on foot and mounted. |
| `TileMoveRadius` | 0 | `Shapes.cs` | An AI tile move's body: a point. |
| Whole tile | 15/16 of the cells | generator `FULL` | A base this full is left out (it fills its tile). |
| `SeeThroughOpacity` | 0.7 | generator | Lattice art over its base under this lets light pass. |

---

## 6. Structural metadata

The generator now appends independent `structure` records for walls, doors,
openings, low walls, see-through pieces, floors, blocks, roofs, fires and lights.
The existing `collide`, `light`, `sort` and seat records are unchanged. Movement
continues to use those footprints. Lighting reads a mounted emitter's structural
facing, projects window and firebox apertures onto receiving floors, and uses
verified enclosure rooms for ceilings. It also recognizes structural openings
whose tiledata name is just "wall". Its wall grid otherwise uses the existing
`light` footprints and locally gathered height bands.

```json
{"id":"0x0001","structure":{"class":"opening","top":20,"artTop":20,"facing":"south","cells":["3FFFFF"],"apertures":[{"start":2,"end":20,"sill":5,"lintel":16,"passable":false}]}}
```

The example abbreviates `cells`; actual masks use 22 hex rows. These masks are
structural footprints, independent of the existing purpose-specific footprints.
`Shapes.GetStructure` reads the metadata; `ShapeAdapter` converts it into the
shared enclosure input. A structure override replaces that piece's complete
structural description while preserving other purposes.

- `class`: `wall`, `lowWall`, `opening`, `seeThrough`, `floor`, `roof`, `block`,
  `fire`, `light`, `door`, or explicit `none`.
- `top`: actual height over base, already halved for Bridge tiles. A zero-height window flag uses its visible art height. `artTop` records
  visible art height where it differs. Neither changes existing tiledata rules.
- `facing`: `none`, `north`, `east`, `south`, `west`. The generator measures the
  footprint's long axis and warm light/fire pixels for mounted emission faces. A wall-mounted light (a
  wall torch or sconce: a `light` named for a wall) faces `south` when its flame is left of its art's
  middle (it hangs on a north-edge wall) and `east` when right of it (a west-edge wall); the client's
  lighting shines it from that wall (LIGHTING.md).
- `cells`, `box` or `circle`: same mask encoding as purpose footprints; omitted
  means a full structural tile. Aperture spans use **unsigned cells 0..22**,
  exclusive end, along X for north/south faces and Y for east/west faces.
- `apertures`: `start`, `end`, `sill`, `lintel`, `passable`. Heights are relative to
  base, sill inclusive and lintel exclusive. The wall outside each hole remains
  solid. Openings are measured as transparent runs beneath an opaque lintel;
  ground-reaching arches can have sill zero. On `fire` records the aperture describes the emitting firebox, measured from strongly coloured embers with a small rim allowance; it does not make the whole oven passable. Its flame height comes from this mouth rather than the chimney top. Opacity below 0.7 over the whole extruded base classifies a lattice family; walls under 8 Z are low walls.

Window flags force opening classification even for opaque glass, using a conservative central aperture when no transparent hole is measurable. Arch passability follows tiledata. Lattice families are identified offline and checked over the whole base; fire on the image’s right faces east. These are offline measurements and classifications, not runtime name guesses. Ambiguous art,
opaque glass and exceptional shard pieces may need reviewed structural overrides.
Roof slope normals come from neighboring placed roof heights during enclosure
calculation, rather than a universal per-graphic tilt.

See [the enclosure implementation guide](shared/enclosures/README.md) for bake,
volume/wing calculations, overlays, runtime refresh and protocol integration.

Structural opaque-glass fallback apertures use the central six cells (8–14),
with sill at half the piece height and lintel at four fifths. Before falling back, bounded transparent image holes are measured together so
narrow panes separated by mullions are not discarded. Reviewed plaster windows
`0x013A/B` use those measured cells 5–12 / 6–13 and Z 9–14. Structural wall/door jamb strips extend
through up to three terminal cells to close art-trim seams between pieces;
arches retain their measured base and apertures. These changes do not alter
existing collide/light/sort footprints.

Overhead lintels with a transparent skirt below their art are classified as
openings even when named "wall". The generator shifts their top silhouette down
to measure the footprint, retaining its east/south orientation and an opaque
upper course. Nujel'm's `0x0171/172` lintels and `0x092B/0930` oven mouths have
real-asset fixture checks, including a ray below and into the tavern lintel.

---

## 7. Planned shared 3D geometry

The shape describes occupied space and its boundary surfaces. Enclosures derive
air intervals and room topology from structural geometry. Lighting and physics
query the same geometry with different policies. Room IDs describe ownership and
help find candidates; they are not proof of visibility or physical clearance.
Different room IDs do not forbid light through a portal, and unlabeled outdoor
air still has queryable geometry.

### 7.1 Coordinates, heights and representation

Keep the 22 × 22 horizontal grid. At each fine cell, allow **multiple disjoint
Z intervals**, rather than one footprint with one top or a single height map.
This represents a tabletop above its legs, a bridge above a passage, and several
surfaces at the same horizontal position. Store sparse spans and share identical
profiles; do not allocate a dense voxel grid over world height.

Within a tile, new geometry uses unsigned horizontal cell bounds `[0,22]`, with
exclusive ends; a signed fine position converts by adding 11. This is an explicit adapter
from the legacy signed masks and inclusive `box` bounds, not a change to them.
Geometry extending across a tile edge must be indexed in every affected column
under its placed instance, rather than clipped to the owning tile.
Local heights are in UO Z relative to the placed item's base. Volumetric spans
use `[bottom,top)`; their top boundary remains a possible contact surface.
Zero-thickness floors or panes require an explicit sheet with crossing and side
rules, rather than an empty interval that disappears during union.

Authored effective heights must not be halved again for `Bridge`. Legacy records
continue to use existing tiledata height rules. Distinguish visual extent
(`artTop`), physical geometry and compatibility support height where they differ;
an art-height estimate must not silently authorize a new walking height.

Author compact primitives: masked extrusions, boxes, slabs, stepped profiles,
wall aperture profiles and planar slopes. Compile them into shared column/query
data. Keep analytic plane information for contact normals and sprite projection;
a discretized slope's cell boundaries must not become artificial stair risers.
Define fixed-point or rational evaluation, rounding, boundary ownership and hit
tie-breaking once for every authoritative consumer. Preserve C# 7.3 support.

Definitions are local to a graphic. Placement supplies the world position,
sub-position and supported orientation; multis and boats supply their transform.
Transform geometry, normals, apertures and surface identities together. Placed
neighbors can still supply roof topology where no reviewed local slope exists.

### 7.2 Geometry, material and policy

Do not encode every interaction in a piece class or one `passable` boolean.
Keep these distinct:

* **Geometry:** occupied regions, sheets, gaps and boundary surfaces.
* **Material:** optical transmission and optional tint; a physical material key
  can later select friction or restitution without changing the geometry.
* **Policy:** whether a particular consumer treats a surface as a collider,
  eligible support, light receiver, occluder or structural room boundary.

Clear glass transmits light but collides. An open aperture contains no glass
collider. Bars have solid members and gaps; a body's dimensions determine whether
it fits. A geometric gap does not grant movement permission: tiledata, gameplay
rules and the authoritative controller still apply. Initial optical transport is
straight-through attenuation; scattering and refraction are separate future work.
Emission remains explicit: a window aperture does not create a light, and a
firebox's emitting mouth does not make the oven a traversable tunnel.

## 8. Planned window and opening geometry

Retain rectangular apertures as the simplest case. Extend them to **profiles**:
for each span along the wall, store one or more open `[sill,lintel)` ranges.
Adjacent spans may share a range. This preserves arches, narrow panes and solid
mullions without requiring an arbitrary mesh. Do not merge separate panes into
their combined bounding rectangle; that would let light through the mullion.

An opening also needs its wall plane, normal and depth through the wall. The
initial profile can be extruded through a constant depth; a reviewed recess or
changing tunnel profile may need several sections. Keep a pane's position and
material within that tunnel separate from the hole through the masonry. A thick
wall clips oblique rays against its reveals as well as its front aperture.

Lighting projects through the surviving aperture onto actual receiving surfaces:
floors, treads, risers and walls. For point lights, use source-to-receiver rays;
for sun and moon, use their direction. Test the ray's height at each intervening
solid or sheet, and accumulate transmission at each distinct material crossing.
Do not repeatedly attenuate the same pane merely because it covers several cells.
Opaque frames and intervening slabs still cast shadows in either direction.

Art alpha is measurement evidence, not optical truth. Transparent pixels can be
background or artistic trim, and opaque painted glass may transmit light in the
world. Preserve the existing conservative aperture fallback for unreviewed art,
with its uncertainty recorded (§11). Exact pane profiles require review.

## 9. Planned stairs and support surfaces

A stair definition needs tread footprints and elevations, riser boundaries,
ascent direction, and geometry below the treads. Distinguish solid masonry,
suspended stairs with a slab underneath, and open treads. Do not fill the space
under every staircase down to its base. Multi-piece flights are assembled from
placed parts; a graphic describes its local steps, not a guessed whole flight.

Each tread is an identifiable support surface; each riser and underside is a
separate boundary with its own normal and material. Derive them from the solids
where possible, then annotate their roles. Keep actual steps distinct even when
their heights are close. A stair's overall ascent direction is not its tread's
lighting or contact normal.

Support queries consider the body's footprint, current height, allowed step or
drop, and headroom. Return eligible candidates rather than the globally highest
surface: an overhead stair must not pull a body onto itself. Sweeps must detect
riser and underside impacts as well as support on top. Character step-up limits
and a rolling body's ledge limits remain separate controller policies.

Future animation can request foot contacts, tread edges and ascent direction
from these surfaces. An optional smooth motion envelope may guide a character's
root movement, but must not replace the exact geometry used by foot placement,
lighting and rigid-body contacts. Authoritative movement must adopt any changed
support behavior before prediction uses it. No animation change is part of the
initial shape rollout.

## 10. Planned surfaces and shared queries

### 10.1 Surface identity and classic-art correspondence

A query hit returns its position, outward normal, material, local surface ID and
owning placed instance. IDs identify authored surfaces, not a transient merged
rectangle or array index. Include the definition revision when caching them.
Do not erase semantic tread or pane boundaries when merging equal intervals for
occupancy. Explicit support eligibility and gameplay policy decide walkability;
an upward normal alone is insufficient.

Geometry also needs a rendering correspondence. For classic art, generate or
review surface masks or a compact depth/normal map assigning visible pixels to
local surfaces. Lighting must place tread light on tread pixels and riser light
on riser pixels, without painting a bounding prism over transparent art. Align
this mapping to the existing art anchor; preserve visible reveals and overhangs.
Sprite alpha remains visual coverage, independent of collision and transmission.
Painted shading in the original sprite limits the resulting relighting.

### 10.2 Query responsibilities

The following are required operations, not names of existing APIs:

| Operation | Required result or behavior |
|---|---|
| Local occupancy | Ordered occupied intervals or sheets at a fine position, with materials and surface references. |
| Support candidates | Nearby eligible surfaces, contact position/normal, clearance and identity for the supplied body footprint and height range. |
| Body overlap and sweep | Collision or earliest impact for explicit body dimensions and motion, including thin sheets and stair edges. |
| Ray intersections | Ordered material crossings at the ray's changing height; collision and optical policies consume the same crossings differently. |
| Receiver lookup | Visible surface position, normal and identity for a rendered art sample. |

Compile graphic definitions once and cache placed geometry by revision. Use
bounds and column intervals to reject candidates before detailed queries.
Enclosure topology remains the coarse structural model; transient furniture and
decoration can participate in local queries without becoming baked room walls.
Opening a door changes local geometry and light transport without merging
server-assigned room identities. Invalidate affected query/light caches on item,
door or placement changes; do not reflood rooms for every light update.

Every world-query adapter must state which sources it includes: land, statics,
multis, doors, dynamic items and moving bodies. Current ordinary rigid-body
terrain uses land/statics, while the projectile path has a broader adapter.
Adding richer shapes does not implicitly expand either source set. Authoritative
queries and prediction need matching sources, transforms and unknown-data rules.
Animation may use a cosmetic fallback for missing contacts; it cannot authorize
movement into unknown geometry.

## 11. Planned generation, review and fallback

Use art measurements, tiledata, reusable family templates and reviewed overrides.
A single isometric sprite cannot uniquely determine hidden depth, the back of
a window, or a stair's underside. Record provenance per property or component:
measured art, template, reviewed override or compatibility fallback, plus reason
and confidence. Aperture confidence may differ from collision confidence. Keep
shape confidence distinct from the enclosure archive's boundary certainty.

Review sheets should show the art overlay, top and side views, pane profiles,
support surfaces and representative rays/contacts. Prioritize common windows,
arches, stair families, slabs and bridges before attempting all art. Opaque glass,
compound corners and unsupported shapes need visible review diagnostics.

Missing richer geometry uses the explicit legacy adapter for the enabled
consumer. A malformed reviewed definition is a validation error, not an excuse
to silently substitute a full-tile block or an open hole. Bound primitive counts,
profile complexity and intervals per cell in the versioned format; reject inputs
that exceed those limits. Define concrete limits with the reader implementation.

## 12. Staged adoption and compatibility

1. **Current lighting rebuild:** retain the implemented §6 inputs, room ownership,
   aperture projection and legacy fallbacks. Establish the query boundary before
   depending on richer shapes. Completing this rebuild does not require the new
   stair or window representation.
2. **Next shape pass:** version the richer format and deterministic compiler;
   implement reviewed pane profiles, wall depth, stair geometry, surface queries
   and art correspondence for a bounded set of families. Validate them through
   lighting and enclosure fixtures while movement and ordinary bodies retain
   their current adapters. Extend `ShapeAdapter`/`ColumnBuilder` to consume the
   new structural intervals before baking topology from them.
3. **Physics and movement:** adopt support and sweep queries in both servers and
   client prediction, with matching world sources and deterministic replay tests.
   Update PROTOCOL.md for changed collision or support semantics. Foot placement
   and stair animation follow after authoritative support behavior is stable.

Keep existing `collide`, `light` and `sort` footprints during migration; do not
silently reinterpret them as the new solids. Readers must explicitly select a
supported version and consumer path. A source-data schema version, the compiled
geometry contract and network packet versions are separate: richer local shapes
do not themselves require geometry to be sent over the room-box protocol.

Shape inputs and shared geometry code already participate in enclosure archive
identity. A relevant change requires regenerated/synced data and a matching bake;
changed geometry semantics require a geometry-contract version change. Even a
material-only shape-file edit changes today's input hash. Do not bypass archive
verification to trial new shapes; use a matching isolated fixture/bake. A future
split of topology and optical hashes needs its own compatibility design.

Experimental consumer switches belong in Options → UOHD and their normal category
(for example, Video → Lights), following the repository option rules. A local
visual switch must not select different authoritative collision semantics.

## 13. Acceptance cases for the shape pass

Add bounded deterministic geometry fixtures before connecting consumers. Then
verify real art in the existing world screenshot and lighting harnesses.

| Case | Required evidence |
|---|---|
| Rectangular, arched and mullioned windows | Light passes through each pane in both directions; frame, arch corners and mullions block it. |
| Thick window at oblique angles | Reveals clip the light; moving the source changes the receiving patch consistently. |
| Glass and bars | Optical transmission and body/projectile collision differ according to material, gaps and body dimensions. |
| Successive panes and an intermediate slab | Transmission is applied once per pane crossing; the slab blocks the source-to-receiver ray. |
| Stairs lit from above, below and either end | Treads, risers and undersides receive distinct light; solid masonry blocks light and open space below remains open. |
| Stair support and impact | Contacts stay on the correct tread; sweeps hit risers/undersides; headroom, step and drop limits are respected. |
| Bridge, stacked slabs and tabletop | Several heights coexist in a column; a body below is not snapped onto an overhead surface. |
| Placements and dynamic changes | Fine offsets, supported orientations, multi/boat transforms and door revisions preserve geometry, identity and cache invalidation. |
| Legacy, missing and invalid definitions | Legacy output stays stable; fallback is explicit; invalid or unsupported richer data is rejected. |
| Authority and prediction | Client and both servers produce identical authoritative contacts and movement results for the same inputs. |

For lighting or geometry implementation changes, capture before/after world shots
and diff them; add precise `dark`/`lit` regression regions before fixing reported
bugs. Include daylight art alignment and night lighting, opposing views and slopes.
Inspect captures before approving goldens. Run `task shots:test` and the relevant
shape/movement/enclosure checks.

Use [the performance harness](scripts/perf/README.md) for real-client lighting and
physics measurements. Keep suites
stable, add bounded window/stair workloads, and compare repeated compatible
Release runs sequentially. Track definition/cache size, query allocations and
rebuild cost as well as FPS or physics steps/s. Rendering or model changes that
affect the three-path bench must also follow its repository validation workflow.

## 14. Implemented version 1

### 14.1 Record and compatibility

The generator appends independent `geometry` records. Existing purpose masks and
`structure` records remain byte-for-byte unchanged. A geometry record or override
replaces only the geometry for that graphic. This example is a solid tread; XY
is unsigned fine units and Z is UO height, before fixed-point query conversion:

```json
{"id":"0x071F","geometry":{"version":1,"source":"example-template","confidence":"reviewed","ascent":"north","materials":[{"name":"stone","collides":true,"receives":true,"transmission":[0,0,0]}],"parts":[{"id":1,"material":0,"bounds":[0,0,0,22,7,5],"kind":"solid","support":true,"role":"tread"}]}}
```

Material transmission is RGB in `[0,255]`; 255 passes unchanged. Physical
collision and light reception are independent booleans. Parts reference a
material by zero-based index and have stable positive IDs within a definition
revision. Bounds are `[x0,y0,z0,x1,y1,z1]`, with exclusive volume maxima. One equal
pair defines a two-sided sheet. A part can also give a 22-row `cells` mask and
an analytic `topPlane` of three heights at `(0,0)`, `(22,0)`, `(0,22)`. Planes
retain their exact rational normal instead of becoming stair-step contacts.

`kind` is `solid`, `opening`, `lowWall`, `seeThrough` or `none`, for the optional
enclosure adapter. `support`, `passable` and `role` annotate parts. A transparent
`opening` part records the tunnel/portal, a separate sheet represents glazing,
and opaque masked parts describe the frame. Pane contours are compiled into
these parts; they are not reduced to a combined rectangular hole. Firebox
emission stays in `structure.apertures` and does not subtract opaque oven solids.

`source` and `confidence` (`measured`, `inferred`, `reviewed`, `fallback`) apply to the current
whole definition. Optional `basis` is the SHA-256 identity of the effective
structural record from which it was generated. A changed structural override
invalidates a mismatched derived definition; `GetGeometry` then returns an
explicit `structure-adapter` fallback. An independently authored definition may
omit `basis`. `GetGeometry` caches the effective result; `Load` resets it.

The reader rejects unknown versions, fractional bounds, invalid references,
duplicate part IDs and excessive complexity. Limits are 256 parts, 16 materials,
8,192 compiled mask rectangles, XY bounds from −22 through 44, and Z bounds from
−512 through 512. A mask must have exactly 22 rows within the tile. Geometry
queries can address extended local bounds; world adapters remain responsible
for indexing placed overhangs in neighboring tiles.

### 14.2 Query API and units

All types are in `Uohd.World`, compiled from the same C# 7.3 source on the client
and both servers. `ShapeGeometry.Unit` is 1024. A `ShapePoint` contains fixed-point
**local unsigned fine X/Y and local UO Z**. For a placed object, subtract its world
origin and add 11 to signed sub-coordinates before multiplying by `Unit`. Geometry
does not select world sources or authorize movement.

* `Shapes.GetGeometry(graphic)` returns cached explicit geometry, a structural
  compatibility fallback, or null when neither description exists.
* `TryArtSurface(width,height,pixelX,pixelY,out hit)` intersects the isometric view
  ray through a pixel centre, using the existing art anchor. The caller supplies
  alpha coverage: a hit must never paint transparent background. Misses remain
  visible diagnostics rather than being auto-aligned to a neighboring surface.
* `TrySurface(from,to,out hit)` returns the first receiving surface.
  `Trace(from,to,purpose,out hit)` selects collision, receiver or optical policy.
* `Transmission(from,to)` returns RGB transmission along the segment, testing its
  changing height against every part. Touching compiled intervals are merged;
  disjoint material crossings attenuate separately. Outward receiver rays avoid
  an immediate endpoint self-hit.
* `AppendColumn(cellX,cellY,output)` appends spans in bottom-height order into a
  caller-owned collection. Spans retain material, part, interval kind and support
  metadata; callers can union overlapping occupancy for their own policy.
* `TrySupport(x,y,feetZ,stepUp,drop,bodyHeight,radius,out hit)` selects reachable
  local support with body clearance. `SweepBox(from,to,halfWidth,halfDepth,height,
  out hit)` provides deterministic box sweeps, including sheets and risers.
  Existing rigid-body and mobile movement paths do not automatically adopt them.

`ShapeRayHit` returns `Position`, `NormalX/Y/Z`, `PartId`, `SurfaceId`,
`MaterialIndex` and a segment `Fraction` over `ShapeGeometry.FractionUnit`.
Normals are signed, outward, **unnormalized** integer vectors. Surface IDs encode
part and face; include graphic/instance and definition revision in world caches.
Ray endpoints must be bounded local coordinates within ±4096 × `Unit` per axis.
Receiver and transmission hot paths allocate no memory after geometry creation.
`Detailed` is false whenever confidence is `fallback`, including an explicit
compatibility record. Consumers must keep established rendering for these
unreviewed masks instead of treating their voxel edges as validated art faces.

`ShapeAdapter.GetDetailed` and `ColumnBuilder` can consume the richer intervals
explicitly. The default `Get` path, authoritative movement, rigid-body terrain
source sets and room-box wire format retain their existing behavior. Lighting
consumer integration is maintained separately in the client.

### 14.3 Generated coverage and review

The retained base contains 745 explicit geometry records: 80 inferred single-pane
cavity templates, 57 measured bounded-pane profiles, 147 window compatibility
definitions, 260 fitted stair templates, seven wall/oven profiles, nine masonry
post prism templates, five sandstone corner templates, 170 arch profiles, eight
tent wall/pole profiles and two porous leaf crowns. Twelve stair images fail the
silhouette threshold and keep their structural fallback. Other graphics
use the structural compatibility compiler on demand. These counts describe the
current asset set, not a requirement for a different shard's art. The eight
rough-stone refinements in §16 and eight thatch profiles in §17 append after that
base: 761 geometry records cover 759 graphics, with the later `0x00CA/00CB` profiles superseding their earlier
compatibility geometry. Legacy records remain byte-identical.

Pane measurement preserves separate bounded transparent components and their
along/Z contour, using the same pixel-centre projection as receiver queries.
For an eligible single pane, the view-through silhouette is contracted by wall
depth: a `(2,2,1)` view ray shifts by one fine cell along the window and half a Z
unit per depth cell. The cavity template reverses this contraction to infer the
wider physical opening, opaque side reveals and upward-facing sill. Depth is
bounded by opaque art width and retained frame margins. The back cavity flares
into the room while retaining the original outer frame/returns. This is marked
`inferred`: alpha alone cannot uniquely reconstruct hidden depth. Separated panes
and mullions retain the contour profile; opaque glass keeps the conservative
aperture fallback. Detailed geometry is an opt-in approximation, and a fallback
is not evidence of validated visual normals.

The retained legacy stair fitting compares fixed-anchor silhouettes of bounded
stepped templates in four directions, accepting IoU ≥ 0.80. The common stone/marble/wood stair graphics
have three treads and roughly 0.96–0.98 silhouette overlap. This measures projected
coverage, not hidden geometry or artistic approval. Their measured visual tops
can differ from legacy Bridge support heights; movement still uses the latter.
These silhouette-only records are superseded by the explicit refinements and
receiver demotions in §19; silhouette overlap alone does not enable adoption.

Named sandstone/stone posts with the Wall flag use a single rectangular-prism
template when fixed-anchor silhouette IoU is at least 0.90. Footprint dimensions
are seeded from occupied art width, then dimensions and height are fitted within
bounded ranges. This preserves broad post faces instead of using voxel/stitch
edges as extra receivers. Nine current posts qualify, including
`0x015B/0161/0167/016B/0202`; wooden posts, lamps and cloth are outside this family.
The `0x016B` fit uses `(12,12,0)`–`(22,22,10)`, with IoU about 0.981, and its marked
art pixel `(14,33)` resolves to a `+Y` face with a clear outward source path.
These hidden-volume templates are marked `inferred`; existing movement masks
remain unchanged. `task shapes:fixtures` includes the separate real-art post
checks.

Sandstone walls with a two-arm L footprint use a fitted corner template when
fixed-anchor silhouette IoU is at least 0.93. The two joined box arms retain
broad top/side planes and an open inner quadrant. This infers cap depth from art
instead of extruding the legacy two-fine-cell corner mask. The reviewed family
is `0x0158/015E/0164/0168/024C`; other material families retain their existing
path. For `0x0164`, the inferred arms are `(12,0,0)`–`(22,22,10)` and
`(0,12,0)`–`(12,22,10)`. All three marked art pixels `(41,14)`, `(40,15)`,
`(39,16)` resolve to one `+X` plane at Z9.75, with clear paths from the reported
local source `(33,-11,8)`. Direct opaque receiver coverage is 2,396/2,484;
one-pixel fringe handling reaches all 2,484 pixels, versus 2,010 with the old
mask. `task shapes:fixtures` verifies the cap normal, both opaque arms, open
quadrant and exact seam pixels alongside coverage.

The focused real-art set includes `0x0163`'s sill/jamb, `0x015A`'s arch-side panel,
`0x015F/0166/0169`'s wall caps, `0x016A/016B`'s short wall/post,
`0x016D/0170/0172`'s arches and `0x0930/0931`'s oven/chimney. Occupancy is
sampled over height, and arch depth comes from opaque content width rather than
the allocated sprite canvas. Named arch opening families, including their
nonpassable end pieces, use this measured depth (including `0x00CF/00D1`).
The suspended `0x0172` lintel therefore has no full-height phantom edge column. Oven mouths remain optically blocked from
behind; an emitter outside the mouth can shine outward. These are measured
approximations with explicit unmapped fringe pixels, not complete reconstruction
of the unseen side of the art.

```sh
task shapes
task shapes:test
task shapes:fixtures
dotnet run -c Release --project scripts/shapes -- inspect-art assets work/shape-art 0x0163 0x0170 0x0172 0x0930
```

Alongside the footprint review PNG, generation writes `.geometry.png` and
`.geometry.json` review outputs. The PNG pairs source art with receiver faces:
green tops, blue X faces, amber Y faces, red unmapped pixels. The JSON identifies
each graphic and records provenance, silhouette fit, compatibility height and
mapped receiver counts. Real-map fixtures cover stacked merlons at
`3655,1216..1218`, the tavern arch at `3728..3730,1263`, oven pieces at
`3732..3735,1264`, and the `0x00D1` torch-to-floor path at `1511,1647,z20`.
They also check the exact opaque `0x0163` art pixels `(7,51)`, `(8,61)` and
`(10,72)`: signed inward jamb/upward sill normals, recessed positions, positive
facing and clear transmission from local `(12,5,12)`. Every bounded transparent
pixel in that sprite must remain open to its camera ray. A high receiver hit
percentage alone does not establish correct surface ownership or normals.

`scripts/enclosures/install.py` includes every shared shape source in its code
identity. After changing shared geometry or generated data, sync and rebuild a
matching enclosure archive before client captures. Coordinate client builds and
data replacement with concurrent lighting work. Full arbitrary primitive sets,
component-level provenance, broad hidden-surface authoring, authoritative movement
adoption and stair animation remain later stages of the contract above.

## 15. Version-2 material sheets

The reader accepts versions 1 and 2. The existing 735 definitions retain their
version-1 records; the ten reviewed tent/leaf definitions use version 2. Unknown
versions fail closed. Neither these records nor the new queries change legacy
collision, light/sort masks, structural metadata, authoritative movement or
default enclosure topology.

### 15.1 Polygon and material contract

Version 2 adds optional material `backlight`, an integer from 0 to 255, default
zero. It controls receiving light from the back face independently of RGB
segment transmission. Opaque materials keep zero backlight. The additive C# API
is `ShapeMaterial.Backlight`, with optional final constructor argument
`int backlight = 0`. Hits continue to expose `MaterialIndex`; callers use that
index to retrieve both coefficients. Geometry does not create proxy light sources.

A part may have `polygon`: three to eight integer `[X,Y,Z]` vertices defining a
finite, convex, coplanar, two-sided sheet. `polygonScale` is a power of two from
1 through 1024, default 1, specifying vertex units per fine XY/UO Z unit. Bounds
remain unscaled integers. The reader validates coplanarity, winding, convexity,
arithmetic limits and containment. Polygon sheets cannot also have a cell mask,
top plane or support policy. Their XY bounds may overhang the home tile, within
−88..110; world consumers must register actual bounds across every touched tile.

`ShapePart.Polygon`, `PolygonScale`, `IsSheet` and `HalfOpenEdges` expose this
description. Existing constructor arguments and hit fields remain compatible.
Intersection, signed normals, sweeps and RGB transmission use continuous planes;
they introduce no voxel side faces. Receiver/transmission queries allocate no
memory after geometry creation. `AppendColumn` skips polygon sheets instead of
inventing occupied intervals throughout their bounding boxes. They are not yet
an input to authoritative movement or room-column adoption.

Optional `halfOpenEdges: true` assigns optical boundary ownership using a fixed
isometric projection and directed edges. Coplanar adjacent parts and translated
placed panels attenuate once at exact seams/vertices; reviewed shallow folds
retain consistent ownership. Within one geometry, equal-material polygon edges
also deduplicate coincident crossings. Receiving and collision queries retain
closed boundaries. A coplanar point ray does not cross a sheet, and an outward
receiver ray avoids immediate endpoint self-attenuation.

### 15.2 Reviewed canvas and leaf families

The generic tent fitter is enabled for reviewed `0x0368..036F` art. Gray canvas
and long brown poles are separated offline. Bowed outer walls use measured ruled
bands; finite inner panels and folded/end pieces follow the art contour, keeping
real flap/hem cutouts. Repeated full panels share a 22-fine span and matching
depth profiles rather than scattered full-height strips. Canvas is collidable
and receiving in the opt-in geometry API, with RGB `(32,32,32)` transmission and
backlight 64; fitted wooden poles remain opaque with backlight zero. Existing
movement masks remain unchanged. Receiver coverage, transparent end corners,
band crossings and exact placed-panel seams have real-art fixture checks.

Only the matching `0x0CD4/0CD5` leaf crowns adopt the porous crown fitter. Its
four continuous facets infer shallow depth while preserving measured projection.
Occupied four-pixel cells merge into 69/68 finite parts; completely empty cells
remain optical gaps. Every opaque art pixel has a receiver, and 627/625 wholly
empty cells are checked open. About 21% of the receiving footprint covers fine
gaps inside occupied cells: RGB `(176,196,160)` transmission represents unresolved
porosity there, independently of backlight 96. These are noncolliding filtering
surfaces, **not filled canopy volumes**. Their hidden depth and coefficients are
marked `inferred`, not a physical reconstruction from one sprite.

Visible receivers still require the original sprite alpha. Consumers retain
the material index, sample each receiver at its own height, and handle transmitted
backlight without counting the receiver's own sheet twice. The matching barewood
`0x0CD3`, other leaf families and tent roofs retain their previous paths. The
reviewed thatch family in §17 is separate from those retained tent roofs. This coverage does not imply that every cloth or foliage
graphic now has detailed material geometry.

`task shapes` regenerates these ten records after the version-1 set.
`task shapes:test` includes polygon/material, allocation, version compatibility
and folded-edge ownership checks. `task shapes:fixtures` also runs the tent and
leaf real-art checks. Native tent controls verify the open `0x036C` corner and
backlit `0x036F` canvas. Controlled crown captures verify per-pixel receiving
against the generated texture; native lighting regression and performance
validation remain part of the consumer workflow.

## 16. Rough-stone wall courses and parapets

The reviewed rough-stone family `0x00C7/C8/C9/CA/CB/DC/DD/DE` uses generic masonry
corner and full-course prism fits. Geometry is generated per graphic, with no
location-specific flags or lighting exceptions. The original 745 geometry
records remain unchanged; eight later refinements replace only the effective
geometry of these graphics. Six graphics gain explicit definitions, while
`0x00CA/00CB` supersede their compatibility windows. The reader's normal last
geometry record wins rule applies. Existing masks, structure, default enclosure
calculation and authoritative movement retain their previous data and behavior.

Straight courses span all 22 fine cells along the wall. Depth and visual height
are fitted against fixed-anchor art, with silhouette IoU at least 0.93; corners
reuse the joined two-arm masonry template. This avoids both irregular inverse-art
voxel faces and a shortened post fit that would leave gaps between placed courses.
`0x00C7` fits two ten-fine arms at height 20; `0x00C8/C9` fit ten-fine straight
walls at height 20. Direct opaque receiver coverage is about 98%, and a one-pixel
fringe reaches all opaque pixels for those lower walls.

The three cap profiles keep broad top and side planes. `0x00DC/DD` fit four-Z
visual solids, while their legacy tiledata/structural height remains three;
`0x00DE` fits three Z. This inferred visual fit overlaps successive three-Z cap
placements by one Z for DC/DD. It does not change legacy stacking or support
heights. Cap receiver coverage with a one-pixel fringe is 100% for DC/DD and
98.4% for DE. The matching `0x00DF` post keeps its previously reviewed profile.

Arrow-loop sprites have opaque art inside their dark slits: transparency alone
cannot measure their hidden openings. The fitted ten-fine wall body retains the
existing six-fine nonpassable aperture at Z10..16. A perpendicular light ray
passes it, but the diagonal isometric view hits the opaque inner reveal or sill,
consistent with the art. Jambs, sill, lintel and ordinary wall bands remain
opaque; collision queries still reject traversal through the opening. These
profiles are marked `inferred`, not measured through-holes.

`task shapes:fixtures` includes 76 rough-masonry checks: fixed-anchor coverage,
unbroken course spans, corner air/arms, arrow-loop transmission and collision,
inner reveal/sill normals, and exact world light/view paths at the ruined tower.
The `0x051E` floor at Z35 remains a zero-thickness slab. It blocks descending
rays to the lower wall/ground, accepts light at its own surface endpoint, and
introduces no vertical face below itself. The reported hidden `0x00CA` pixel
and visible upper paver retain their exact independent receiver positions.
Neither this adoption nor the matching archive bake changes enclosure topology;
the lighting consumer remains responsible for choosing and clipping visible art.


## 17. Finite thatch roof planes, ridges and valleys

The reviewed `0x05A4/A5/A6/A7/A8/A9/AA/B1` family uses a generic finite roof
fitter. Four directional planes, two ridge orientations, a reentrant valley and
a ridge elbow share the observed three-Z-per-tile pitch. Topology is reviewed
against neighboring placed pieces; fitted dimensions use art only, with no map
location flags. Fixed-anchor silhouette fits calibrate one robust family height
(4.71875 Z for this asset set). Every slope and ridge uses the same unshifted
22-fine lattice; art fitting controls finite footprints without moving shared
planes. A bounded convex contour follows the opaque thatch edge.
This contour method is restricted to this solid, hole-free family; it is not
appropriate for cloth flap cutouts or porous foliage.

Each profile is closed by top, underside and outer edge facets, using the existing
version-2 polygon primitive. Parts have opaque, colliding, receiving thatch material;
there are 10–19 facets per graphic. The underside is offset vertically by half a
Z. This hidden thickness is an authored conservative approximation, so confidence
is `inferred` despite measured silhouettes and pitch. Internal slope joins do not
create vertical voxel faces. Finite overhangs extend beyond home tiles and must
participate in world spatial registration, optical queries and projectile sweeps.

Direct opaque receiver coverage is 99.4–100%; one-pixel fringe coverage is 100%
for this asset set. Vertical `TrySurface` queries return the actual top or underside
and signed analytic normal. At the reported `0x05A6` placement `(650,2190,26)`, the
point `(650.378,2190)` has modeled top Z33.352539 and underside Z32.852539, with
normals `(-3,0,22)` and `(3,0,-22)`. Both the truncated flash source Z30 and actual
Z30.884 lie below the roof. Receiving and shadow queries use their existing
incident-side bias to avoid fixed-point endpoint self-intersection.

Polygon facets retain their existing query contract: `SweepBox`, `Trace`,
`Transmission` and art/vertical surface queries operate on finite faces;
`TrySupport` and `AppendColumn` do not turn polygon meshes into walking support
or enclosing column volumes. The eight definitions append after all 753 previous
records without changing masks, structure, legacy room ceilings or unreviewed
roofs. The coordinated physics integration opts only Detailed roofs into finite
facet sweeps; ordinary statics, fallback roofs and authoritative mobile movement
keep their established paths.

`task shapes` regenerates the profiles; `task shapes:fixtures` includes
`thatch-fixtures`. Its real-art, front/back optical, finite box-sweep, overhang,
allocation and actual map0 joined-placement checks run without a client build.
The join regression also checks 4,683 coplanar overlaps and 9,366 grazing paths
above and below neighboring skins, in both directions. Vertical coverage alone
cannot detect a tiny step between independently fitted planes: the shared
lattice removes those steps without weakening roof opacity or receiver bias.
Native roof receiving, fireworks and performance remain the lighting/physics
consumer's separate validation step.

## 18. Exact roof solids and wall/eave assemblies

The version-3 reader retains versions 1 and 2. `ShapePrism` represents a convex
finite XY footprint between two rational height planes, rather than a collection
of quantized voxel faces. Coordinates use `ShapeGeometry.Unit = 1024` in local
fine XY and UO Z. Each plane `[a,b,c,d]` means
`z = (a*x + b*y + d) / c`. The footprint has three to eight vertices; its upper
and lower planes cannot cross. Exact signed planes drive ray intersections,
transmission, box sweeps, art receivers, support and occupied columns. Columns
round outward, and support rounds upward, so quantization cannot place a resting
body below the plane it collided with. Stable surface IDs identify analytic
faces independently of a pixel's rounded hit position.

`RoofGenerator` fits finite art outlines to directional slopes, ridges, folds,
valleys and flat templates. A family shares one height/pitch lattice; per-art
fitting controls its footprint and whole-course phase. Independently fitted
planes must not introduce tiny height steps at otherwise coplanar tile joins.
The original eight thatch profiles in §17 are superseded by equivalent prism
records on their established family lattice. Opaque roof skins are half a Z
thick. Canvas roof materials retain filtering and backlighting. Hidden thickness,
depth and assembly attachment are inferred, not measured physical dimensions.

The current append adds 999 roof graphics covering all 100,649 non-chimney map0
roof placements, plus 383 thin flat floor/paver graphics. Chimneys, architectural
ornaments and tiny roof-flagged art are excluded. Flat floor skins end at the
standing plane and extend half a Z below it; art height does not create a tall
slab. There are 2,143 geometry records for 2,133 graphics. All 761 preceding
records and the legacy masks/structure records remain byte-identical. The wider
coverage is inferred: silhouette fit and matching optical/collision queries do
not establish the hidden depth of every roof or resolve every unusual map join.

`roofPitch` marks authored roof/floor assemblies: absent means no assembly,
zero means flat, and a positive value is the tiled rise. `Shapes.RoofTileReach`
derives the collision search margin from actual authored overhangs, currently
two owner tiles. Lighting registers the same finite bounds. A prism's
`opticalGroup` merges touching, same-material pieces for transmission; a folded
skin attenuates once at its shared join while separated crossings remain separate.

`RoofJointCache` closes the visual mounting gap between a structural wall or
opening and an attached roof's underside. It clips each actual wall footprint
against finite roof prisms, using integer arithmetic and the same rational
planes. The roof's nominal datum must be within one tiled rise of the wall top
(one Z for a flat roof). A genuinely elevated roof stays detached. Openings
below the wall top remain open; movable doors do not manufacture a seal. These
invisible assembly solids participate in projectile collision and light
transmission, and never become painted art receivers. The cache serves both
consumers; no coordinate-specific building rule is used.

`task shapes:test` covers prism queries, strict version compatibility, assembly
attachment, material unions and allocation-free hot paths. `roof-fixtures` in
`task shapes:fixtures` checks real art, finite sweeps, support and actual placed
roof/floor profiles. Coplanar neighbor checks include grazing paths in both
directions; noncoplanar map placements are recorded separately. Native lighting
and performance tests remain necessary consumer checks. General mobile roof
walking and the default enclosure bake still use their established rules.


## 19. Reviewed stair treads and risers

Stair receiver adoption requires `Detailed && Ascent != "none"`, together with
surface/non-roof eligibility. This capability says that the finite tread, riser
and side planes have been reviewed; a stair name, silhouette fit or number of
parts alone does not. Existing signed surface hits supply the position, normal,
material and stable face identity. No new query API or graphic-specific consumer
rule is needed.

The appended pass contains 85 reviewed straight profiles and 175 explicit
fallback demotions. The old 2,143 geometry records, all purpose masks and all
structural records remain a byte-identical prefix. The total is 2,403 geometry
records for 2,133 graphics. Unsupported old templates retain their materials and
parts for compatibility, but `confidence: "fallback"` and `ascent: "none"`
prevent their unvalidated faces from replacing established rendering. Ambiguous
corners, decorative spirals, carpeted assemblies and open BoardBatten stairs
remain fallback. In particular, the 275 placed `0x03EE` corner pieces are not
mistaken for a straight two-tread flight: alternative wrapped-corner plateau
layouts share its outer silhouette and disagree about interior face ownership.
This pass does not close their hidden spaces or the BoardBatten gaps.

The fitter measures bounded constant-height runs along an exposed art edge,
using pixel centres and the fixed isometric anchor. The common solid families
have runs 7/8/7 fine units with tread tops at Z1.5, Z3.25 and Z5, rather than the
old integer Z1/Z3/Z5 template. Measured frontal examples in both axes calibrate a
material family. Its south/east counterpart rotates that same lattice only when
facing flags, finite silhouette and interior face review agree. Hidden rear
risers are inferred by that family rotation, not claimed visible in the art.
The fitting algorithm accepts two to eight bounded plateaus; there is no runtime
three-step assumption. The tall `0x43B4` and `0x43B5` art independently measures
six treads on runs 3/4/3/4/4/4. Their first tops are Z11.125 and Z1.375; their
highest tops are Z19.125 and Z9.375. The former's visible solid plinth is retained.
Neither tall graphic is placed in the scanned map0 statics.

Each reviewed tread is a closed finite `ShapePrism` from the visible solid base
to its fractional top. Shared `opticalGroup` values join touching same-material
pieces. Horizontal tops return +Z, true risers return their signed horizontal
normal, sides retain their actual planes and the base returns -Z. Optical rays,
sweeps and support use those same exact planes. Closing to the base is an
inferred property of these reviewed solid families, not a rule for suspended or
open stairs. For example, wooden `0x0739` art pixel `(14,52)` now hits local
`(14.5,22,1.25)` on +Y; the old fit hit Z1 on +Z. A lamp below Z1.5 can illuminate
that front while remaining below the tread. Authoritative movement, Bridge
support heights and physics source code are unchanged; animation remains future
consumer work.

Full map0 coverage scans 2,912,345 statics and counts 8,458 named stair placements
across 276 named definitions. Dynamic items, server decoration and other maps
are outside this denominator. Reviewed profiles cover 7,145 placements (84.48%):

| Material family | Reviewed placements | Fallback placements |
|---|---:|---:|
| Stone | 4,102 | 895 |
| Marble | 577 | 62 |
| Wood | 1,223 | 110 |
| Sandstone | 1,243 | 203 |
| Other families | 0 | 43 |

Reviewed placed directions are north 2,482, west 2,350, east 1,263 and south 1,050.
All reviewed map0 placements have three treads; the two six-tread and 16 reviewed
Eodon definitions have no map0 placements. Fallback counts remain explicit in
the per-graphic audit rather than being reported as missing art.

`stair-fixtures` in `task shapes:fixtures` checks all 260 refinements, with
3,908 assertions for signed art hits, fractional plateau heights, low/overhead
source paths, closed-base undersides, finite body sweeps, support limits and
allocation-free hot queries. It also writes a full-map placement audit grouped
by family, direction and tread count. Exact tangent rays intentionally do not
inflate the physical footprint: one-pixel art fringe ownership remains the
consumer's responsibility. Native direction/source screenshots and performance
measurements are separate consumer validation.


## 20. Two-axis stair corners and low masonry caps

The next append retains all 2,403 preceding records byte-for-byte and adds 42
reviewed square corner stairs plus five low masonry profiles. There are 2,450
geometry records for 2,138 graphics. The reader accepts `northwest`, `northeast`,
`southwest` and `southeast` ascent strings in addition to the cardinal values.
Query signatures, movement and physics source are unchanged. Stair consumers
still use `Detailed && Ascent != "none"` and actual signed hit normals; diagonal
ascent does not imply a diagonal riser plane.

A convex corner is the minimum of two independently measured cardinal height
profiles. Its five nonoverlapping XY prism pieces form nested square treads at
Z1.5, Z3.25 and Z5. Both exposed contours must agree before a material family
qualifies; hidden rotations require that same measured family lattice and their
own finite silhouette/fringe checks. The reported `0x0756` corner at
`(1462,1729,1)` previously kept a north-only fallback body. That body incorrectly
blocked the torch ray from fine `(32164,38082,8)` to the neighboring `0x0752`
tread at fine `(32172,38024,2.5)`. The corrected corner and receiving stair both
leave its incident-side path clear. No coordinate-specific rule is used.

These 42 definitions cover 439 additional map0 stair placements, bringing the
reviewed count to 7,584/8,458 (89.67%). All four diagonal directions are covered.
Wrapped/concave `0x03EE/0717`, rounded `0x0759..075D` and open BoardBatten pieces
remain explicit fallback; this pass does not fill their gaps.

The five `0x0060..0064` stone masonry pieces fit finite strip, L and post
primitives at the original art anchor. Depth is eight or nine fine units. Their
caps use fractional planes: `0x0063` has a Z6.25 body and a small inset first
capstone ending at Z6.75, rather than inflating the whole wall to cover that art.
Top, outer side and end faces retain distinct signed normals. These hidden solid
volumes are inferred; legacy structural heights and movement masks are retained.
Front/back source paths, finite sweeps and art ownership are checked separately
from silhouette IoU. The latter is 98.5–100%; all opaque art is within a one-pixel
receiver fringe except one of 2,591 pixels on the masonry L.

`corner-stair-fixtures` adds 2,917 checks for actual corner rays, fractional tops,
signed risers, two-axis joins, support, finite collision and allocation-free hot
queries. `low-masonry-fixtures` adds 74 receiver/material/front-back/cap checks.
Both run in `task shapes:fixtures`. The plaster family is outside this append:
its good receiver fit alone is insufficient to validate roof mounting seams.


## 21. Closed plaster panels and finite course attachments

The next append preserves all 2,450 earlier geometry records byte-for-byte and
adds seven closed plaster profiles: `0x0127`, `0x0130`, `0x0133`, `0x0136`,
`0x0137`, `0x0138` and `0x014A`. The result has 2,457 geometry records for
2,145 graphics. The raw art was reviewed individually: `0x0127` is a closed
L corner; the five tall straight pieces are opaque timber/plaster panels;
`0x014A` is an upper trim course. None is a door, window or opaque recessed
reveal. This classification does not follow merely from tile flags, an empty
aperture list or rectangular silhouette fit. Timber decoration is not resolved
into separate beam volumes, and hidden thickness remains inferred.

The existing bounded strip/L fitter measures depth five fine units, tall panel
tops at Z19.5, and trim at Z3, using the original art anchor. Geometry, signed
positions and normals are shared; movement masks and nominal structural heights
remain unchanged. Exact opaque receiver coverage is at least 97% for tall panels
and 92% for trim; all opaque pixels are within the established one-pixel fringe.
These are closed panel profiles, not permission to promote an arbitrary wall
containing an authored aperture.

A measured top can sit below a compatibility mounting datum. Two cached shared
attachment APIs seal only actual placed assemblies:

```cs
// Retained compatibility overload:
roofJoints.Get(wallStructure, roofGeometry, offset);
// Reviewed actual wall cap:
roofJoints.Get(wallStructure, wallGeometry, roofGeometry, offset);
// Reviewed wall cap and upper-course underside:
courseJoints.Get(lowerStructure, lowerGeometry,
                 upperStructure, upperGeometry, offset);
```

`courseJoints` is a `WallCourseJointCache`; both caches have `Clear()`. Offsets
are upper/roof origin minus lower/wall origin in fixed-point fine XY and UO Z.
A course's lower piece must be a Detailed wall/opening (or a reviewed Detailed
door under §23); its upper piece may also be a low trim. Lower low walls,
unsupported doors, decorative solids, filtering materials,
noncolliding materials, disjoint footprints and floating gaps are rejected.
Actual opaque, colliding cap/underside parts must overlap in finite XY, lie
within one Z of the lower nominal top, and leave a positive gap no higher than
one Z. Touching or overlapping faces need no course seal. Compound/L pieces are
clipped individually, preserving holes and open quadrants instead of filling
an enclosing hull. The roof overload uses actual opaque, colliding wall caps
near the nominal top and qualifying individual roof parts; it cannot borrow
Part0's material. The old three-argument overload and compatibility fallback
retain their existing behavior.

Attachments receive no light, create no art coverage, and supply no support.
They are invisible optical/collision volumes. Shared projectile sweeps use these
same finite attachments; ordinary statics retain their previous coarse physics
behavior. The collision envelope remains the solver's swept axis-aligned sphere
envelope. Movement and body stepping are unchanged. Client receiver/world
assembly adoption is owned and validated with the lighting consumer.

`plaster-fixtures` runs 98 receiver/generator assertions and 166 assembly
assertions in `task shapes:fixtures`, including real map mounts, the demonstrated
half-Z gaps beneath stacked trim, both empty doorway cells below their headers,
windows/arches/open doors, sloped/compound/translated caps, repeated stacks,
negative gaps, mixed materials, bidirectional optical and swept-envelope paths,
and warmed allocation checks. Twenty of 26 new material checks fail against the
previous isolated API. The legacy mixed-material output remains byte-identical;
the existing 160 prism/joint checks and C# 7.3 compile still pass. None of this
alone establishes that plaster adoption fixes a reported broad lighting stripe:
source attenuation and final screen ownership need native consumer evidence.

`Taskfile.yml` explicitly syncs `WallCourseJointCache.cs` to the client, ServUO
and ModernUO Shapes folders. Their SDK default compile globs include that file.
The shapes/enclosure tools and C# 7.3 compatibility project include shared shape
sources through wildcards; the shapes tool and compatibility project also
compile the shared physics caller so assembly tests exercise production code.

## 22. Closed dungeon wall receivers

The next append preserves the previous 2,457 geometry records byte-for-byte and
adds `0x0241..0244`, yielding 2,461 records for 2,149 graphics. Raw-art review
identifies two closed straight dungeon walls, a closed L corner and a narrow
post. They contain no authored doorway/window or opaque recessed reveal. The L
retains its open inner quadrant; the post does not become a full wall strip.
Stone blocks and hidden rear depth remain inferred solid geometry, rather than
individually modeled texture features. Movement masks and structures are unchanged.

`0x0241/0242` use a 6.75-fine strip and top Z22; `0x0243` uses a six-fine L and
top Z22.25; `0x0244` uses a seven-fine post and top Z21.75. The existing rational
box/L/post primitives return analytic signed top and side normals. The straight
family opts into quarter-fine depth fitting. Equal contour fits prefer greater
exact opaque art receiver coverage: depth6.5/top22 maps 2,722 opaque pixels,
whereas depth6.75/top22 maps 2,831. Existing families retain whole-fine defaults
and their previous output. No runtime API change or graphic-specific consumer
exception is required.

All four profiles have perfect sampled contour fits at the original art anchor.
Exact receiver coverage is 98.7% on each straight wall, 98.0% on the L and 97.9%
on the post; all opaque pixels map within the established one-pixel fringe,
with no false exact receiver coverage outside the art. These contour scores do
not establish normals or source visibility on their own: the fixtures check
those independently.

The reported Hythloth screen pixel `(686,880)` belongs to `0x0241` at
`(5918,31,44)`, art `(20,42)` in a 44×118 sprite. Its exact hit is local
`(20.5,22,18.5)`, world fine `(130205.5,693,62.5)`, normal `(0,+1,0)`. Four
reconstructed carried/static torch paths to that receiver remain blocked by
actual placed wall geometry. The receiver mask must follow opaque sprite alpha
and finite world visibility; an ambient rectangle over a buried wall is not an
alternative adoption path. Final screen ownership and visual correctness remain
part of native consumer validation.

`dungeon-fixtures` runs 262 assertions in `task shapes:fixtures`: the reviewed
258 receiver/source/finite/sweep/allocation checks plus four exact generator/data
checks. It covers 63 real translated wall-run joins, each at and on both sides of
the shared edge; signed top/X/Y sources; the empty L quadrant and finite post;
the exact reported pixel; serialization and the four placed torch paths. The
bounded map fixture is read from assets around `(5905,22)` with radius16. It does
not claim full map placement coverage. Source/API/physics remain unchanged, and
the matching full map0 bake retains asset/decoration input identity.


## 23. Rigid door leaves and version-4 art calibration

The next append preserves all 2,461 prior geometry records byte-for-byte and
adds 46 finite door profiles, yielding 2,507 records for 2,195 graphics. Reviewed
families are metal `0x0675..0680,0683..0684`, wood `0x06A5..06B4`, and reinforced
wood `0x06E5..06F4`: 23 closed/open pairs in all eight server facings. The complete
metal `0x0681/0682` pair remains fallback because `0x0682` has legacy nominal top
zero. Legacy purpose masks, structures, movement and ordinary body stepping are
unchanged. Adoption uses geometry capability, with no graphic/location rule in
the lighting consumer.

All 48 audited raw sprites depict opaque panels with no enclosed alpha opening;
`0x0684` has a Window tile flag but its raw art is a closed metal leaf, its
structure is Door, and it has no aperture. Handles and hinges are not modeled
separately. Hidden thickness, rear faces and the physical interpretation of
painted trim remain inferred rather than measured 3D ground truth.

### 23.1 A coherent family datum

Independent perfect sprite fits shrink and translate a door between closed and
open states. The adopted model instead uses one height, 22-fine span and thickness
per family, with bottom Z0:

| Family | Height Z | Thickness fine | Gap to nominal Z20 header |
|---|---:|---:|---:|
| Metal | 19.5 | 5 | 0.5 |
| Wood | 19.5 | 3.5 | 0.5 |
| Reinforced wood | 19.25 | 4 | 0.75 |

Height and thickness use robust quarter-unit medians of closed-panel art fits.
The long-axis hinge is a 22-fine lattice endpoint. Its thin-axis position stays
within that common section and is fitted to the open contour at one-eighth-fine
resolution. Every reviewed open is an exact 90-degree rotation of its closed
leaf about the same world hinge, accounting for the real server placement offset.
The finite physical leaf never shrinks to match a shorter sprite. All 23 vertex
sets agree exactly under those rotations and offsets.

A common rigid leaf without art calibration gives only about 0.94 aggregate
silhouette IoU. Version 4 stores the discrepancy explicitly as a positive
axis-aligned 3D affine mapping from art-proxy coordinates into physical model
coordinates. It does not alter physical query geometry to improve a silhouette.
The reader retains versions 1–3; the writer emits version 4 only for calibrated
records, preserving older encodings exactly.

```json
"artCalibration": {
  "source": [-256, 18688, 0, 22784, 22272, 19968],
  "target": [0, 18944, 0, 22528, 22528, 19968]
}
```

This excerpt is `0x06A7`'s calibration: each array contains
`[minX,minY,minZ,maxX,maxY,maxZ]` in integer fixed-point coordinates.
XY uses local unsigned fine units and Z uses UO height, both multiplied by 1,024. Signed sub-tile XY converts by adding 11 fine
units. Negative overhang is valid. Each axis must have positive span and scale
between one-quarter and four; invalid or unsupported records fail validation.

### 23.2 Physical receivers and visual camera space

`ShapeGeometry` exposes `HasArtCalibration`, read-only `ArtCalibration` and
`ArtProxyMin/Max`. Uncalibrated entries retain their existing fast query path.
For calibrated entries:

```csharp
bool TryArtRay(int width, int height, double pixelX, double pixelY,
               out ShapePoint from, out ShapePoint to);
bool TryProjectArtPoint(int width, int height, ShapePoint localModel,
                       out double pixelX, out double pixelY);
// On ShapeArtCalibration:
bool TryToModel(ShapePoint artProxy, out ShapePoint model);
bool TryToArtProxy(ShapePoint model, out ShapePoint artProxy);
```

Art coordinates are continuous pixel-edge coordinates: pixel `(x,y)` has centre
`(x+0.5,y+0.5)`. `TryArtRay` returns a finite physical-local segment; it makes no
alpha or occupancy assertion. Invalid dimensions, nonfinite coordinates and
points outside the frame return false. Exact `TryArtSurface` uses that same ray
core. `TryProjectArtPoint` maps physical-local points back into continuous art
coordinates; floor selects an alpha cell, and outside-frame projections return
false. The affine methods are unbounded by the frame or model bounds and fail
only on fixed-point integer overflow. Their stored arrays are cloned and public
bounds are values. All these hot queries allocate zero after warmup.

Hit positions and signed normals always belong to the physical solid. A camera
ray must first be expressed in art-proxy space, then transformed into model
space for the hit query. Compare visual depth in proxy space and return the
physical hit for lighting. Use proxy bounds and the original sprite projection
for alpha/view coverage; use physical bounds for optical transmission and swept
collision. Under anisotropic calibration, an ordinary physical camera direction
is not projection invariant. Unscaled isometric pixel deltas cannot reconstruct
calibrated receivers or fringe extensions correctly.

Some open physical leaves extend outside their home tile and outside legacy
Light rows: `0x06A6` has 37 fine² outside those rows and `0x06A8` has 71.5625 fine².
Even closed metal `0x0675` has a 22-fine² uncovered back band. A consumer adopting
these receivers must register actual physical optical bounds and query the finite
leaf, while removing its vacated legacy columns. An opaque enclosing box would
close valid passages. Visual proxy bounds remain separate from optical bounds.
No legacy mask data is rewritten.

### 23.3 Header attachments and projectile sweeps

`WallCourseJointCache` also accepts a Detailed measured Door as a lower cap with
a positive legacy nominal top. The existing finite rule still requires actual
opaque, colliding lower-cap/upper-underside overlap, both within one Z of the
nominal top and a positive gap no greater than one Z. Only the overlapping cap
is sealed. Shifted open leaves retain a clear doorway; disjoint or floating
headers, real holes, upper Door pieces, fallback leaves, and filtering or
noncolliding parts remain rejected. The visible leaf is not inflated.

The attachment is invisible, opaque and colliding, and neither receives light nor
supports a body. Roof-Door rejection and the old three-argument roof overload
remain unchanged. Shared projectile physics uses the same finite Detailed leaf
and header attachment, including non-Impassable open leaves and neighboring-owner
overhangs. Unsupported doors retain their old point-footprint path. This opt-in
does not change character movement or ordinary body stepping.

### 23.4 Reproduction and validation

`DoorLeafGenerator`, `DoorArtFitter` and `DoorHingeFitter` reproduce the reviewed
records from art and family rules during `task shapes`. `door-fixtures` in
`task shapes:fixtures` verifies all 46 shipped definitions and the exact retained
prefix, then runs 1,875 receiver/query, 99 assembly/world/projectile and 105
calibration assertions: 2,126 checks including 47 production data checks. The
fixture reads actual house statics from map0, adds both real closed/open server
placements, and tests all placed bodies plus finite course/roof joints. The two
excluded metal frames are tested as negative audit evidence and never installed.

Exact opaque hits inverse-project to their original alpha cells through both
public inverse paths. Minimum exact coverage is 98.76% on metal and 100% on wood;
all remaining opaque pixels fit the established one-pixel fringe. Maximum direct
inverse error is approximately 0.0066 pixels. Tests independently cover signed
front/back/top/underside planes, finite edges, exact rigid hinges, paired seams,
real gaps, outside-home optical bounds, mixed materials, compound/slanted headers,
translated joins, bidirectional rays/sweeps and zero warmed allocations. Existing
13,874 available geometries had byte-identical sampled art/ray/sweep results
against the previous API. Shared sources still compile as C# 7.3.

At the reported house, opaque `0x06A7` art `(15,81)` maps to physical local
`(15.1543,22,4.125)` with normal `(0,+1,0)`. The actual torch path from world fine
`(32912,37972,8)` is clear through the placed world and attachments. Private native
validation passed 412 client tests and 27 checks over 20 views: that front ROI
rose from ambient to +33.3, and wood/metal/reinforced closed/open/reclosed passage
controls passed. Broader consumer screenshots and matched performance remain
pending; this is not a performance approval.

Canonical promotion uses the exact private full map0 archive validated natively:
content ID `B96DCBD09CCBCEC8`, data SHA256 `148DA0FC485127235672869FBC9051E1CADFF1ABBDF4D87EABD218BF48DE196A`,
and source hash `B9814834A1CC8802DB957E024CF47403D5FF257D3C16609EAA4138F0CABF77D2`.
All 1,450 topology tables and the rebuild index remain byte-identical to the
previous dungeon4 archive; asset and decoration inputs are unchanged. Only the
geometry contract/content identity changes. No identity bypass is used.


## 24. Gable and eave fill

Classic gables are stacked 3-Z courses, or nothing at all on a side the classic view never
shows. The roof's finite skin sits 4 to 8 Z above its placed height (§18), so every gable and
many eaves had a stepped gap under the roof that light and projectiles passed through and the
model views showed. `Uohd.World.GableFill` builds the closing solid once for every consumer:

* **Where:** `../UltimateProtocol/shared/physics/GableFill.cs`, copied by `task shared:sync`
  to `Game/Physics/` in the client and `Server/Physics/` in both servers. It is not under
  `shapes/`, because `scripts/enclosures/install.py` hashes every `shapes/*.cs` file into the
  room archive's geometry contract. The fill does not change rooms, so it must not invalidate
  the baked topology.
* **Input:** a placed wall and a reader that lists the statics (and optionally the land
  height) of a tile. It is C# 7.3, uses integer arithmetic only, and is cached by the wall's
  graphic and its roofs' relative placements. A cache hit allocates nothing.
* **Eligible walls:** `wall` and `opening` pieces, and `lowWall` courses stacked on another
  wall. The piece must be its column's top wall piece within 48 Z (`GableFill.Reach`), with no
  floor or land at its crown. It must also stand at the outside of the roof canopy across its
  run: two tiles out on at least one side there is no roof of that storey. Partitions under the
  same roof on both sides are never filled. The run and section come from the structure's most
  common row and column of cells; posts are skipped.
* **Solid:** each opaque roof prism within the wall's thickness, and higher than its crown,
  closes the wall's section along the run the prism covers. The top is the prism's lower plane
  extended across the wall; the bottom sits 1/8 Z inside the crown. Where two roofs cover the
  same run, each keeps only where its plane is the lower one (coincident planes are kept once),
  so the solid meets the roof skin with no step or gap. The parts are convex `ShapePrism`
  solids in one optical group, with a dark, colliding material. `PartRoof` records the roof
  each part closes under.
* **Consumers:**
  * `SpherePhysics.ProjectileBlocked` sweeps projectiles against the fill of every wall near a
    roof;
  * the client's `OccupancyGrid` stamps it as light-blocking voxels in every view;
  * the 2:1 and perspective views draw its faces under the roofs that are drawn
    (WORLD_MODELS.md, "Walls reach the roof").

`GableFillTests` (client unit tests) cover the Trinsic hall's layout on the real shape data:
the bare west gable, including its window under the ridge; partitions, ground railings,
supporting walls and floors left unfilled; caching; and an optical ray stopped in the gap.
`RoofAssemblyTests` checks that projectile queries still allocate nothing after warmup.
