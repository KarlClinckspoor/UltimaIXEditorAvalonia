namespace U9Editor.Core
{
    /// <summary>
    /// Water that takes the breath at the surface: on map 9 only, where it is more than 800 object units deep (0x581190, 0x418B80). A full
    /// breath lasts 30 s at 1500 units and 5 s at 2000; then each picture takes 20 health.
    /// </summary>
    public static class DeepSea
    {
        const int Map = 9, Deep = 800, Strong = 1410;

        /// <param name="water">The water's level in object units.</param>
        /// <param name="ground">The ground's height in terrain steps.</param>
        public static string At(int map, int water, int ground)
        {
            int depth = water - ground * 4;
            return map != Map || depth <= Deep ? null : depth <= Strong ? "deep sea: swimming here slowly takes the breath" : "deep sea: swimming here drowns the Avatar in seconds";
        }
    }
}
