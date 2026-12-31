// SPDX-License-Identifier: BSD-2-Clause
using System;
using Server.Network;
using Server.Physics;
using Uohd.Physics;

namespace Server
{
    public interface IFlightWings { }
    public interface IFlightDoor
    {
        bool Open { get; }
        bool Locked { get; }
    }

    public partial class Mobile
    {
        private sealed class FlightSession
        {
            public Map Map;
            public MapSphereTerrain Terrain;
            public CreatureFlight Motion;
            public CharacterFall Fall;
            public Point3D SafeGround, Expected;
            public FlightInput Input;
            public int? SupportZ;
            public int? RoofZ;
            public bool ReleaseFlap, Hermes, Harness, ForcedLanding;
            public FlightFrame? PendingMove;
            public long LastInput;
#if ServUO
            public Timer Timer;
#else
            public TimerExecutionToken Timer;
#endif
        }

        private FlightSession _flight;
        public bool InCreatureFlight => _flight != null;
        public bool InFreeFall => _flight?.Fall != null;

        public bool TryGetFlightDrop(out BodyState body)
        {
            var flight = _flight;
            if (flight == null || flight.Fall != null || !CanFlyForm || flight.Map != Map || flight.Expected != Location ||
                flight.PendingMove.HasValue)
            {
                body = default;
                return false;
            }
            body = flight.Motion.Drop();
            return true;
        }

        private FlightFrame? TakeFlightMove()
        {
            var flight = _flight;
            if (flight == null)
            {
                return null;
            }
            var move = flight.PendingMove;
            flight.PendingMove = null;
            return move;
        }

        private JumpPoint FlightPosition => new JumpPoint(X * FineUnitsPerTile + SubX, Y * FineUnitsPerTile + SubY, Z);
        private bool HasFlightSource => FlightWire.HasWings(Body.BodyID) ||
            (FlightWire.CanWearWings(Body.BodyID) && FindItemOnLayer(Layer.Cloak) is Item wings &&
             wings is IFlightWings && FlightWire.IsWingGraphic(wings.ItemID) && !wings.Deleted);

        private bool WearingHermes => FlightWire.CanWearWings(Body.BodyID) &&
            FindItemOnLayer(Layer.Cloak) is Item wings && wings is IFlightWings && wings.ItemID == FlightWire.HermesWingGraphic;

        private bool CanFlyForm => Server.Movement.Movement.FlightEnabled && !Deleted && Player &&
            NetState != null && Alive && HasFlightSource && !Mounted && !Flying &&
            !Frozen && !Paralyzed && Spell == null && Stam > 1 && Map != null && Map != Map.Internal;

        // An explicit takeoff distinguishes a flight-aware client from a legacy jump.
        public bool HandleFlightRequest(string request)
        {
            if (FlightWire.TryControl(request, out var input))
            {
                if (_flight != null && !InFreeFall)
                {
                    _flight.Input.Receive(input);
                    _flight.LastInput = Core.TickCount;
                }
                return true;
            }
            if (request != FlightWire.Takeoff)
            {
                return false;
            }
            long now = Core.TickCount;
            if (_flight != null || _jumpInProgress || NetState == null)
            {
                return true;
            }
            if (!CanFlyForm || _nextJumpTime is long next && unchecked(now - next) < 0 ||
                !AllowJump(Direction) || Server.Movement.Movement.IsWetSupportAt(Map, Location))
            {
                SendJump(NetState, default);
                return true;
            }

            _nextJumpTime = unchecked(now + 500);
            var start = FlightPosition;
            var terrain = new MapSphereTerrain(Map);
            int liftZ = Z + CreatureFlight.LiftHeight;
            if (Z > sbyte.MaxValue || liftZ > FlightWire.Ceiling ||
                !CreatureFlight.Clear(terrain, start, new JumpPoint(start.X, start.Y, liftZ)))
            {
                SendJump(NetState, default);
                return true;
            }

            bool hermes = WearingHermes;
            _flight = new FlightSession
            {
                Map = Map, Terrain = terrain, Hermes = hermes, Harness = FlightWire.CanWearWings(Body.BodyID),
                Motion = new CreatureFlight(start, (byte)FineFacing, hermes),
                SafeGround = Location, Expected = Location, LastInput = now
            };
            StartFlightTimer();
            DisruptiveAction();
            ProcessDelta();
            BroadcastFlight(_flight.Motion.Frame);
            return true;
        }

