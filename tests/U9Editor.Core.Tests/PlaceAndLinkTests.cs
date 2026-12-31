using System;
using System.IO;
using System.Linq;
using System.Reflection;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class PlaceAndLinkTests
    {
        static MapEditor Britannia(out IDisposable keep)
        {
            var open = typeof(EditorTests).GetMethod("Open", BindingFlags.NonPublic | BindingFlags.Static);
            var b = open.Invoke(null, null);
            keep = (IDisposable)b;
            return (MapEditor)b.GetType().GetField("Editor").GetValue(b);
        }

        static MapLink Resolve(MapEditor ed, MapObject zone) =>
            new MapLinks(ed.Scripts, n => n == 9 ? ed.Nonfixed : null).From(9).Single(l => l.Zone == zone);

        [Fact]
        public void PlacingAThroneDrawsItsModel()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                Assert.Equal(ObjectFileKind.Nonfixed, ed.KindFor(2894));        // the shipped throne is nonfixed
                var o = ed.Place(ObjectFileKind.Nonfixed, 2894, 500 * 128, 550 * 128, ed.GroundZ(500 * 128, 550 * 128));
                Assert.Equal(2894, o.Source.Type);
                Assert.Equal(1793, o.Model);                                  // the throne model, as TYPES.DAT says
                Assert.True(ed.Models.SlotOf(o.Id) >= 0);
                ed.Undo();
                Assert.True(o.Source.Removed);
                Assert.False(ed.HasChanges);
            }
        }

        [Fact]
        public void OnlyKindsOfCreatureCanStandOnAMapTwice()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                ed.Characters = U9.Formats.Combat.NpcTable.Load(GamePaths.Find(GameFolder.FindNear(AppContext.BaseDirectory).Root, "runtime/npc.flx"));
                int person = Enumerable.Range(1, 351).First(i => !ed.Characters[i].IsTemplate), kind = Enumerable.Range(1, 351).First(i => ed.Characters[i].IsTemplate);
                Assert.Throws<InvalidOperationException>(() => ed.Place(ObjectFileKind.Nonfixed, person, 510 * 128, 560 * 128, 2000));
                Assert.Throws<InvalidOperationException>(() => ed.Place(ObjectFileKind.Nonfixed, 400, 510 * 128, 560 * 128, 2000));
                Assert.False(ed.HasChanges);
                var creature = ed.Place(ObjectFileKind.Nonfixed, kind, 510 * 128, 560 * 128, 2000);
                Assert.NotNull(ed.Duplicate(creature, 511 * 128, 560 * 128, 2000));

                var p = Prefab.Copy(ed, new[] { creature }, 1, ground: false);
                Assert.Equal((0, 1), (ed.PastePrefab(p, 200, 200, new PasteOptions()) is var r ? r.People : -1, r.Objects.Count));
                BitConverter.TryWriteBytes(p.Objects[0].Tree.Record.AsSpan(0x0A), (ushort)person);
                r = ed.PastePrefab(p, 200, 200, new PasteOptions());
                Assert.Equal((1, 0), (r.People, r.Objects.Count));
            }
        }

        [Fact]
        public void RetargetingTheCaveSendsItToANewArrivalAndUndoPutsItBack()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                var zone = ed.Nonfixed.Objects.Single(o => o.Type == 1111 && Math.Abs(o.PointX - 573.0) < 0.3 && Math.Abs(o.PointRow - 262.4) < 0.3);
                var link = Resolve(ed, zone);
                Assert.Equal(89, link.DestinationMap);
                int oldSlot = link.TriggerSlot;

                int newLink = ed.FreeLink();
                var arrival = ed.NewArrival(newLink, 510 * 128, 560 * 128, ed.GroundZ(510 * 128, 560 * 128));
                ed.RetargetLink(link, 9, newLink, 1134);

                var now = Resolve(ed, zone);
                Assert.NotEqual(oldSlot, now.TriggerSlot);                     // a new slot: other zones keep the old script
                Assert.Equal((9, newLink), (now.DestinationMap, now.DestinationLink));
                Assert.Equal(arrival.Source, now.Arrival.Object);
                Assert.True(ed.ScriptsChanged);

                ed.Undo();
                ed.Undo();
                var back = Resolve(ed, zone);
                Assert.Equal((oldSlot, 89), (back.TriggerSlot, back.DestinationMap));
                Assert.False(ed.Scripts.IsUsed(now.TriggerSlot));
                Assert.False(ed.HasChanges);
            }
        }

        [Fact]
        public void ARetargetedLinkNoLongerAsksForASecondMarker()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                var zone = ed.Nonfixed.Objects.Single(o => o.Type == 1111 && Math.Abs(o.PointX - 573.0) < 0.3 && Math.Abs(o.PointRow - 262.4) < 0.3);
                int slot = Resolve(ed, zone).TriggerSlot;
                ed.SetScriptOps(slot, TriggerScripts.ChangeMapScript(5, 0, 89, 0xC1));     // effect, processes go on, keep the offset
                var link = Resolve(ed, zone);
                Assert.Equal(0xC1, link.Flags);
                ed.RetargetLink(link, 9, 77);
                Assert.Equal((9, 77, 0x41), (Resolve(ed, zone).DestinationMap, Resolve(ed, zone).DestinationLink, Resolve(ed, zone).Flags));
            }
        }

        [Fact]
        public void ARetargetedScriptDoesTheRestAsBefore()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                var zone = ed.Nonfixed.Objects.Single(o => o.Type == 1111 && Math.Abs(o.PointX - 573.0) < 0.3 && Math.Abs(o.PointRow - 262.4) < 0.3);
                int slot = Resolve(ed, zone).TriggerSlot;
                TriggerOp first = new(0x1013, 0x1FFF, 7), last = new(0x1101, 1096, 1), end = new(0x10FF, 0, 0);
                ed.SetScriptOps(slot, new[] { first, new TriggerOp(0x111F, 0, 0x0159), last, end });
                var old = Resolve(ed, zone);
                Assert.Equal(1, old.OpIndex);
                ed.RetargetLink(old, 9, 77);
                var now = Resolve(ed, zone);
                Assert.Equal((9, 77, 1), (now.DestinationMap, now.DestinationLink, now.Flags));
                var ops = ed.Scripts[now.TriggerSlot];
                Assert.Equal(new[] { first.ToString(), "1011:46e,4d", "101f:0,109", $"1011:0,{zone.Link:x}", last.ToString(), end.ToString() }, ops.Select(o => o.ToString()));
            }
        }

        [Fact]
        public void FreeNumbersAreOnesTheGameLeavesAlone()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                var used = ed.Nonfixed.Objects.Select(o => o.Link).ToHashSet();
                var free = ed.FreeLinks(200);
                Assert.Equal(200, free.Distinct().Count());
                Assert.All(free, n => Assert.True(n is > 0 and < MapEditor.FirstWipedLink && !used.Contains(n)));
                Assert.Equal(free[0], ed.FreeLink());
                Assert.NotNull(MapEditor.LinkWarning(30000));
                Assert.Null(MapEditor.LinkWarning(29999));
            }
        }

        [Fact]
        public void TheAvatarAndTypesTheGameLacksAreNotPlaced()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                Assert.Equal(5784, ed.Types.Loaded);
                Assert.Throws<InvalidOperationException>(() => ed.Place(ObjectFileKind.Nonfixed, 0, 64000, 64000, 0));
                Assert.Throws<InvalidOperationException>(() => ed.Place(ObjectFileKind.Nonfixed, 5784, 64000, 64000, 0));
                Assert.Throws<InvalidOperationException>(() => ed.Place(ObjectFileKind.Fixed, 8191, 64000, 64000, 0));
                Assert.False(ed.HasChanges);
            }
        }

        [Fact]
        public void AScriptLongerThanTheGamesRoomIsRefusedAndOneWithoutAnEndGetsOne()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                int slot = ed.Scripts.FreeSlot();
                var op = new TriggerOp(0x1011, 0, 1);
                Assert.Throws<InvalidOperationException>(() => ed.SetScriptOps(slot, Enumerable.Repeat(op, 85).ToArray()));
                Assert.False(ed.Scripts.IsUsed(slot));
                ed.SetScriptOps(slot, Enumerable.Repeat(op, 84).ToArray());
                Assert.Equal(85, ed.Scripts[slot].Length);
                Assert.Equal(TriggerOp.End, ed.Scripts[slot][^1].Command);
            }
        }

        [Fact]
        public void ANewLinkCopiedFromTheCaveLandsOnItsArrival()
        {
            var ed = Britannia(out var keep);
            using (keep)
            {
                var cave = ed.Nonfixed.Objects.Single(o => o.Type == 1111 && Math.Abs(o.PointX - 573.0) < 0.3 && Math.Abs(o.PointRow - 262.4) < 0.3);
                var seg = ed.Nonfixed.Data.AsSpan(ed.Nonfixed.DataStart + cave.PropertyOffset, 16).ToArray();
                int newLink = ed.FreeLink();
                var arrival = ed.NewArrival(newLink, 505 * 128, 548 * 128, ed.GroundZ(505 * 128, 548 * 128));
                var zone = ed.NewLink(cave.Raw, seg, 520 * 128, 540 * 128, ed.GroundZ(520 * 128, 540 * 128), 9, newLink);

                var l = Resolve(ed, zone.Source);
                Assert.Equal(arrival.Source, l.Arrival.Object);
                Assert.Equal(cave.Properties.Params[0], zone.Source.Properties.Params[0]);   // same trigger area
            }
        }
    }
}
