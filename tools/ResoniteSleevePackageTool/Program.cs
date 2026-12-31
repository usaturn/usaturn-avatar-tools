using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Elements.Core;

namespace Usaturn.Resonite.Sleeves;

internal static class Program
{
    private const string MainRecord = "R-Main.record";
    private const string EngineTypePrefix = "[FrooxEngine]FrooxEngine.";
    private const string GenericGravity = "modular_avatar/dynamic_bone_template.generic.Gravity";
    private const int MinimumBoneCount = 4;
    private const float MinimumForearmLengths = 1.25f;
    private const float Gravity = -9.81f;
    private const float Elasticity = 4f;
    private const float Stiffness = 0.05f;
    private static readonly Vector3 WorldGravity = new(0f, Gravity, 0f);

    private sealed record Slot(DataTreeDictionary Data, Slot Parent, Matrix4x4 Transform);
    private sealed record Arm(string Upper, string Lower, string Hand, float ForearmLength);

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2) throw new ArgumentException("Expected the Resonite installation directory and package path.");
            var engine = Path.GetFullPath(args[0]);
            AssemblyLoadContext.Default.Resolving += (context, name) =>
            {
                var path = Path.Combine(engine, name.Name + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            PatchPackage(Path.GetFullPath(args[1]));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static void PatchPackage(string path)
    {
        JsonObject record;
        string originalEntry;
        List<string> changed;
        using var output = new MemoryStream();
        using (var zip = ZipFile.OpenRead(path))
        {
            var recordEntry = zip.GetEntry(MainRecord) ?? throw new InvalidDataException("Resonite main record is missing.");
            using var recordStream = recordEntry.Open();
            record = JsonNode.Parse(recordStream).AsObject();
            var uri = record["assetUri"].GetValue<string>();
            const string prefix = "packdb:///";
            if (!uri.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("Unsupported main record URI.");
            originalEntry = "Assets/" + uri.Substring(prefix.Length);
            using var entry = (zip.GetEntry(originalEntry) ?? throw new InvalidDataException("Resonite avatar asset is missing.")).Open();
            using var input = new MemoryStream();
            entry.CopyTo(input);
            input.Position = 0;
            var tree = DataTreeConverter.LoadAuto(input);
            changed = PatchSleeves(tree);
            if (changed.Count != 0) DataTreeConverter.ToBRSON(tree, output, 4);
        }

        if (changed.Count != 0)
        {
            output.Position = 0;
            var hash = Convert.ToHexString(SHA256.HashData(output)).ToLowerInvariant();
            record["assetUri"] = "packdb:///" + hash;
            output.Position = 0;
            ReplaceArchive(path, originalEntry, "Assets/" + hash, output, record);
        }

        Console.WriteLine(changed.Count);
        foreach (var name in changed) Console.WriteLine(name);
    }

    private static List<string> PatchSleeves(DataTreeDictionary tree)
    {
        var changed = new List<string>();
        var root = tree.TryGetDictionary("Object") ?? throw new InvalidDataException("Resonite avatar root is missing.");
        var types = tree.TryGetList("Types").Select(node => ((DataTreeValue)node).Extract<string>()).ToArray();
        var rig = Components(root, types).SingleOrDefault(item => item.Type == EngineTypePrefix + "BipedRig").Data;
        if (rig == null) return changed;
        var slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        IndexSlots(root, null, slots);
        var rigBones = Field(rig, "Bones").TryGetDictionary("Data");
        var arms = new[] { GetArm(rigBones, "Left", slots), GetArm(rigBones, "Right", slots) }
            .Where(arm => arm != null).ToArray();
        var skinnedBones = slots.Values.SelectMany(slot => Components(slot.Data, types))
            .Where(item => item.Type == EngineTypePrefix + "SkinnedMeshRenderer")
            .SelectMany(item => List(Field(item.Data, "Bones"), "Data"))
            .Select(bone => Read<string>(bone, "Data")).ToHashSet(StringComparer.Ordinal);

        foreach (var slot in slots.Values)
        foreach (var component in Components(slot.Data, types))
        {
            if (component.Type != EngineTypePrefix + "DynamicBoneChain") continue;
            var chain = component.Data;
            var gravity = Field(chain, "Gravity");
            var gravityValue = Vector(gravity, "Data");
            if (gravityValue != Vector3.Zero && gravityValue != WorldGravity) continue;
            var bindings = List(slot.Data, "Children").Where(child => StringField(child, "Name") == "Bindings")
                .SelectMany(binding => List(binding, "Children")).SelectMany(child => Components(child, types))
                .Where(binding => binding.Type.StartsWith(EngineTypePrefix + "DynamicField<", StringComparison.Ordinal))
                .Select(binding => binding.Data).ToArray();
            var gravityBinding = bindings.FirstOrDefault(binding => StringField(binding, "VariableName") == GenericGravity &&
                StringField(binding, "TargetField") == Read<string>(gravity, "ID"));
            if (gravityBinding == null) continue;
            // An existing v1.5.0 export still has the disabled gravity binding and these values.
            if (gravityValue == WorldGravity && (Read<bool>(Field(gravityBinding, "Enabled"), "Data") ||
                Read<float>(Field(chain, "Elasticity"), "Data") != Elasticity ||
                Read<float>(Field(chain, "Stiffness"), "Data") != Stiffness)) continue;

            var bones = List(Field(chain, "Bones"), "Data").Select(bone => StringField(bone, "BoneSlot"))
                .Where(id => id != null).ToHashSet(StringComparer.Ordinal);
            if (!IsSleeve(bones, slots, arms, skinnedBones)) continue;

            PatchPhysics(chain, bindings);
            var first = bones.First(id => skinnedBones.Contains(id));
            changed.Add(StringField(slots[first].Data, "Name"));
        }
        return changed;
    }

    private static void IndexSlots(DataTreeDictionary data, Slot parent, IDictionary<string, Slot> slots)
    {
        var position = Vector(Field(data, "Position"), "Data");
        var scale = Vector(Field(data, "Scale"), "Data");
        var q = Field(data, "Rotation").TryGetList("Data");
        var rotation = new Quaternion(Number(q[0]), Number(q[1]), Number(q[2]), Number(q[3]));
        var local = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        var slot = new Slot(data, parent, parent == null ? local : local * parent.Transform);
        slots.Add(Read<string>(data, "ID"), slot);
        foreach (var child in List(data, "Children")) IndexSlots(child, slot, slots);
    }

    private static Arm GetArm(DataTreeDictionary bones, string side, IReadOnlyDictionary<string, Slot> slots)
    {
        var upper = StringField(bones, side + "UpperArm");
        var lower = StringField(bones, side + "LowerArm");
        var hand = StringField(bones, side + "Hand");
        if (upper == null || lower == null || hand == null || !slots.ContainsKey(upper) ||
            !slots.TryGetValue(lower, out var lowerSlot) || !slots.TryGetValue(hand, out var handSlot)) return null;
        var length = Vector3.Distance(lowerSlot.Transform.Translation, handSlot.Transform.Translation);
        return length > 0 ? new Arm(upper, lower, hand, length) : null;
    }

    private static bool IsSleeve(HashSet<string> bones, IReadOnlyDictionary<string, Slot> slots, Arm[] arms,
        HashSet<string> skinnedBones)
    {
        if (bones.Count < MinimumBoneCount || !bones.Overlaps(skinnedBones)) return false;
        var hasLongBranch = false;
        foreach (var id in bones)
        {
            if (!slots.TryGetValue(id, out var slot)) return false;
            if (arms.Any(arm => id == arm.Hand || id == arm.Upper || id == arm.Lower)) return false;
            var span = 0f;
            var count = 1;
            var contiguous = true;
            Arm armForBone = null;
            for (var child = slot; child.Parent != null; child = child.Parent)
            {
                var parentId = Read<string>(child.Parent.Data, "ID");
                if (arms.Any(arm => parentId == arm.Hand)) return false;
                armForBone = arms.FirstOrDefault(arm => parentId == arm.Upper || parentId == arm.Lower);
                if (armForBone != null) break;
                contiguous &= bones.Contains(parentId);
                if (contiguous)
                {
                    span += Vector3.Distance(child.Transform.Translation, child.Parent.Transform.Translation);
                    count++;
                }
            }
            if (armForBone == null) return false;
            hasLongBranch |= count >= MinimumBoneCount && span >= armForBone.ForearmLength * MinimumForearmLengths;
        }
        return hasLongBranch;
    }

    private static void PatchPhysics(DataTreeDictionary chain, IEnumerable<DataTreeDictionary> bindings)
    {
        var gravitySpace = Field(chain, "GravitySpace");
        var values = new (DataTreeDictionary Field, DataTreeNode Value)[]
        {
            (Field(chain, "Gravity"), CreateVector(WorldGravity.X, WorldGravity.Y, WorldGravity.Z)),
            (Field(chain, "Elasticity"), new DataTreeValue(Elasticity)),
            (Field(chain, "Stiffness"), new DataTreeValue(Stiffness)),
            (Field(chain, "UseUserGravityDirection"), new DataTreeValue(false)),
            (Field(gravitySpace, "UseParentSpace"), new DataTreeValue(false)),
            (Field(gravitySpace, "Default"), new DataTreeValue("WorldRoot")),
        };
        var targetIds = values.Select(entry => Read<string>(entry.Field, "ID")).ToHashSet(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            if (!targetIds.Contains(StringField(binding, "TargetField"))) continue;
            // DynamicField can relink during loading even when the component is disabled.
            Field(binding, "TargetField").AddOrUpdate("Data", new DataTreeValue((string)null));
            Field(binding, "Enabled").AddOrUpdate("Data", false);
        }
        foreach (var entry in values) entry.Field.AddOrUpdate("Data", entry.Value);
    }

    private static void ReplaceArchive(string path, string originalEntry, string newEntry, Stream payload, JsonObject record)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(path, temporary);
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Update))
            {
                zip.GetEntry(MainRecord).Delete();
                using (var recordStream = zip.CreateEntry(MainRecord).Open())
                using (var writer = new StreamWriter(recordStream)) writer.Write(record.ToJsonString());
                if (zip.GetEntry(newEntry) == null)
                {
                    using var replacement = zip.CreateEntry(newEntry, CompressionLevel.NoCompression).Open();
                    payload.CopyTo(replacement);
                }
                zip.GetEntry(originalEntry).Delete();
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static IEnumerable<(string Type, DataTreeDictionary Data)> Components(DataTreeDictionary slot, string[] types)
        => List(slot.TryGetDictionary("Components"), "Data")
            .Select(component => (types[Read<int>(component, "Type")], Field(component, "Data")));

    private static IEnumerable<DataTreeDictionary> List(DataTreeDictionary parent, string field)
        => parent?.TryGetList(field)?.OfType<DataTreeDictionary>() ?? Enumerable.Empty<DataTreeDictionary>();

    private static DataTreeDictionary Field(DataTreeDictionary parent, string field)
        => parent?.TryGetDictionary(field) ?? throw new InvalidDataException("Missing Resonite field: " + field);

    private static T Read<T>(DataTreeDictionary data, string key) => data.ExtractOrDefault<T>(key, default);
    private static string StringField(DataTreeDictionary data, string key) => data.TryGetDictionary(key)?.ExtractOrDefault<string>("Data", null);

    private static float Number(DataTreeNode node) => ((DataTreeValue)node).Extract<float>();

    private static Vector3 Vector(DataTreeDictionary field, string key)
    {
        var values = field.TryGetList(key);
        return new Vector3(Number(values[0]), Number(values[1]), Number(values[2]));
    }

    private static DataTreeList CreateVector(float x, float y, float z)
    {
        var list = new DataTreeList();
        list.Add(new DataTreeValue(x));
        list.Add(new DataTreeValue(y));
        list.Add(new DataTreeValue(z));
        return list;
    }
}
