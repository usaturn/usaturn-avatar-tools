using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using Rule = Usaturn.EditorTools.Resonite.ResoniteColorSettings.Rule;

[assembly: InternalsVisibleTo("Usaturn.EditorTools.Resonite.Ndmf")]

namespace Usaturn.EditorTools.Resonite
{
    internal static class ResoniteColorRules
    {
        private static readonly string[] ReflectionMaps =
        {
            "_MetallicGlossMap", "_SmoothnessTex", "_ReflectionColorTex", "_ReflectionCubeTex"
        };
        private static readonly Vector4 DefaultTone = new Vector4(0, 1, 1, 1);

        internal static Rule Detect(Material material, out string reason)
        {
            if (!material || !material.shader)
                return Skip("マテリアルまたはシェーダーの参照がありません。", out reason);

            var shader = material.shader.name;
            if (shader == "lilToon")
                return DetectMatCap(material, out reason);
            if (IsMulti(shader))
            {
                if (Is(material, "_TransparentMode", 0)) return DetectMatCap(material, out reason);
                if (Is(material, "_TransparentMode", 2)) return DetectTransparent(material, out reason);
                return Skip("対応する lilToon Multi の描画モードではありません。", out reason);
            }

            const string prefix = "Hidden/lilToon";
            if (!shader.StartsWith(prefix, StringComparison.Ordinal))
                return Skip("対応する lilToon シェーダーではありません。", out reason);

            var variant = shader.Substring(prefix.Length);
            if (variant.StartsWith("Tessellation", StringComparison.Ordinal))
                variant = variant.Substring("Tessellation".Length);
            if (variant.EndsWith("Outline", StringComparison.Ordinal))
                variant = variant.Substring(0, variant.Length - "Outline".Length);

            switch (variant)
            {
                case "": return DetectMatCap(material, out reason);
                case "Cutout":
                    var fallback = material.GetTag("VRCFallback", false);
                    if (fallback.Length != 0 && !fallback.Contains("Cutout"))
                        return Skip("VRCFallback がカットアウト以外を指定しています。", out reason);
                    return DetectMaskedAdditiveMatCap(material, out reason);
                case "Transparent":
                case "OnePassTransparent":
                case "TwoPassTransparent": return DetectTransparent(material, out reason);
                default: return Skip("対応する lilToon の半透明・不透明の描画モードではありません。", out reason);
            }
        }

        private static Rule DetectTransparent(Material material, out string reason)
        {
            if (!Is(material, "_UseReflection", 0))
                return Skip("光沢が有効、または光沢設定を確認できません。", out reason);
            if (!Is(material, "_AlphaMaskMode", 1))
                return Skip("アルファマスクの方式が「置き換え」ではありません。", out reason);
            if (!Texture(material, "_MainTex") || !Texture(material, "_AlphaMask"))
                return Skip("メインテクスチャまたはアルファマスクの参照がありません。", out reason);
            if (!material.HasProperty("_Metallic") || !material.HasProperty("_Reflectance"))
                return Skip("金属度または反射率のプロパティがありません。", out reason);
            if (material.GetTag("VRCFallback", false).Contains("Cutout"))
                return Skip("VRCFallback がカットアウトを指定しています。", out reason);
            if (material.GetFloat("_Metallic") <= 0 && !HasUnlitFallback(material))
                return Skip("金属度の残留や Unlit フォールバックがありません。", out reason);

            reason = "光沢オフの半透明で、置き換えアルファマスクと金属度の残留または Unlit を検出。";
            return Rule.TransparentWithoutReflection;
        }

