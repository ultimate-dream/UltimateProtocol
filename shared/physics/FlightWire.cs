// SPDX-License-Identifier: BSD-2-Clause
using System;
using Uohd.Movement;

namespace Uohd.Physics
{
    [Flags]
    public enum FlightKeys : byte
    {
        None = 0, Left = 1, Up = 2, Down = 4, Right = 8, Flap = 16, Land = 32
    }

    public readonly struct FlightFrame
    {
        public readonly JumpPoint Point;
        // A turn advances in 3 degree increments from one of sixteen
        // initial facings. 240 steps represent both exactly in one byte.
        public readonly byte HeadingStep, Speed;
        public float Heading => HeadingStep * 1.5f;
        public byte Facing => (byte)(((HeadingStep + 7) / 15) & 15);
        public readonly sbyte Roll, Pitch;
        public readonly bool Active, Flapping;

        // Powered flight tops out at 245. A reserved speed keeps v4 peers
        // tracking position and processing touchdown even without the pose.
        private const byte IcarianRise = 0xFD;
        private const byte FreeFall = 0xFE;
        public bool Ascending => Active && Speed == IcarianRise;
        public bool Ballistic => Ascending || Falling;
        public static FlightFrame Icarian(JumpPoint point, byte heading, sbyte pitch) =>
            new FlightFrame(heading, point, IcarianRise, 0, pitch, true, false);
        public bool Falling => Active && Speed == FreeFall;
        public bool Crash => !Active && Speed == FreeFall;
        public static FlightFrame Fall(JumpPoint point, byte heading) =>
            new FlightFrame(heading, point, FreeFall, 0, 0, true, false);
        public static FlightFrame Impact(JumpPoint point, byte facing) =>
            new FlightFrame(point, facing, FreeFall, 0, 0, false, false);

        // Inactive frames have no airspeed. Reuse that byte for a touchdown
        // cue so older clients still process the ordinary end of flight.
        private const byte ForcedContact = 0xFF;
        public bool ForcedLanding => !Active && Speed == ForcedContact;
        public static FlightFrame Touchdown(JumpPoint point, byte facing, bool forced) =>
            new FlightFrame(point, facing, forced ? ForcedContact : (byte)0, 0, 0, false, false);

        // Ordinary movement and the client's tile list still use signed-byte Z.
        // Leave room for the mobile's head. Only the flight frame carries full altitude.
        public JumpPoint WorldPoint => Active && Point.Z > FlightWire.MobileZLimit
            ? new JumpPoint(Point.X, Point.Y, FlightWire.MobileZLimit) : Point;

        public FlightFrame(JumpPoint point, byte facing, byte speed, sbyte roll, sbyte pitch, bool active, bool flapping)
            : this((byte)(facing * 15), point, speed, roll, pitch, active, flapping) { }

        public FlightFrame(byte headingStep, JumpPoint point, byte speed, sbyte roll, sbyte pitch, bool active, bool flapping)
        {
            Point = point;
            HeadingStep = headingStep;
            Speed = speed;
            Roll = roll;
            Pitch = pitch;
            Active = active;
            Flapping = flapping;
        }
    }

    public static class FlightWire
    {
        public const int TickMs = 100;

        // A press and release can both arrive before a client frame or shard
        // tick. Keep one tap per axis. A quick reversal must not become a
        // two-key brake. Land is handled separately as a one-shot request.
        public static FlightKeys MergeTaps(FlightKeys pending, FlightKeys keys)
        {
            const FlightKeys bank = FlightKeys.Left | FlightKeys.Right;
            const FlightKeys pitch = FlightKeys.Up | FlightKeys.Down;
            if ((keys & bank) != 0) pending &= ~bank;
            if ((keys & pitch) != 0) pending &= ~pitch;
            return pending | keys;
        }

        public const short IcarianBuff = 0x7000;
        public const int IcarianDurationMs = 7000;
        public const int IcarianAltitude = 400;
        public const int FallThreshold = 20; // One story in world Z.
        // The powered clip has ten intervals. Integrate the same cadence for
        // wing impulses on the shard and pose sampling on the client.
        public static float WingKeysPerMs(int speed) => .010f + speed * .00005f;
        public const int MobileZLimit = 110;
        public const int Ceiling = 480;
        public const int MinimumGlideSpeed = 20; // tenths of a tile per second
        public const int BrakeStep = 20;
        public const byte Subcommand = 0x88;
        public const int PayloadLength = 20;
        public const string Takeoff = "fly";
        private const byte PolicyBit = 4;
        private const byte Version = 4;

