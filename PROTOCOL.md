# uohd: Sub-Tile Grid and Wire Protocol

This document specifies the uohd fine-positioning grid and every packet field uohd adds to the UO protocol. It's implemented identically in the client (ClassicUO, `client/`), ServUO (`server/`) and ModernUO (`serverv2/`). All multi-byte fields are big-endian, as in standard UO packets.

It replaces the earlier 16×16 grid, whose steps were 22/16 = 1.375 screen pixels. Rounding those to whole pixels made movement stutter in a 1-1-2 pixel pattern, uneven on either side of the tile centre, and with a different rhythm across tile seams.

## 1. The grid

A tile is 22 fine units on each axis. A position is the tile (`X`, `Y`) plus a signed sub-position (`subX`, `subY`):

- **Range:** `-11 ≤ sub ≤ +10`. `0` is the tile centre; `-11` is the tile's west (x) or north (y) edge.
- **Canonical seams:** `+11` isn't valid, because that point is `-11` of the next tile. Every point has exactly one encoding.
- **Absolute fine coordinate:** `tile × 22 + sub`. To split it back: `tile = floor((abs + 11) / 22)`, `sub = abs − tile × 22`.
- **Screen offset from the tile centre, in exact whole pixels:**

  ```
  dx = subX − subY
  dy = subX + subY
  ```

  One unit along a map axis is exactly (±1, +1) px. A full tile is (±22, +22), matching UO's 44×44 tile diamond. A mobile's drawn position is therefore always on a whole pixel. Mid-step interpolation rounds to the nearest pixel (`floor(v + 0.5)`), never truncates.
- **Constants:**

  | Constant | Value | Notes |
  | :--- | :--- | :--- |
  | Units per tile | 22 | Shared: `FineGrid.UnitsPerTile`; servers: `Mobile.FineUnitsPerTile`; client: `Constants.FINE_UNITS_PER_TILE` |
  | Range | `FineMin = −11`, `FineMax = +10` | |
  | Centre | `FineCenter = 0` | |
  | Manual step | 6 | `FineStepDefault` / `FINE_STEP` |
  | Precise (Alt) step | 2 | `FINE_STEP_PRECISE` |
  | NPC step | 6 | |
  | Minimum NPC wander | 3 | |

  Steps are even so a diagonal's half step on its minor axis is a whole number.

Mobiles and world items both carry a sub-position. Items default to the tile centre; a dropped item takes the drop request's sub-position. Teleports and `MoveToWorld` reset mobiles to the centre.

## 2. Directions

- **Facing:** `fineFacing` is `0..15`, clockwise from **north**, where north (map −Y) is **screen up-right**.
  - East is screen down-right, south screen down-left, west screen up-left.
  - Screen bottom is SE, legacy direction 3 ("Down"), which is fine facing 6.
- **Legacy direction:** `direction = fineFacing >> 1`. An odd facing sits between two legacy directions and maps to the counter-clockwise one. If game code changes `Direction` without a fine move, `FineFacing` falls back to `Direction × 2`, so the two never disagree.
- **Art direction:** a 16-direction sprite or 3D pose is `dir16 = (fineFacing − 6) & 15`, so dir16 0 faces screen bottom and dir16 counts clockwise on screen.
- **3D turntable angle:** `−dir16 × 22.5°` (SKELETAL_RENDERER.md).
- **Classic 8-direction art:** uses `direction` with ClassicUO's existing `GetAnimDirection` mirroring.
- **Running:** the legacy `Direction.Running` bit (0x80) still carries it.

## 3. Steps

A move request names a 16-way direction `d` and a step size `s` in fine units (1..22; 22 is a full tile). With `(ax, ay)` the unit delta of legacy direction `d >> 1` and `(bx, by)` that of the next legacy direction clockwise:

```
even d:  (dx, dy) = (ax × s, ay × s)
odd d:   (dx, dy) = ((ax + bx) × s / 2, (ay + by) × s / 2)     (integer division, truncating)
```

The new sub-position is `sub + d` per axis.
- **Entering the next tile:** if the result is below −11 or above +10, the step enters the next tile on that axis, and `sub` wraps by ±22. A diagonal step crosses at most one tile edge per axis, so the tile step itself may be cardinal.
- **Footprints:** every step, whether or not it changes tile, is swept against footprints at each fine point it passes (section 6). A step that changes tile is also subject to the normal tile movement rules.
- **Timing:** a step costs the normal tile move delay × `s / 22` (integer division, at least 1 ms). A turn costs the unscaled turn delay. The client interpolates a fractional step over its whole scaled duration; a whole-tile step finishes one frame early, as in classic UO.

The grid, headings, step deltas and timing are implemented once in `shared/movement/` (`FineGrid`, `FineDirection`, `MoveTiming`).
- **Turning:** a request whose direction differs from the current fine facing only turns, as in classic UO.
- **Walking backward** keeps the requested facing for turns, timing and replication. For a stride, compute the displacement and check collisions using `d XOR 8`. The reverse bit belongs only to the request. Observers use the signed position change and unchanged facing to interpolate the stride.

Client prediction and the servers use these exact formulas.

## 4. Client → server packets

The byte layouts in sections 4 and 5 are implemented once in `shared/movement/ClassicWire.cs`
(field sets in `ClassicWireFields.cs`). A connection's layout is a `ClassicFraming`:

| Flag | Meaning |
| :--- | :--- |
| `Extended` | UOHD framing (the `0xBF`/`0x0085` offer, or explicit configuration): the fine fields below are present |
| `ContainerGrid` | 6017+ clients: `0x08` carries the container grid byte |
| `HighSeas` | 7090+ clients: standalone `0xF3` is 26 bytes (24 in Stygian Abyss) |
| `NewEquipment` | 7.0.33.1+ clients: every `0x78` equipment row carries a hue |
| `Bundled` | The record is a `0xF3` inside a `0xF7` list |

Without `Extended` the fine fields are not sent; a reader then takes sub-position 0, model 0 and
fine facing `0xFF` (none), and a `0x02` as a 22-unit step in the legacy heading. Fixed-size
packets must be exactly their selected length. A failed read or write reports nothing and writes
nothing.

| Packet | Direction | Standard | UOHD |
| :--- | :--- | :--- | :--- |
| `0x02` Move request | C→S | 7 | 9 |
| `0x08` Drop item, before 6017 | C→S | 14 | 14 |
| `0x08` Drop item, 6017+ | C→S | 15 | 17 |
| `0x22` Resync request | C→S | 3 | 3 |
| `0x20` Player update | S→C | 19 | 22 |
| `0x21` Move reject | S→C | 8 | 11 |
| `0x22` Move acknowledge | S→C | 3 | 5 |
| `0x77` Mobile moving | S→C | 17 | 20 |
| `0x78` Mobile incoming | S→C | variable, at least 23 | variable, at least 26 |
| `0xF3` World object, Stygian Abyss | S→C | 24 | 24 |
| `0xF3` World object, High Seas, standalone | S→C | 26 | 31 |
| `0xF3` World object, High Seas, inside `0xF7` | S→C | 26 | 26 |

