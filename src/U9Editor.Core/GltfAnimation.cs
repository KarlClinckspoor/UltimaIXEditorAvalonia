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
    /// Animations through glTF: a model with its limbs as the bones of a skin, for posing in Blender, and what comes back.
    /// <para>Blender may give the bones other axes than the file had, so nothing is taken from a bone's own turn: only how far
    /// each has moved the skin from the stance it was bound in (its node times the inverse bind matrix). That and the
    /// limb's place in the model give the pose.</para>
    /// </summary>
    public static partial class GltfModel
    {
        const string ModelTag = "u9_model_";
        // game to glTF axes, (x, y, z) to (x, z, -y): a quarter turn about x
        static readonly Quaternion Axes = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
        static Quaternion ToGltf(Quaternion q) => Axes * q * Quaternion.Conjugate(Axes);
        static Quaternion FromGltf(Quaternion q) => Quaternion.Conjugate(Axes) * q * Axes;

        /// <summary>The model with its limbs as bones, playing an animation (null: none).</summary>
        public static byte[] ExportAnimated(byte[] record, int number, ModelAnimation animation, Func<int, byte[]> readBitmap, int lod = 0) =>
            Export(SappearModel.Triangles(record, lod), readBitmap, ModelTag + number.ToString(CultureInfo.InvariantCulture), new Bones(record, animation));

        /// <summary>The name of a limb's bone: its track's, which begins with LEFT_ or RIGHT_ as Blender's mirrored poses need it.</summary>
        static Dictionary<int, string> BoneNames(IEnumerable<int> limbs, ModelAnimation a)
        {
            var names = new Dictionary<int, string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int id in limbs)
            {
                string name = a?.Tracks.FirstOrDefault(t => t.Limb == id)?.Name;
                if (string.IsNullOrWhiteSpace(name) || !used.Add(name)) used.Add(name = $"LIMB_{id}");
                names[id] = name;
            }
            return names;
        }

        delegate int AddAccessor(float[] data, int components, string type, bool minMax);

        sealed class Bones
        {
            readonly List<SappearModel.LimbPose> rest;
            readonly byte[] record;
            readonly ModelAnimation animation;
            readonly Dictionary<int, int> index = new();

            public Bones(byte[] record, ModelAnimation animation)
            {
                this.record = record;
                this.animation = animation;
                rest = SappearModel.Skeleton(record);
                for (int i = 0; i < rest.Count; i++) index.TryAdd(rest[i].Id, i);
            }

            public int IndexOf(int limb) => index[limb];

            /// <summary>Each limb's turn and place on its parent, in glTF axes and metres.</summary>
            (Quaternion Turn, Vector3 Place)[] Local(List<SappearModel.LimbPose> pose, Vector3 way) => pose.Select(l =>
            {
                if (l.Parent == l.Id) return (ToGltf(l.Turn), ToGltf(l.Place + way) / UnitsPerMetre);
                var p = pose[index[l.Parent]];
                var back = Quaternion.Conjugate(p.Turn);
                return (ToGltf(back * l.Turn), ToGltf(Vector3.Transform(l.Place - p.Place, back)) / UnitsPerMetre);
            }).ToArray();

            public (JsonArray Skins, JsonArray Animations) Write(JsonArray nodes, JsonArray sceneNodes, AddAccessor add)
            {
                static JsonArray Q(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
                static JsonArray V(Vector3 v) => new(v.X, v.Y, v.Z);
                int first = nodes.Count;
                var names = BoneNames(rest.Select(l => l.Id), animation);
                var local = Local(rest, Vector3.Zero);
                var inverse = new float[16 * rest.Count];
                for (int i = 0; i < rest.Count; i++)
                {
                    nodes.Add(new JsonObject { ["name"] = names[rest[i].Id], ["rotation"] = Q(local[i].Turn), ["translation"] = V(local[i].Place), ["extras"] = new JsonObject { ["u9_limb"] = rest[i].Id } });
                    var m = Matrix4x4.CreateFromQuaternion(ToGltf(rest[i].Turn)) * Matrix4x4.CreateTranslation(ToGltf(rest[i].Place) / UnitsPerMetre);
                    Matrix4x4.Invert(m, out var v);
                    // affine: the last column must be exact
                    new[] { v.M11, v.M12, v.M13, 0, v.M21, v.M22, v.M23, 0, v.M31, v.M32, v.M33, 0, v.M41, v.M42, v.M43, 1 }.CopyTo(inverse, 16 * i);
                }
                for (int i = 0; i < rest.Count; i++)
                {
                    if (rest[i].Parent == rest[i].Id) { sceneNodes.Add(first + i); continue; }
                    var parent = nodes[first + index[rest[i].Parent]].AsObject();
                    if (parent["children"] is not JsonArray children) parent["children"] = children = new JsonArray();
                    children.Add(first + i);
                }
                nodes[0]["skin"] = 0;
                var joints = new JsonArray();
                for (int i = 0; i < rest.Count; i++) joints.Add(first + i);
                var skins = new JsonArray(new JsonObject { ["name"] = nodes[0]["name"].GetValue<string>(), ["joints"] = joints, ["inverseBindMatrices"] = add(inverse, 16, "MAT4", false) });
                if (animation == null) return (skins, null);

                int frames = (int)Math.Round(animation.Milliseconds * 3 / 100.0) + 1;
                var turns = rest.Select(_ => new float[4 * frames]).ToArray();
                var places = rest.Select(_ => new float[3 * frames]).ToArray();
                for (int f = 0; f < frames; f++)
                {
                    double ms = ModelAnimation.FrameMs(f);
                    var pose = Local(SappearModel.Skeleton(record, animation, ms), AnimationList.Way(animation, record, ms));
                    for (int i = 0; i < rest.Count; i++)
                    {
                        var q = pose[i].Turn;
                        if (f > 0 && q.X * turns[i][4 * f - 4] + q.Y * turns[i][4 * f - 3] + q.Z * turns[i][4 * f - 2] + q.W * turns[i][4 * f - 1] < 0) q = -q;
                        (turns[i][4 * f], turns[i][4 * f + 1], turns[i][4 * f + 2], turns[i][4 * f + 3]) = (q.X, q.Y, q.Z, q.W);
                        pose[i].Place.CopyTo(places[i], 3 * f);
                    }
                }
                int times = add(Enumerable.Range(0, frames).Select(f => f / 30f).ToArray(), 1, "SCALAR", true);
                var samplers = new JsonArray();
                var channels = new JsonArray();
                void Channel(int bone, string path, int output)
                {
                    samplers.Add(new JsonObject { ["input"] = times, ["output"] = output, ["interpolation"] = "LINEAR" });
                    channels.Add(new JsonObject { ["sampler"] = samplers.Count - 1, ["target"] = new JsonObject { ["node"] = first + bone, ["path"] = path } });
                }
                for (int i = 0; i < rest.Count; i++)
                {
                    if (!animation.Moves(rest[i].Id)) continue;
                    Channel(i, "rotation", add(turns[i], 4, "VEC4", false));
                    if (rest[i].Id is 1 or ModelAnimation.Pelvis) Channel(i, "translation", add(places[i], 3, "VEC3", false));
                }
                return (skins, new JsonArray(new JsonObject { ["name"] = $"{animation.Number} {animation.Name}", ["samplers"] = samplers, ["channels"] = channels }));
            }
        }

        /// <summary>The number of the model a file was exported from; null when it does not tell.</summary>
        public static int? ModelOf(byte[] glb)
        {
            var root = JsonNode.Parse(ReadGlb(glb).Json).AsObject();
            foreach (var list in new[] { "skins", "meshes", "nodes" })
                foreach (var n in root[list]?.AsArray() ?? new JsonArray())
                    if (n["name"]?.GetValue<string>() is { } s && s.StartsWith(ModelTag, StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(s.AsSpan(ModelTag.Length, s.Skip(ModelTag.Length).TakeWhile(char.IsAsciiDigit).Count()), out int number)) return number;
            return null;
        }

        /// <summary>
        /// The animation of a .glb as one of the game's, a key a frame at 30 a second. <paramref name="like"/> gives what the file
        /// has not: the limbs and their names, the events (moved in proportion when the length differs), and the tracks of limbs the
        /// model lacks.
        /// </summary>
        /// <param name="record">The model it was exported from.</param>
        /// <param name="name">Which animation, when there are several.</param>
        /// <param name="notes">Gets a line for each thing the game will not do as Blender shows it.</param>
        public static ModelAnimation ImportAnimation(byte[] glb, byte[] record, ModelAnimation like, string name, ICollection<string> notes)
        {
            try { return ReadAnimation(glb, record, like, name, notes); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException || ex is InvalidOperationException || ex is ArgumentException || ex is NullReferenceException ||
                                       ex is IndexOutOfRangeException || ex is FormatException || ex is OverflowException || ex is KeyNotFoundException)
            {
                throw new InvalidDataException("The .glb file is damaged: " + ex.Message, ex);
            }
        }

        static ModelAnimation ReadAnimation(byte[] glb, byte[] record, ModelAnimation like, string name, ICollection<string> notes)
        {
            var (json, bin) = ReadGlb(glb);
            var root = JsonNode.Parse(json).AsObject();
            if (root["skins"] is not JsonArray { Count: > 0 } skins) throw new InvalidDataException("The file has no armature with a model on it.");
            if (root["animations"] is not JsonArray { Count: > 0 } all) throw new InvalidDataException("The file has no animation.");
            string Named(JsonNode a) => a["name"]?.GetValue<string>() ?? "";
            var chosen = name == null ? (all.Count == 1 ? all[0] : null) : all.FirstOrDefault(a => Named(a).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (chosen == null) throw new InvalidDataException((name == null ? "The file has several animations, name one: " : $"There is no animation \"{name}\"; there are: ") + string.Join(", ", all.Select(a => $"\"{Named(a)}\"")));

            var nodes = root["nodes"].AsArray();
            var parentOf = new Dictionary<int, int>();
            for (int i = 0; i < nodes.Count; i++) foreach (var c in nodes[i]["children"]?.AsArray() ?? new JsonArray()) parentOf[c.GetValue<int>()] = i;

            // the channels of each node
            var turnOf = new Dictionary<int, Curve>();
            var placeOf = new Dictionary<int, Curve>();
            float from = float.MaxValue, to = float.MinValue;
            foreach (var c in chosen["channels"].AsArray())
            {
                if (c["target"]?["node"] is not JsonNode target) continue;
                string path = c["target"]["path"].GetValue<string>();
                if (path is not ("rotation" or "translation")) continue;
                var s = chosen["samplers"][c["sampler"].GetValue<int>()];
                int n = path == "rotation" ? 4 : 3;
                var curve = new Curve(Floats(root, bin, s["input"].GetValue<int>(), 1), Floats(root, bin, s["output"].GetValue<int>(), n), n, s["interpolation"]?.GetValue<string>() ?? "LINEAR");
                (path == "rotation" ? turnOf : placeOf)[target.GetValue<int>()] = curve;
                from = Math.Min(from, curve.Times[0]);
                to = Math.Max(to, curve.Times[^1]);
            }
            if (turnOf.Count == 0) throw new InvalidDataException($"The animation \"{Named(chosen)}\" turns no bone.");
            int frames = (int)Math.Round((to - from) * 30) + 1;
            if (frames is < 2 or > 3000) throw new InvalidDataException($"The animation is {to - from:0.00} seconds long; it can be from one frame to 100 seconds.");

            // which joint is which limb
            var rest = SappearModel.Skeleton(record);
            var byName = BoneNames(rest.Select(l => l.Id), like).ToDictionary(p => p.Value, p => p.Key, StringComparer.OrdinalIgnoreCase);
            var skin = skins[0];
            var joints = skin["joints"].AsArray().Select(j => j.GetValue<int>()).ToArray();
            var binds = Floats(root, bin, skin["inverseBindMatrices"].GetValue<int>(), 16);
            var jointOf = new Dictionary<int, (int Node, Matrix4x4 Bind)>();
            for (int j = 0; j < joints.Length; j++)
            {
                var node = nodes[joints[j]];
                int limb;
                if (Number((node["extras"] as JsonObject)?["u9_limb"]) is long told) limb = (int)told;
                else
                {
                    string bone = node["name"]?.GetValue<string>() ?? "";
                    if (!byName.TryGetValue(bone, out limb) && !(bone.StartsWith("LIMB_", StringComparison.OrdinalIgnoreCase) && int.TryParse(bone.AsSpan(5), out limb))) continue;
                }
                var b = binds.AsSpan(16 * j, 16);
                jointOf.TryAdd(limb, (joints[j], new Matrix4x4(b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15])));
            }
            if (!rest.Any(l => jointOf.ContainsKey(l.Id))) throw new InvalidDataException("None of its bones is a limb of the model. Were they renamed?");
            var lost = rest.Where(l => like.Moves(l.Id) && !jointOf.ContainsKey(l.Id)).Select(l => like.Tracks.First(t => t.Limb == l.Id).Name).ToList();
            if (lost.Count > 0) notes?.Add("Not in the file, so left as they were: " + string.Join(", ", lost));

            var index = new Dictionary<int, int>();
            for (int i = 0; i < rest.Count; i++) index.TryAdd(rest[i].Id, i);
            var keys = like.Tracks.Select(t => new ModelAnimation.Key[t.Keys.Length == 0 ? 0 : frames]).ToArray();
            var stretched = new Dictionary<int, float>();
            var turned = new HashSet<int>();
            double stretch = like.Milliseconds / Math.Max(1.0, ModelAnimation.FrameMs(frames - 1));
            var pose = new (Quaternion Turn, Vector3 Place)?[rest.Count];
            for (int f = 0; f < frames; f++)
            {
                float time = from + f / 30f;
                var world = new Dictionary<int, Matrix4x4>();
                Matrix4x4 World(int n, int depth = 0)
                {
                    if (depth > 128) throw new InvalidDataException("The bones go round in a circle.");
                    if (world.TryGetValue(n, out var m)) return m;
                    var node = nodes[n].AsObject();
                    m = LocalMatrix(node);
                    bool turns = turnOf.TryGetValue(n, out var turn), goes = placeOf.TryGetValue(n, out var place);
                    if (turns || goes)
                    {
                        if (!Matrix4x4.Decompose(m, out var scale, out var q, out var t)) throw new InvalidDataException("A bone has no size.");
                        if (turns) { var v = turn.At(time); q = Quaternion.Normalize(new Quaternion(v.X, v.Y, v.Z, v.W)); }
                        if (goes) { var v = place.At(time); t = new Vector3(v.X, v.Y, v.Z); }
                        m = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(t);
                    }
                    if (parentOf.TryGetValue(n, out int p)) m *= World(p, depth + 1);
                    return world[n] = m;
                }
                for (int i = 0; i < rest.Count; i++)
                {
                    pose[i] = null;
                    if (!jointOf.TryGetValue(rest[i].Id, out var joint)) continue;
                    var moved = joint.Bind * World(joint.Node);          // from the stance to the pose
                    if (!Matrix4x4.Decompose(moved, out _, out var by, out _)) throw new InvalidDataException("A bone has no size.");
                    pose[i] = (Quaternion.Normalize(FromGltf(by) * rest[i].Turn), FromGltf(Vector3.Transform(ToGltf(rest[i].Place) / UnitsPerMetre, moved)) * UnitsPerMetre);
                }
                (Quaternion Turn, Vector3 Place)? OnParent(int i, bool stance)
                {
                    var l = rest[i];
                    var own = stance ? (l.Turn, l.Place) : pose[i];
                    if (own is not { } o || l.Parent == l.Id) return own;
                    int p = index[l.Parent];
                    if ((stance ? (rest[p].Turn, rest[p].Place) : pose[p]) is not { } on) return null;
                    var back = Quaternion.Conjugate(on.Turn);
                    return (Quaternion.Normalize(back * o.Turn), Vector3.Transform(o.Place - on.Place, back));
                }
                for (int i = 0; i < rest.Count; i++)
                    if (OnParent(i, false) is { } now && OnParent(i, true) is { } stands)
                    {
                        if (rest[i].Id is not (1 or ModelAnimation.Pelvis))
                            stretched[rest[i].Id] = Math.Max(stretched.GetValueOrDefault(rest[i].Id), (now.Place - stands.Place).Length());
                        if (!like.Moves(rest[i].Id) && Math.Abs(Quaternion.Dot(now.Turn, stands.Turn)) < 0.9998f) turned.Add(rest[i].Id);       // over 2 degrees
                    }

                int ms = ModelAnimation.FrameMs(f);
                for (int t = 0; t < like.Tracks.Count; t++)
                {
                    if (keys[t].Length == 0) continue;
                    int limb = like.Tracks[t].Limb;
                    var (turn, place) = like.At(limb, ms * stretch).Value;
                    if (index.TryGetValue(limb, out int i) && OnParent(i, false) is { } p) (turn, place) = (p.Turn, limb is 1 or ModelAnimation.Pelvis ? p.Place : place);
                    if (f > 0 && Quaternion.Dot(keys[t][f - 1].Rotation, turn) < 0) turn = -turn;
                    keys[t][f] = new ModelAnimation.Key(ms, turn, place);
                }
            }
            string Called(int limb) => byName.First(p => p.Value == limb).Key;
            foreach (var (limb, far) in stretched.Where(s => s.Value > 1).OrderByDescending(s => s.Value))
                notes?.Add(string.Create(CultureInfo.InvariantCulture, $"{Called(limb)} is moved off its joint by up to {far:0.#} units; the game only turns limbs"));
            foreach (int limb in turned) notes?.Add($"{Called(limb)} is turned, but animation {like.Number} has no track for it: left out");

            var events = like.Events.Select(e =>
            {
                if (frames == like.FrameCount || like.Milliseconds == 0) return e;
                double by = ModelAnimation.FrameMs(frames - 1) / (double)like.Milliseconds;
                return e with { Ms = (int)Math.Round(e.Ms * by), Value = e.Kind == ModelAnimation.LoopEvent ? (int)Math.Round(e.Value * by) : e.Value };
            }).ToList();
            if (frames != like.FrameCount && events.Count > 0) notes?.Add($"{frames} frames instead of {like.FrameCount}: the {events.Count} events were moved in proportion");
            // an event after the end never comes: without its loop the figure stays in the last pose
            int end = ModelAnimation.FrameMs(frames - 1);
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e.Ms <= end) continue;
                events[i] = e with { Ms = end, Value = e.Kind == ModelAnimation.LoopEvent && e.Value >= end ? 0 : e.Value };
                notes?.Add($"an event at {e.Ms} ms came after the end: moved to {end} ms");
            }
            return like.With(like.Tracks.Select((t, i) => t with { Keys = keys[i] }).ToList(), events);
        }

        /// <summary>One channel of a glTF animation.</summary>
        sealed class Curve
        {
            public readonly float[] Times;
            readonly float[] values;
            readonly int n;
            readonly bool step, cubic;

            public Curve(float[] times, float[] values, int n, string kind)
            {
                (Times, this.values, this.n, step, cubic) = (times, values, n, kind == "STEP", kind == "CUBICSPLINE");
                if (times.Length == 0 || values.Length != times.Length * n * (cubic ? 3 : 1)) throw new InvalidDataException("A channel of the animation has not as many values as times.");
            }

            Vector4 V(int key, int part = 1)
            {
                int o = cubic ? (3 * key + part) * n : key * n;
                return new Vector4(values[o], values[o + 1], values[o + 2], n == 4 ? values[o + 3] : 0);
            }

            public Vector4 At(float t)
            {
                if (t <= Times[0]) return V(0);
                if (t >= Times[^1]) return V(Times.Length - 1);
                int hi = Array.BinarySearch(Times, t);
                if (hi >= 0) return V(hi);
                hi = ~hi;
                int lo = hi - 1;
                float d = Times[hi] - Times[lo], f = (t - Times[lo]) / d;
                Vector4 a = V(lo), b = V(hi);
                if (step) return a;
                if (cubic)
                {
                    float f2 = f * f, f3 = f2 * f;
                    return (2 * f3 - 3 * f2 + 1) * a + d * (f3 - 2 * f2 + f) * V(lo, 2) + (3 * f2 - 2 * f3) * b + d * (f3 - f2) * V(hi, 0);
                }
                if (n == 3) return Vector4.Lerp(a, b, f);
                var q = Quaternion.Slerp(new Quaternion(a.X, a.Y, a.Z, a.W), new Quaternion(b.X, b.Y, b.Z, b.W), f);
                return new Vector4(q.X, q.Y, q.Z, q.W);
            }
        }
    }
}
