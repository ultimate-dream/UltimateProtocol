// SPDX-License-Identifier: BSD-2-Clause
using System;
using Uohd.World;

namespace Uohd.Physics
{
    // Input can change several times between shard beats. Land is an edge,
    // while even a quick press and release must drive one beat.
    internal struct FlightInput
    {
        private FlightKeys _held, _pending;

        public void Receive(FlightKeys keys)
        {
            FlightKeys previous = _held;
            _held = keys;
            if (keys == FlightKeys.Land)
            {
                if (previous != FlightKeys.Land) _pending = FlightKeys.Land;
            }
            else
            {
                if (_pending == FlightKeys.Land && (keys & (FlightKeys.Flap | FlightKeys.Down)) != 0)
                    _pending = FlightKeys.None;
                if (_pending == FlightKeys.Land) return;
                _pending = FlightWire.MergeTaps(_pending, keys);
            }
        }

        public FlightKeys Take()
        {
            var pending = _pending;
            _pending = FlightKeys.None;
            if (pending == FlightKeys.Land) return pending;
            return _held == FlightKeys.Land ? FlightKeys.None : _held | pending;
        }
    }

    // Only the shard advances the integrator. Keep fractions across beats, including
    // shallow banks where rounding each individual movement would erase the turn.
    public sealed class CreatureFlight
    {
        private double _x, _y, _z, _heading;
        private double _dx, _dy, _dz;
        // The feet stay planted through the crouch. Movement is displayed
        // one beat behind the server, with push-off around 250 ms.
        private static readonly int[] LiftSteps = { 0, 0, 6, 8, 6 };
        public const int LiftHeight = 20;
        public const int SkimHeight = 3;
        public const int ApproachHeight = 7;
        public const int SupportProbeHeight = ApproachHeight + 8;
        // A full-speed Hermes dive covers just under 19 Z per server tick.
        public int ProbeHeight => _powerScale == 2 ? ApproachHeight + 19 : SupportProbeHeight;
        private int _roll, _pitch, _lift;
        // Airspeed in tenths of a tile/s. Only round for the byte on the wire.
        private double _speed = 40;
        private readonly int _powerScale;
        private double MaxPoweredSpeed => _powerScale * 1.25 * 98;
        private byte ReportedSpeed => (byte)Math.Round(_speed, MidpointRounding.AwayFromZero);
        private int _turnRate, _holdTicks;
        private bool _hover;
        private double _wingPhase;
        public bool Landing { get; private set; }
        public FlightFrame Frame { get; private set; }
        public bool Perched { get; private set; }

        public CreatureFlight(JumpPoint start, byte facing, bool hermes = false)
        {
            _powerScale = hermes ? 2 : 1;
            _x = start.X;
            _y = start.Y;
            _z = start.Z;
            _heading = facing * 22.5;
            Frame = new FlightFrame(start, facing, 0, 0, 0, true, true);
        }

        // Arrest the descent at the real altitude, without replaying a
        // ground launch. Keep lateral momentum within the new wing limits.
        internal static CreatureFlight Catch(CharacterFall fall, bool hermes)
        {
            var frame = fall.Frame;
            var motion = new CreatureFlight(frame.Point, frame.Facing, hermes)
            {
                _lift = LiftSteps.Length,
                _heading = frame.Heading
            };
            double dx = fall.TravelX, dy = fall.TravelY;
            double speed = Math.Sqrt(dx * dx + dy * dy) * 100 / CharacterJump.TileDistance;
            motion._speed = Math.Min(speed, motion.MaxPoweredSpeed);
            double scale = speed > 0 ? motion._speed / speed : 0;
            motion._dx = dx * scale;
            motion._dy = dy * scale;
            motion.Frame = new FlightFrame(frame.HeadingStep, frame.Point, motion.ReportedSpeed, 0, 0, true, false);
            return motion;
        }

        private static int Approach(int value, int target, int step) =>
            value + Math.Max(-step, Math.Min(step, target - value));

