using System;

namespace U9.Formats.Terrain
{
    /// <summary>
    /// One terrain height point, packed in a u32:
    /// <list type="bullet">
    /// <item>bits 0-11: height, 0-4095, in steps of 4 object units (1/32 of the distance between points).</item>
    /// <item>bit 12: hole. The quad is not drawn and does not block movement; from far, the ground is drawn coarser and only the sampled points' holes show.</item>
    /// <item>bits 13-14: rotation of the quad's texture in quarter turns (see <see cref="Rotation"/>).</item>
    /// <item>bit 15: which way the quad is split into two triangles (see <see cref="Bit15"/>).</item>
    /// <item>bits 16-19: frame within the texture. Bits 20-21 are not used by the game (0x573800) and 0 in every shipped map; they are kept.</item>
    /// <item>bits 22-31: texture number.</item>
    /// </list>
    /// <para>The rotation was found from the 9-frame transition textures (frames 0-2 an outer corner, 3-5 an inner
    /// corner, 6-8 an edge, each showing the second material at known corners): over Britannia's 80,498 pairs of
    /// neighbouring transition quads, the corners they share agree in 98.2% of pairs under this reading (40% under
    /// the swap/mirror reading it replaces). Bits 13-15 are spread evenly over all points, plain ground included,
    /// so plain ground is turned at random to hide the tiling.</para>
    /// </summary>
    public readonly struct TerrainPoint : IEquatable<TerrainPoint>
    {
        public const int MaxHeight = 0xFFF, MaxFrame = 0xF;

        public readonly uint Raw;

        public TerrainPoint(uint raw) { Raw = raw; }

        public int Height => (int)(Raw & 0xFFF);
        public bool Hole => (Raw & (1u << 12)) != 0;
        /// <summary>
        /// Quarter turns of the texture on the quad east and north of the point. With (u, v) the position in the
        /// quad (u east, v north) and the texture's top row at v = 0 of its coordinates: 0 shows (u, 1 - v), 1 shows
        /// (1 - v, 1 - u), 2 shows (1 - u, v), 3 shows (v, u). So 0 puts the texture's top to the north, 2 turns it
        /// half round, and 1 and 3 are the quarter turns.
        /// </summary>
        public int Rotation => (int)((Raw >> 13) & 3);
        /// <summary>
        /// The diagonal of the quad east and north of the point: set, the south-east to north-west corners are joined;
        /// clear, the south-west to north-east ones (u9.exe's terrain mesh builder, 0x573800). The game's own height at a place
        /// (0x4DFD30) misses the bit and always takes the second: effects, the camera and some spells can be a little off on steep ground.
        /// </summary>
        public bool Bit15 => (Raw & (1u << 15)) != 0;
        public int Frame => (int)((Raw >> 16) & MaxFrame);
        public int Texture => (int)(Raw >> 22);


        public TerrainPoint WithHeight(int height)
        {
            if ((uint)height > MaxHeight) throw new ArgumentOutOfRangeException(nameof(height));
            return new TerrainPoint((Raw & ~0xFFFu) | (uint)height);
        }
        public TerrainPoint WithHole(bool on) => WithBit(12, on);
        public TerrainPoint WithRotation(int quarterTurns) => new TerrainPoint((Raw & ~(3u << 13)) | ((uint)(quarterTurns & 3) << 13));
        public TerrainPoint WithFrame(int frame)
        {
            if ((uint)frame > MaxFrame) throw new ArgumentOutOfRangeException(nameof(frame));
            return new TerrainPoint((Raw & ~((uint)MaxFrame << 16)) | ((uint)frame << 16));
        }
        public TerrainPoint WithTexture(int texture)
        {
            if ((uint)texture > 0x3FF) throw new ArgumentOutOfRangeException(nameof(texture));
            return new TerrainPoint((Raw & 0x003FFFFFu) | ((uint)texture << 22));
        }

        TerrainPoint WithBit(int bit, bool on) => new TerrainPoint(on ? Raw | (1u << bit) : Raw & ~(1u << bit));

        public bool Equals(TerrainPoint other) => Raw == other.Raw;
        public override bool Equals(object obj) => obj is TerrainPoint p && Equals(p);
        public override int GetHashCode() => (int)Raw;
        public static bool operator ==(TerrainPoint a, TerrainPoint b) => a.Raw == b.Raw;
        public static bool operator !=(TerrainPoint a, TerrainPoint b) => a.Raw != b.Raw;
        public override string ToString() =>
            $"h={Height} tex={Texture} frame={Frame}{(Hole ? " hole" : "")} rot={Rotation}{(Bit15 ? " b15" : "")}";
    }
}
