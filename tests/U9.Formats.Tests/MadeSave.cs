using System;
using System.IO;
using System.Linq;
using System.Text;

namespace U9.Formats.Tests
{
    /// <summary>A saved game made for the tests, with the parts the program looks for and nothing else.</summary>
    static class MadeSave
    {
        public const int Map = 9, X = 54900, Y = 30600, Z = 2052;

        public static byte[] Text(string s) => Encoding.ASCII.GetBytes(s + "\0");

        /// <summary>What every process writes: nine numbers, a name in 100 bytes, version 0, its objects, and its map.</summary>
        public static void Process(BinaryWriter w, string name, int numbers = 9)
        {
            for (int i = 0; i < numbers; i++) w.Write(0);
            var n = new byte[100];
            Text(name).CopyTo(n, 0);
            w.Write(n);
            w.Write(0);
            w.Write(1);
            w.Write(77);
            w.Write(Map);
        }

        public static void Other(BinaryWriter w) { w.Write(0x20); Process(w, "SomeProcess"); w.Write(new byte[8]); }

        public static byte[] State(Action<BinaryWriter> processes, bool flight, int avatarOffset, int[] spells)
        {
            var s = new MemoryStream();
            var w = new BinaryWriter(s);
            var people = new byte[512 * 316];
            for (int i = 0; i < 512; i++)
            {
                Encoding.ASCII.GetBytes(i == 0 ? "Avatar" : $"Somebody {i}").CopyTo(people, 316 * i + 4);
                people[316 * i + 0x34] = people[316 * i + 0x36] = people[316 * i + 0x38] = 90;
            }
            people[0xC5] = 4;                                               // the mark of the venom
            w.Write(8); w.Write(2);
            var flags = new byte[1024];
            flags[0x1E3] = 1;
            w.Write(flags);
            w.Write(people);
            w.Write(X); w.Write(Y); w.Write(Z);
            w.Write(new byte[876 - 12]);
            w.Write(1); w.Write(1000); w.Write(2);                          // handles; number 1 is the Avatar's object
            for (int i = 0; i < 1000; i++) { w.Write(i == 1 ? 1 : 0); w.Write(i == 1 ? Map : 0); w.Write(i == 1 ? avatarOffset : 0); }
            w.Write(2); w.Write(new byte[53]);                              // camera, no sprites
            w.Write(2); w.Write(new byte[172]); w.Write(flight ? 1 : 0);    // view
            if (flight)
            {
                w.Write(5); w.Write(new byte[12]);
                w.Write(100f); w.Write(200f); w.Write(300f);                // the camera's place before the flight
                w.Write(1.5f); w.Write(0.5f); w.Write(640f);                // yaw, pitch, distance
                w.Write(new byte[173 - 40]);
            }
            w.Write(new byte[48]);
            Other(w);
            processes?.Invoke(w);
            Other(w);
            w.Write(0xA6); w.Write(3); w.Write(new byte[27]);               // the Avatar's movement, with the place twice
            for (int i = 0; i < 2; i++) { w.Write((float)X); w.Write((float)Y); w.Write((float)Z); }
            w.Write(-1);
            w.Write(1);                                                     // one loaded chunk
            w.Write((byte)1); w.Write(X / 1024); w.Write(Y / 1024); w.Write(X / 1024); w.Write(Y / 1024); w.Write(3);
            w.Write((byte)0);
            w.Write(2);
            w.Write(people);
            w.Write(new byte[512 * 16]);
            w.Write(avatarOffset); w.Write(new byte[511 * 4]);
            w.Write(new byte[12 + 352 * 4 + 16]);
            w.Write(3);                                                     // the interface: owned, shown, state
            w.Write(Enumerable.Repeat((byte)1, 11).ToArray()); w.Write(new byte[11]); w.Write(7); w.Write((byte)0); w.Write(new byte[8192]);
            w.Write(1); w.Write(new byte[16]);                              // lights: one and none
            w.Write(1); w.Write(new byte[70]); w.Write(0); w.Write(new byte[100]);
            w.Write(2); w.Write(new byte[157]); w.Write(2); w.Write(new byte[8 + 40]);      // weather
            w.Write(0); w.Write(spells.Length);                             // running spells
            foreach (int id in spells) w.Write(id);
            w.Write(1); w.Write(Map);
            return s.ToArray();
        }

        public static byte[] Game(Action<BinaryWriter> processes = null, bool flight = false, byte[] objects = null, int avatarOffset = 4096, byte[] picture = null, params int[] spells)
        {
            var s = new MemoryStream();
            var w = new BinaryWriter(s);
            void Part(byte[] b) { w.Write(b.Length); w.Write(b); }
            w.Write(Encoding.ASCII.GetBytes("U9:008"));
            Part(Text("play"));
            Part(Text("x"));
            w.Write((float)X); w.Write((float)Y); w.Write((float)Z);
            w.Write(new byte[28]);
            w.Write(Map);
            w.Write(new byte[8]);
            Part(picture ?? new byte[] { 1, 2, 3 });
            Part(State(processes, flight, avatarOffset, spells));
            Part(Text("journal"));
            if (objects != null) { w.Write(Map); Part(objects); }
            w.Write(-1);
            return s.ToArray();
        }
    }
}