        public FlightFrame Advance(FlightKeys keys, int? supportZ = null)
        {
            if (keys == FlightKeys.Land) Landing = true;
            else if ((keys & (FlightKeys.Flap | FlightKeys.Down)) != 0) Landing = false;
            if (Landing)
            {
                _lift = LiftSteps.Length;
            }
            bool lifting = _lift < LiftSteps.Length;
            // Only flare over a verified landing surface under our feet. A
            // neighbouring roof or wall must not initiate a landing.
            int gap = supportZ.HasValue ? Frame.Point.Z - supportZ.Value : int.MaxValue;
            bool dive = (keys & FlightKeys.Up) != 0 && (keys & FlightKeys.Down) == 0;
            // During a dive the flare must arrest forward travel over the
            // verified support. Levelling the pitch first converts dive speed
            // into a long ground skim. Keep settling if the pilot lets go.
            bool steep = _pitch <= -42 && (keys & (FlightKeys.Down | FlightKeys.Flap)) == 0;
            if (!lifting && gap > 0 && gap <= ApproachHeight && (dive || steep))
            {
                Landing = true;
                _speed = 0;
            }
            // Both turn keys act as an air brake. Ignore brief overlaps while
            // reversing a turn. Releasing the controls normally keeps gliding.
            const FlightKeys both = FlightKeys.Left | FlightKeys.Right;
            bool powered = (keys & FlightKeys.Flap) != 0;
            _holdTicks = !lifting && !Landing && !powered && (keys & both) == both ? Math.Min(3, _holdTicks + 1) : 0;
            if (powered || Landing) _hover = false;
            else if (_holdTicks == 3) _hover = true;
            bool brake = Landing || !lifting && !_hover && gap == 1 &&
                (keys & (FlightKeys.Down | FlightKeys.Flap)) == 0 && _pitch <= 0;
            bool flap = lifting || !brake && (powered || _hover);
            if (brake)
            {
                keys = FlightKeys.None;
            }
            int bank = ((keys & FlightKeys.Right) != 0 ? 1 : 0) - ((keys & FlightKeys.Left) != 0 ? 1 : 0);
            int climb = ((keys & FlightKeys.Down) != 0 ? 1 : 0) - ((keys & FlightKeys.Up) != 0 ? 1 : 0);
            _turnRate = Approach(_turnRate, bank * 90, 30);
            _heading = (_heading + _turnRate * .1 + 360) % 360;
            _roll = Approach(_roll, _turnRate / (_hover ? 6 : 2), 9);
            _pitch = Approach(_pitch, _hover ? 0 : climb * 70, 14);
            // Only the powered envelope changes with the harness. Both variants
            // coast at the same speed and sweep the full distance each beat.
            int trim = _pitch < 0 ? -_pitch * 45 / 70 : -_pitch * 20 / 70;
            double target = flap ? Math.Min(MaxPoweredSpeed, _powerScale * 1.25 * (85 + trim))
                : Math.Max(FlightWire.MinimumGlideSpeed, 40 + trim);
            double stroke = 0;
            if (!lifting)
            {
                double previous = _wingPhase;
                _wingPhase = (_wingPhase + FlightWire.WingKeysPerMs(Frame.Speed) * FlightWire.TickMs / 10) % 1;
                // Difference of heights, so holding level never accumulates lift.
                if (flap) stroke = Math.Sin(_wingPhase * 2 * Math.PI) - Math.Sin(previous * 2 * Math.PI);
                double thrust = flap ? _powerScale * (5 + Math.Round(2 * stroke)) : _speed > target ? 1.5 : 3;
                double step = brake ? FlightWire.BrakeStep : _hover ? 9 : thrust;
                double delta = (brake || _hover ? 0 : target) - _speed;
                _speed += Math.Max(-step, Math.Min(step, delta));
                if (!brake && !_hover)
                {
                    _speed = Math.Max(_speed, FlightWire.MinimumGlideSpeed);
                }
            }
            double radians = _pitch * Math.PI / 180;
            double distance = lifting ? 0 : _speed * Math.Cos(radians) * CharacterJump.TileDistance / 100.0;
            _dx = distance * Math.Sin(_heading * Math.PI / 180);
            _dy = -distance * Math.Cos(_heading * Math.PI / 180);
            // A tile is 70/9 height units. Slow powered hovering moves
            // vertically without steering into a dive or pitching the body.
            double dz = lifting ? LiftSteps[_lift++] : Landing ? -3 :
                _hover ? climb * 2 : Math.Sin(radians) * _speed * 7 / 90 - (flap ? 0 : .25 * Math.Cos(radians));
            if (!lifting && flap && (_z < FlightWire.Ceiling || dz < 0)) dz += stroke * .42;
            if (!brake && gap > 0 && gap <= ProbeHeight) dz = Math.Max(dz, 1 - gap);
            if (brake && gap > 0 && gap <= ApproachHeight)
            {
                // Ease the last few steps and finish braking before planting.
                dz = Math.Max(dz, gap > 5 ? -2 : -1);
                if (_speed > 0 && gap == 1)
                {
                    dz = 0;
                }
            }
            _dz = Math.Min(FlightWire.Ceiling - _z, dz);
            _x += _dx;
            _y += _dy;
            _z += _dz;
            var point = new JumpPoint((int)Math.Round(_x), (int)Math.Round(_y), (int)Math.Round(_z));
            Frame = new FlightFrame((byte)Math.Round(_heading / 1.5), point,
                lifting ? (byte)0 : ReportedSpeed, (sbyte)_roll, (sbyte)_pitch, true, flap);
            return Frame;
        }

