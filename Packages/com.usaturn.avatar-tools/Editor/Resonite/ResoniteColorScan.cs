using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Entry = Usaturn.EditorTools.Resonite.ResoniteColorSettings.Entry;
using Rule = Usaturn.EditorTools.Resonite.ResoniteColorSettings.Rule;

namespace Usaturn.EditorTools.Resonite
{
    internal static class ResoniteColorScan
    {
        private const string MaterialSlotPrefix = "m_Materials.Array.data[";
        private const string VrcAvatar = "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor";
        private const string NdmfAvatar = "nadena.dev.ndmf.runtime.components.NDMFAvatarRoot";
        private const string MergeAnimator = "nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator";
        private const string MergeBlendTree = "nadena.dev.modular_avatar.core.ModularAvatarMergeBlendTree";

        internal static IEnumerable<Transform> Hierarchy(Transform root)
        {
            var remaining = new Stack<Transform>();
            remaining.Push(root);
            while (remaining.Count > 0)
            {
                var current = remaining.Pop();
                if (current != root && IsAvatarRoot(current)) continue;
                yield return current;
                for (var child = current.childCount - 1; child >= 0; child--)
                    remaining.Push(current.GetChild(child));
            }
        }

        internal static IEnumerable<Renderer> Renderers(IEnumerable<Transform> hierarchy)
            => hierarchy.SelectMany(t => t.GetComponents<Renderer>())
                .Where(r => r is MeshRenderer || r is SkinnedMeshRenderer);

        internal static string Validate(Entry entry, Renderer renderer, Material[] materials,
            ISet<(Renderer, int)> animatedSlots)
        {
            if (!renderer) return "Renderer の参照が見つかりません。";
            if (entry.Slot < 0 || entry.Slot >= materials.Length || materials.Length != entry.SlotCount)
                return "マテリアルのスロット構成が変わりました。";
            if (!entry.Source || materials[entry.Slot] != entry.Source)
                return "スロットの元マテリアルが変わりました。";
            if (animatedSlots.Contains((renderer, entry.Slot)))
                return "マテリアルを切り替えるアニメーションがあります。";

            var detected = ResoniteColorRules.Detect(entry.Source, out var reason);
            if (detected != entry.Conversion)
                return detected == Rule.None ? reason : "マテリアルに適用するルールが変わりました。";
            return null;
        }

        internal static Transform AnimationRoot(Transform selection)
        {
            for (var current = selection; current; current = current.parent)
            {
                if (IsAvatarRoot(current)) return current;
            }
            return selection.root;
        }

        internal static HashSet<(Renderer, int)> AnimatedSlots(Transform root, IReadOnlyCollection<Renderer> renderers)
        {
            var slots = new HashSet<(Renderer, int)>();
            if (renderers.Count == 0) return slots;

            var sources = new Dictionary<Transform, HashSet<AnimationClip>>();
            foreach (var item in Hierarchy(root))
            {
                foreach (var animator in item.GetComponents<Animator>())
                    AddController(item, animator.runtimeAnimatorController);
                foreach (var animation in item.GetComponents<Animation>())
                {
                    AddClip(item, animation.clip);
                    foreach (AnimationState state in animation) AddClip(item, state.clip);
                }
                foreach (var component in item.GetComponents<MonoBehaviour>())
                {
                    if (!component) continue;
                    switch (component.GetType().FullName)
                    {
                        case VrcAvatar:
                            using (var descriptor = new SerializedObject(component))
                            {
                                AddLayers(item, descriptor.FindProperty("baseAnimationLayers"));
                                AddLayers(item, descriptor.FindProperty("specialAnimationLayers"));
                            }
                            break;
                        case MergeAnimator:
                            using (var merge = new SerializedObject(component))
                            {
                                var origin = MergeRoot(root, item, merge, "pathMode", "relativePathRoot");
                                AddController(origin, merge.FindProperty("animator")?.objectReferenceValue as RuntimeAnimatorController);
                            }
                            break;
                        case MergeBlendTree:
                            using (var merge = new SerializedObject(component))
                            {
                                var origin = MergeRoot(root, item, merge, "PathMode", "RelativePathRoot");
                                AddMotion(origin, merge.FindProperty("BlendTree")?.objectReferenceValue as Motion);
                            }
                            break;
                    }
                }
            }

            var clipBindings = new Dictionary<AnimationClip, EditorCurveBinding[]>();
            foreach (var source in sources)
            {
                var byPath = renderers.Where(r => r.transform.IsChildOf(source.Key))
                    .ToLookup(r => AnimationUtility.CalculateTransformPath(r.transform, source.Key));
                foreach (var clip in source.Value)
                {
                    if (!clipBindings.TryGetValue(clip, out var bindings))
                    {
                        bindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
                        clipBindings.Add(clip, bindings);
                    }

                    foreach (var binding in bindings)
                    {
                        if (!binding.propertyName.StartsWith(MaterialSlotPrefix, StringComparison.Ordinal) ||
                            !binding.propertyName.EndsWith("]", StringComparison.Ordinal)) continue;
                        var index = binding.propertyName.Substring(MaterialSlotPrefix.Length,
                            binding.propertyName.Length - MaterialSlotPrefix.Length - 1);
                        if (!int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)) continue;
                        foreach (var renderer in byPath[binding.path])
                        {
                            if (binding.type.IsAssignableFrom(renderer.GetType())) slots.Add((renderer, slot));
                        }
                    }
                }
            }
            return slots;

            void AddClip(Transform origin, AnimationClip clip)
            {
                if (!clip) return;
                if (!sources.TryGetValue(origin, out var clips))
                {
                    clips = new HashSet<AnimationClip>();
                    sources.Add(origin, clips);
                }
                clips.Add(clip);
            }

            void AddController(Transform origin, RuntimeAnimatorController controller)
            {
                if (!controller) return;
                foreach (var clip in controller.animationClips) AddClip(origin, clip);
            }

            void AddLayers(Transform origin, SerializedProperty layers)
            {
                if (layers == null || !layers.isArray) return;
                for (var index = 0; index < layers.arraySize; index++)
                    AddController(origin, layers.GetArrayElementAtIndex(index)
                        .FindPropertyRelative("animatorController")?.objectReferenceValue as RuntimeAnimatorController);
            }

            void AddMotion(Transform origin, Motion motion)
            {
                if (motion is AnimationClip clip) AddClip(origin, clip);
                if (motion is BlendTree tree)
                {
                    foreach (var child in tree.children) AddMotion(origin, child.motion);
                }
            }
        }

        private static bool IsAvatarRoot(Transform transform)
            => transform.GetComponents<MonoBehaviour>().Any(c => c &&
                (c.GetType().FullName == VrcAvatar || c.GetType().FullName == NdmfAvatar));

        private static Transform MergeRoot(Transform root, Transform component, SerializedObject merge,
            string modeProperty, string rootProperty)
        {
            var mode = merge.FindProperty(modeProperty);
            if (mode != null && mode.enumValueIndex == 1) return root;

            var reference = merge.FindProperty(rootProperty);
            var path = reference?.FindPropertyRelative("referencePath")?.stringValue;
            if (string.IsNullOrEmpty(path)) return component;
            var target = reference.FindPropertyRelative("targetObject")?.objectReferenceValue as GameObject;
            if (target && target.transform.IsChildOf(root)) return target.transform;
            if (path == "$$$AVATAR_ROOT$$$") return root;
            return root.Find(path) ?? component;
        }
    }
}