        private static Rule DetectMatCap(Material material, out string reason)
        {
            var fallback = material.GetTag("VRCFallback", false);
            if (fallback.Contains("Cutout") || fallback.Contains("Transparent") || fallback.Contains("Fade"))
                return Skip("VRCFallback が不透明以外を指定しています。", out reason);
            if (HasMaskedFirstMatCap(material)) return DetectMaskedAdditiveMatCap(material, out reason);
            var matCap = ActiveMatCap(material);
            if (matCap == null)
                return Skip("有効な MatCap が1枚の条件を満たしていません。", out reason);
            if (!Texture(material, matCap + "Tex"))
                return Skip("MatCap テクスチャの参照がありません。", out reason);
            if (!material.HasProperty("_Color") || !material.GetColor("_Color").Equals(Color.white) ||
                !material.HasProperty("_MainTex") || Texture(material, "_MainTex"))
                return Skip("白い無地のベースが必要です。", out reason);
            if (!Is(material, "_UseMain2ndTex", 0) || !Is(material, "_UseMain3rdTex", 0) ||
                !Is(material, "_MainGradationStrength", 0) ||
                !material.HasProperty("_MainTexHSVG") ||
                !material.GetVector("_MainTexHSVG").Equals(DefaultTone))
                return Skip("追加のカラーレイヤー、色調補正、グラデーションの設定を確認してください。", out reason);
            if (!Is(material, matCap + "BlendMode", 0) || !Is(material, matCap + "Blend", 1) ||
                !material.HasProperty(matCap + "Color") || material.GetColor(matCap + "Color").a != 1)
                return Skip("MatCap は通常合成、ブレンド量とカラーのアルファは 1 が必要です。", out reason);
            if (!material.HasProperty(matCap + "BlendMask") || Texture(material, matCap + "BlendMask") ||
                !Is(material, matCap + "ShadowMask", 0) || !Is(material, matCap + "BackfaceMask", 0))
                return Skip("MatCap のブレンドマスク、影・裏面の無効化の設定を確認してください。", out reason);

            reason = "白い無地のベースを置き換える通常合成の MatCap を1枚検出。";
            return Rule.MatCapOnWhite;
        }

        private static Rule DetectMaskedAdditiveMatCap(Material material, out string reason)
        {
            if (!HasMaskedFirstMatCap(material))
                return Skip("マスク付きの第1 MatCap がありません。", out reason);
            if (!IsSupportedAdditiveMatCap(material, "_MatCap") ||
                (!Is(material, "_UseMatCap2nd", 0) && !IsSupportedAdditiveMatCap(material, "_MatCap2nd")))
                return Skip("加算 MatCap のテクスチャ、ライティング、影・裏面の設定を確認してください。", out reason);

            if (!(Texture(material, "_MainTex") is Texture2D) || !Is(material, "_UseMain2ndTex", 0) ||
                !Is(material, "_UseMain3rdTex", 0) || !Is(material, "_MainGradationStrength", 0) ||
                !Is(material, "_AlphaMaskMode", 0) || Texture(material, "_AlphaMask") ||
                !Is(material, "_UseParallax", 0) || material.GetVector("_MainTex_ScrollRotate") != Vector4.zero)
                return Skip("メインテクスチャ、追加レイヤー、アルファマスク、UV の設定を確認してください。", out reason);
            if (!ResoniteMaskedMatCapBake.IsAvailable)
                return Skip("MatCap の色を焼き込むシェーダーを利用できません。", out reason);

            reason = HasBakeableReflection(material)
                ? "変換時に省略されるマスク付き加算 MatCap とキューブマップ反射を検出。"
                : "変換時に省略されるマスク付きの加算 MatCap を検出。";
            return Rule.MaskedAdditiveMatCap;
        }

        private static bool HasMaskedFirstMatCap(Material material)
            => Is(material, "_UseMatCap", 1) && Texture(material, "_MatCapBlendMask");

        private static bool HasBakeableReflection(Material material)
            => Is(material, "_UseReflection", 1) && Is(material, "_ApplyReflection", 1) &&
                Is(material, "_ReflectionCubeOverride", 1) && Is(material, "_ReflectionBlendMode", 1) &&
                Is(material, "_ReflectionCubeEnableLighting", 1) &&
                Texture(material, "_ReflectionCubeTex") is Cubemap &&
                Texture(material, "_ReflectionColorTex") is Texture2D && !Texture(material, "_SmoothnessTex");

        private static bool IsSupportedAdditiveMatCap(Material material, string prefix)
        {
            return Texture(material, prefix + "Tex") is Texture2D && material.GetFloat(prefix + "Blend") > 0 &&
                Is(material, prefix + "BlendMode", 1) && Is(material, prefix + "EnableLighting", 1) &&
                Is(material, prefix + "MainStrength", 0) && Is(material, prefix + "ShadowMask", 0) &&
                Is(material, prefix + "BackfaceMask", 0);
        }

