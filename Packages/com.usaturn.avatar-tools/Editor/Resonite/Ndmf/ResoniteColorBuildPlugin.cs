using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using UnityEngine;
using Usaturn.EditorTools.Resonite;
using Entry = Usaturn.EditorTools.Resonite.ResoniteColorSettings.Entry;
using Rule = Usaturn.EditorTools.Resonite.ResoniteColorSettings.Rule;

[assembly: ExportsPlugin(typeof(ResoniteColorBuildPlugin))]

namespace Usaturn.EditorTools.Resonite
{
    internal sealed class ResoniteColorBuildPlugin : Plugin<ResoniteColorBuildPlugin>
    {
        private sealed class BuildTargets
        {
            internal readonly List<(Entry Entry, ObjectReference Renderer)> Slots =
                new List<(Entry, ObjectReference)>();
        }

        public override string QualifiedName => "com.usaturn.editor-tools.resonite-color";
        public override string DisplayName => "Resonite 発色の自動設定";

        protected override void Configure()
        {
            InPhase(BuildPhase.Resolving).OnAllPlatforms(sequence => sequence
                .AfterPass("nadena.dev.ndmf.system.RemoveEditorOnly")
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("Resonite 発色設定の読み込み", Capture));

            InPhase(BuildPhase.Optimizing).OnPlatforms(new[] { WellKnownPlatforms.Resonite }, sequence => sequence
                .AfterPlugin("nadena.dev.modular-avatar")
                // Apply to the registered slots before Avatar Optimizer merges their renderers.
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("Resonite 用マテリアルの設定", Apply));
        }

        private static void Capture(BuildContext context)
        {
            var avatar = context.AvatarRootTransform;
            var hierarchy = ResoniteColorScan.Hierarchy(avatar).ToArray();
            var settings = hierarchy.SelectMany(t => t.GetComponents<ResoniteColorSettings>()).ToArray();
            if (settings.Length == 0) return;

            if (context.PlatformProvider.QualifiedName == WellKnownPlatforms.Resonite)
            {
                IObjectRegistry registry = context.ObjectRegistry;
                var renderers = ResoniteColorScan.Renderers(hierarchy).ToArray();
                var materials = renderers.ToDictionary(renderer => renderer, renderer => renderer.sharedMaterials);
                var animated = ResoniteColorScan.AnimatedSlots(avatar, renderers);
                var targets = context.GetState(_ => new BuildTargets());

                foreach (var scope in settings)
                foreach (var entry in scope.Entries)
                {
                    if (!entry.Renderer || !materials.TryGetValue(entry.Renderer, out var slots) ||
                        !entry.Renderer.transform.IsChildOf(scope.transform))
                    {
                        Warn(entry, "Renderer が登録した階層に見つかりません。", scope.gameObject);
                        continue;
                    }

                    var reason = ResoniteColorScan.Validate(entry, entry.Renderer, slots, animated);
                    if (reason != null)
                    {
                        Warn(entry, reason, scope.gameObject);
                        continue;
                    }
                    targets.Slots.Add((entry, registry.GetReference(entry.Renderer)));
                }
            }

            foreach (var scope in settings) Object.DestroyImmediate(scope);
        }

        private static void Apply(BuildContext context)
        {
            var targets = context.GetState(_ => new BuildTargets()).Slots;
            if (targets.Count == 0) return;

            var avatar = context.AvatarRootTransform;
            IObjectRegistry registry = context.ObjectRegistry;
            var renderers = ResoniteColorScan.Renderers(ResoniteColorScan.Hierarchy(avatar)).ToArray();
            var replacements = renderers.Select(renderer => (Renderer: renderer, Reference: registry.GetReference(renderer, false)))
                .Where(item => item.Reference != null).ToLookup(item => item.Reference, item => item.Renderer);
            var animated = ResoniteColorScan.AnimatedSlots(avatar, renderers);
            var processed = new HashSet<(Renderer, int)>();
            var materials = new Dictionary<Renderer, Material[]>();
            var copies = new Dictionary<(Material, Rule), Material>();

            foreach (var target in targets)
            {
                var entry = target.Entry;
                var matches = replacements[target.Renderer].Take(2).ToArray();
                if (matches.Length != 1)
                {
                    Warn(entry, "NDMF の登録情報からビルド後の Renderer を特定できません。",
                        context.AvatarRootObject, target.Renderer.Path);
                    continue;
                }

                var renderer = matches[0];
                var slot = (renderer, entry.Slot);
                if (processed.Contains(slot)) continue;
                if (!materials.TryGetValue(renderer, out var slots)) slots = renderer.sharedMaterials;

                var reason = ResoniteColorScan.Validate(entry, renderer, slots, animated);
                if (reason != null)
                {
                    Warn(entry, reason, renderer.gameObject);
                    continue;
                }

                var key = (entry.Source, entry.Conversion);
                if (!copies.TryGetValue(key, out var copy))
                {
                    copy = ResoniteColorRules.Duplicate(entry.Source, entry.Conversion, out var bakedTexture);
                    if (bakedTexture) context.AssetSaver.SaveAsset(bakedTexture);
                    context.AssetSaver.SaveAsset(copy);
                    registry.RegisterReplacedObject(entry.Source, copy);
                    copies.Add(key, copy);
                }

                slots[entry.Slot] = copy;
                materials[renderer] = slots;
                processed.Add(slot);
            }

            foreach (var item in materials) item.Key.sharedMaterials = item.Value;
        }

        private static void Warn(Entry entry, string reason, GameObject context, string originalPath = null)
        {
            var location = !string.IsNullOrEmpty(originalPath) ? originalPath :
                entry.Renderer ? entry.Renderer.name : context.name;
            var material = entry.Source ? entry.Source.name : "マテリアル参照なし";
            Debug.LogWarning($"[Resonite 発色の自動設定] {location} / スロット {entry.Slot} ({material}) をスキップしました。" +
                $"{reason} ツールで再スキャンし、設定を登録してください。", context);
        }
    }
}
