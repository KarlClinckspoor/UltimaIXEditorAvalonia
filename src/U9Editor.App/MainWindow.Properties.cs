using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Adding and removing object properties, their help, and the type-wide values of TYPES.DAT.</summary>
    public partial class MainWindow
    {
        sealed class PropChoice
        {
            public int Id;
            /// <summary>What other objects of the type have there most often; null when none has the property.</summary>
            public (int A, int B)? Usual;
            public string Words;
            public override string ToString() => PropertyNames.NameOf(Id) + (Words != null ? ": here usually " + Words : "");
        }

        static readonly (int Bit, string Name, string Tip)[] typeFlags =
        {
            (0x01, "Never hidden", "TYPES.DAT flag 0x01: always drawn, also when the walls between two spaces hide it"),
            (0x02, "Not with scenery", "TYPES.DAT flag 0x02: people, creatures and things that can be pushed (weight below 255) collide with it; what cannot move does not"),
            (0x04, "Not with its like", "TYPES.DAT flag 0x04: two things that both have it never collide with each other"),
            (0x08, "Camera passes", "TYPES.DAT flag 0x08: does not block the camera"),
            (0x10, "Door between spaces", "TYPES.DAT flag 0x10: a door, which closes the opening between two spaces"),
            (0x20, "Unique model", "TYPES.DAT flag 0x20: no place in the game was found that reads it"),
            (0x40, "Detail", "TYPES.DAT flag 0x40: small scenery, which stops nobody until its model is loaded"),
            (0x80, "Takes things", "TYPES.DAT flag 0x80: a container; the player can put things in"),
            (0x100, "Mesh collision", "TYPES.DAT flag 0x100: collides with its model's faces"),
        };
        readonly Dictionary<int, CheckBox> typeFlagBoxes = new Dictionary<int, CheckBox>();
        int typeShown = -1;

        readonly List<(uint Bits, CheckBox Tick)> objectFlagBoxes = new List<(uint, CheckBox)>();
        bool showingFlags;

        /// <summary>A tick for each flag a person may want to change; a click changes all selected objects.</summary>
        void ShowFlags(SceneObject o)
        {
            if (o == null || editor == null) return;
            showingFlags = true;
            if (objectFlagBoxes.Count == 0)
                foreach (var (bits, name, tip) in MapEditor.ObjectFlags)
                {
                    var tick = new CheckBox { Content = name, FontSize = 11 };
                    ToolTip.SetTip(tick, tip);
                    tick.IsCheckedChanged += (s, e) => { if (!showingFlags) SetFlags(bits, tick.IsChecked == true); };
                    objectFlagBoxes.Add((bits, tick));
                    ObjectFlagPanel.Children.Add(tick);
                }
            foreach (var (bits, tick) in objectFlagBoxes) tick.IsChecked = (o.Source.Flags & bits) == bits;
            showingFlags = false;
        }

        void SetFlags(uint bits, bool on)
        {
            if (editor == null || selected == null) return;
            var all = View.Selection.Count > 1 ? View.Selection.ToList() : new List<SceneObject> { selected };
            Edit(() => { if (editor.SetFlags(all, bits, on)) StatusText.Text = $"{MapEditor.ObjectFlags.First(f => f.Bits == bits).Name}: {(on ? "on" : "off")}{(all.Count > 1 ? $" for {all.Count} objects" : "")}. Ctrl+Z undoes it."; });
            if (selected != null) ShowFlags(selected);
        }

        /// <summary>The object's link number, and the size of a trigger zone, in words the game's own two numbers do not have.</summary>
        void ShowLinkAndZone(SceneObject o)
        {
            bool own = o != null && editor != null && o.Kind == ObjectFileKind.Nonfixed && propTarget == o.Source;
            LinkRow.IsVisible = own;
            ZoneRow.IsVisible = own && editor.PropertiesOf(o.Source).Any(p => p.Id == PropertySegment.TriggerArea);
            if (!own) return;
            ObjectLink.Text = o.Source.Link.ToString();
            if (o.Source.Type >= 0x200 && o.Source.Link == 0 && o.Source.Properties?.TriggerSlots().Any(s => s > 0) == true)
                PropHelpText.Text = "Its link number is 0, so the game never runs its scripts. Give it a free number.";
            if (!ZoneRow.IsVisible) return;
            var z = Spawns.ZoneOf(o.Source);
            string Points(int units) => (units / 128.0).ToString("0.##", CultureInfo.InvariantCulture);
            (ZoneWidth.Text, ZoneDepth.Text, ZoneHeight.Text) = (Points(z.Width), Points(z.Depth), Points(z.Height));
        }

        void OnObjectLinkKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { OnObjectLinkSet(sender, e); e.Handled = true; } }
        void OnZoneKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { OnZoneSet(sender, e); e.Handled = true; } }

        void OnObjectLinkFree(object sender, RoutedEventArgs e)
        {
            if (editor?.Nonfixed != null) ObjectLink.Text = editor.FreeLink().ToString();
        }

        void OnObjectLinkSet(object sender, RoutedEventArgs e)
        {
            if (propOwner == null || editor == null) return;
            if (!ParseValue(ObjectLink.Text, out int link)) { StatusText.Text = "A link number is a whole number from 0 to 65535."; return; }
            var o = propOwner;
            Edit(() =>
            {
                if (Many is { } all && propTarget == o.Source)
                {
                    int n = editor.SetObjectLinks(all, link);
                    StatusText.Text = n == 0 ? "They have that link number already." : $"The link number of {n} objects is now {link}. {(MapEditor.LinkWarning(link) is string lw ? lw + " " : "")}Ctrl+Z undoes it.";
                }
                else if (editor.SetObjectLink(o, link)) StatusText.Text = $"The link number is now {link}. {(MapEditor.LinkWarning(link) is string w && !(o.Source.Type == 3030 && link is >= 32768 and <= 65000) ? w + " " : "")}Ctrl+Z undoes it.";
            });
            ShowContents(o, sameObject: true);
        }

        void OnZoneSet(object sender, RoutedEventArgs e)
        {
            if (propOwner == null || editor == null) return;
            bool Units(TextBox box, out int units)
            {
                bool ok = double.TryParse(box.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v is > 0 and < 126;
                units = ok ? Math.Max(1, (int)Math.Round(v * 128)) : 0;
                return ok;
            }
            if (!Units(ZoneWidth, out int w) || !Units(ZoneDepth, out int d) || !Units(ZoneHeight, out int h)) { StatusText.Text = "Type the zone's width, depth and height in points, such as 3, 3 and 3."; return; }
            var o = propOwner;
            Edit(() =>
            {
                if (editor.SetZoneSize(o, w, d, h)) StatusText.Text = "The zone has its new size. Ctrl+Z undoes it.";
            });
            ShowContents(o, sameObject: true);
        }

        void ShowTypeAndAddRow(SceneObject o)
        {
            var target = o != null ? propTarget ?? o.Source : null;
            ShowType(target?.Type ?? -1);
            bool canAdd = o != null && editor != null && o.Kind == ObjectFileKind.Nonfixed && target != null;
            PropAddId.IsEnabled = canAdd;
            if (!canAdd) { PropAddId.ItemsSource = null; return; }
            var have = editor.PropertiesOf(target).Select(p => p.Id).ToHashSet();
            // what its kind carries on this map comes first, with the commonest values
            var usual = ObjectSearch.UsualProperties(editor.Nonfixed.Objects.Where(x => x.Type == target.Type));
            PropAddId.ItemsSource = PropertyNames.All.Keys
                .Where(id => !have.Contains(id) && MeaningOf(id, target.Type).Use == PropertyUse.ByHand)
                .Select(id => (Id: id, At: usual.FindIndex(u => u.Id == id)))
                .OrderBy(x => x.At < 0 ? int.MaxValue : x.At).ThenBy(x => PropertyNames.NameOf(x.Id), StringComparer.OrdinalIgnoreCase)
                .Select(x => new PropChoice { Id = x.Id, Usual = x.At < 0 ? null : (usual[x.At].A, usual[x.At].B),
                                               Words = x.At < 0 ? null : MeaningOf(x.Id, target.Type).Describe((uint)usual[x.At].A | (uint)usual[x.At].B << 16, NameInProperty) }).ToList();
        }

        PropertyMeaning MeaningOf(int id, int type) => PropertyGuide.Of(id, type, typeTable != null && type >= 0 && type < typeTable.Count ? typeTable[type].Usecode : 0);
        string NameInProperty(PropertyField f, uint v) =>
            f.Kind == FieldKind.Creature ? Spawns.Creatures.FirstOrDefault(c => c.Row == v).Type is int t && t > 0 ? typeNames?[t] ?? "type " + t : null
            : f.Kind == FieldKind.Type ? typeNames?[(int)v] : null;
        string PropertyInWords(ObjectProperty p) => MeaningOf(p.Id, propTarget?.Type ?? 0).Describe(p.Value(), NameInProperty);

        void InitProperties()
        {
            PropFields.TypeName = t => typeNames?[t];
            PropFields.OpenScript = n => OpenScript(n);
            PropFields.Entered += () => { if (PropAddButton.IsVisible) OnPropAdd(null, null); else OnPropSet(null, null); };
        }

        /// <summary>The fields of a property the object has, or of one to be added.</summary>
        void ShowProperty(int id, uint value, bool isNew)
        {
            var m = MeaningOf(id, propTarget?.Type ?? 0);
            PropHelpText.Text = m.Text + (m.On != null ? $" Works on {m.On}." : "");
            // the game makes a character with a name from their own object, not from one on the map
            if (propTarget != null && characters != null && propTarget.Type is > 0 && propTarget.Type < characters.Count && characters.PlaceOf(propTarget.Type) != null && editor.MapNumber != 0)
                PropHelpText.Text += " This is a character with a name: the game takes their properties from their own record, so on this object it may do nothing.";
            PropEdit.IsVisible = true;
            PropSetButton.IsVisible = PropRemoveButton.IsVisible = !isNew;
            PropAddButton.IsVisible = isNew;
            PropFields.Show(m, value);
        }

        void OnPropAddPicked(object sender, SelectionChangedEventArgs e)
        {
            if (PropAddId.SelectedItem is not PropChoice c) return;
            PropList.SelectedItem = null;
            ShowProperty(c.Id, c.Usual is var (a, b) ? (uint)a | (uint)b << 16 : Sensible(c.Id), isNew: true);
        }

        /// <summary>What a property that no other object of the kind has starts with, so that adding it does something.</summary>
        static uint Sensible(int id) => id switch { 0x4E => 0x7FFF, 0x21 or 0x61 => 0xFFFFFF, 0x42 or 0x49 or 0x4A or 0x4B or 0x81 or 0x94 => 100, 0x11 or 0x4D or 0x4C or 0x43 or 0x53 or 0x54 or 0x58 or 0x82 => 1, 0x57 => 2, 0x22 => 400, 0x20 => 128, _ => 0 };

        void OnPropAdd(object sender, RoutedEventArgs e)
        {
            if (propOwner == null || propTarget == null || editor == null) return;
            if (PropAddId.SelectedItem is not PropChoice c) { StatusText.Text = "Pick the property to add first."; return; }
            if (PropFields.Read(out string why) is not uint value) { StatusText.Text = "Not done: " + why; return; }
            int a = (int)(value & 0xFFFF), b = (int)(value >> 16);
            var owner = propOwner;
            var target = propTarget;
            Edit(() =>
            {
                int n = 1;
                if (AllOf(target) is { } all) n = editor.PutProperty(all, c.Id, a, b); else editor.AddProperty(owner, target, c.Id, a, b);
                StatusText.Text = $"Added{(n > 1 ? $" to {n} objects" : "")} {PropertyNames.NameOf(c.Id)}: {MeaningOf(c.Id, target.Type).Describe(value, NameInProperty)}. Ctrl+Z undoes it.{LightProblem(target)}";
            });
            editors[editor.MapNumber] = editor;
            ShowContents(owner, sameObject: true);
            UpdateTitle();
        }

        /// <summary>What is wrong with a light source's colour and range, to say after a change; empty when nothing is.</summary>
        string LightProblem(MapObject o)
        {
            if (o == null || o.Type != 1510 || editor == null) return "";
            var p = editor.PropertiesOf(o);
            uint? Of(int id) => p.Where(x => x.Id == id).Select(x => (uint?)x.Value()).FirstOrDefault();
            bool range = (Of(0x22) ?? 0) % 0x1000 > 0, colour = (Of(0x21) ?? 0) % 0x1000000 > 0, flicker = (Of(0x23) ?? 0) > 0;
            return colour && !range ? " It has a colour but no Light Range, so it now lights the whole map: set a range too."
                : range && !colour ? " It has a range but no Light Color, so it is black: set a colour too."
                : !range && flicker ? " It flickers but has no Light Range, so it has no limit: set a range and a colour too." : "";
        }

        /// <summary>The selected objects when several are and the properties shown are those of one of them: a change goes to all. Else null.</summary>
        List<SceneObject> AllOf(MapObject target) => Many is { } all && target == propOwner?.Source ? all : null;

        static bool ParseValue(string text, out int v)
        {
            v = 0;
            if (string.IsNullOrWhiteSpace(text)) return true;
            return int.TryParse(text.Trim(), out v) && v >= 0 && v <= 0xFFFF;
        }

        void OnPropRemove(object sender, RoutedEventArgs e)
        {
            if (PropList.SelectedItem is not PropItem pi || propOwner == null || propTarget == null || editor == null) return;
            var owner = propOwner;
            var target = propTarget;
            Edit(() =>
            {
                int n = 1;
                if (AllOf(target) is { } all) n = editor.TakeProperty(all, pi.Property.Id); else editor.RemoveProperty(owner, target, pi.Property);
                StatusText.Text = $"Removed {pi.Property.Name}{(n > 1 ? $" from {n} objects" : "")}. Ctrl+Z puts it back.";
            });
            editors[editor.MapNumber] = editor;
            ShowContents(owner, sameObject: true);
            UpdateTitle();
        }

        // ---- the type's TYPES.DAT entry

        void ShowType(int type)
        {
            var types = editor?.Types;
            TypePanel.IsVisible = types != null && type >= 0 && type < types.Count;
            TypeNone.IsVisible = !TypePanel.IsVisible;
            typeShown = TypePanel.IsVisible ? type : -1;
            if (!TypePanel.IsVisible) return;
            if (typeFlagBoxes.Count == 0)
                foreach (var (bit, name, tip) in typeFlags)
                {
                    var cb = new CheckBox { Content = name, FontSize = 11, Margin = new Avalonia.Thickness(0, 0, 8, 0) };
                    ToolTip.SetTip(cb, tip);
                    typeFlagBoxes[bit] = cb;
                    TypeFlagPanel.Children.Add(cb);
                }
            var t = types[type];
            int count = editor.Objects.All.Count(o => !o.Source.Removed && o.Source.Type == type);
            TypeHeader.Text = $"Type {type} ({typeNames?[type] ?? "no name"}): {count} on this map";
            TypeNameBox.Text = typeNames?[type] ?? "";
            TypeNameBox.IsEnabled = typeNames != null;
            TypeHp.Text = t.HitPoints.ToString();
            TypeWeight.Text = t.Weight.ToString();
            TypeVolume.Text = t.Volume.ToString();
            TypeBook.Text = t.Book.ToString();
            TypeModel.Text = t.DefaultModel.ToString();
            TypeUsecode.Text = t.Usecode.ToString();
            foreach (var kv in typeFlagBoxes) kv.Value.IsChecked = (t.Flags & kv.Key) != 0;
        }

        void OnTypeSet(object sender, RoutedEventArgs e)
        {
            if (editor?.Types == null || typeShown < 0) return;
            var values = new List<(TypeField, int)>();
            bool Field(TextBox box, TypeField f)
            {
                if (!int.TryParse(box.Text?.Trim(), out int v) || v < 0 || v > TypeTable.MaxOf(f))
                {
                    StatusText.Text = $"{f} is a whole number from 0 to {TypeTable.MaxOf(f)}.";
                    return false;
                }
                values.Add((f, v));
                return true;
            }
            if (!Field(TypeHp, TypeField.HitPoints) || !Field(TypeWeight, TypeField.Weight) || !Field(TypeVolume, TypeField.Volume) ||
                !Field(TypeBook, TypeField.Book) || !Field(TypeModel, TypeField.DefaultModel) || !Field(TypeUsecode, TypeField.Usecode)) return;
            int flags = editor.Types[typeShown].Flags;
            foreach (var kv in typeFlagBoxes) flags = kv.Value.IsChecked == true ? flags | kv.Key : flags & ~kv.Key;
            values.Add((TypeField.Flags, flags));
            int type = typeShown;
            string before = editor.UndoDescription;
            string name = TypeNameBox.Text ?? "";
            bool renamed = false;
            // the name first: only it can be refused now
            if (TypeNameBox.IsEnabled && !Edit(() => renamed = editor.RenameType(type, name))) return;
            Edit(() => editor.SetTypeFields(type, values));
            editors[editor.MapNumber] = editor;
            StatusText.Text = renamed || editor.UndoDescription != before
                ? $"Changed type {type} for all its objects. Ctrl+S saves it, Ctrl+Z undoes it{(renamed && editor.UndoDescription != $"rename type {type}" ? ", the name with a second Ctrl+Z" : "")}." : "Nothing changed.";
            UpdateTitle();
        }

        void OnTypeEdited(int type)
        {
            EndSceneForEdit();
            if (editor != null) editors[editor.MapNumber] = editor;
            if (type == typeShown) ShowType(type);
            UpdateTitle();
        }
    }
}