        // A roof can be solid without being a legal floor to stand or log out on.
        // Only a deliberate approach may stop on it. Skim past during normal travel.
        public FlightFrame FollowRoof(JumpPoint start, int roof, FlightKeys keys)
        {
            var next = Frame.Point;
            bool approach = Landing || (keys & (FlightKeys.Up | FlightKeys.Down)) == FlightKeys.Up;
            bool touch = approach && Frame.Speed == 0 && start.Z >= roof && next.Z <= roof;
            int z = touch ? roof : Math.Min(FlightWire.Ceiling, Math.Max(next.Z, roof + (approach ? 1 : 2)));
            if (!touch && z == next.Z) return Frame;
            _z = z;
            _dz = z - start.Z;
            if (touch)
            {
                _dx = _dy = _dz = _speed = 0;
                _pitch = _roll = _turnRate = 0;
                Perched = true;
                Landing = false;
            }
            Frame = new FlightFrame(Frame.HeadingStep, new JumpPoint(next.X, next.Y, z), Frame.Speed,
                (sbyte)_roll, (sbyte)_pitch, true, !touch && Frame.Flapping);
            return Frame;
        }

        // Keep the turn so the pilot can bank away. A blocked displacement
        // must not accumulate or become the velocity of a dropped item.
        public FlightFrame Deflect(JumpPoint start, JumpPoint accepted, bool preserveSpeed = false, bool land = false)
        {
            _x = accepted.X;
            _y = accepted.Y;
            _z = accepted.Z;
            _dx = accepted.X - start.X;
            _dy = accepted.Y - start.Y;
            _dz = accepted.Z - start.Z;
            if (land || _dx == 0 && _dy == 0 && !preserveSpeed)
            {
                _speed = 0;
            }
            _lift = LiftSteps.Length;
            Perched = false;
            Landing = land;
            Frame = new FlightFrame(Frame.HeadingStep, accepted, ReportedSpeed, Frame.Roll, Frame.Pitch, true, !land);
            return Frame;
        }

        // Use the unrounded movement of the last accepted beat. Deriving this
        // from successive integer Z positions would lose most shallow descents.
        public BodyState Drop()
        {
            const double scale = (double)SpherePhysics.TickMs / FlightWire.TickMs;
            return new BodyState
            {
                X = Frame.Point.X * SpherePhysics.FineUnit,
                Y = Frame.Point.Y * SpherePhysics.FineUnit,
                Z = SpherePhysics.ZToQ(Frame.Point.Z),
                VX = (long)Math.Round(_dx * SpherePhysics.FineUnit * scale),
                VY = (long)Math.Round(_dy * SpherePhysics.FineUnit * scale),
                VZ = (long)(_dz * SpherePhysics.One * 9 / 70 * scale),
                Yaw = SpherePhysics.YawOfFineFacing(Frame.Facing)
            };
        }

        // At cave mouths the terrain is the mountain *above* a separate
        // static floor. The entrance stairs can straddle both sets of heights.
        [ThreadStatic] private static SphereStatic[] _passageTiles;

