# UltimateProtocol

Shared code, schemas and data used by ClassicUO, Godot Ultima Online, ServUO and ModernUO.

## License and origin

The original UltimateProtocol code, including the shared files copied into
GUO, is available under the [BSD 2-Clause License](LICENSE). Keep the
copyright notice, conditions and disclaimer with source redistributions and
include them in the documentation or other materials for binary distributions.

We developed the shared implementation using AI coding agents. It was
written independently of ModernUO and ServUO. Those servers consume the
shared code. References to them and conditional compilation switches support
integration with their APIs. We did not copy or adapt their code into the
shared implementation.

Existing third-party notices still apply. This license covers our contributions
and grants no rights to Ultima Online game data or third-party content.

## Local client geometry

[Generate shapes and room archives](scripts/README.md) with one uv command using your own game installation.

## Shared components

[Use a pinned Git checkout from GUO](integrations/README.md) for shared C# sources.


`shared/` contains the movement, physics, worldmodels, shapes, enclosures and prop contracts. See `PROTOCOL.md` for the wire protocol and `SHAPES.md` for shape data.

[Floor and tabletop art](shared/worldmodels/art/ArtPlacement.cs) and [wall hangings](shared/worldmodels/art/HangingArt.cs) share placement rules between ClassicUO and GUO. Use the base graphic before animation to choose the plane.

[Roof and gable geometry](shared/worldmodels/roofs/README.md) is shared by the two 3D clients. The servers use the physical solids in `shared/physics/GableFill.cs`.

[Room peeling](shared/occlusion/README.md) shares storey visibility, perspective cutaways and the client enclosure cache between ClassicUO and GUO.

[Camera controls](shared/camera/) are shared by ClassicUO and GUO. Edit the originals here and run `task shared:sync` from the workspace. `CameraDial.Controls.cs` handles the dial, snap stops and keyboard angles. `GameScene.Camera.cs` routes player and helm input, including perspective arrow steering. `HeadingLock.cs` tracks continuous aim and eases yaw. The clients own their renderers, profile bindings and platform input events.

Run `dotnet test tests/MovementPolicy/MovementPolicy.Tests.csproj` to verify
both movement policies across the full range of step and heading bytes, and
`dotnet test tests/WorldPhysics/WorldPhysics.Tests.csproj` to verify shared 3D
world/prop model loading, subtile collision, and projectile/rigid-body sweeps.

The repositories are sibling checkouts. From `../UltimateOrchestration`, use `task shared:sync` to copy shared sources into their consumers and `task shared:check` to check those copies. Generator, adapter and validation tools live in `../UltimateOrchestration/scripts/`.

The standard enclosure archives and bake metadata for maps 0–5 are tracked under `shared/enclosures/data/`. New map directories remain ignored. Server sync applies any configured map repair overlay before installing the archives.
