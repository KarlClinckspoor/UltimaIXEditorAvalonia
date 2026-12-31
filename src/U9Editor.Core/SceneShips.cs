using System;
using System.Linq;
using System.Numerics;

namespace U9Editor.Core
{
    /// <summary>How a ship rolls on the waves, all the time and wherever it is (0x61EFE0). The game starts it at a random moment.</summary>
    internal static class SceneWaves
    {
        const float Rate = 0.05f, Heave = 8;

        public static float Up(double ms) => MathF.Sin(Turn(ms, 1.8f)) * Heave;
        /// <summary>About the ship's own axes: up to 6 degrees along its length, up to 3.4 across.</summary>
        public static Quaternion Roll(double ms) =>
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Sin(Turn(ms, 1.5f)) * MathF.PI / 30) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Cos(Turn(ms, 1.35f)) * 3.4f * MathF.PI / 180);
        static float Turn(double ms, float halfTurns) => (float)(ms / 1000 * Rate * halfTurns * Math.PI);
    }

    public sealed partial class SceneRun
    {
        /// <summary>The movement controller of the two ships, Raven's and the pirates'.</summary>
        const int ShipController = 19;
        /// <summary>The objects that say where Raven's ship lies at a quay, and where it goes to when it leaves.</summary>
        const int DockType = 5454, OpenWaterType = 5455;
        /// <summary>The marker a ship goes to without casting off first: the one from which it moors.</summary>
        const int MooringLink = 407;
        const float SeaLevel = 2008;
        const int ShipReach = 0xA00, DockReach = 0x380, OpenWaterReach = 0x580, DockMs = 4000;
        /// <summary>How long casting off takes where it is not known what is solid: as measured at the only quay that a shipped scene leaves so.</summary>
        const int CastOffMs = 1070;
        const double SailPerSecond = 200, ShipTurnPerSecond = 45;

        /// <summary>The game ends casting off when nothing solid above the sea is under the ship any more (0x61FB70); never later than the whole way.</summary>
        int CastOffTime(SceneActor a, Vector3 quay, Vector3 water)
        {
            var (height, radius) = world.ModelBody(a.Model.At(now));
            if (world.Solid?.Invoke(new(quay.X, quay.Y), new(water.X, water.Y), radius, height) is not { } ground) return CastOffMs;
            int ms = 0;
            while (ms < DockMs && ground.Under(Vector3.Lerp(quay, water, (float)ms / DockMs)).Z > SeaLevel) ms += 33;
            return Math.Clamp(ms, 33, DockMs);
        }

        bool IsShip(SceneActor a) => a.IsNpc && !a.IsAvatar && world.Npcs?.ControllerOf(a.Type) == ShipController;

        void Float(SceneActor a)
        {
            a.OnWaves = true;
            a.Position.Set(now, a.Position.At(now) with { Z = SeaLevel });
        }

        /// <summary>
        /// Activity 30: a ship sails from marker to marker, each with the next link, then again from the first. It turns
        /// while it sails, both evenly, and goes on when both are done; at each marker the marker's second script runs.
        /// </summary>
        void Sail(SceneActor a, int first)
        {
            if (!IsShip(a) || a.DockedAt > now || Marker(a.Position.At(now), first, ShipReach) == null) return;
            a.Sails = true;
            int run = a.MoveRun;
            void Leg(int link)
            {
                var from = a.Position.At(now);
                var m = Marker(from, link, ShipReach) ?? Marker(from, link = first, ShipReach);
                if (m == null) { Stop(a); Moor(a); return; }
                var to = m.Position.At(now) with { Z = SeaLevel };
                double sails = Math.Max(1000, Vector3.Distance(from, to) / SailPerSecond * 1000), turns = 0;
                float yaw = to == from ? MathF.PI : MathF.Atan2(to.X - from.X, from.Y - to.Y);
                double off = Math.Abs(MathF.IEEERemainder(yaw - Yaw(a.Rotation.At(now)), 2 * MathF.PI)) * 180 / Math.PI;
                if (off > 1) TurnTo(a, yaw, turns = Math.Max(100, off / ShipTurnPerSecond * 1000));
                a.Position.Add(now, now + sails, f => Vector3.Lerp(from, to, (float)f));
                Touch(a);
                At(now + Math.Max(sails, turns), () =>
                {
                    if (run != a.MoveRun || a.Gone) return;
                    RunScript(m, 2);
                    if (run == a.MoveRun && a.Asked == null && !a.Gone) Leg(link + 1);
                });
            }
            // one that already lies at its first marker runs the script there at once and sails for the next
            if (Marker(a.Position.At(now), first, ShipReach) is { } here && new Vector2(here.Position.At(now).X - a.Position.At(now).X, here.Position.At(now).Y - a.Position.At(now).Y).Length() < 64)
            {
                RunScript(here, 2);
                if (run == a.MoveRun && a.Asked == null && !a.Gone) Leg(first + 1);
                return;
            }
            if (first != MooringLink && Nearest(DockType, a, 64) != null && Nearest(OpenWaterType, a, OpenWaterReach) is { } open)
            {
                Vector3 quay = a.Position.At(now), water = open.Position.At(now) with { Z = SeaLevel };
                int off = CastOffTime(a, quay, water);
                a.Position.Add(now, now + off, f => Vector3.Lerp(quay, water, (float)f * off / DockMs));
                float heading = Yaw(a.Rotation.At(now)), turn = MathF.IEEERemainder(Yaw(open.Rotation.At(now)) - heading, 2 * MathF.PI);
                a.Rotation.Add(now, now + off, f => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, heading + turn * (float)f * off / DockMs));
                At(now + off, () => { if (run == a.MoveRun && !a.Gone) Leg(first); });
            }
            else Leg(first);
        }

        /// <summary>The nearest object of a type in a square around a ship.</summary>
        SceneActor Nearest(int type, SceneActor a, int reach)
        {
            var at = a.Position.At(now);
            return OfClass(type).Where(d => !d.Gone && d.Position.At(now) is var p && Math.Abs(p.X - at.X) <= reach && Math.Abs(p.Y - at.Y) <= reach && Math.Abs(p.Z - at.Z) <= 1000)
                .OrderBy(d => Vector3.DistanceSquared(d.Position.At(now), at)).FirstOrDefault();
        }

        /// <summary>A ship that no longer sails goes to the quay, when one is near.</summary>
        void Moor(SceneActor a)
        {
            if (!a.Sails) return;
            a.Sails = false;
            var from = a.Position.At(now);
            if (Nearest(DockType, a, DockReach) is not { } dock) return;
            var to = dock.Position.At(now) with { Z = SeaLevel };
            a.DockedAt = now + DockMs;
            a.Position.Add(now, now + DockMs, f => Vector3.Lerp(from, to, (float)f));
            TurnTo(a, Yaw(dock.Rotation.At(now)), DockMs);
        }
    }
}