        private static int? LandBelow(IJumpTerrain terrain, int x, int y, int z, out int ceiling)
        {
            ceiling = int.MaxValue;
            int? land = terrain.TryGetJumpLandZ(x, y, out int walk) ? walk : (int?)null;
            if (land.HasValue && walk <= z + SkimHeight) return land;
            if (!terrain.GetLand(x, y, out int raw, out bool blocked)) return land;

            var tiles = _passageTiles ?? (_passageTiles = new SphereStatic[256]);
            int count = terrain.GetStatics(x, y, tiles);
            int best = int.MinValue;
            for (int i = 0; i < count; i++)
            {
                var t = tiles[i];
                if (!t.Surface || t.Impassable || t.Roof || t.Wet || t.Wall) continue;
                int top = t.Z + (t.Bridge ? t.Height / 2 : t.Height);
                if (top > z + SkimHeight) continue;
                if ((blocked && raw >= top + CharacterJump.FootHeight) || (t.Bridge && top <= raw && raw <= top + 5))
                    best = Math.Max(best, top);
            }
            if (best == int.MinValue) return land;
            if (raw >= best + CharacterJump.FootHeight)
            {
                if (z >= raw) return land;
                ceiling = raw;
            }
            return best;
        }

        public static int Floor(IJumpTerrain terrain, JumpPoint point, int fromZ, int? waterZ = null)
        {
            int? land = LandBelow(terrain, point.TileX, point.TileY, fromZ, out _);
            // The swimming plane replaces interpolated bank corners. Dry
            // floors and decks above it still win the support query.
            if (waterZ.HasValue && (!land.HasValue || land.Value < waterZ.Value)) land = waterZ;
            long support = SpherePhysics.GroundAt(terrain, point.X * SpherePhysics.FineUnit,
                point.Y * SpherePhysics.FineUnit, SpherePhysics.ZToQ(fromZ), land, stepUpZ: 0, jumpLanding: true);
            return SpherePhysics.QToZ(support + SpherePhysics.ZToQ(1) / 2);
        }

        // Probe a bounded path around a post, never just its endpoint. A
        // successful sidestep must also leave a clear forward path. This
        // prevents alternating left and right against a continuous fence.
        public static bool TryRoute(IJumpTerrain terrain, JumpPoint start, FlightFrame frame, FlightKeys keys,
            out JumpPoint next, out bool brake)
        {
            next = start;
            brake = false;
            int dx = frame.Point.X - start.X, dy = frame.Point.Y - start.Y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < 1) return false;
            bool ClearPath(JumpPoint a, JumpPoint b) => Sweep(terrain, a, b, true, true, out _);
            var level = new JumpPoint(frame.Point.X, frame.Point.Y, start.Z);
            if (Sweep(terrain, start, level, true, true, out int graphic, out int hitStep))
            {
                return false;
            }
            int side = (keys & FlightKeys.Left) != 0 ? -1 : 1;
            double reach = Math.Max(distance, CharacterJump.TileDistance);
            int aheadX = (int)Math.Round(dx * reach / distance);
            int aheadY = (int)Math.Round(dy * reach / distance);
            for (int width = 6; width <= 18; width += 6)
            for (int pass = 0; pass < 2; pass++)
            {
                int offset = pass == 0 ? side * width : -side * width;
                int sx = (int)Math.Round(-dy * offset / distance);
                int sy = (int)Math.Round(dx * offset / distance);
                var around = new JumpPoint(start.X + sx, start.Y + sy, start.Z);
                var ahead = new JumpPoint(around.X + aheadX, around.Y + aheadY, start.Z);
                if (!ClearPath(start, around) || !ClearPath(around, ahead)) continue;
                double scale = Math.Min(1, distance / width);
                next = new JumpPoint(start.X + (int)Math.Round(sx * scale),
                    start.Y + (int)Math.Round(sy * scale), start.Z);
                return true;
            }

            // Duck under a lintel if there is still a clear path above ground.
            int floor = Floor(terrain, start, start.Z);
            for (int drop = 2; drop <= 12 && start.Z - drop > floor; drop += 2)
            {
                var lower = new JumpPoint(start.X, start.Y, start.Z - drop);
                if (!ClearPath(start, lower)) break;
                if (!ClearPath(lower, new JumpPoint(level.X, level.Y, lower.Z))) continue;
                next = new JumpPoint(start.X, start.Y, start.Z - 2);
                return true;
            }