        public static byte Policy(bool subTile, bool flight) =>
            (byte)(MovementPolicyWire.Encode(subTile) | (flight ? PolicyBit : 0));
        public static bool Enabled(byte flags) => (flags & PolicyBit) != 0;

        // The stock mobtypes.txt CanFlying (0x08) bodies, plus player gargoyles.
        // Both endpoints use the effective body (including BodyMod) so a client
        // animation override cannot grant a form the ability to fly.
        // A distinct static lets the cursor and backpack identify the wearable
        // without confusing ordinary Fey Wings with flight equipment.
        public const int LegacyAngelWingGraphic = 0x5726;
        public const int AngelWingGraphic = 0x6FFE;
        public const int HermesWingGraphic = 0x6FFD;
        public static bool IsWingGraphic(int graphic) => graphic == AngelWingGraphic || graphic == HermesWingGraphic;
        public static bool CanWearWings(int body) => body == 400 || body == 401;

        public static bool HasWings(int body)
        {
            switch (body)
            {
                case 4: case 67: case 754: case 755: case 666: case 667: // gargoyles
                case 9: case 10: case 38: case 40: case 43: // daemons, balron, ice fiend
                case 5: case 6: case 30: case 73: case 831: case 832: // birds and harpies
                case 39: case 317: // mongbat and vampire bat
                case 12: case 49: case 59: case 60: case 61: case 62:
                case 102: case 104: case 106: case 718: case 758: case 826:
                case 1417: case 1418: case 1419: case 1420: case 1421: case 1422:
                    return true;
                default:
                    return false;
            }
        }

        public static string Control(FlightKeys keys) => "fly:" + ((byte)keys).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);

        public static bool TryControl(string command, out FlightKeys keys)
        {
            keys = FlightKeys.None;
            if (command == null || command.Length != 6 || !command.StartsWith("fly:", StringComparison.Ordinal) ||
                command[4] < '0' || command[4] > '9' || command[5] < '0' || command[5] > '9')
            {
                return false;
            }
            int value = (command[4] - '0') * 10 + command[5] - '0';
            if (value > (int)FlightKeys.Land)
            {
                return false;
            }
            keys = (FlightKeys)value;
            return true;
        }

        public static byte[] Encode(uint serial, FlightFrame frame)
        {
            var point = frame.Point;
            return new byte[]
            {
                0xBF, 0, 5 + PayloadLength, 0, Subcommand, Version,
                (byte)(serial >> 24), (byte)(serial >> 16), (byte)(serial >> 8), (byte)serial,
                (byte)(point.X >> 24), (byte)(point.X >> 16), (byte)(point.X >> 8), (byte)point.X,
                (byte)(point.Y >> 24), (byte)(point.Y >> 16), (byte)(point.Y >> 8), (byte)point.Y,
                (byte)(point.Z >> 8), (byte)point.Z, frame.HeadingStep, frame.Speed, (byte)frame.Roll, (byte)frame.Pitch,
                (byte)((frame.Active ? 1 : 0) | (frame.Flapping ? 2 : 0))
            };
        }

        private static int Read(byte[] p, int i) => p[i] << 24 | p[i + 1] << 16 | p[i + 2] << 8 | p[i + 3];

        public static bool TryDecode(byte[] p, out uint serial, out FlightFrame frame) =>
            TryDecode(p, 0, p?.Length ?? 0, out serial, out frame);

        public static bool TryDecode(byte[] p, int start, int length, out uint serial, out FlightFrame frame)
        {
            serial = 0;
            frame = default;
            if (p == null || length != PayloadLength || start < 0 || start > p.Length - length ||
                p[start] != Version || p[start + 15] >= 240 || p[start + 19] > 3 || p[start + 19] == 2)
            {
                return false;
            }
            int z = (short)(p[start + 13] << 8 | p[start + 14]);
            if (z < sbyte.MinValue || z > Ceiling || (p[start + 19] == 0 && z > sbyte.MaxValue))
            {
                return false;
            }
            var point = new JumpPoint(Read(p, start + 5), Read(p, start + 9), z);
            if ((uint)point.TileX > ushort.MaxValue || (uint)point.TileY > ushort.MaxValue)
            {
                return false;
            }
            serial = (uint)Read(p, start + 1);
            frame = new FlightFrame(p[start + 15], point, p[start + 16], (sbyte)p[start + 17], (sbyte)p[start + 18],
                (p[start + 19] & 1) != 0, (p[start + 19] & 2) != 0);
            return true;
        }
    }
}