        private void StartFlightTimer()
        {
            var beat = TimeSpan.FromMilliseconds(FlightWire.TickMs);
#if ServUO
            _flight.Timer = Timer.DelayCall(beat, beat, TickFlight);
#else
            Timer.StartTimer(beat, beat, TickFlight, out _flight.Timer);
#endif
        }

        private bool IsLedgeDrop(int floor) => Z - floor > FlightWire.FallThreshold &&
            Server.Movement.Movement.FlightEnabled && Player && Alive && NetState != null &&
            !Flying && !Mounted && Map != null && Map != Map.Internal;

        private void StartLedgeFall(Point3D previous, JumpPoint from, Direction direction) =>
            StartBallisticFlight(CharacterFall.FromStep(from, FlightPosition, (byte)FineFacing, GetMoveDelay(direction)), previous);

        private void StartBallisticFlight(CharacterFall arc, Point3D safeGround)
        {
            _flight = new FlightSession
            {
                Map = Map, Terrain = new MapSphereTerrain(Map), SafeGround = safeGround, Expected = Location, Fall = arc
            };
            StartFlightTimer();
            BroadcastFlight(_flight.Fall.Frame);
        }

        private void TickFall(FlightSession flight)
        {
            var fall = flight.Fall;
            if (fall.Frame.Falling && CanFlyForm && AllowJump(Direction))
            {
                flight.Hermes = WearingHermes;
                flight.Harness = FlightWire.CanWearWings(Body.BodyID);
                flight.Motion = CreatureFlight.Catch(fall, flight.Hermes);
                flight.Fall = null;
                flight.Input = default;
                flight.LastInput = Core.TickCount;
                flight.SupportZ = flight.RoofZ = null;
                flight.ReleaseFlap = flight.ForcedLanding = false;
                BroadcastFlight(flight.Motion.Frame);
                return;
            }
            // A blocked vertical sweep can mean the top of a solid object
            // with no walkable surface. Resolve it at the contact, too.
            bool landing = !fall.Advance(flight.Terrain, FallWaterZ) || fall.Landed;
            var frame = fall.Frame;
            var destination = frame.WorldPoint;
            bool wet = false;
            if (landing && !TryFallLanding(flight, fall.Point, out destination, out wet))
            {
                EndFlight();
                return;
            }
            bool moved = MoveInAir(flight, destination, frame.Facing, landing);
            if (_flight != flight) return;
            if (!moved || Map != flight.Map || Location != new Point3D(destination.TileX, destination.TileY, destination.Z))
            {
                EndFlight();
                return;
            }
            flight.Expected = Location;
            if (!landing)
            {
                BroadcastFlight(frame);
                return;
            }
            // Apply the existing nonlethal player penalty once, using the true
            // apex rather than the clamped mobile Z or a single network step.
            int drop = fall.Drop + fall.Point.Z - destination.Z;
            bool crash = !wet && drop > FlightWire.FallThreshold;
            if (crash && AccessLevel == AccessLevel.Player)
            {
                Hits -= drop / FlightWire.FallThreshold * 10 - 5;
#if ServUO
                SendMessage("Ouch!");
#endif
            }
            EndFlight(false, crash);
        }

        private int? FallWaterZ(JumpPoint at, int fromZ) =>
            Server.Movement.Movement.TryGetWetSupportZ(Map, at.TileX, at.TileY, fromZ, out int z) && z <= fromZ
                ? z : (int?)null;

