using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using U9.Formats.Models;

namespace U9Editor.Core
{
    /// <summary>
    /// A model with moving limbs from a .glb. The game's limbs are stiff, each a piece of its own, so a triangle goes whole
    /// to the bone that most of its corners follow most.
    /// </summary>
    public static partial class GltfModel
    {
        /// <summary>
        /// The game's record for a .glb: with an armature of one of the game's models (see <see cref="ExportAnimated"/>) a
        /// model of limbs that moves by the game's animations, without one a stiff model.
        /// </summary>
        /// <param name="template">The record it replaces; null for none.</param>
        /// <param name="readModel">Gives the game's models, for the skeleton.</param>
        /// <param name="notes">Gets a line for each thing that was not taken over.</param>
        public static byte[] Build(byte[] glb, byte[] template, Func<int, byte[]> readModel, ICollection<string> notes = null)
        {
            if (SkeletonOf(glb) is not int number)
            {
                var tris = Import(glb);
                return tris.Count == 0 ? throw new InvalidDataException("The file has no triangles.") : SappearWriter.Build(tris, template);
            }
            var skeleton = readModel(number);
            if (!SappearModel.IsModel(skeleton)) throw new InvalidDataException($"The armature is that of model {number}, which the game does not have.");
            var limbs = new LimbReader(skeleton);
            var all = Import(glb, limbs);
            if (all.Count == 0) throw new InvalidDataException("The file has no triangles on the armature.");
            foreach (string name in limbs.LeftOut) notes?.Add($"{name} is on no bone: left out");
            var places = limbs.Places(notes);
            try { return SappearWriter.BuildLimbs(all, skeleton, places); }
            catch (ArgumentException e) { throw new InvalidDataException(e.Message, e); }
        }

        /// <summary>The number of the model whose limbs a file's armature has; null when it has none of the game's.</summary>
        public static int? SkeletonOf(byte[] glb) => JsonNode.Parse(ReadGlb(glb).Json)["skins"] is JsonArray { Count: > 0 } ? ModelOf(glb) : null;

        /// <summary>Which limb each corner follows, and where the limbs are.</summary>
        sealed class LimbReader
        {
            readonly byte[] skeleton;
            readonly List<SappearModel.LimbPose> rest;
            readonly HashSet<int> known;
            readonly Dictionary<int, int> limbOfNode = new();
            readonly Dictionary<int, Vector3> restOf = new();
            readonly Dictionary<(int, int), JsonObject> looks = new();
            JsonObject root;
            byte[] bin;
            int[] joints;

            public List<string> LeftOut { get; } = new();

            public LimbReader(byte[] skeleton)
            {
                this.skeleton = skeleton;
                rest = SappearModel.Skeleton(skeleton);
                known = rest.Select(l => l.Id).ToHashSet();
            }

            public void Open(JsonObject root, byte[] bin)
            {
                (this.root, this.bin) = (root, bin);
                var nodes = root["nodes"].AsArray();
                var parentOf = new Dictionary<int, int>();
                for (int i = 0; i < nodes.Count; i++) foreach (var c in nodes[i]["children"]?.AsArray() ?? new JsonArray()) parentOf[c.GetValue<int>()] = i;
                var skins = root["skins"].AsArray();
                var bones = skins.SelectMany(s => s["joints"].AsArray().Select(j => j.GetValue<int>())).ToHashSet();
                foreach (int n in bones)
                    if (Told(nodes[n]) is int limb) limbOfNode[n] = limb;
                if (limbOfNode.Count == 0) throw new InvalidDataException("None of its bones is a limb of the model. Were they renamed?");
                // a bone added in Blender moves with the limb it hangs on
                foreach (int n in bones)
                {
                    int up = n;
                    for (int guard = 0; guard < 128 && !limbOfNode.ContainsKey(up) && parentOf.TryGetValue(up, out int p); guard++) up = p;
                    if (limbOfNode.TryGetValue(up, out int limb)) limbOfNode.TryAdd(n, limb);
                }
                foreach (var s in skins)
                {
                    if (s["inverseBindMatrices"] is not JsonNode b) continue;
                    var m = Floats(root, bin, b.GetValue<int>(), 16);
                    var js = s["joints"].AsArray();
                    for (int j = 0; j < js.Count; j++)
                    {
                        int n = js[j].GetValue<int>();
                        if (Told(nodes[n]) is not int limb) continue;
                        var v = m.AsSpan(16 * j, 16);
                        if (Matrix4x4.Invert(new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]), out var world))
                            restOf.TryAdd(limb, FromGltf(world.Translation) * UnitsPerMetre);
                    }
                }
            }

