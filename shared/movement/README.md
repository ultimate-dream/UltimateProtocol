# Fine obstacle steering

`FineObstacleSteering.cs` is a dependency-free C# 7.3 local route selector.
`task shared:sync` distributes it to ClassicUO, ServUO and ModernUO. ClassicUO
uses it for ordinary manual fine movement; both servers continue validating
the resulting ordinary walk requests with their existing collision rules.
It does not change the protocol, relax hitboxes, or steer server NPCs.

On a blocked request, search for a complete bypass and rejoin the input heading.
The search permits at most 12 fine cells sideways, 36 forward, two backward
for clearance when pressed against an object, and eight Z of elevation change.
It stops after 1,536 expanded states or 8,192 legality probes. If no complete
bypass fits those bounds, movement stops normally. Failed searches are retried
at most every 150 ms while the position, heading and world structure stay fixed.

Every edge uses the caller's normal swept-body and tile/floor legality checks.
Emitted segments are rechecked and compressed into legal 16-direction requests.
The route cursor advances only when prediction reaches the planned position;
turn-only packets do not consume it. A changed heading, reposition, resync,
mount/map change, changed structure, or idle pause discards stale steering.
Releasing input issues no additional moves. Classic movement, explicit path
walking, and Alt precision movement retain direct control.

Validation:

```sh
dotnet test client/tests/ClassicUO.UnitTests/ClassicUO.UnitTests.csproj -c Release --filter FullyQualifiedName~FineObstacleSteeringTests
dotnet build scripts/shapes/compatibility/Compatibility.csproj -c Release
task client:build
task shots:capture NAME=fine-steering SHOTS=$PWD/scripts/shots/fine_steering.json
python3 scripts/shots/fine_steering_test.py shots/fine-steering
```

The offline native fixture exercises `PlayerMobile.Walk`, including predicted
turns and packet construction. It simulates immediate acknowledgements and
consumes each predicted step synchronously; it is not a network-latency test.
The fixture checks a real lamp-post collision mask, a wide stone wall, precision
input and an unobstructed path. It does not alter the player's normal profile.