        private bool TryFallLanding(FlightSession flight, JumpPoint hit, out JumpPoint destination, out bool wet)
        {
            destination = default;
            wet = false;
            // Check the actual impact first. Search nearby tile centres by
            // distance from the fine position, stopping once no closer tile
            // can exist. Limit the search on large stretches of void.
            int best = int.MaxValue;
            for (int ring = 0; ring <= 8; ring++)
            {
                for (int x = -ring; x <= ring; x++)
                for (int y = -ring; y <= ring; y++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) != ring) continue;
                    int px = (hit.TileX + x) * FineUnitsPerTile, py = (hit.TileY + y) * FineUnitsPerTile;
                    var above = ring == 0 && AllowsSubTileMovement ? hit : new JumpPoint(px, py, hit.Z);
                    int dx = above.X - hit.X, dy = above.Y - hit.Y;
                    int distance = dx * dx + dy * dy;
                    if (distance >= best || !TryFallSurface(flight.Terrain, hit, above, out var ground, out bool water))
                        continue;
                    best = distance;
                    destination = ground;
                    wet = water;
                }
                int next = ring * FineUnitsPerTile + FineUnitsPerTile / 2;
                if (best <= next * next) break;
            }
            return best != int.MaxValue;
        }

        private bool TryFallSurface(MapSphereTerrain terrain, JumpPoint hit, JumpPoint above,
            out JumpPoint point, out bool wet)
        {
            int? water = FallWaterZ(above, hit.Z);
            int floor = CharacterFall.Support(terrain, above, hit.Z, water, out bool roof);
            point = new JumpPoint(above.X, above.Y, floor);
            wet = water == floor;
            if (floor < sbyte.MinValue || floor > sbyte.MaxValue || floor > hit.Z + SpherePhysics.StepUpZ) return false;
            var location = new Point3D(point.TileX, point.TileY, floor);
            // A verified roof or water plane supplies its own support. Still
            // require room for the body and a clear path to the landing.
            bool fits = wet
                ? Server.Movement.Movement.Swimming(this, Map, location).CanTraverseWet &&
                    Server.Movement.Movement.CanFitWetLanding(Map, point.TileX, point.TileY, floor, CharacterJump.FootHeight, this)
                : Map.CanFit(point.TileX, point.TileY, floor, CharacterJump.FootHeight, true,
                    point.TileX != X || point.TileY != Y, !roof);
            if (!fits) return false;
            if (floor > hit.Z)
            {
                var up = new JumpPoint(hit.X, hit.Y, floor);
                if (!CreatureFlight.Clear(terrain, hit, up)) return false;
                hit = up;
                above = point;
            }
            return (above.X == hit.X && above.Y == hit.Y ||
                    CreatureFlight.Clear(terrain, hit, above, waterZ: wet && hit.Z == floor ? water : null)) &&
                CreatureFlight.Clear(terrain, above, point, waterZ: wet ? water : null) &&
                Region.CanMove(this, Direction, location, Location, Map);
        }

        private bool MoveInAir(FlightSession flight, JumpPoint destination, byte facing, bool landing)
        {
            flight.PendingMove = new FlightFrame(destination, facing, 0, 0, 0, !landing, false);
            try
            {
                return Move((Direction)(facing >> 1));
            }
            finally
            {
                flight.PendingMove = null;
            }
        }

        private bool CanTouchDown(JumpPoint ground)
        {
            return ground.Z >= sbyte.MinValue && ground.Z <= sbyte.MaxValue &&
                Map.CanFit(ground.TileX, ground.TileY, ground.Z, CharacterJump.FootHeight, true,
                    ground.TileX != X || ground.TileY != Y, true) &&
                !Server.Movement.Movement.IsWetSupportAt(Map, new Point3D(ground.TileX, ground.TileY, ground.Z));
        }

        private static bool CanLaunchFromRoof(FlightSession flight, JumpPoint start)
        {
            var lift = new JumpPoint(start.X, start.Y, start.Z + CreatureFlight.LiftHeight);
            return lift.Z <= FlightWire.Ceiling &&
                CreatureFlight.Clear(flight.Terrain, start, lift);
        }

        private void TickFlight()
        {
            var flight = _flight;
            if (flight == null)
            {
                return;
            }
            if (Deleted || !Alive || NetState == null || flight.Map != Map || flight.Expected != Location)
            {
                EndFlight();
                return;
            }
            if (flight.Fall != null)
            {
                TickFall(flight);
                return;
            }
            if (!CanFlyForm || flight.Hermes != WearingHermes || flight.Harness != FlightWire.CanWearWings(Body.BodyID))
            {
                var last = flight.Motion.Frame;
                flight.ForcedLanding = false;
                flight.Fall = new CharacterFall(last.Point, last.HeadingStep, flight.Motion.Drop());
                TickFall(flight);
                return;
            }
            long age = unchecked(Core.TickCount - flight.LastInput);
            var input = flight.Input.Take();
            if (age > 750) input = age > 3000 ? FlightKeys.Land : FlightKeys.None;
            if (flight.ForcedLanding) input = FlightKeys.Land;
            var start = flight.Motion.Frame.Point;
            if (flight.Motion.Perched)
            {
                if (age > 3000)
                {
                    EndFlight();
                    return;
                }
                bool supported = SpherePhysics.TryRoofSupport(flight.Terrain, start, start.Z - 4, start.Z,
                    out int top) && top == start.Z;
                if ((input & FlightKeys.Flap) == 0) flight.ReleaseFlap = false;
                if (supported && (input & FlightKeys.Down) == 0 &&
                    (flight.ReleaseFlap || (input & FlightKeys.Flap) == 0))
                {
                    BroadcastFlight(flight.Motion.Frame);
                    return;
                }
                if (!CanLaunchFromRoof(flight, start))
                {
                    // A structure can change after touchdown. Do not strand
                    // the pilot or push them through a newly placed ceiling.
                    EndFlight();
                    return;
                }
                flight.Motion = new CreatureFlight(start, flight.Motion.Frame.Facing, flight.Hermes);
                flight.RoofZ = null;
                BroadcastFlight(flight.Motion.Frame);
                return;
            }
            bool dive = (input & (FlightKeys.Up | FlightKeys.Down)) == FlightKeys.Up;
            bool approach = input == FlightKeys.Land || flight.Motion.Landing || dive;
            var frame = flight.Motion.Advance(input, approach && flight.RoofZ.HasValue ? flight.RoofZ : flight.SupportZ);
            var point = frame.Point;
            if (frame.Flapping && frame.Speed == 0 && point.Z == start.Z)
            {
                // Planted anticipation beat. Do not run ground movement callbacks.
                BroadcastFlight(frame);
                return;
            }
            int floor = CreatureFlight.Floor(flight.Terrain, point, start.Z);
            bool roof = SpherePhysics.TryRoofSupport(flight.Terrain, point,
                start.Z - flight.Motion.ProbeHeight, start.Z + CreatureFlight.SkimHeight, out int roofZ) && roofZ > floor;
            if (roof && point.Z <= roofZ + 2)
            {
                frame = flight.Motion.FollowRoof(start, roofZ, input);
                point = frame.Point;
            }
            // A descent may reach a higher floor between ticks. Test that
            // touchdown at standing height before considering any detour.
            int obstacle = -1;
            bool touchdown = point.Z <= floor && start.Z > floor;
            bool cruising = flight.Harness && !flight.Motion.Perched && !flight.Motion.Landing &&
                !touchdown && (point.X != start.X || point.Y != start.Y);
            bool clearPass = cruising && CreatureFlight.Sweep(flight.Terrain, start, point, true, true, out obstacle);
            if (cruising && !clearPass && !TryFlightDoor(obstacle, point))
            {
                bool routed = CreatureFlight.TryRoute(flight.Terrain, start, frame, input, out var route, out var brake);
                if (brake || !routed && (input & FlightKeys.Down) == 0 && point.Z <= start.Z &&
                    !CreatureFlight.Sweep(flight.Terrain, start, new JumpPoint(point.X, point.Y, start.Z),
                        true, true, out _))
                {
                    routed = brake = TryWallLanding(flight, start, point, out route);
                }
                if (routed)
                {
                    flight.ForcedLanding = brake;
                    point = route;
                    frame = flight.Motion.Deflect(start, point, preserveSpeed: !brake, land: brake);
                    floor = CreatureFlight.Floor(flight.Terrain, point, start.Z);
                    roof = false;
                }
            }
            bool landing = point.Z <= floor && (start.Z > floor || flight.Motion.Landing && start.Z == floor);
            if (landing)
            {
                point = new JumpPoint(point.X, point.Y, floor);
                if (!AllowsSubTileMovement)
                {
                    point = new JumpPoint(point.TileX * FineUnitsPerTile, point.TileY * FineUnitsPerTile, floor);
                }
            }
            if (!AllowJump((Direction)(frame.Facing >> 1)))
            {
                EndFlight();
                return;
            }
            // Touchdown always requires standing clearance, including when
            // the earlier prone sweep fitted underneath a lintel.
            if (point.Z < sbyte.MinValue || (landing ? !CanTouchDown(point) : point.Z <= floor) ||
                flight.Motion.Perched && (!Map.CanFit(point.TileX, point.TileY, point.Z, CharacterJump.FootHeight,
                    true, point.TileX != X || point.TileY != Y, false) || !CanLaunchFromRoof(flight, point)) ||
                (landing || !clearPass) && !CreatureFlight.Sweep(flight.Terrain, start, point, !landing && !flight.Motion.Perched &&
                    (point.Z >= start.Z || flight.Harness && !flight.Motion.Landing), flight.Harness, out _))
            {
                // A wall, an eave, water, or an occupied tile isn't a touchdown.
                // Try level travel over it, or climb in place against a wall.
                if (age > 3000)
                {
                    EndFlight();
                    return;
                }
                // At a rising eave ease up in place before crossing the lip.
                // Never move through a wall or acquire a perch from below.
                // The leading corner of the collision box can meet the eave
                // while the centre is still in air. Only use it for clearance.
                int dx = Math.Sign(point.X - start.X), dy = Math.Sign(point.Y - start.Y);
                bool lip = roof && roofZ >= start.Z || (dx != 0 || dy != 0) &&
                    SpherePhysics.TryRoofZ64(flight.Terrain, point.X + dx * Uohd.World.Shapes.BodyRadius,
                        point.Y + dy * Uohd.World.Shapes.BodyRadius, start.Z - 1, start.Z + CreatureFlight.SkimHeight, out _);
                int rise = lip ? Math.Min(2, FlightWire.Ceiling - start.Z) : 0;
                roof = false;
                point = new JumpPoint(frame.Point.X, frame.Point.Y, start.Z);
                if (floor >= start.Z || !CreatureFlight.Sweep(flight.Terrain, start, point, true, flight.Harness, out _))
                {
                    point = new JumpPoint(start.X, start.Y, Math.Max(start.Z + rise, frame.Point.Z));
                    if (point.Z == start.Z || !CreatureFlight.Clear(flight.Terrain, start, point, airborne: true))
                    {
                        HoldFlight(flight, start);
                        return;
                    }
                    floor = CreatureFlight.Floor(flight.Terrain, point, start.Z);
                }
                frame = flight.Motion.Deflect(start, point, rise > 0 && point.Z > start.Z);
                landing = false;
            }
            var destination = landing ? point : frame.WorldPoint;
            bool moved = MoveInAir(flight, destination, frame.Facing, landing);
            if (_flight != flight)
            {
                return;
            }
            if (!moved && age <= 3000 && Map == flight.Map && Location == flight.Expected)
            {
                HoldFlight(flight, start);
                return;
            }
            if (!moved || Map != flight.Map || Location != new Point3D(destination.TileX, destination.TileY, destination.Z))
            {
                EndFlight();
                return;
            }
            flight.Expected = Location;
            if (landing)
            {
                EndFlight(false);
                return;
            }
            flight.SupportZ = null;
            flight.RoofZ = roof && point.Z >= roofZ ? roofZ : (int?)null;
            if (flight.Motion.Perched)
            {
                flight.ReleaseFlap = (input & FlightKeys.Flap) != 0;
                BroadcastFlight(frame);
                return;
            }
            // Keep a supported position for logout, world saves and invalid terrain.
            var ground = new JumpPoint(X * FineUnitsPerTile, Y * FineUnitsPerTile, floor);
            // Include the fastest possible descent before the next sample.
            bool near = point.Z - floor <= flight.Motion.ProbeHeight;
            bool changed = X != flight.SafeGround.X || Y != flight.SafeGround.Y || floor != flight.SafeGround.Z;
            if ((near || changed) && CanTouchDown(ground))
            {
                if (near)
                {
                    flight.SupportZ = floor;
                }
                var location = new Point3D(X, Y, floor);
                if (changed && CreatureFlight.Clear(flight.Terrain, point, ground) &&
                    Region.CanMove(this, Direction, location, Location, Map))
                {
                    flight.SafeGround = location;
                }
            }
            BroadcastFlight(frame);
        }

        private bool TryWallLanding(FlightSession flight, JumpPoint start, JumpPoint blocked, out JumpPoint next)
        {
            // A thin wall can share a tile with the pilot. Look back at most
            // one tile for standing room, sweeping the retreat and descent.
            int dx = blocked.X - start.X, dy = blocked.Y - start.Y;
            int length = Math.Max(Math.Abs(dx), Math.Abs(dy));
            for (int back = 0; back <= FineUnitsPerTile; back += FineUnitsPerTile / 2)
            {
                var above = new JumpPoint(start.X - dx * back / length, start.Y - dy * back / length, start.Z);
                int floor = CreatureFlight.Floor(flight.Terrain, above, start.Z);
                var ground = new JumpPoint(above.X, above.Y, floor);
                if (floor > start.Z || !CanTouchDown(ground) ||
                    back > 0 && !CreatureFlight.Clear(flight.Terrain, start, above) ||
                    !CreatureFlight.Clear(flight.Terrain, above, ground) ||
                    !Region.CanMove(this, Direction, new Point3D(ground.TileX, ground.TileY, floor), Location, Map))
                {
                    continue;
                }
                next = back > 0 ? above : new JumpPoint(start.X, start.Y, Math.Max(floor, start.Z - 2));
                return true;
            }
            next = start;
            return false;
        }

        private bool TryFlightDoor(int graphic, JumpPoint target)
        {
            if (graphic < 0) return false;
            // Use the door's normal access checks. Never remove its collision
            // geometry or toggle a door which is already open.
            Item door = null;
#if ServUO
            var items = Map.GetItemsInRange(Location, 2);
#else
            var items = Map.GetItemsInRange<Item>(Location, 2);
#endif
            foreach (Item item in items)
            {
                if (item.ItemID != graphic || !(item is IFlightDoor panel) || panel.Open || panel.Locked ||
                    item.Z + item.ItemData.Height <= Z || item.Z >= Z + CharacterJump.FootHeight ||
                    !CanSee(item) || !InLOS(item)) continue;
                int dx = item.X * FineUnitsPerTile - FlightPosition.X;
                int dy = item.Y * FineUnitsPerTile - FlightPosition.Y;
                int vx = target.X - FlightPosition.X, vy = target.Y - FlightPosition.Y;
                if (dx * vx + dy * vy < 0 || Math.Abs(dx * vy - dy * vx) >
                    FineUnitsPerTile * Math.Max(Math.Abs(vx), Math.Abs(vy))) continue;
                door = item;
                break;
            }
#if ServUO
            items.Free();
#endif
            if (door == null) return false;
            door.OnDoubleClick(this);
            return ((IFlightDoor)door).Open;
        }

        private void HoldFlight(FlightSession flight, JumpPoint start)
        {
            flight.ForcedLanding = false;
            flight.SupportZ = null;
            flight.RoofZ = null;
            BroadcastFlight(flight.Motion.Deflect(start, start));
        }

        private void EndFlight(bool recover = true, bool crash = false)
        {
            var flight = _flight;
            if (flight == null)
            {
                return;
            }
            _flight = null;
#if ServUO
            flight.Timer?.Stop();
#else
            flight.Timer.Cancel();
#endif
            if (Deleted || Map == null || Map == Map.Internal)
            {
                return;
            }
            if (recover && Map == flight.Map && Location == flight.Expected)
            {
                SetLocation(flight.SafeGround, true);
            }
            BroadcastFlight(crash ? FlightFrame.Impact(FlightPosition, (byte)FineFacing)
                : FlightFrame.Touchdown(FlightPosition, (byte)FineFacing, !recover && flight.ForcedLanding));
            _nextJumpTime = unchecked(Core.TickCount + 350);
        }

        private void BroadcastFlight(FlightFrame frame)
        {
#if ServUO
            var packet = FlightWire.Encode(unchecked((uint)Serial.Value), frame);
#else
            var packet = FlightWire.Encode((uint)Serial, frame);
#endif
            var clients = Map.GetClientsInRange(Location);
            foreach (var state in clients)
            {
                if (state.Mobile?.CanSee(this) == true || state == NetState)
                {
#if ServUO
                    state.Send(new JumpPacket(packet));
#else
                    state.Send(packet);
#endif
                }
            }
#if ServUO
            clients.Free();
#endif
        }
    }
}
