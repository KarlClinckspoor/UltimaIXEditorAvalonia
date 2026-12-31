using System;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Saves;
using Xunit;

namespace U9.Formats.Tests
{
    /// <summary>
    /// Saved games made here, with the parts the program looks for and nothing else. With U9_SAVES naming a folder of real
    /// ones, those are read, written back and repaired too.
    /// </summary>
    public class SavedGameTests
    {
        const int Map = 9, X = 54900, Y = 30600, Z = 2052;

        static byte[] Text(string s) => Encoding.ASCII.GetBytes(s + "\0");

        /// <summary>What every process writes: nine numbers, a name in 100 bytes, version 0, its objects, and its map.</summary>
        static void Process(BinaryWriter w, string name, int numbers = 9)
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

        static void Other(BinaryWriter w) { w.Write(0x20); Process(w, "SomeProcess"); w.Write(new byte[8]); }

        static byte[] State(Action<BinaryWriter> processes, bool flight, int avatarOffset, int[] spells)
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

        static byte[] Game(Action<BinaryWriter> processes = null, bool flight = false, byte[] objects = null, int avatarOffset = 4096, params int[] spells)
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
            Part(new byte[] { 1, 2, 3 });
            Part(State(processes, flight, avatarOffset, spells));
            Part(Text("journal"));
            if (objects != null) { w.Write(Map); Part(objects); }
            w.Write(-1);
            return s.ToArray();
        }

        static void Venom(BinaryWriter w) { w.Write(0xD2); Process(w, "VenomProcess"); w.Write(new byte[24]); }
        static void Fade(BinaryWriter w, int direction) { w.Write(0x99); Process(w, "FadeArmor"); w.Write(1); w.Write(new byte[8]); w.Write(direction); w.Write(new byte[20]); }
        static void Poison(BinaryWriter w) { w.Write(0xA3); w.Write(1.4f); Process(w, "PoisonCamCon"); w.Write(new byte[18]); }

        [Fact]
        public void A_saved_game_is_written_as_it_was_read()
        {
            var b = Game();
            var g = SavedGame.Read(b);
            Assert.Equal(b, g.ToBytes());
            Assert.Equal(("play", Map, (X, Y, Z)), (g.Name, g.Map, g.Place));
            Assert.Empty(g.Faults());
        }

        [Fact]
        public void Other_and_damaged_files_are_refused()
        {
            var b = Game();
            Assert.Throws<InvalidDataException>(() => SavedGame.Read(new byte[100]));
            foreach (int n in new[] { 5, 40, 5000, b.Length - 1 }) Assert.Throws<InvalidDataException>(() => SavedGame.Read(b[..n]));
            Assert.Throws<InvalidDataException>(() => SavedGame.Read(b.Append((byte)0).ToArray()));
        }