### 0x02 Move request: 9 bytes (standard 7 + 2)

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0x02` |
| 1 | byte | Legacy direction (`fineDir >> 1`), 0x80 = running, 0x40 = walking backward when advertised |
| 2 | byte | Sequence |
| 3–6 | uint32 | Fast-walk key |
| 7 | byte | **Step size**: fine units, 1..22 |
| 8 | byte | **Fine direction**: 0..15 |

### 0x08 Drop item (6017+): 17 bytes (standard 15 + 2)

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0x08` |
| 1–4 | uint32 | Item serial |
| 5–6, 7–8 | uint16 | X, Y |
| 9 | sbyte | Z |
| 10 | byte | Container grid index |
| 11–14 | uint32 | Container serial (`0xFFFFFFFF` = ground) |
| 15 | sbyte | **subX**, −11..+10 (ground drops) |
| 16 | sbyte | **subY** |

### 0x08 Drop item (before 6017): 14 bytes (unchanged)

This form has no grid byte and no fine fields: the container serial follows Z directly.

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0x08` |
| 1–4 | uint32 | Item serial |
| 5–6, 7–8 | uint16 | X, Y |
| 9 | sbyte | Z |
| 10–13 | uint32 | Container serial (`0xFFFFFFFF` = ground) |

### 0x22 Resync request: 3 bytes (unchanged)

The client's request stays the classic 3 bytes, `22 00 00`, in every framing. Only the server's
0x22 changes, so a reader must know the direction to size a 0x22.

## 5. Server → client packets

### 0xBF / 0x0085 UOHD movement protocol offer: 6 bytes

After accepting game-server login and enabling compression, a UOHD server sends
`BF 00 06 00 85 01` before the initial character list (`0xA9`). The final byte
identifies the version of the packet layouts in sections 4 and 5. A client
that understands version 1 selects those layouts for the game connection.
The server already uses these layouts, so no reply is required. A tile-based
client can use the same wire format with full-tile requests and ignore the
sub-tile fields on receive. Standard shards omit the offer. Legacy UOHD
shards can still use explicitly configured framing.

### 0xBF / 0x0086 UOHD movement policy: 6 bytes

After the framing offer and before the initial character list, the server sends
`BF 00 06 00 86 <flags>`. Bit 0 of the flags byte allows
fractional steps and odd (16-way) headings for players. Bit 1 allows walking
backward in either movement mode. Bit 2 allows creature flight.
Other bits are reserved. With flight off the bytes are `03` for fractional
movement and `02` for whole-tile movement. With flight on they are `07`
and `06`. Clients must omit the reverse bit for older offers (`00`, `01`) and standard shards.
The policy applies to the connection and leaves the UOHD packet layouts intact.
A client that receives a legacy framing offer without this policy retains its
existing movement preference. A new client resets the policy on reconnect.

In whole-tile mode the client requests 22 units and an even heading. The server
rejects fractional steps and odd headings, and centers the player before world
entry. Jumps land on tile centers within their permitted reach. NPC movement and
item sub-positions continue to use their existing rules.

Servers read the option at startup and default to whole-tile movement. Set
`SubTileEnabled=true` in ServUO's `Config/Movement.cfg`, or
`"movement.subTileEnabled": "True"` under `settings` in ModernUO's
`Distribution/Configuration/modernuo.json`, to enable fractional movement.
Restart the server after editing the setting.

### 0x20 Player update: 22 bytes (standard 19 + 3)

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0x20` |
| 1–4 | uint32 | Serial |
| 5–6 | uint16 | Body |
| 7 | byte | Graphic increment |
| 8–9 | uint16 | Hue |
| 10 | byte | Flags |
| 11–12, 13–14 | uint16 | X, Y |
| 15–16 | uint16 | Server ID |
| 17 | byte | Direction |
| 18 | sbyte | Z |
| 19 | sbyte | **subX** |
| 20 | sbyte | **subY** |
| 21 | byte | **fineFacing** |

### 0x21 Move reject: 11 bytes (standard 8 + 3)

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0x21` |
| 1 | byte | Sequence |
| 2–3, 4–5 | uint16 | X, Y |
| 6 | byte | Direction |
| 7 | sbyte | Z |
| 8 | sbyte | **subX** |
| 9 | sbyte | **subY** |
| 10 | byte | **fineFacing** |

### 0x22 Move acknowledge: 5 bytes (standard 3 + 2)

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0x22` |
| 1 | byte | Sequence |
| 2 | byte | Notoriety |
| 3 | sbyte | **subX** after the step (authoritative) |
| 4 | sbyte | **subY** |

If the authoritative sub-position differs from the client's prediction for that sequence, the client treats the step as rejected and resyncs.

### 0x77 Mobile moving: 20 bytes (standard 17 + 3)

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0x77` |
| 1–4 | uint32 | Serial |
| 5–6 | uint16 | Body |
| 7–8, 9–10 | uint16 | X, Y |
| 11 | sbyte | Z |
| 12 | byte | Direction |
| 13–14 | uint16 | Hue |
| 15 | byte | Flags |
| 16 | byte | Notoriety |
| 17 | sbyte | **subX** |
| 18 | sbyte | **subY** |
| 19 | byte | **fineFacing** |

### 0x78 Mobile incoming: variable (+3)

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0x78` |
| 1–2 | uint16 | Packet length, the whole packet |
| 3–6 | uint32 | Serial |
| 7–8 | uint16 | Body |
| 9–10, 11–12 | uint16 | X, Y |
| 13 | sbyte | Z |
| 14 | byte | Direction |
| 15–16 | uint16 | Hue |
| 17 | byte | Flags |
| 18 | byte | Notoriety |
| 19 | sbyte | **subX** |
| 20 | sbyte | **subY** |
| 21 | byte | **fineFacing** |
| 22 | | Equipment rows (19 without the UOHD fields) |

Each equipment row is a uint32 serial, a uint16 graphic and a byte layer, then the hue:

- **New format (7.0.33.1+):** the uint16 hue always follows, and the graphic is the full 16 bits. A row is 9 bytes.
- **Legacy format:** the hue follows only when the graphic's high bit (`0x8000`) is set; the graphic is the low 15 bits. A row is 9 bytes with a hue, 7 without, and a graphic of `0x8000` or above can't be sent.

A zero serial (4 bytes) ends the list and the packet: the shortest packet is 23 bytes, or 26 with
the UOHD fields. Servers skip a layer already sent, but the format allows repeats and a reader
keeps them. `ClassicWire` writes the header with a zero length, then rows and the terminator, and
`FinalizeMobileIncoming` checks the whole packet before it writes the length. A received packet
is valid only when its declared length is its actual length and the terminator ends it exactly.

### Remote movement playback

ClassicUO and Godot use `shared/movement/RemoteWalk.cs` for extended `0x77` and
`0x78` updates to other players and NPCs. The observer's own walking preference
does not affect playback. Each stride starts at the last queued pose and includes
the signed offsets on both ends. A change of tile can be a single fine unit.

