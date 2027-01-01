using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Combat;
using U9.Formats.Text;
using U9.Mods;

namespace U9Editor.Core
{
    // The unsaved changes of the windows that save by themselves, for a recovery copy, and putting them back as undo steps.

    public sealed partial class DialogueEditing
    {
        /// <summary>The lines and voices that differ from the files: what <see cref="Save"/> would write.</summary>
        public List<RecoveryPart> UnsavedParts()
        {
            var parts = new List<RecoveryPart>();
            if (!HasChanges) return parts;
            var saved = TextTable.Load(TextPath);
            var lines = Enumerable.Range(0, Text.Count).Where(i => Text[i] != saved[i]).Select(i => (i, new[] { Encoding.Unicode.GetBytes(Text[i] ?? "") })).ToList();
            if (lines.Count > 0) parts.Add(new("dialogue", TextPath, RecoveryEntries.Pack(lines)));
            if (clipsDirty && SpeechPath != null)
            {
                var voices = newClips.Keys.Union(before.Keys).Order().Where(i => !Same(Record(i), SpeechTable.ReadRecord(SpeechPath, i))).Select(i => (i, new[] { Record(i) })).ToList();
                if (voices.Count > 0) parts.Add(new("voices", SpeechPath, RecoveryEntries.Pack(voices)));
            }
            return parts;
        }

        static bool Same(byte[] a, byte[] b) => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);

        /// <summary>Puts lines and voices of a recovery copy in place of what is there: the lines as one undo step, each voice as another.</summary>
        public bool PutBack(IReadOnlyCollection<RecoveryPart> parts)
        {
            bool any = false;
            if (parts.FirstOrDefault(p => p.Name == "dialogue")?.Data is { } lines)
                any |= SetLines(RecoveryEntries.Unpack(lines).Where(l => l.Number < Text.Count).Select(l => (l.Number, Text[l.Number], Encoding.Unicode.GetString(l.Pieces[0]))));
            if (parts.FirstOrDefault(p => p.Name == "voices")?.Data is { } voices && SpeechPath != null)
                foreach (var (line, p) in RecoveryEntries.Unpack(voices))
                {
                    if (p[0] == null || Same(Record(line), p[0])) continue;
                    bool had = newClips.TryGetValue(line, out var prev);
                    if (!had && !before.ContainsKey(line)) before[line] = SpeechTable.ReadRecord(SpeechPath, line);
                    newClips[line] = p[0];
                    Push(new ClipStep(line, had ? prev : null, p[0]));
                    any = true;
                }
            return any;
        }
    }

    public sealed partial class CombatEditing
    {
        /// <summary>The numbers that differ from the saved ones: of u9.exe's tables, and of NPC.FLX.</summary>
        public List<RecoveryPart> UnsavedParts()
        {
            var parts = new List<RecoveryPart>();
            if (!HasChanges) return parts;
            byte[] now = Tables.Image, saved = Open(Root).Tables.Image;
            var runs = new List<(int, byte[][])>();
            for (int i = 0; i < now.Length; i++)
            {
                if (now[i] == saved[i]) continue;
                int from = i;
                while (i < now.Length && now[i] != saved[i]) i++;
                runs.Add((from, new[] { now[from..i] }));
            }
            if (runs.Count > 0) parts.Add(new("combat", ExePatchFile.PathIn(Root), RecoveryEntries.Pack(runs)));
            var people = Npcs.ChangedRecords().Select(c => (c.Index, new[] { c.Saved, c.Now })).ToList();
            if (people.Count > 0) parts.Add(new("combat-characters", NpcPath, RecoveryEntries.Pack(people)));
            return parts;
        }

        /// <summary>Puts the numbers of a recovery copy in place of what is there; each place in a file is one undo step.</summary>
        public bool PutBack(IReadOnlyCollection<RecoveryPart> parts)
        {
            bool any = false;
            if (parts.FirstOrDefault(p => p.Name == "combat")?.Data is { } tables)
                foreach (var (at, p) in RecoveryEntries.Unpack(tables))
                {
                    if (at < 0 || at + p[0].Length > Tables.Image.Length) throw new InvalidDataException("The recovery copy is of another u9.exe.");
                    var before = Tables.ReadBytes(at, p[0].Length);
                    if (before.AsSpan().SequenceEqual(p[0])) continue;
                    Tables.WriteBytes(at, p[0]);
                    Push(new ExeStep(at, before, p[0]));
                    any = true;
                }
            if (parts.FirstOrDefault(p => p.Name == "combat-characters")?.Data is { } people)
                foreach (var (index, p) in RecoveryEntries.Unpack(people))
                {
                    var before = Npcs.RecordBytes(index);
                    Npcs.PutRecord(index, p[0], p[1]);
                    var after = Npcs.RecordBytes(index);
                    if (before.AsSpan().SequenceEqual(after)) continue;
                    Push(new NpcStep(index, before, after));
                    any = true;
                }
            return any;
        }
    }

    public sealed partial class SaveEditing
    {
        /// <summary>The saved game with its changes, and where the Avatar goes at the first step.</summary>
        public List<RecoveryPart> UnsavedParts() =>
            HasChanges ? new() { new("saved-game", Path, RecoveryEntries.Pack(new[] { (0, new[] { now.Bytes, now.Bound == null ? null : Encoding.UTF8.GetBytes(now.Bound) }) })) } : new();

        /// <summary>Puts the saved game of a recovery copy in place of what is there, as one undo step.</summary>
        public bool PutBack(byte[] data)
        {
            var p = RecoveryEntries.Unpack(data)[0].Pieces;
            if (p[0].AsSpan().SequenceEqual(now.Bytes)) return false;
            var was = now;
            try { Show(new State(p[0], p[1] == null ? null : Encoding.UTF8.GetString(p[1]))); }
            catch { Show(was); throw; }
            undo.Add(was);
            if (undo.Count > Steps) undo.RemoveAt(0);
            redo.Clear();
            return true;
        }
    }
}