            int? Told(JsonNode node)
            {
                if (Number((node["extras"] as JsonObject)?["u9_limb"]) is long told && known.Contains((int)told)) return (int)told;
                string name = node["name"]?.GetValue<string>() ?? "";
                if (LimbNames.TryGetValue(name, out int limb) && known.Contains(limb)) return limb;
                return name.StartsWith("LIMB_", StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out limb) && known.Contains(limb) ? limb : null;
            }

            public int? LimbOf(int node) => limbOfNode.TryGetValue(node, out int l) ? l : null;
            public void Use(int skin) => joints = root["skins"][skin]["joints"].AsArray().Select(j => j.GetValue<int>()).ToArray();
            public void LeaveOut(string mesh) => LeftOut.Add(mesh);

            /// <summary>The limb each corner follows most.</summary>
            public int[] Corners(JsonObject attributes, int count)
            {
                var most = new float[count];
                var limb = new int[count];
                for (int set = 0; attributes[$"JOINTS_{set}"] is JsonNode j && attributes[$"WEIGHTS_{set}"] is JsonNode w; set++)
                {
                    var (jd, jo, js, jn, jt) = View(root, bin, j.GetValue<int>());
                    var (wd, wo, ws, wn, wt) = View(root, bin, w.GetValue<int>());
                    int jSize = jt == 5121 ? 1 : jt == 5123 ? 2 : throw new InvalidDataException("Unknown type of bone numbers.");
                    int wSize = wt == 5126 ? 4 : wt == 5123 ? 2 : wt == 5121 ? 1 : throw new InvalidDataException("Unknown type of weights.");
                    if (js == 0) js = 4 * jSize;
                    if (ws == 0) ws = 4 * wSize;
                    if (jn < count || wn < count) throw new InvalidDataException("Fewer weights than corners.");
                    CheckRoom(jd, jo, js, count, 4 * jSize);
                    CheckRoom(wd, wo, ws, count, 4 * wSize);
                    for (int i = 0; i < count; i++)
                        for (int k = 0; k < 4; k++)
                        {
                            int a = wo + i * ws + k * wSize, b = jo + i * js + k * jSize;
                            float weight = wSize == 4 ? BitConverter.ToSingle(wd, a) : wSize == 2 ? BitConverter.ToUInt16(wd, a) / 65535f : wd[a] / 255f;
                            if (weight > most[i] && LimbOf(joints[jSize == 1 ? jd[b] : BitConverter.ToUInt16(jd, b)]) is int l) (most[i], limb[i]) = (weight, l);
                        }
                }
                // what no bone holds goes with the root
                for (int i = 0; i < count; i++) if (limb[i] == 0) limb[i] = rest[0].Id;
                return limb;
            }

            /// <summary>
            /// The new places of the limbs. The animations say where the root and the hips are, so those stay, and the whole
            /// figure with them.
            /// </summary>
            public Dictionary<int, Vector3> Places(ICollection<string> notes)
            {
                var places = new Dictionary<int, Vector3>();
                foreach (var l in rest)
                {
                    if (!restOf.TryGetValue(l.Id, out var p) || (p - l.Place).Length() < 0.05f) continue;
                    if (l.Id == ModelAnimation.Pelvis || l.Parent == l.Id)
                    {
                        if ((p - l.Place).Length() > 1) notes?.Add("The root or the hips were moved; the game's animations put them back, so they stay where they were. Move the rest of the body instead");
                        continue;
                    }
                    places[l.Id] = p;
                }
                return places;
            }