On deck, hull movement shifts the walk queue's tile coordinates and preserves
its fine offsets. A matching `0x78` equipment refresh leaves that queue intact.
A changed `0x78` pose places the passenger directly when the deck turns.

### 0xF3 World object

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0xF3` |
| 1–2 | uint16 | `0x0001` |
| 3 | byte | Type: 0 item, 1 mobile, 2 multi |
| 4–7 | uint32 | Serial |
| 8–9 | uint16 | Graphic |
| 10 | byte | Graphic increment |
| 11–12, 13–14 | uint16 | Amount, second amount |
| 15–16, 17–18 | uint16 | X, Y |
| 19 | sbyte | Z |
| 20 | byte | Direction or light |
| 21–22 | uint16 | Hue |
| 23 | byte | Flags |
| 24–25 | uint16 | High Seas only: reserved, 0 |
| 26 | sbyte | **subX** (UOHD, standalone High Seas only) |
| 27 | sbyte | **subY** |
| 28–29 | uint16 | **Model ID** (0 = draw from art; 1–3 reserved for retired cube/sphere/barrel) |
| 30 | byte | **Fine facing** (`0xFF` = none) |

- **Stygian Abyss:** 24 bytes, offsets 0–23. It never carries the UOHD fields.
- **High Seas, standalone:** 26 bytes, or 31 with the UOHD fields.
- **High Seas, inside `0xF7`:** 26 bytes in every framing. A `0xF7` reader can't size a longer record, so the UOHD fields aren't sent.

A reader without the fields takes sub-position 0, model 0 and fine facing `0xFF`.

### Engine discrepancies the shared codec settles

These were found while writing `ClassicWire`. All four engines (`ClassicUO`, `ServUO`, `ModernUO` and `Godot-Ultima-Online`) now consume `ClassicWire`.

- **ServUO pre-6017 `0x08`:** `DropReq` read a grid byte at offset 10 and the container serial at 11–14. The 14-byte form has no grid byte, so the serial is at 10–13.
- **ClassicUO Stygian Abyss `0xF3`:** `UpdateItemSA` always read the High Seas word at offset 24. A 24-byte packet ends at offset 23, so the word must be read only in the High Seas form.
- **ModernUO `CreateWorldEntity` / `SendBatchEntities`:** `CreateWorldEntity` returned the buffer's length, not the bytes written, when the buffer already held a packet. `SendBatchEntities` took a single span before its loop and wrote every entity into it, then advanced past bytes it never wrote. Each bundled record needs its own span at the builder's current position and its own written length (26 bytes, without the UOHD fields).

### 0xFE Physics body state (uohd): 35 bytes

ModernUO and ServUO send this snapshot after the ordinary world item. ClassicUO
matches the serial and advances the same fixed-point simulation. The server
owns the item's location and sends corrections on impacts, at rest and during
motion. Item pickup or removal ends the simulation. No client message can
assign a body position or velocity.

| Offset | Type | Field |
| :--- | :--- | :--- |
| 0 | byte | `0xFE` |
| 1–4 | uint32 | Item serial |
| 5–28 | int32 × 6 | X, Y, Z, VX, VY, VZ in physics units (velocities per 50 ms tick) |
| 29 | byte | Flags: 1 grounded, 2 asleep, 4 upright |
| 30 | byte | Shape 0 sphere, 1 box, 2 barrel, 7 cube gift, 8 long gift, 9 tall gift |
| 31–32 | uint16 | Yaw (65536 = one turn) |
| 33–34 | int16 | Yaw rate per tick |

Physics units are fixed-point tiles with **One = 90112 per tile** (22 × 4096), so a fine unit is exactly 4096 and a body's sub-position is `floor(offset / 4096)`. Positions are relative to tile centres (`tile × One`). Sines use their own scale, `TrigOne = 65536` (`shared/physics/SpherePhysics.cs`).

The body origin is the bottom centre. Yaw runs from east toward south.
Shapes 3 through 6 belong to fireworks and are invalid in this packet.
Ordinary airborne drops keep their existing art and use a rolling sphere
for contacts. Wrapped gifts have separate box footprints and can be kicked
after coming to rest.

| Item | Graphic | Hue | Length × width × height in tiles |
| --- | --- | --- | --- |
| `PhysicsGiftCube` | 0x46A2 | 0x21 | 0.75 × 0.75 × 0.75 |
| `PhysicsGiftLong` | 0x46A5 | 0x48F | 1.10 × 0.60 × 0.45 |
| `PhysicsGiftTall` | 0x46A6 | 0x53 | 0.60 × 0.60 × 1.00 |

Coal (`0x19B9`, hue `0x965`) uses sphere contacts. A stack travels as one
world item until its first floor impact. The server retains the original
serial for one rock, creates one item for each remaining unit and sends the
individual world records and body snapshots. This works for drops on foot
and in flight. The ground drop limit is 100 rocks per release. If splitting
would exceed the shard's 256 moving bodies, the stack stays whole and keeps
its full amount.

### Items and light sources: sent from further away

Items on the ground (doors, signs, lamp posts, furniture, multis) are sent from
32 tiles, further than mobiles (the update range, 18 to 24). A large window, a
zoomed-out view or the 3D camera shows well past 24 tiles, and doors popped in
on screen. An item whose tile data has the light-source flag goes out 6 tiles
further still (38), so its light reaches the screen before the lamp itself
does. The client keeps an item until it is that far away (`Constants.ITEM_VIEW_RANGE`,
`Constants.LIGHT_RANGE_MARGIN`; at least its view range). Mobiles keep the
update range. The packets are unchanged; only the ranges differ.

- ModernUO: `Core.ItemUpdateRange` (32) and `Core.LightRangeMargin` (6). A
  mobile's moves, `SendEverything` and `ClearScreen` search
  `Core.MaxItemUpdateRange` (38) for items. A multi goes out 4 tiles past
  items; a custom house by half its size, up to 38.
- ServUO: items go out to the larger of the client's update range and
  `Core.ItemUpdateRange`, lights 6 further. Moves search `GlobalRadarRange` (40),
  which covers them; multis add half their size, up to 39.
- Room tables (section 11) go out as far as items, plus the light margin.

### Distant fixtures (0xBF / 0x0089, version 1)

ClassicUO requests extra scenery while flying or using perspective. It sends
`view:cache` via the animation request (0x12, selector 0xC7) on entry and every
5 seconds, and `view:near` after 30 seconds out of perspective or flight.
A subscription expires after 12 seconds
without renewal. ModernUO and ServUO send only visible ground doors, lights
and signs within 252 tiles normally or 412 tiles during creature flight.
This includes a margin beyond the 240 to 400 tile draw radius.
The client retains previously delivered fixtures up to 508 tiles from the
viewer during a subscription. The shard withdraws hidden, deleted or changed
fixtures outside the discovery radius and sends no new records there.
The original `view:far` subscription still withdraws at the discovery radius.
Mobile, inventory and interaction ranges stay unchanged.

Each batch begins with `BF`, the total byte length (u16), `00 89`, version
(u8) and map ID (u8). The rest is 1–128 standalone 31-byte extended
`0xF3` item records. A zero graphic withdraws the corresponding distant
fixture. Ignore stale maps and withdrawals for inventory or equipment.
The two streams share item serials and overlap by six tiles so a nearby
door stays present when the viewer moves away.

The server checks tracked fixtures every 200 ms, scanning newly entered
strips of land as the viewer moves and refreshing one 16-tile strip per
tick for newly placed objects. A steady view sends no unchanged records.

## 6. Shapes and footprints

The shape file describes each piece of art (SHAPES.md); this section is the part the protocol depends on, its footprints. Impassable items whose base doesn't fill their tile (walls, posts, trees, statues) list the fine cells they stand on. `shared/shapes/shapes.jsonl` is generated from the art by `task shapes`; `shared/shapes/shapes.overrides.jsonl` holds hand fixes. `task shared:sync` ships both to all three codebases.

- **Format:** JSON Lines with `//` and `/* */` comments, one record per item (a record may span lines). `Shapes.cs` reads it with its own small JSON reader, the same way in all three codebases.
  - `id` (`"0x00C8"`), and informational `name`, `rule` (`extruded` or `edge`) and `kind`.
  - `volumes`: each has `for` (any of `collide`, `light`, `sort`; all three when absent) and its cells, either `cells` (22 hex rows, subY −11..+10 north to south, bit `subX + 11` blocked) `box` (`[x0, y0, x1, y1]`, signed sub-positions, inclusive) or `circle` (`[x, y, r]`: the cells within radius `r` of sub-position `(x, y)`, `d² ≤ r(r + 1)` as a body's disc). The generator gives trees, stumps, lamp and sign posts, barrels, kegs, pillars and columns a `collide` circle where their art meets the ground, so bodies slip around them; their `light` and `sort` volumes keep the cells. Volumes for one purpose add up; an empty one (`"cells": []`) means the item doesn't count for that purpose. An optional `z` (`[low, high]`, relative to the item) is reserved; tiledata's height applies.
  - `seat`: where a sitter may be: within `width` cells of `path` (a polyline of signed sub-positions; one point for a chair), `z` above the item, facing one of `facings` (fine facings). Read and clamped by `Shapes.Seat`; not yet used by movement.
  - **Overrides** are read after the generated file and replace only the purposes (and seat) they give; `"drop": true` removes an item, which then fills its tile again.
- **Purposes:** movement on both sides uses `collide`, the client's 3D lighting `light`, and draw order `sort`. An item with no footprint for a purpose fills its whole tile for it.
- **Rules** (`Shapes.cs`):
  - **Body:** a mobile's body is a disc of fine cells around its position. A cell at distance `d` from the body's cell is inside when `d² ≤ r(r + 1)`, so radius 1 is a 3×3 square.
    - **Players:** radius 6 on foot, 8 mounted (`Shapes.BodyRadius`, `MountedBodyRadius`; the servers' `Mobile.FineBodyRadius`). The client predicts its own steps with the same radius, mounted when the player has a mount-layer item.
    - **Creatures:** an AI tile move (pathing, pursuit) uses radius 0 (`TileMoveRadius`), a point, as the classic tile rules do, so creatures can still pass a wall corner diagonally where those rules allow. Idle wander drifts use the full radius.
  - **Overlap:** a body's overlap at a point is the number of obstacle cells inside its disc, on its tile and on each neighbouring tile the disc reaches. It counts impassable items that overlap the body vertically:
    - an item with a collision footprint counts its footprint cells;
    - an item without one, on a neighbouring tile, counts that whole tile's cells;
    - an item without one on the body's own tile counts 0, because tile movement rules have already allowed the body there.
  - **Sweep:** a step of `(dx, dy)` fine units is checked at every point it passes, not just where it lands, so it can't skip a footprint thinner than the step or leave a tile through a wall standing on it. With `n = max(|dx|, |dy|)`, point `k` (1..n) is the start plus `(dx × k / n, dy × k / n)` (integer division, truncating) in absolute fine coordinates, split back into tile and sub-position (section 1). Points on either side of a tile seam are checked against their own tile.
  - **Escape:** no point's overlap may exceed the overlap at the point before it (the first point's, at the step's start). A clear body stays clear. A body already inside a footprint (a door opened onto it, a teleport) may move out of it, or along it at the same depth, but never deeper, and never into another obstacle after leaving the first. (Until 2026-11-14 each point had to be strictly shallower than the start, so a body in an opened door could get stuck.)
  - **Tile steps:** on the tile a step enters, impassable items with a footprint don't block the classic tile check; the sweep has checked them, with the body's radius. A point body (radius 0, an AI tile move) sweeps only a line, which could thread a table's tile between its footprint's cells, so its steps take the classic tile check in full.
  - **Draw order:** a body is drawn behind an item on its own tile when any of the item's sort footprint cells is nearer the viewer (larger `x + y`, screen depth) within the body's screen columns (`|(x − y) − (subX − subY)| ≤ 7`). So a south-edge wall hides a body north of it, a north- or west-edge wall doesn't hide a body at the tile centre, and a post hides a body only from directly behind.
  - **Pathfinding:** NPC route planning uses whole tiles.

## 7. Saves

Items store their sub-position as two sbytes: ServUO `Item` version 16, ModernUO `Item` version 13. Older saves held a packed 16-grid byte, which is converted on load by `sub = clamp(round((v − 8) × 22 / 16), −11, +10)`, rounding halves to even, centre to centre (`FineGrid.FromLegacySub16`). Mobiles don't persist a sub-position.

## 8. Client-side only (no wire fields)

- **Art system:** which art draws a mobile (3D model, 16-direction sprite or classic sprite) is decided per mobile on the client, from the same position and facing. The options are under Options → Video → Character Art.
- **Sub-tile movement option:** Options → General (and UOHD) → "Sub-tile movement", profile `SubTileMovement`, default on. Off, the player's own steps are classic: 8 directions, 22 units, tile centre to tile centre (`FineGrid.ClassicStep`). From off centre it takes one or two ordinary fine steps back onto a centre, so the servers see only legal section 3 steps. Other mobiles still move on the fine grid.
- **Locomotion:** walk and run poses are phase-locked to Euclidean distance on this grid. Each clip's measured stride (in metres) is converted to tiles at 0.713 m per tile, and the poses are retimed for constant planted-foot speed (SKELETAL_RENDERER.md §5.4).

## 9. Not adopted from the earlier proposal

- **32-way directions.** Movement stays 16-way to match the art; a 32-way facing for 3D turning can come later as a facing-only field.
- **Packing sub-position, run and direction into one `uint16`.** Separate signed bytes are clearer, and run stays in the legacy direction byte.
- **A speed field on 0x77.** Remote mobiles are interpolated from their steps.
- **An extended 0x6E** (blend times, upper-body overrides). The renderers don't support them yet; it would be a separate proposal.
- **Its direction table.** It placed north at screen up-left and screen bottom at SW (90° off), which would have turned every 16-direction sprite and 3D model the wrong way.

## 10. Seeded physics fireworks (`0xBF`, subcommand `0x78`, version 2)

`WandOfPhysicsAndLighting` is an administrator-only constructible item on both servers, with unlimited uses, no loot/crafting entry and no damage. Double-click it in your pack or hand and target ground, art or an object within 12 tiles. There is a 600 ms use interval and a limit of 16 simultaneous flights. The shell uses the shared shapes' collision footprints, land, static and multi floors/ceilings, and dynamic items. Indoor launches lower the apex and shorten flight time. A shell has a 50% explosion roll per collision tick, with an eight-second safety fuse. The explosion emits a brief large light and exactly 25 physical sparks; each spark independently samples a lifetime from a truncated power-law density proportional to `t^-2`, between 0.5 and 5 seconds (quantized to 50 ms ticks). On expiry it burns out with 25% probability or becomes a stationary, same-colour small light explosion with 75% probability. These secondary flashes last 200 ms, light a two-tile radius (the main flash reaches about five tiles), and produce no further sparks. All lifetimes and expiry rolls consume the shared seeded stream.

The server chooses one seed when launching. `FireworkBurst` in the canonical `shared/physics/SpherePhysics.cs` owns the xorshift32 stream, palette, bounce rolls, spark velocities, colours and lifetimes. The shared fixed-tick solver (`SpherePhysics.cs` + `WorldPhysicsCollider.cs`) advances each body at 50 ms, sweeping against packed 3D world/prop models (`shared/worldmodels/`, `models.bin` `UOWM` v1) when loaded, falling back to `shared/shapes/` collision footprints and `ShapeGeometry` otherwise, and reflecting along the true isotropic 3D hit normal. Dynamic ground items supply their fine `SubX`/`SubY` offsets to both movement and projectile queries. Client sprites and their coloured lights interpolate the same simulation. These are local transient effects, not world items or per-particle `0xFE` updates.

Authored roofs and flat roof/floor skins use shared finite geometry for projectile sweeps, including sloped tops, undersides and eaves extending beyond their owner tile. The search margin comes from their actual authored bounds. Attached wall tops and roof undersides share invisible joint solids, so a rocket cannot enter a building through a gap introduced by the classic art anchors. The same geometry receives and blocks light; genuinely detached roofs remain open. Other statics and roofs without detailed profiles retain their existing footprint and tile-height collision rules. This changes local collision geometry, not the seeded-firework wire format.

Server → client messages use the ordinary variable-length `0xBF` header, uint16 subcommand `0x0078`, then:

| Field | Type |
| --- | --- |
| Version | byte, `2` |
| Mode | byte: `0` launch/checkpoint, `1` requested correction |
| Flight ID | uint32 |
| Launch seed | uint32 |
| Elapsed simulation ticks | uint32 |
| State checksum | uint32, FNV-1a over tick, RNG state, palette and live particle state |
| Launch X, Y, Z, VX, VY, VZ | int32 × 6, physics units as in `0xFE` |

Mode 0 is **47 bytes including the packet header**. It is sent at launch, once per second and on completion. Late observers replay the original launch to its current tick. Existing observers compare the saved checksum at that tick (including when local prediction is ahead). Normal packets contain no bounce decisions or spark outcomes.

A checksum mismatch is logged on the client and requests a correction: client → server `0xBF`, length **9**, subcommand `0x0078`, uint32 flight ID. Only observers of that flight on the same map can request it, at most once per ten ticks. Completed flights remain available for corrections for one second.

Mode 1 appends uint32 current RNG state, uint32 palette index and 27 fixed particle slots (shell, flash, 25 sparks). Each slot is uint32 remaining lifetime, uint32 hue, byte shape (`3` shell, `4` spark, `5` main flash, `6` spark flash), then int32 × 6 position/velocity. A spark flash reuses its original spark slot. It is **946 bytes total**. The client replaces its state at that tick and resumes deterministic prediction. No seed is derived from a local clock, runtime `Random`, rendering frequency or particle creation order. Version 2 changes the seeded simulation and requires matching client/server builds. Its maximum age is 264 ticks (13.2 seconds), including the shell fuse, longest spark lifetime and final flash.

Offline visual fixtures: `scripts/shots/fireworks.json`, using per-shot `firework_seed`, `firework_target: [x,y,z]` and `firework_tick` (`-1` freezes three ticks into the explosion; other negative values select the number of ticks since the explosion). Run it with the screenshot harness's `UOHD_SHOTS`/`UOHD_SHOTS_OUT` environment variables. Existing baseline shots are retained unchanged.

## 11. Enclosure room boxes (`0xBF`, subcommand `0x79`, version 2)

This is a topology-only extension. Geometry is computed locally by the shared
column builder from identical inputs. Version 1's geometry-bearing chunk format
is unsupported. No fields are appended to classic mobile/item packets, and no
lighting, visibility, movement or physics consumer is enabled.

Each message has the ordinary variable-length `0xBF` header (byte ID, uint16
length, uint16 subcommand `0x0079`), followed by byte version `2` and byte operation.
All multi-byte values are big-endian.

| Operation | Direction | Remaining payload |
| --- | --- | --- |
| 0 Subscribe | client → server | uint64 verified map archive content ID |
| 1 Room table fragment | server → client | envelope below, then compressed table bytes |
| 2 Accept/reset | server → client | uint64 accepted content ID |
| 3 Unavailable/mismatch | server → client | uint64 server content ID, zero if absent |
| 4 Boat room definition fragment | server → client | same envelope; map field is owner serial, coordinates are hull-local |
| 5 Boat placement | server → client | placement fields below |

Control messages are exactly 15 bytes including the UO header. The client and
server verify their actual local map/static/index/tiledata files, diff files,
shape files and compiled shared-code identity against the contract embedded in `topology.uoma` before
accepting a subscription. Mismatches leave enclosure queries unavailable. The
content ID hashes deterministic topology and input provenance; timing/memory
measurements do not affect it. Map changes and disconnect clear session state.

After version/operation, a table fragment contains int32 map, int32 anchor X/Y,
uint32 revision, int32 complete encoded length, int32 offset, uint32 FNV-1a of the
complete encoded table, then up to 60,000 bytes. The envelope is 30 bytes including
version/operation; a full packet is 60,035 bytes. The anchor identifies a whole
room table, **not a 16×16 chunk**. Spatial indexes reference the same table from
all intersecting chunks without duplicating its room records.

Assemblies are ordered, contiguous, checksummed, bounded to four pending tables
and 16 MiB each. Packed and expanded table sizes are bounded. Inner map/key/revision
must match the envelope. Partial or older revisions never replace accepted data.
Revision exhaustion requires a new session instead of wraparound.

Table format: magic `UORB` (`0x554F5242`), byte format version 2, int32 expanded
length, uint32 expanded-data FNV-1a checksum, then a DEFLATE stream. Expanded fields:

- int32 map, int32 anchor X/Y, uint32 revision, byte dynamic flag;
- int32 coverage-box count and XY boxes for atomic replacement coverage;
- int32 room-record count; each record has uint16 local volume, uint16 local wing,
  byte type, byte boundary uncertainty, int32 box count, then its boxes.

A box begins with byte fine-offset flag and four signed int16 tile offsets from
the table anchor (`x0,y0,x1,y1`, exclusive maximum). When flagged, four unsigned
bytes 0..21 add fine-cell offsets to those bounds. Room boxes then have int16 floor
and cap; coverage boxes have no Z fields. An ordinary room box is 13 bytes before
compression; a fine exception is 17. Types, bounds, counts and height ranges are
validated. Only capped room air with at least 16 Z clearance is stored. Ten-unit light
ceilings remain locally calculable without a room record. **No land,
intervals, roof records, barriers, sky distances or 64-bit membership IDs are sent.**

Lookup first confirms local air and its floor/cap, then assigns the box's room.
This prevents solid wall cells or roofless air in a boundary tile from becoming
room air. Exact fine exceptions distinguish two rooms on one tile. Room/wing
stamp identities are derived locally from table scope and 16-bit indices.

A fixed-multi change sends its completed affected room table, including connected
static topology when necessary. Higher revision coverage supersedes older labels;
a table with coverage but no rooms removes those labels. Static-only tables and matching baseline decoration/generated doors need
no traffic. Each map ships as one indexed `topology.uoma` file; rebuild indexes
and closed-door anchors in `rebuild.uori` stay server-only. Observers receive relevant tables as far as items go (section 5), plus six tiles.

Boat placement fields after version/operation are uint32 owner, uint32 placement
revision, int32 map/X/Y/Z, uint32 definition revision, int32 definition count (1).
Total length is 39 bytes. Map -1 removes the placement/definition. A placement is
accepted only after its room-box definition arrives. Hull geometry is computed
locally; ordinary motion sends placements only and does not reflood world rooms.

See [the implementation guide](shared/enclosures/README.md) for commands and
remaining performance/asset-review limits.

### Bed pose (`0xBF`, subcommand `0x007A`, version 1)

A 3D-enabled client requests a visual lying pose; the server retains authority over
position and collision. All multibyte values are big-endian. The payload starts
with a version byte (`1`) and an operation byte. A lie request (operation `1`)
contains item serial (32 bits, zero for map or multi statics), graphic, X and Y
(16 bits each), and signed Z, sub-X and sub-Y (one byte each). A clear request
(operation `0`) has no further fields. Sending the lie request asserts the
character's 3D option is enabled; switching it off sends a clear request.

The server validates the actual target, fine-position reach, line of sight and
mobile state. A set notification (operation `2`) contains the mobile serial
(32 bits), followed by the same target fields as a lie request. A clear
notification (operation `3`) contains only the mobile serial. Notifications
are sent to visible observers, including when a lying mobile first enters
view; observers retain the target until its art loads and display the pose only
when their own 3D option is enabled. The server clears poses when movement or
other state changes invalidate them. The packet does not alter a mobile's
world position or collision.
### Character jumps (`0xBF`, subcommand `0x007C`, version 4)

The client waits for its outstanding movement to settle and sends one Animate
request (`0x12`, selector `0xC7`). `jump` requests a vertical jump, `jumpf`
requests a forward jump along the current fine facing, and `jumpt:X:Y` requests
a map tile using unsigned decimal coordinates within the current jump range. The server chooses
the exact fine-grid endpoint, validates the character, clearance and landing,
and broadcasts the approved arc to visible clients. On level ground, a walking
jump reaches 1.5 tiles on foot or 2.5 tiles while mounted. Running doubles the
reach, matching the standard movement-speed ratio. Each unit of vertical drop
adds one fine unit at a walk or two at a run, up to half a tile at a walk and
one tile at a run.
All ridable mounts use the mounted collision volume. The boat helm shares the
mount layer and cannot jump. On level ground, a moving mount normally rises
about 1.9 UO Z units and a full
five-tile run jump takes 500 ms. Moving leaps can arc higher for clearance when needed.
Version 4 retains the packet layout and identifies the updated mounted heights and
travel limits. ClassicUO, ModernUO and ServUO share the same trajectory and bounds.
Walls block these arcs, while low obstacles can be cleared.
A jump can land on a higher walkable surface below its apex. The ascending
portion reaches its peak earlier to clear the face of a rise.
A forward jump may shorten to a nearer clear landing, down to one tile.
An aimed jump validates the requested tile.

The jump notification is 33 bytes including the five-byte extended-command
header. Its payload is version (u8), mobile serial (u32), facing (u8, 0–15),
arc height encoded as the duration in 50 ms simulation ticks (u8), travel time in milliseconds
(u16 big endian, zero for a vertical jump), flags (u8, bit 0 mounted,
bit 1 running),
launch point, and landing point. Each
point occupies nine bytes with two signed global fine coordinates (i32 big
endian) and a signed UO Z (i8). Zero arc ticks cancels or rejects a jump.
Travel time is proportional to distance at the character's current pace. A
travelling jump launches immediately and releases movement at landing.
On foot, a vertical jump prepares for 60 ms, spends 400 ms in the air, and
recovers for 220 ms. Mounted, those phases take 120, 400, and 180 ms.
Clients can play a planted rear for a stationary horse or follow the vertical
arc for a hopping mount. Walking and running jumps show a
short recovery after movement has been released on dry ground.
The shared physics code samples the clearance arc locally. A travelling jump's
landing uses the regular movement notifications and player-position update.
Normal fall damage uses the difference between takeoff and landing heights.

Walking, swimming and shoreline scrambles use ordinary movement notifications.
Clients choose the pose from the wet support surface at the character's current
height and the accepted movement. Jump planning checks walkable multi
components and planks above water before trying a water landing. The target
stays fixed in world coordinates during flight. The server rechecks clearance
and support at touchdown, so a departing boat cannot leave a rider standing
over open water. On foot, a jump can also land on exposed water, including
below the takeoff point.

### Creature flight (0xBF / 0x0088, version 3)

Restart after setting `"movement.flightEnabled": "True"` in the settings of
ModernUO's `Distribution/Configuration/modernuo.json` or `FlightEnabled=true`
in ServUO's `Config/Movement.cfg`. Both servers default to off. This setting
is independent of walking and sailing. It leaves the racial gargoyle toggle
and the version 4 jump format unchanged.

Jump in ClassicUO while in a winged body to take off. The shared
`FlightWire.HasWings` list checks the current body, including Polymorph.
The shard rejects an invalid takeoff with a zero-tick jump reply. After
acceptance ClassicUO shows the flight gump. Left and Right bank into turns,
Down pulls up and Up dives by default. ClassicUO's Reverse flight pitch
preference swaps those inputs locally. The blue sky and green ground rotate behind a
fixed wing marker. A climb lowers airspeed and a dive increases it. A
level glide tends toward 4 tiles/s, with a minimum of 2 in a steep climb.
Holding Space flaps toward 10.625 tiles/s in level flight. The fastest powered
dive reaches 12.25 tiles/s. Speeds round to the nearest tenth on the wire.
Releasing the keys levels the wings and returns to a forward glide with a
gradual descent, shedding 1.5 tiles/s each second above glide speed.
Speed is airspeed. Pitch ranges
from −70° to +70° and divides motion between forward and vertical travel.
Roll follows the turn rate and eases back to level. The powered wing cycle
modulates acceleration and lift without adding sustained altitude at level pitch.

Holding both turn keys for three ticks without Flap applies the air brake.
The flyer slows into a powered hover. Pitch controls now move vertically,
and a turn rotates in place. Flap resumes forward travel. This uses the
existing Left and Right bits together. No new packet or version is needed.
Escape brakes and lands. A low dive or an unpowered glide also slows
before contact over a verified support. The classic ground controls
resume at touchdown.

On non-walkable roofs, level flight skims the eaves. A dive or Escape can
brake to a stationary perch above the roof under the flyer. The shard
keeps flight active, with zero speed, bank and pitch and no flapping.
The client checks for roof support at that height before settling the
feet. A stationary brake in open air continues to use the approach pose.
The usual control heartbeat continues. Flap or pull up to launch again.
Only walkable ground can become a recovery position on loss of form,
disconnect or save. Perching does not grant access to walk on roofs.

Client commands use the animation request (0x12, selector 0xC7). Clients
send `fly` to take off. Takeoff requires 20 Z of clearance. The absolute
flight ceiling is Z 480.
The first two beats leave the feet planted for the crouch. The next
three lift the flyer by 6, 8 and 6 Z respectively.
During flight `fly:NN` supplies
two decimal digits on input changes and every 250 ms. Left, Up, Down,
Right and Flap use bits 0 through 4 respectively. Value 32 alone requests
landing once per press. Neutral input continues the approach. Flap or
nose-up input cancels it. A held landing request cannot restart a rejected
approach until released. The server clears held controls after 750 ms of silence and
starts landing after 3 seconds. The server advances every 100 ms,
sweeps the body against terrain and structures and applies movement
and region rules. Ground walk packets are blocked in flight. A blocked
descent can continue level over an obstacle. At a wall the flyer can
bank away or climb in place. A rejected landing resumes flapping and
allows steering again. Loss of form, a blocked timeout landing, world
saves and disconnects still use the last safe ground position.

A state frame is 25 bytes, big endian. After `BF 00 19 00 88` come version
(4, u8), mobile serial (u32), absolute fine X and Y (two i32), world Z (i16),
heading (u8, 0–239 clockwise from north in 1.5° steps), speed in tenths of a tile per second (u8), roll and pitch
in degrees (two i8), and flags (u8, bit 0 active, bit 1 flapping). The
server sends frames to the pilot and nearby observers. The camera follows
heading directly. Mobile facing rounds it to the nearest of 16 directions. The final frame
clears both flags and includes the landing position, centered when
fractional walking is off. Other clients still receive normal mobile
movement. Flight never takes a client-supplied position or velocity.

Flight frames carry signed Z from −128 through 480. Landings must fit
within the signed-byte world range. Ordinary mobile updates cap airborne Z at 110 to leave headroom in the signed-byte
world. Flight collision checks, camera tracking and item releases use the
full altitude from the flight simulation.

During flight, a ground drop (`0x08`, target `0xFFFFFFFF`) releases the
held item at the flyer's current fine position. The shard ignores the
clicked destination and applies the normal drop callbacks. The launch
velocity is the last unrounded flight displacement scaled from a 100 ms
flight step to a 50 ms body step, including vertical motion. Drops onto
containers, items and mobiles follow the ordinary targeting rules.

### World clock (`0xBF`, subcommand `0x0084`, version 1)

ModernUO sends this 11-byte packet when its world clock changes, and to a
newly logged-in player if an override is active. The six bytes after the
extended header are the version, one mode byte, and a signed big-endian
32-bit minute value. Mode 0 adds the value to the normal clock. Mode 1 holds
the clock at that absolute minute before locality offsets. Mode 0 with value
zero restores the default. The client discards the override on disconnect.
The shared clock applies facet and longitude offsets after either mode.

## Experimental ship helm (0xBF / 0x0087, version 1)

ModernUO and ServUO start with subtile sailing off by default. Enable it
persistently with `SubTileSailingEnabled=true` in ServUO's
`Config/Movement.cfg`, or `"movement.subTileSailingEnabled": "True"` under
`settings` in ModernUO's `Configuration/modernuo.json` (takes effect on server
start). ClassicUO and Godot-Ultima-Online share `ShipFrame.cs`,
`ShipClientTrack.cs` and `ShipClientFleet.cs`. They negotiate after login on shards that sent the UOHD
movement policy. Only clients that sent Hello receive ship frames. Switching
off releases all seats and discards the temporary offsets. Standard boat
packets and the saved multi keep their usual tile positions and cardinal
facings.

The first active snapshot finishes any queued 0xF6 movement before taking
over presentation. The shared fleet tracks membership, pilot control and
expiry. Map changes clear the fleet but retain the connection's policy.
Each renderer supplies its tile dimensions before rounding pixel shifts.

While aboard, a negotiated single click or a double click on the tillerman
opens ship controls. The shard sends a standard gump when subtile sailing is
off, the client has not sent Hello, or the boat is still using stock movement.
With fine sailing, walking past the tiller or opening the panel with a
single click leaves movement on foot. Double-clicking the tillerman aboard
takes a free helm and shifts the tillerman to port. Double-clicking the
tillerman again or double-clicking your seated character releases the helm.
The live panel shows **Take the till** when the helm is free and **Release
the till** for the confirmed pilot. The button is disabled while another
player is at the helm. The anchor button shows **Raise anchor** at anchor and **Drop anchor**
otherwise. Edit the name in the title and press Enter to submit it. The
shard checks ownership or GM access and returns the accepted name.
The standard gump has type `0x554F484D` (UOHM). Its first two text entries
are the name (text entry 1) and status. Its control group ID is the tiller item serial.
ClassicUO uses that item's facing to point the compass north during standard
sailing. For subtile sailing it uses the interpolated heading from the
ship frame. ClassicUO draws the wooden helm and replies with
the original gump serial and the corresponding `Helm` button ID. Other
clients use the supplied layout. This never attaches a ship or seats a pilot.

With subtile sailing enabled, spoken movement orders to an item tillerman
start or reuse the same ship frame without opening the panel or taking a
seat. The shard uses the existing localized speech keywords. A seated pilot
has exclusive control. Only viewers that negotiated ship frames receive
the smooth poses. Standard viewers still see the tile and facing updates.

**Forward** and **unfurl sail** latch forward motion. **Left** and **right**
drift sideways. **Port** and **starboard** turn 90 degrees, as do **turn
left** and **turn right**. **Come about** turns 180 degrees. Turns retain
the current thrust. **Slow** uses half speed and **one** runs for five
ticks. **Stop**, **furl sail** and **drop anchor** cancel translation,
turning and navigation. Chart orders use the same pins and arrival rules
as standard sailing, turning toward each pin before advancing. Disabling
subtile sailing restores the shard's original speech handling.

Edit the sources in `shared/ships/`, then
run `task shared:sync`. Fields are big-endian. The five-byte extended packet
header is BF, total length (u16), subcommand (u16).

**Client to shard** uses 13 bytes before any name data. The payload is version (u8), order
(u8), tillerman item serial (u32, zero for Hello), argument (u16).

| Order | Argument |
| --- | --- |
| 0 Hello, 1 Open, 2 Sit, 3 Stand | 0 |
| 4 Raise, 5 Lower, 6 Stop | 0 |
| 7 Forward, 8 Backward, 9 Port, 10 Starboard | 0 |
| 11 Turn left, 12 Turn right | 0, one 4.5° increment per press or held tick, retaining thrust |
| 13 Manual | 3 × (throttle + 1) + rudder + 1, each input −1 through +1 |
| 14 Aim | 0–3599, tenths of a degree clockwise from north |
| 15 Rename | 0, legacy rename prompt |
| 16 ReadName | 0, query the current name when opening the helm |
| 17 SetName | UTF-16 code unit count (0–40), followed by that many big-endian units. Zero clears the name. |
| 18 SetSail | 0 Slow, 1 Cruise, 2 Full. Requires Instruments. |
| 19 Instruments | 0, sent once with serial zero after Hello to request sailing telemetry |

ReadName and SetName replies use the same layout as SetName with reply
flag 32 in place of the order. They do not update the ship track or policy.

ClassicUO requests Instruments after Hello. A new Hello resets the opt-in.
Standard control gumps and clients sending only Hello keep the original
packet layout. Without telemetry, the client has no measured speed.

**SetSail** changes the fine helm's selected pace without starting the boat.
The captain may select it at anchor, with command buttons, or while seated.
It also governs mouse aim. Only the pilot can change it when the helm is
occupied. The setting lasts for the current ship controller, including
stops and handoffs. A newly attached controller starts at Cruise.

| Setting | Speed in tiles/s |
| --- | --- |
| Slow | 1.0 |
| Cruise | 2.0 |
| Full | 3.5 for small hulls, 3.2 for medium, 3.0 for large and other hulls |

Dragon prows use the same rate as other boats of their size. The target
thrust changes by up to 0.5 tiles/s per tick while underway. The manual
helm also applies its normal velocity smoothing. Spoken slow and normal
orders select Slow and Cruise immediately. Spoken one-tile orders retain
their five-step distance. Chart navigation clips the final step to each pin.

The shard checks the actual helm, boat, command permission, deck membership
and pilot. Sit reserves one seat. Only its occupant may use Manual or Aim.
Holding keyboard or mouse input refreshes the order every 200 ms. Releasing
it sends Manual 4, which centres the rudder and retains thrust. After 600 ms
without input, the rudder also centres. Opposite thrust brakes over five ticks
from full speed. Release and press again to reverse. Drop anchor and explicit
Stop halt immediately. A held panel turn repeats every 100 ms.
Stand returns the helm to the tillerman and retains thrust while the captain
remains aboard. Clicking a deck surface requests Stand and starts walking
to the selected deck tile after the server confirms release.
The seated player retains their deck position for standing up. Their physical
position while seated is the starboard seat.
The client places that player's appearance on starboard and moves the
uniformed sailor to port. The active character's steering pose and tiller
use the change in heading between snapshots. The second figure is local
to the client and has no entry in the ship manifest.

**Shard to client movement** uses 32 + 4 × count bytes plus three bytes
when the Instruments flag is present. The payload contains version
and flags (u8 each), boat, tiller and visible pilot serials (u32 each), tile
X, tile Y, heading (u16 each), signed world X and Y offsets (i16 each,
45,056 units per tile), cardinal facing (u8, north = 0 through west = 3),
count (u16), optional instruments and visible member serials (u32 each, maximum 2,048). Flags are
active 1, anchored 2, moving 4, open panel 8, enabled 16. Boat zero carries
the shard policy. A nonzero boat without active ends that track.

Active frames for opted-in viewers set flag 64 and insert three u8 values
after count, before the first member. They carry the selected sail, the
measured speed over ground in tenths of a tile/s, and motion (0 stopped,
1 turning in place, 2 ahead, 3 astern, 4 port, 5 starboard). The shard
measures actual displacement across tile and map boundaries and uses
its dominant axis relative to the bow for the direction.

The shard advances at 100 ms per step, with 90,112 internal units per tile.
A step covers 0.2 tiles at Cruise and up to 4.5 degrees of turn.
Manual steering spreads a single rudder input over three ticks with weights
7/15, 5/15 and 3/15. A mouse bearing stops the turn at its target.
World velocity follows thrust with 48% of the difference applied per tick,
so the hull drifts briefly as the bow turns. The brake limits the resulting
speed and an anchor or stop clears momentum.
The ordinary multi changes tile at half a tile and turns when heading
differs by at least 48 degrees. For classic sailing ships (multis 0–23)
the shard checks the rotated, translated deck outline against water, shore,
statics, items and other multis. It checks two intermediate or final poses
per straight step and four per turning step. At first contact it subdivides
the remaining interval four times, moves to the last clear pose and stops.
Touching a tile edge is legal. The silhouette excludes sails and the rudder.
If the hull already overlaps shore, each sampled translation or turn must
strictly reduce the area over dry tiles until the hull is afloat. Moving
parallel to a bank with unchanged overlap is blocked. Statics, items and
other multis still block recovery. The shard checks both ends of a map wrap
and requires a clear arrival. Custom hulls retain stock fit tests.
Passenger walking and map storage use the cardinal deck. The client
derives local offsets from that deck, including in-progress walks, and
applies one interpolated transform to the hull, fixtures, cargo and people.
Pitch, roll and heave are visual. All three cameras use the same continuous
heading. Classic keeps its parallel 44×44 projection while a ship is tracked.
The shard carries a controlled pet's deck post through translation and turns.
A new full snapshot replaces the visible manifest.
Large position changes snap across map seams. Tracks expire after 2.5 s.

**Interaction coordinates** use the latest authoritative snapshot. `WorldPose`
stores tile-centred XY at 90,112 units per tile, UO Z and clockwise heading
in tenths of a degree. `EntityFrame.Resolve` rotates a passenger's fine
position and facing by the difference between the heading and proxy facing
around the multi centre, then adds the fractional world offset. The pilot
uses the starboard seat or hand grip rotated by the full heading. The
default frame is the identity. `ToLocal` inverts the transform for contacts
with bodies simulated on a particular deck.

On the shards, keep entity identity until calling `PhysicalPosition.Of` for
physics or `InteractionLocation()` for tile queries. A bare world point
has no parent and receives no additional transform. Carried items inherit
the root carrier's pose. Free projectiles acquire a world origin once.
Attached visuals, lights and targeting use the character's rendered anchor,
including the seated pilot. The client interpolates between snapshots and
applies cosmetic wave motion only while drawing.

ModernUO resolves both endpoints inside the engine for range, distance,
targeting, line of sight and effects. Map sectors still index stored tiles.
For effect recipients and movable sight blockers, `EntityPosition.SearchBounds`
includes nearby decks in the candidate search. The final check uses the
original range or sight line against projected positions. Passing an
entity's raw `Location` into an interaction discards the frame association.
Use the entity overload when one is available.