        internal static string PlannedValues(Material material, Rule rule)
        {
            if (rule == Rule.MaskedAdditiveMatCap)
            {
                if (HasBakeableReflection(material))
                    return "MatCap と反射の明部の色をマスクに沿ってベースに焼き込み、書き出し用の金属度を 0 に設定";
                return "MatCap の明部の色をマスクに沿ってベースに焼き込み" +
                    (Is(material, "_UseReflection", 0) ? "、無効な光沢を除去" : string.Empty);
            }
            if (rule == Rule.MatCapOnWhite)
            {
                var active = ActiveMatCap(material);
                var matCap = active == null ? null : Texture(material, active + "Tex");
                return matCap ? "ベース色 = 黒、MatCap = " + matCap.name : "MatCap の参照が変わりました。再スキャンしてください。";
            }
            if (rule != Rule.TransparentWithoutReflection)
                return string.Empty;

            var values = "金属度・反射率・滑らかさ = 0、反射マップを解除";
            return NeedsTransparentFallback(material) ? values + "、VRCFallback = Transparent" : values;
        }

        internal static Material Duplicate(Material source, Rule rule, out Texture2D bakedTexture)
        {
            bakedTexture = null;
            var bakeReflection = rule == Rule.MaskedAdditiveMatCap && HasBakeableReflection(source);
            if (rule == Rule.MaskedAdditiveMatCap) bakedTexture = ResoniteMaskedMatCapBake.Bake(source, bakeReflection);
            var copy = new Material(source) { name = source.name + " (Resonite Color)" };
            if (bakedTexture)
            {
                copy.SetTexture("_MainTex", bakedTexture);
                copy.SetColor("_Color", Color.white);
                copy.SetVector("_MainTexHSVG", DefaultTone);
                copy.SetTexture("_MainColorAdjustMask", null);
                copy.SetFloat("_UseMatCap", 0);
                copy.SetFloat("_UseMatCap2nd", 0);
                copy.SetTexture("_MatCapTex", null);
                copy.SetTexture("_MatCap2ndTex", null);
                copy.SetTexture("_MatCapBlendMask", null);
                copy.SetTexture("_MatCap2ndBlendMask", null);
                if (bakeReflection || Is(source, "_UseReflection", 0)) ClearReflection(copy);
                if (bakeReflection) copy.SetFloat("_UseReflection", 0);
                return copy;
            }
            if (rule == Rule.MatCapOnWhite)
            {
                copy.SetColor("_Color", Color.black);
                if (ActiveMatCap(source) == "_MatCap2nd")
                {
                    // Resonite support reads the first MatCap texture and tint.
                    copy.SetFloat("_UseMatCap", 1);
                    copy.SetFloat("_UseMatCap2nd", 0);
                    copy.SetTexture("_MatCapTex", source.GetTexture("_MatCap2ndTex"));
                    copy.SetColor("_MatCapColor", source.GetColor("_MatCap2ndColor"));
                    if (copy.HasProperty("_MatCapBlendMask")) copy.SetTexture("_MatCapBlendMask", null);
                }
                return copy;
            }

            ClearReflection(copy);
            if (NeedsTransparentFallback(source)) copy.SetOverrideTag("VRCFallback", "Transparent");
            return copy;
        }

        private static void ClearReflection(Material material)
        {
            material.SetFloat("_Metallic", 0);
            material.SetFloat("_Reflectance", 0);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0);
            foreach (var property in ReflectionMaps)
            {
                if (material.HasProperty(property)) material.SetTexture(property, null);
            }
        }

        private static bool NeedsTransparentFallback(Material material)
        {
            // Resonite support 0.0.49 infers the blend mode from the shader name only without a fallback tag.
            var tag = material.GetTag("VRCFallback", false);
            return (tag.Length > 0 || IsMulti(material.shader.name)) &&
                !tag.Contains("Transparent") && !tag.Contains("Fade");
        }

        private static string ActiveMatCap(Material material)
        {
            if (Is(material, "_UseMatCap", 1) && Is(material, "_UseMatCap2nd", 0)) return "_MatCap";
            if (Is(material, "_UseMatCap", 0) && Is(material, "_UseMatCap2nd", 1)) return "_MatCap2nd";
            return null;
        }

        private static bool IsMulti(string shader)
            => shader == "_lil/lilToonMulti" || shader == "Hidden/lilToonMultiOutline";

        private static bool HasUnlitFallback(Material material)
        {
            var tag = material.GetTag("VRCFallback", false);
            return tag == "Unlit" || tag == "UnlitDoubleSided";
        }

        private static bool Is(Material material, string property, float value)
            => material.HasProperty(property) && material.GetFloat(property) == value;

        private static Texture Texture(Material material, string property)
            => material.HasProperty(property) ? material.GetTexture(property) : null;

        private static Rule Skip(string message, out string reason)
        {
            reason = message;
            return Rule.None;
        }
    }
}
