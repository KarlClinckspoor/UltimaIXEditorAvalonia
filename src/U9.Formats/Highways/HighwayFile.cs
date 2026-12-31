using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace U9.Formats.Highways
{
    /// <summary>A point of the network: the link number of its marker (type 1134), and its place in object units.</summary>
    public readonly record struct HighwayPoint(int Id, int X, int Y);

    /// <summary>A way from one point to another through others: the ids in order, the first <see cref="From"/>, the last <see cref="To"/>.</summary>
    public sealed record Highway(int From, int To, int Cost, IReadOnlyList<int> Points)
    {
        /// <summary>The word after the cost: 0 in every shipped highway, not read by the game.</summary>
        public int Unused { get; init; }
    }

    /// <summary>
    /// static/highway.dat: the ways NPCs travel by when their schedules send them somewhere (loaded by u9.exe at 0x4B5730).
    /// u32 point count, u32 highway count; the points, each u32 id, u32 x, u32 y; u32 bytes that follow; the highways, each u16
    /// from, to, point count, cost, 0, then the point ids.
    /// </summary>
    public sealed class HighwayFile
    {
        readonly SortedDictionary<int, HighwayPoint> points = new();
        readonly List<Highway> highways = new();

        public string Path { get; private set; }
        public IReadOnlyCollection<HighwayPoint> Points => points.Values;
        public IReadOnlyList<Highway> Highways => highways;

        public static HighwayFile Load(string path) { var f = Read(File.ReadAllBytes(path)); f.Path = path; return f; }
        public static HighwayFile Read(byte[] data) { var f = new HighwayFile(); f.Put(data); return f; }

        /// <summary>Takes over the content of a file's bytes.</summary>
        public void Put(byte[] d)
        {
            int U32(int at) => at + 4 <= d.Length ? BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at)) : throw Bad();
            int U16(int at) => at + 2 <= d.Length ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at)) : throw Bad();
            static InvalidDataException Bad() => new("highway.dat is cut short or is not a highway file");
            int pointCount = U32(0), count = U32(4), at = 8;
            if (pointCount < 0 || count < 0 || at + 12L * pointCount + 4 > d.Length) throw Bad();
            var newPoints = new List<HighwayPoint>();
            for (int i = 0; i < pointCount; i++, at += 12) newPoints.Add(new HighwayPoint(U32(at), U32(at + 4), U32(at + 8)));
            if (newPoints.Select(p => p.Id).Distinct().Count() != pointCount) throw new InvalidDataException("highway.dat has a point twice");
            at += 4;
            var newHighways = new List<Highway>();
            for (int i = 0; i < count; i++)
            {
                int from = U16(at), to = U16(at + 2), n = U16(at + 4), cost = U16(at + 6), unused = U16(at + 8);
                at += 10;
                var ids = new int[n];
                for (int k = 0; k < n; k++, at += 2) ids[k] = U16(at);
                newHighways.Add(new Highway(from, to, cost, ids) { Unused = unused });
            }
            points.Clear();
            foreach (var p in newPoints) points[p.Id] = p;
            highways.Clear();
            highways.AddRange(newHighways);
        }

        public byte[] ToBytes()
        {
            int size = highways.Sum(h => 10 + 2 * h.Points.Count), at = 8;
            var d = new byte[8 + 12 * points.Count + 4 + size];
            void U32(int v) { BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(at), v); at += 4; }
            void U16(int v) { BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(at), checked((ushort)v)); at += 2; }
            BinaryPrimitives.WriteInt32LittleEndian(d, points.Count);
            BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(4), highways.Count);
            foreach (var p in points.Values) { U32(p.Id); U32(p.X); U32(p.Y); }
            U32(size);
            foreach (var h in highways)
            {
                U16(h.From); U16(h.To); U16(h.Points.Count); U16(h.Cost); U16(h.Unused);
                foreach (int id in h.Points) U16(id);
            }
            return d;
        }

        public HighwayPoint? this[int id] => points.TryGetValue(id, out var p) ? p : null;
        public bool Has(int id) => points.ContainsKey(id);
        public Highway Find(int from, int to) => highways.Find(h => h.From == from && h.To == to);
        /// <summary>The highways a point lies on.</summary>
        public IEnumerable<Highway> Through(int id) => highways.Where(h => h.Points.Contains(id));

        /// <summary>The length of a way in object units (points the file does not have are passed over).</summary>
        public double LengthOf(IEnumerable<int> ids)
        {
            double sum = 0;
            HighwayPoint? last = null;
            foreach (int id in ids)
            {
                if (this[id] is not { } p) continue;
                if (last is { } l) sum += Math.Sqrt(Math.Pow(p.X - l.X, 2) + Math.Pow(p.Y - l.Y, 2));
                last = p;
            }
            return sum;
        }

        /// <summary>What the file holds as a way's cost: its length over 16. The game divides it by the time a schedule gives, for the speed of characters far from the Avatar.</summary>
        public int CostOf(IEnumerable<int> ids) => (int)Math.Clamp(Math.Round(LengthOf(ids) / 16), 1, 65535);

        /// <summary>Adds a point or moves it; the highways through it get their cost anew.</summary>
        public void SetPoint(HighwayPoint p)
        {
            if (p.Id is < 1 or > 65534) throw new ArgumentOutOfRangeException(nameof(p), "A point's id is 1 to 65534.");
            points[p.Id] = p;
            for (int i = 0; i < highways.Count; i++)
                if (highways[i].Points.Contains(p.Id)) highways[i] = highways[i] with { Cost = CostOf(highways[i].Points) };
        }

        /// <summary>Takes a point out of the file; it may not lie on a highway.</summary>
        public void RemovePoint(int id)
        {
            if (Through(id).Any()) throw new InvalidOperationException($"Point {id} is on a highway.");
            points.Remove(id);
        }

        /// <summary>Makes the way between a pair of points these points, new or in place of what it was, with its cost.</summary>
        public Highway SetHighway(IReadOnlyList<int> ids)
        {
            if (ids.Count < 2) throw new ArgumentException("A highway needs at least two points.");
            foreach (int id in ids) if (!Has(id)) throw new ArgumentException($"There is no point {id}.");
            for (int i = 1; i < ids.Count; i++) if (ids[i] == ids[i - 1]) throw new ArgumentException($"Point {ids[i]} comes twice in a row.");
            var h = new Highway(ids[0], ids[^1], CostOf(ids), ids.ToArray());
            int at = highways.FindIndex(x => x.From == h.From && x.To == h.To);
            if (at >= 0) highways[at] = h; else highways.Add(h);
            return h;
        }

        public bool RemoveHighway(int from, int to) => highways.RemoveAll(h => h.From == from && h.To == to) > 0;
    }
}