            /// <summary>Blender leaves out a material's own values unless told to keep them; its name still tells the texture.</summary>
            public JsonObject LookOf(string name, bool twoSided)
            {
                if (name == null || !name.StartsWith("u9_tex", StringComparison.OrdinalIgnoreCase)) return null;
                var parts = name[6..].Split('_', '.');
                if (parts.Length < 2 || !int.TryParse(parts[0], out int texture) || parts[1].Length < 2 || !int.TryParse(parts[1].AsSpan(1), out int frame)) return null;
                if (looks.Count == 0)
                    foreach (var t in SappearModel.Triangles(skeleton))
                        looks.TryAdd((t.Texture, t.Frame), new JsonObject
                        {
                            ["u9_texture"] = t.Texture, ["u9_frame"] = t.Frame, ["u9_flags"] = t.Flags, ["u9_colour"] = t.Colour, ["u9_material"] = t.Material,
                            ["u9_last_frame"] = t.LastFrame, ["u9_rate"] = t.FrameRate, ["u9_mode"] = t.FrameMode, ["u9_see_through"] = (int)t.SeeThrough,
                        });
                var look = looks.GetValueOrDefault((texture, frame)) ?? new JsonObject { ["u9_texture"] = texture, ["u9_frame"] = frame, ["u9_flags"] = twoSided ? TwoSided : 0 };
                return JsonNode.Parse(look.ToJsonString()).AsObject();          // numbers as a file has them
            }
        }

        /// <summary>The makers' names of the limbs that people and most creatures share, from the tracks of anim.flx.</summary>
        static readonly Dictionary<string, int> LimbNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["BIP01"] = 1, ["PELVIS"] = 2, ["LEFT_THIGH"] = 3, ["LEFT_SHIN"] = 4, ["LEFT_FOOT"] = 5, ["RIGHT_THIGH"] = 6, ["RIGHT_SHIN"] = 7,
            ["RIGHT_FOOT"] = 8, ["WAIST"] = 12, ["TORSO"] = 13, ["NECK"] = 14, ["HEAD"] = 15, ["LEFT_SHOULDER"] = 17, ["LEFT_BICEP"] = 18,
            ["LEFT_FOREARM"] = 19, ["LEFT_HAND"] = 20, ["RIGHT_SHOULDER"] = 21, ["RIGHT_BICEP"] = 22, ["RIGHT_FOREARM"] = 23, ["RIGHT_HAND"] = 24,
            ["ROOT"] = 38, ["BASE"] = 39, ["HINGE_L"] = 40, ["SECT_1"] = 50, ["HINGE_R"] = 62, ["SECT_1B"] = 98, ["SECT_1A"] = 99, ["SECT_2A"] = 100,
            ["SECT_2B"] = 101, ["SECT_3A"] = 102, ["SECT_3B"] = 103, ["SECT_4A"] = 104, ["SECT_4B"] = 105, ["LEFT_TOE1A"] = 305,
            ["RIGHT_TOE1A"] = 306, ["CAMERA"] = 308, ["JAW"] = 309, ["HARD_RIGHT"] = 310, ["SECT_8"] = 311, ["SECT_7"] = 313, ["SECT_2"] = 314,
            ["SECT_3"] = 315, ["SECT_4"] = 316, ["SECT_6"] = 317, ["SECT_5"] = 318, ["LEFT_EYELID"] = 319, ["RIGHT_EYELID"] = 320, ["SECT_7B"] = 321,
            ["SECT_7A"] = 322, ["SECT_2C"] = 323, ["SECT_1C"] = 324, ["SECT_5A"] = 325, ["SECT_5B"] = 326, ["SECT_5C"] = 327, ["SECT_5D"] = 328,
            ["CAMERA01_TARGET.LWO"] = 329, ["CAMERA02_TARGET.LWO"] = 330, ["DIRECT01_TARGET.LWO"] = 331, ["DIRECT02_TARGET.LWO"] = 332,
            ["DIRECT03_TARGET.LWO"] = 333, ["DIRECT04_TARGET.LWO"] = 334, ["LEFT_ARM"] = 335, ["LEFT_LEG"] = 336, ["NECK_A"] = 337, ["NECK_B"] = 338,
            ["RIGHT_ARM"] = 339, ["RIGHT_LEG"] = 340, ["TAIL_A"] = 341, ["TAIL_B"] = 342, ["TAIL_C"] = 343, ["TAIL_D"] = 344, ["TONGUE"] = 345,
            ["SECT1NULL"] = 362, ["SECT3NULL"] = 363, ["SECT4NULL"] = 364, ["SECT_6A"] = 365, ["SECT_6B"] = 366, ["SECT6NULL"] = 367,
            ["RIGHTHAND_NULL"] = 368, ["LEFTHAND_NULL"] = 369, ["LEFT_TOE2A"] = 370, ["RIGHT_TOE2A"] = 371, ["SECT_9"] = 380,
            ["BIP01_L_FINGER01"] = 381, ["BIP01_L_FINGER02"] = 382, ["BIP01_L_TOE00"] = 383, ["BIP01_R_FINGER01"] = 384, ["BIP01_R_FINGER02"] = 385,
            ["BIP01_R_TOE00"] = 386, ["_HEAD_"] = 388, ["_JAW_"] = 391, ["_LEFT_BICEP_"] = 392, ["_LEFT_FOOT_"] = 393, ["_LEFT_FOREARM_"] = 394,
            ["_LEFT_HAND_"] = 395, ["_LEFT_SHIN_"] = 396, ["_LEFT_THIGH_"] = 398, ["_LEFT_TOE1A_"] = 399, ["_LEFT_TOE2A_"] = 400, ["_NECK_"] = 401,
            ["_PELVIS_"] = 402, ["_RIGHT_BICEP_"] = 403, ["_RIGHT_FOOT_"] = 404, ["_RIGHT_FOREARM_"] = 405, ["_RIGHT_HAND_"] = 406,
            ["_RIGHT_SHIN_"] = 407, ["_RIGHT_THIGH_"] = 409, ["_RIGHT_TOE1A_"] = 410, ["_RIGHT_TOE2A_"] = 411, ["_ROOT_"] = 412, ["_TORSO_"] = 419,
            ["_WAIST_"] = 420, ["FOOTSTEPS"] = 421, ["RIGHT_1"] = 427, ["RIGHT_2"] = 428, ["LEFT_1"] = 429, ["LEFT_2"] = 430, ["RIGHT_WING_A"] = 432,
            ["RIGHT_WING_B"] = 433, ["RIGHT_WING_C"] = 434, ["RIGHT_WING_D"] = 435, ["LEFT_WING_A"] = 436, ["LEFT_WING_B"] = 437,
            ["LEFT_WING_C"] = 438, ["LEFT_WING_D"] = 439, ["PLANE.LWO"] = 441, ["BIP01_L_TOE12"] = 455, ["BIP01_R_TOE12"] = 458,
            ["CAM_FRONT_TARGET.LWO"] = 459, ["CAM_SIDE_TARGET.LWO"] = 460, ["_LEFT_CLAVICLE_"] = 461, ["_LEFT_TOE1B_"] = 462, ["_LEFT_TOE2B_"] = 463,
            ["_RIGHT_CLAVICLE_"] = 464, ["_RIGHT_TOE1B_"] = 465, ["_RIGHT_TOE2B_"] = 466, ["_TAIL_"] = 467, ["LEFT_TOES"] = 559, ["RIGHT_TOES"] = 560,
            ["TAIL"] = 561, ["LEFT_WING_E"] = 604, ["LEFT_BALL"] = 605, ["LEFT_TOE2B"] = 606, ["BIP01_L_TOE22"] = 607, ["LEFT_TOE1B"] = 612,
            ["RIGHT_BALL"] = 613, ["RIGHT_TOE2B"] = 614, ["BIP01_R_TOE22"] = 615, ["RIGHT_TOE1B"] = 620, ["LEFT_CLAVICLE"] = 621,
            ["LEFT_FINGER_1A"] = 622, ["LEFT_FINGER_2A"] = 624, ["LEFT_FINGER_2B"] = 625, ["BIP01_L_FINGER12"] = 626, ["LEFT_FINGER_3A"] = 627,
            ["LEFT_FINGER_3B"] = 628, ["BIP01_L_FINGER22"] = 629, ["LEFT_FINGER_4A"] = 630, ["LEFT_FINGER_4B"] = 631, ["BIP01_L_FINGER32"] = 632,
            ["NECK_C"] = 633, ["RIGHT_CLAVICLE"] = 634, ["RIGHT_FINGER_1A"] = 635, ["RIGHT_FINGER_1B"] = 636, ["RIGHT_FINGER_2A"] = 637,
            ["RIGHT_FINGER_2B"] = 638, ["BIP01_R_FINGER12"] = 639, ["RIGHT_FINGER_3A"] = 640, ["RIGHT_FINGER_3B"] = 641, ["BIP01_R_FINGER22"] = 642,
            ["RIGHT_FINGER_4A"] = 643, ["RIGHT_FINGER_4B"] = 644, ["BIP01_R_FINGER32"] = 645, ["RIGHT_WING_E"] = 646, ["LEFT_TOE_2A"] = 647,
            ["LEFT_TOE_2B"] = 648, ["LEFT_TOE_3A"] = 649, ["LEFT_TOE_3B"] = 650, ["LEFT_TOE_4A"] = 651, ["LEFT_TOE_4B"] = 652, ["LEFT_TOE_1A"] = 653,
            ["LEFT_TOE_1B"] = 654, ["RIGHT_TOE_2A"] = 655, ["RIGHT_TOE_2B"] = 656, ["RIGHT_TOE_3A"] = 657, ["RIGHT_TOE_3B"] = 658,
            ["RIGHT_TOE_4A"] = 659, ["RIGHT_TOE_4B"] = 660, ["RIGHT_TOE_1A"] = 661, ["RIGHT_TOE_1B"] = 662, ["WING_ROOT"] = 663, ["HINGE_1"] = 670,
            ["HINGE_2"] = 671, ["LEFT_BONE_A"] = 678, ["LEFT_BONE_B"] = 679, ["LEFT_BONE_C"] = 680, ["LEFT_BONE_D"] = 681, ["ROBE_A"] = 682,
            ["ROBE_B"] = 683, ["ROBE_C"] = 684, ["LEFT_HAND_A"] = 685, ["LEFT_HAND_B"] = 686, ["LEFT_HAND_C"] = 687, ["LEFT_HAND_D"] = 688,
            ["LEFT_HAND_E"] = 689, ["LEFT_HAND_F"] = 690, ["LEFT_HAND_G"] = 691, ["LEFT_HAND_H"] = 692, ["LEFT_HAND_I"] = 693, ["STAFF"] = 694,
            ["RIGHT_HAND_A"] = 695, ["RIGHT_HAND_B"] = 696, ["RIGHT_HAND_C"] = 697, ["RIGHT_HAND_D"] = 698, ["RIGHT_HAND_E"] = 699,
            ["RIGHT_HAND_G"] = 700, ["RIGHT_BONE_A"] = 702, ["RIGHT_BONE_B"] = 703, ["RIGHT_BONE_C"] = 704, ["RIGHT_BONE_D"] = 705,
            ["RIGHT_BONE_E"] = 706, ["RIGHT_BONE_F"] = 707, ["RIGHT_BONE_G"] = 708, ["RIGHT_HAND_F"] = 709, ["BONE_BASE"] = 710,
            ["LEFT_BONE_BASE"] = 711, ["RIGHT_BONE_BASE"] = 712, ["HIPS"] = 713, ["BELLY"] = 714, ["BIP01_L_FINGER31"] = 715,
            ["BIP01_R_FINGER31"] = 716, ["GOAL_SECT_1"] = 726, ["GOAL_SECT_2"] = 727, ["GOAL_SECT_3"] = 728, ["GOAL_SECT_4"] = 729,
            ["GOAL_SECT_5"] = 730, ["GOAL_SECT_6"] = 731, ["GOAL_RIGHT_HAND"] = 732, ["GOAL_LEFT_HAND"] = 733, ["TAIL_BASE"] = 734,
            ["WING_BASE"] = 735, ["SECT_8A"] = 737, ["SECT_8B"] = 738, ["SECT_1D"] = 739, ["RIGHT_3"] = 741, ["SHIN"] = 742, ["THIGH"] = 743,
            ["SECT_4C"] = 744, ["SECT_4D"] = 745, ["DIAPER"] = 746, ["LEFT_WING_F"] = 747, ["LEFT_WING_G"] = 748, ["RIGHT_WING_F"] = 749,
            ["RIGHT_WING_G"] = 750, ["SECT_3C"] = 753, ["LEFT_TOE2C"] = 761, ["RIGHT_TOE2C"] = 762, ["LEFT_BIGTOE"] = 763, ["RIGHT_BIGTOE"] = 764,
            ["LID"] = 765,
        };
    }
}