        [Fact]
        public void Numbers_and_flags_are_kept_in_both_tables()
        {
            var g = SavedGame.Read(Game());
            var a = g.Character(0);
            a.SetMaxHealth(300);
            a.SetHealth(250);
            a.Strength = 3;
            a.SetSkill(WeaponSkill.Bow, 2);
            a.SetSpell(20, true);
            g.SetFlag(700, 1);
            g = SavedGame.Read(g.ToBytes());
            a = g.Character(0);
            Assert.Equal((250, 300, 3, 2, true, false, 1), (a.Health, a.MaxHealth, a.Strength, a.Skill(WeaponSkill.Bow), a.KnowsSpell(20), a.KnowsSpell(21), g.GetFlag(700)));
            Assert.True(g.Raw(0).SequenceEqual(g.Raw2(0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => a.SetHealth(301));
            Assert.Throws<ArgumentOutOfRangeException>(() => a.Strength = 4);
            Assert.Throws<ArgumentOutOfRangeException>(() => g.SetFlag(1024, 1));
        }

        [Fact]
        public void Each_record_that_crashes_the_game_is_found_and_only_it_is_taken_out()
        {
            var clean = SavedGame.Read(Game()).ToBytes();
            void Check(SaveFault fault, Action<BinaryWriter> record, params int[] spells)
            {
                var g = SavedGame.Read(Game(record, spells: spells));
                Assert.Equal(new[] { fault }, g.Faults());
                g.Repair(fault);
                Assert.Empty(g.Faults());
                if (fault == SaveFault.SerpentVenom)
                {
                    Assert.Equal(0, g.GetFlag(0x1E3));
                    Assert.Equal(0, g.Raw(0)[0xC5] | g.Raw2(0)[0xC5]);
                    Assert.Equal(clean.Length, g.ToBytes().Length);
                }
                else Assert.Equal(clean, g.ToBytes());
            }
            Check(SaveFault.SerpentVenom, Venom);
            Check(SaveFault.ArmorFade, w => Fade(w, 0));
            Check(SaveFault.Armageddon, w => w.Write(0x97), 10);
            Check(SaveFault.PoisonEdge, Poison);
            Check(SaveFault.WardrobeDoors, w => { w.Write(0x3C); Process(w, "AnimateWardrobeProcess"); w.Write(new byte[152]); w.Write(2); w.Write(110); w.Write(10); w.Write(new byte[17]); });
            Check(SaveFault.TimeStop, w => w.Write(0x87), 10);
            Assert.Empty(SavedGame.Read(Game(w => Fade(w, 1))).Faults());       // fading out does no harm
        }

        [Fact]
        public void A_running_invisibility_and_a_Time_Stop_before_somebodys_movement_are_found()
        {
            var clean = SavedGame.Read(Game()).ToBytes();
            void Invisible(BinaryWriter w)
            {
                w.Write(0x84); Process(w, "SpellInvis");
                w.Write(4); w.Write(new byte[20]); w.Write(0x1A); w.Write(new byte[32]); w.Write(1); w.Write(new byte[16]);
            }
            var g = SavedGame.Read(Game(Invisible));
            g.Character(0).PutInt(0x48, 0x200);
            Assert.Equal(new[] { SaveFault.InvisibilityRunning }, g.Faults());
            g.Repair(SaveFault.InvisibilityRunning);
            Assert.Equal(clean, g.ToBytes());

            foreach (var (type, lead) in new[] { (0x55, 10), (0x60, 10), (0x5F, 18) })
            {
                void Movement(BinaryWriter w) { w.Write(type); w.Write(Enumerable.Repeat((byte)9, lead).ToArray()); Process(w, "Movement"); w.Write(new byte[40]); }
                g = SavedGame.Read(Game(w => { w.Write(0x87); Movement(w); }, spells: 10));
                Assert.Equal(new[] { SaveFault.TimeStop }, g.Faults());
                g.Repair(SaveFault.TimeStop);
                Assert.Equal(SavedGame.Read(Game(Movement)).ToBytes(), g.ToBytes());
            }
        }

        /// <summary>The number at the end of another record is left alone, also when a real Time Stop was taken out before.</summary>
        [Fact]
        public void A_number_that_looks_like_Time_Stop_is_none_without_a_spell_that_has_no_record()
        {
            static void Torch(BinaryWriter w, int id, int last) { w.Write(0xD4); w.Write(id); Process(w, "AvatarTorch", 8); w.Write(new byte[8]); w.Write(last); }
            foreach (int last in new[] { 0x87, 0x97 })
            {
                Assert.Empty(SavedGame.Read(Game(w => Torch(w, 5, last))).Faults());
                Assert.Empty(SavedGame.Read(Game(w => Torch(w, 5, last), spells: 5)).Faults());      // the spell with that number has a record
                var g = SavedGame.Read(Game(w => { w.Write(0x87); Torch(w, 5, last); }, spells: 10));
                var before = g.ToBytes();
                Assert.NotEmpty(g.Faults());
                Assert.Throws<InvalidDataException>(() => g.Repair(SaveFault.TimeStop));             // which of the two?
                Assert.Equal(before, g.ToBytes());
            }
        }

        /// <summary>The faults of the saved games made for this (not in the repository); the cheats of the games they come from do not count.</summary>
        [Theory]
        [InlineData("healthy-1-new-game")]
        [InlineData("healthy-3-britannia-later")]
        [InlineData("healthy-4-abyss-many-maps")]                   // 135 before a creature's record
        [InlineData("trap-torch-ends-in-135")]
        [InlineData("trap-torch-ends-in-151")]
        [InlineData("trap-135-before-first-process", SaveFault.Seat)]
        [InlineData("timestop-running", SaveFault.TimeStop)]
        [InlineData("armageddon-running", SaveFault.Armageddon)]
        [InlineData("invisibility-running", SaveFault.InvisibilityRunning)]
        [InlineData("poisoned-fails-4096", SaveFault.PoisonEdge)]
        [InlineData("poisoned", SaveFault.Seat, SaveFault.PoisonEdge)]
        [InlineData("chair-walking", SaveFault.Seat)]
        [InlineData("chair-sitting", SaveFault.Seat)]
        [InlineData("bed-lying", SaveFault.Seat)]
        [InlineData("cast-light-4-frames")]
        [InlineData("cast-light-12-frames")]
        [InlineData("conversation")]
        [InlineData("blow-1", SaveFault.Blow)]
        [InlineData("blow-2", SaveFault.Blow)]
        public void Real_games_have_the_faults_they_were_made_with(string name, params SaveFault[] faults)
        {
            string file = Path.Combine(Environment.GetEnvironmentVariable("U9_SAVES") ?? "", name + ".sav");
            Assert.SkipWhen(!File.Exists(file), "Set U9_SAVES to the folder with these saved games.");
            using var flx = FlxArchive.Open(GameData.PathOf(Path.Combine("static", "anim.flx")));
            var g = SavedGame.Load(file);
            g.Animations = n => n < flx.Count && flx.Read(n) is { Length: > 40 } r ? ModelAnimation.Read(r) : null;
            Assert.Equal(faults, g.Faults().Where(f => f != SaveFault.Invulnerable));
            Assert.Equal(name == "poisoned-fails-4096", g.PoisonStopsLoading);
            var types = TypeTable.Load(GameData.PathOf(Path.Combine("static", "TYPES.DAT")));
            g.ClassOf = t => t < types.Count ? types[t].Usecode : 0;
            foreach (var f in g.Faults()) g.Repair(f);
            Assert.Empty(g.Faults());
            Assert.Equal(name is "chair-sitting" or "chair-walking" or "bed-lying", g.SeatFreed);
            Assert.Empty(SavedGame.Read(g.ToBytes()).Faults());
        }

        /// <summary>It depends on where in the file the record lies: 14 places in 4096.</summary>
        [Fact]
        public void Which_poisoned_games_cannot_be_loaded_is_known()
        {
            // a process without a type the game knows would do: only the length in front of the poison changes
            bool Bad(int n) => SavedGame.Read(Game(w => { w.Write(0x20); Process(w, "Filler"); w.Write(new byte[8 + n]); Poison(w); })).PoisonStopsLoading;
            int one = Enumerable.Range(0, 4096 / 14 + 1).Select(i => 14 * i).Single(Bad);
            Assert.Equal(14, Enumerable.Range(one - 14, 29).Where(n => n >= 0).Count(Bad));
        }

        /// <summary>Somebody at a time in an attack, on one track of five.</summary>
        static void Attack(BinaryWriter w, int time, bool avatar, int listener = 13)
        {
            w.Write(avatar ? 0xD5 : 0x62); w.Write(1.2f); Process(w, avatar ? "AvatarAnimCon" : "UAAnimCon(Goblin)");
            w.Write(new byte[4 + 12 + 2 + 4 + 24 + 1 + 264 + 12 + 2 + 12 + 8]);
            for (int k = 0; k < 5; k++)
            {
                w.Write(1f);
                if (k != 2) { w.Write(-1); continue; }
                w.Write(214); w.Write(1f); w.Write(time); w.Write(time + 1); w.Write(new byte[33]); w.Write(listener); w.Write(new byte[44]);
            }
            w.Write(0);
        }

        [Theory]
        [InlineData(528, true, false)]         // a blow at 533
        [InlineData(900, false, false)]        // the last was at 799
        [InlineData(528, true, true)]
        [InlineData(900, false, true)]
        public void A_blow_about_to_land_is_stepped_over(int time, bool lands, bool avatar)
        {
            using var flx = FlxArchive.Open(GameData.PathOf(Path.Combine("static", "anim.flx")));
            SavedGame Open(byte[] b) { var g = SavedGame.Read(b); g.Animations = n => ModelAnimation.Read(flx.Read(n)); return g; }
            var b = Game(w => Attack(w, time, avatar));
            Assert.Empty(SavedGame.Read(b).Faults());       // not known without the animations
            Assert.Empty(Open(Game(w => Attack(w, time, avatar, 0x18))).Faults());      // a spell waits for it, not the fight
            var g = Open(b);
            Assert.Equal(lands ? new[] { SaveFault.Blow } : Array.Empty<SaveFault>(), g.Faults());
            g.Repair(SaveFault.Blow);
            Assert.Empty(Open(g.ToBytes()).Faults());
            Assert.Equal(b.Length, g.ToBytes().Length);
        }

        /// <summary>The Avatar's movement with all its parts, so far as they are looked at.</summary>
        static byte[] WithMovement(int marks, float step)
        {
            var s = new MemoryStream();
            var w = new BinaryWriter(s);
            w.Write(0xA6); w.Write(3); w.Write(new byte[31 + 10]);
            Process(w, "AvatarMovementCon");
            w.Write(1); w.Write(marks); w.Write(new byte[282]); w.Write(step); w.Write(new byte[200]);
            var movement = s.ToArray();
            // in place of the short one of State
            var b = Game();
            int at = b.AsSpan().IndexOf(new byte[] { 0xA6, 0, 0, 0, 3, 0, 0, 0 });
            var r = b.Take(at).Concat(movement).Concat(b.Skip(at + 35 + 24)).ToArray();
            int length = 6 + 4 + 5 + 4 + 2 + 52 + 4 + 3;      // where the length of the state is
            BitConverter.TryWriteBytes(r.AsSpan(length), BitConverter.ToInt32(r, length) + r.Length - b.Length);
            return r;
        }

        [Theory]
        [InlineData(0x4139, 15f)]       // on the way to a chair
        [InlineData(0x0D39, 50f)]       // in bed
        public void An_Avatar_saved_on_a_seat_stands_up(int marks, float step)
        {
            var healthy = WithMovement(0x4139, 50);
            Assert.Empty(SavedGame.Read(healthy).Faults());
            var g = SavedGame.Read(WithMovement(marks, step));
            Assert.Equal(new[] { SaveFault.Seat }, g.Faults());
            g.Repair(SaveFault.Seat);
            Assert.Equal(healthy, g.ToBytes());
        }

        [Fact]
        public void The_mark_of_the_wizard_eye_is_cleared()
        {
            var g = SavedGame.Read(Game());
            var healthy = g.ToBytes();
            g.SetFlag(766, 1);
            Assert.Equal(new[] { SaveFault.WizardEye }, g.Faults());
            g.Repair(SaveFault.WizardEye);
            Assert.Equal(healthy, g.ToBytes());
            Assert.True(SavedGame.OnlyWhenNamed(SaveFault.ShipUnderWay));
        }

        [Theory]
        [InlineData(19, true)]
        [InlineData(3, false)]              // not a ship
        public void A_ship_under_way_is_found_and_stopped(byte controller, bool found)
        {
            const int Ship = 185;
            var map = ObjectMap.Load(GameData.PathOf(Path.Combine("runtime", "nonfixed.9")), ObjectFileKind.Nonfixed);
            var o = map.Objects.First(x => x.Type >= 512 && map.CanLeaveChunk(x));
            BitConverter.TryWriteBytes(map.Data.AsSpan(o.FileOffset + 0x0A), (ushort)Ship);
            Assert.Equal(Ship, o.Type);
            map.ClearFlags(o, 0x4000);
            var still = map.ToBytes();
            map.AddFlags(o, 0x4000);
            var g = SavedGame.Read(Game(objects: map.ToBytes()));
            g.Raw2(Ship)[0xB0] = controller;
            Assert.Equal(found, g.Faults().Contains(SaveFault.ShipUnderWay));
            if (!found) return;
            g.Repair(SaveFault.ShipUnderWay);
            Assert.DoesNotContain(SaveFault.ShipUnderWay, g.Faults());
            Assert.True(g.ToBytes().AsSpan().IndexOf(still) > 0);
        }

        [Fact]
        public void What_should_have_ended_is_ended()
        {
            var g = SavedGame.Read(Game());
            g.Character(0).PutInt(0x48, 0x400201);
            Assert.Equal(new[] { SaveFault.Invulnerable, SaveFault.Invisible }, g.Faults());
            g.Repair(SaveFault.Invulnerable);
            g.Repair(SaveFault.Invisible);
            Assert.Empty(g.Faults());
            Assert.Equal(0x400000, BitConverter.ToInt32(g.Raw(0).Slice(0x48)));
            Assert.True(g.Raw(0).SequenceEqual(g.Raw2(0)));
        }

        [Fact]
        public void A_camera_flight_ends_with_the_view_and_the_interface_back()
        {
            var g = SavedGame.Read(Game(flight: true));
            Assert.Equal(new[] { SaveFault.CameraFlight }, g.Faults());
            g.Repair(SaveFault.CameraFlight);
            Assert.False(g.InFlight);
            Assert.Equal(SavedGame.Read(Game()).ToBytes().Length, g.ToBytes().Length);
            Assert.Empty(SavedGame.Read(g.ToBytes()).Faults());
        }

        /// <summary>Britannia as shipped with an Avatar on it, and where they are in the file.</summary>
        static byte[] WithAvatar(out int offset)
        {
            var m = ObjectMap.Load(GameData.PathOf(Path.Combine("runtime", $"nonfixed.{Map}")), ObjectFileKind.Nonfixed);
            var record = new byte[32];
            m.Data.AsSpan(m.Objects.First(o => o.Type == 1134).FileOffset, 32).CopyTo(record);
            record[0x0A] = record[0x0B] = 0;
            var a = m.Add(record, null, X, Y, Z);
            Assert.Equal(0, a.Type);
            offset = a.FileOffset - m.DataStart;
            return m.ToBytes();
        }

        [Theory]
        [InlineData(X + 100, Y - 200)]
        [InlineData(65600, 67800)]
        public void The_Avatar_moves_with_all_that_points_at_them(int x, int y)
        {
            var objects = WithAvatar(out int offset);
            var g = SavedGame.Read(Game(objects: objects, avatarOffset: offset));
            g.MoveAvatar(x, y, 2600);
            g = SavedGame.Read(g.ToBytes());
            Assert.Equal((x, y, 2600), g.Place);
            g.MoveAvatar(X, Y, Z);              // found again where the saved game says, or this throws
            Assert.Equal((X, Y, Z), g.Place);
            Assert.Throws<ArgumentOutOfRangeException>(() => g.MoveAvatar(-1, Y, Z));
        }

        [Fact]
        public void A_square_with_somebody_in_it_is_refused()
        {
            var g = SavedGame.Read(Game(objects: WithAvatar(out int offset), avatarOffset: offset));
            Assert.Throws<InvalidOperationException>(() => g.MoveAvatar(64236, 67800, 2640));     // Mariah's
        }

        [Fact]
        public void Real_saved_games_are_read_written_and_repaired()
        {
            string folder = Environment.GetEnvironmentVariable("U9_SAVES");
            Assert.SkipWhen(string.IsNullOrEmpty(folder), "Set U9_SAVES to a folder with saved games.");
            foreach (var f in Directory.GetFiles(folder, "*.sav"))
            {
                var b = File.ReadAllBytes(f);
                var g = SavedGame.Read(b);
                Assert.Equal(b, g.ToBytes());
                foreach (var fault in g.Faults()) g.Repair(fault);
                Assert.Empty(SavedGame.Read(g.ToBytes()).Faults());
            }
        }
    }
}