            // Check the entire lip and the headroom above it before rising.
            // Down is the pilot's pull-up control. A slow approach settles
            // vertically on the near side using the ordinary touchdown checks.
            bool climb = frame.Speed >= 50 || frame.Pitch > 0 || (keys & FlightKeys.Down) != 0;
            int rise = Math.Min(10, FlightWire.Ceiling - start.Z);
            var up = new JumpPoint(start.X, start.Y, start.Z + rise);
            if (climb && graphic >= 0 && rise > 0 && ClearPath(start, up))
            {
                // Measure from first contact, independent of speed. Allow a
                // single tile plus room for the body to clear both edges.
                // The original flight line must be open on the far side.
                const int span = CharacterJump.TileDistance + 2 * Shapes.BodyRadius + 2;
                int major = Math.Max(Math.Abs(dx), Math.Abs(dy));
                int check = hitStep + span;
                var far = new JumpPoint(start.X + dx * check / major, start.Y + dy * check / major, up.Z);
                var exit = new JumpPoint(far.X, far.Y, start.Z);
                if (ClearPath(up, far) && ClearPath(far, exit))
                {
                    next = new JumpPoint(start.X, start.Y, start.Z + Math.Min(3, rise));
                    return true;
                }
            }
            if (climb || start.Z <= floor || start.Z - floor > SupportProbeHeight ||
                !Clear(terrain, start, new JumpPoint(start.X, start.Y, floor))) return false;
            brake = true;
            next = new JumpPoint(start.X, start.Y, Math.Max(floor, start.Z - 2));
            return true;
        }

        public static bool Clear(IJumpTerrain terrain, JumpPoint from, JumpPoint to, bool airborne = false,
            int? waterZ = null) => Sweep(terrain, from, to, airborne, false, out _, out _, waterZ);

        public static bool Sweep(IJumpTerrain terrain, JumpPoint from, JumpPoint to, bool airborne,
            bool harness, out int obstacle) =>
            Sweep(terrain, from, to, airborne, harness, out obstacle, out _);

        private static bool Sweep(IJumpTerrain terrain, JumpPoint from, JumpPoint to, bool airborne,
            bool harness, out int obstacle, out int hitStep, int? waterZ = null)
        {
            hitStep = 0;
            obstacle = -1;
            const long unit = SpherePhysics.FineUnit;
            // A flyer can tuck its feet over a lip. Keep the top of the box
            // fixed and leave launch, touchdown and recovery sweeps full size.
            int tuck = airborne ? SkimHeight : 0;
            long inset = SpherePhysics.ZToQ(tuck);
            long skin = SpherePhysics.ZToQ(1) / 16 + inset;
            // A prone pilot fits under a lintel. Keep the standing envelope
            // for walking, touchdown, launch and naturally flying creatures.
            int head = harness && airborne ? 11 : CharacterJump.FootHeight;
            long height = SpherePhysics.ZToQ(head) - inset;
            int lastX = int.MinValue, lastY = int.MinValue, ceiling = int.MaxValue;
            int? support = null;
            // Interpolated land and footprint tests sample the destination of each sweep.
            int count = Math.Max(1, Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)));
            count = Math.Max(count, Math.Abs(to.Z - from.Z));
            long x = from.X * unit, y = from.Y * unit, z = SpherePhysics.ZToQ(from.Z) + skin;
            for (int i = 1; i <= count; i++)
            {
                long tx = from.X * unit + (to.X - from.X) * unit * i / count;
                long ty = from.Y * unit + (to.Y - from.Y) * unit * i / count;
                long tz = SpherePhysics.ZToQ(from.Z) + SpherePhysics.ZToQ(to.Z - from.Z) * i / count + skin;
                int tileX = SpherePhysics.TileOf(tx), tileY = SpherePhysics.TileOf(ty);
                if (tileX != lastX || tileY != lastY)
                {
                    lastX = tileX;
                    lastY = tileY;
                    support = LandBelow(terrain, tileX, tileY, from.Z, out ceiling);
                }
                if (ceiling != int.MaxValue && tz + height > SpherePhysics.ZToQ(ceiling)) return false;
                if (SpherePhysics.SweepWorld(terrain, x, y, z, tx, ty, tz, Shapes.BodyRadius * unit,
                    height, out var hit, waterZ ?? support, waterLanding: waterZ.HasValue, jumpStartZ: from.Z + tuck))
                {
                    obstacle = hit.Graphic;
                    hitStep = i;
                    return false;
                }
                x = tx;
                y = ty;
                z = tz;
            }
            return true;
        }
    }
}
