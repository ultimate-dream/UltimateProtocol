// SPDX-License-Identifier: BSD-2-Clause
using System;

namespace Uohd.Physics
{
    // Keep sub-Z height and the velocity of the last accepted step. Never
    // derive velocity from the rounded (and sometimes clamped) mobile Z.
    public sealed class CharacterFall
    {
        private const double Beat = (double)FlightWire.TickMs / SpherePhysics.TickMs;
        private const double Acceleration = SpherePhysics.Gravity * Beat * Beat;
        private double _x, _y, _z, _vx, _vy, _vz;
        private readonly byte _heading;
        private int _peak;
        private bool _icarian;
        public JumpPoint Point { get; private set; }
        public FlightFrame Frame
        {
            get
            {
                if (!_icarian || _vz <= 0) return FlightFrame.Fall(Point, _heading);
                double horizontal = Math.Sqrt(_vx * _vx + _vy * _vy) * SpherePhysics.FineUnit;
                var pitch = (sbyte)Math.Round(Math.Atan2(_vz, horizontal) * 180 / Math.PI);
                return FlightFrame.Icarian(Point, _heading, pitch);
            }
        }
        public int Drop => _peak - Point.Z;
        internal double TravelX => _vx;
        internal double TravelY => _vy;
        public bool Landed { get; private set; }

        public CharacterFall(JumpPoint start, byte heading, BodyState velocity)
        {
            Point = start;
            _heading = heading;
            _peak = start.Z;
            _x = start.X;
            _y = start.Y;
            _z = SpherePhysics.ZToQ(start.Z);
            _vx = velocity.VX * Beat / SpherePhysics.FineUnit;
            _vy = velocity.VY * Beat / SpherePhysics.FineUnit;
            _vz = velocity.VZ * Beat;
        }

        public static CharacterFall FromStep(JumpPoint from, JumpPoint to, byte facing, int milliseconds)
        {
            long scale = SpherePhysics.FineUnit * SpherePhysics.TickMs;
            return new CharacterFall(to, (byte)(facing * 15), new BodyState
            {
                VX = (to.X - from.X) * scale / Math.Max(1, milliseconds),
                VY = (to.Y - from.Y) * scale / Math.Max(1, milliseconds)
            });
        }

        // The scroll sets the apex in world Z. The gait sets the lateral
        // velocity independently, just as it does for an ordinary jump.
        public static CharacterFall IcarianLaunch(JumpPoint start, byte facing, int dx, int dy, int movementBeatMs)
        {
            var from = new JumpPoint(start.X - dx, start.Y - dy, start.Z);
            var arc = FromStep(from, start, facing, movementBeatMs);
            double rise = SpherePhysics.ZToQ(FlightWire.IcarianAltitude - start.Z);
            arc._vz = Math.Sqrt(2 * Acceleration * rise);
            arc._icarian = true;
            return arc;
        }

        internal static int Support(IJumpTerrain terrain, JumpPoint at, int fromZ, int? waterZ, out bool onRoof)
        {
            int floor = CreatureFlight.Floor(terrain, at, fromZ, waterZ);
            onRoof = SpherePhysics.TryRoofSupport(terrain, at, floor, fromZ, out int roof);
            return onRoof ? roof : floor;
        }

        // Sample the parabola along the path, sweeping the standing body
        // between samples. A wall takes the lateral momentum, a ceiling the
        // upward momentum. Either way gravity continues on the next beat.
        public bool Advance(IJumpTerrain terrain, Func<JumpPoint, int, int?> water = null)
        {
            if (Landed) return false;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(_vx), Math.Abs(_vy)) / 4));
            steps = Math.Max(steps, (int)Math.Ceiling((Math.Abs(_vz) + Acceleration) / SpherePhysics.ZToQ(3)));
            double dt = 1.0 / steps;
            for (int i = 0; i < steps; i++)
            {
                _x += _vx * dt;
                _y += _vy * dt;
                _z += (_vz - Acceleration * dt / 2) * dt;
                _vz -= Acceleration * dt;
                int z = SpherePhysics.QToZ((long)_z + SpherePhysics.ZToQ(1) / 2);
                if (z >= FlightWire.Ceiling && _vz > 0)
                {
                    _z = SpherePhysics.ZToQ(z = FlightWire.Ceiling);
                    _vz = 0;
                }
                if (!TryPlace(terrain, (int)Math.Round(_x), (int)Math.Round(_y), z, water))
                {
                    _x = Point.X;
                    _y = Point.Y;
                    _vx = _vy = 0;
                    if (!TryPlace(terrain, Point.X, Point.Y, z, water))
                    {
                        if (z <= Point.Z) return false;
                        _z = SpherePhysics.ZToQ(Point.Z);
                        _vz = 0;
                    }
                }
                if (Landed) break;
            }
            return true;
        }

        private bool TryPlace(IJumpTerrain terrain, int x, int y, int z, Func<JumpPoint, int, int?> water)
        {
            var at = new JumpPoint(x, y, z);
            int? wet = z <= sbyte.MaxValue ? water?.Invoke(at, Point.Z) : null;
            int floor = Support(terrain, at, Point.Z, wet, out _);
            if (floor > Point.Z || z < sbyte.MinValue && floor < sbyte.MinValue) return false;
            var next = new JumpPoint(x, y, Math.Max(floor, z));
            if (!CreatureFlight.Clear(terrain, Point, next, waterZ: wet == floor ? wet : null)) return false;
            Point = next;
            _peak = Math.Max(_peak, next.Z);
            Landed = z <= floor && _vz <= 0;
            return true;
        }
    }
}
