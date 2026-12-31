using System.Collections.Generic;
using UnityEngine;

namespace Usaturn.EditorTools.Resonite
{
    internal static class ResoniteMaskedMatCapBake
    {
        private const string BaseShader = "Hidden/ltsother_baker";
        private const string CompositeShader = "Hidden/Usaturn/MaskedAdditiveMatCap";
        private const int SampleSize = 24;

        internal static bool IsAvailable => IsSupported(BaseShader) && IsSupported(CompositeShader);

        internal static Texture2D Bake(Material source, bool bakeReflection)
        {
            var main = (Texture2D)source.GetTexture("_MainTex");
            var firstMask = source.GetTexture("_MatCapBlendMask");
            var secondEnabled = source.GetFloat("_UseMatCap2nd") != 0;
            var secondMask = secondEnabled ? source.GetTexture("_MatCap2ndBlendMask") : null;
            var toneMask = source.GetTexture("_MainColorAdjustMask");
            var reflectionMask = bakeReflection ? source.GetTexture("_ReflectionColorTex") : null;
            var metallicMap = bakeReflection ? source.GetTexture("_MetallicGlossMap") : null;
            var width = main.width;
            var height = main.height;
            foreach (var mask in new[] { firstMask, secondMask, toneMask, reflectionMask, metallicMap })
            {
                if (!mask) continue;
                width = Mathf.Max(width, mask.width);
                height = Mathf.Max(height, mask.height);
            }

            var previousTarget = RenderTexture.active;
            var previousSrgb = GL.sRGBWrite;
            var baseMaterial = new Material(Shader.Find(BaseShader));
            var composite = new Material(Shader.Find(CompositeShader));
            var baseTarget = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGBHalf,
                RenderTextureReadWrite.Linear);
            var resultTarget = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            Texture2D result = null;
            try
            {
                baseMaterial.SetColor("_Color", source.GetColor("_Color"));
                baseMaterial.SetVector("_MainTexHSVG", source.GetVector("_MainTexHSVG"));
                if (toneMask) baseMaterial.SetTexture("_MainColorAdjustMask", toneMask);
                GL.sRGBWrite = baseTarget.sRGB;
                Graphics.Blit(main, baseTarget, baseMaterial);

                SetLayer(composite, source, "_MatCap", "1", firstMask);
                if (secondEnabled) SetLayer(composite, source, "_MatCap2nd", "2", secondMask);
                if (bakeReflection) SetReflection(composite, source, reflectionMask, metallicMap);
                GL.sRGBWrite = resultTarget.sRGB;
                Graphics.Blit(baseTarget, resultTarget, composite, 0);

                result = new Texture2D(width, height, TextureFormat.RGBA32, main.mipmapCount > 1)
                {
                    name = source.name + " (Resonite Color Bake)",
                    wrapModeU = main.wrapModeU,
                    wrapModeV = main.wrapModeV,
                    filterMode = main.filterMode,
                    anisoLevel = main.anisoLevel
                };
                RenderTexture.active = resultTarget;
                result.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                result.Apply();
                return result;
            }
            catch
            {
                if (result) Object.DestroyImmediate(result);
                throw;
            }
            finally
            {
                RenderTexture.active = previousTarget;
                GL.sRGBWrite = previousSrgb;
                RenderTexture.ReleaseTemporary(resultTarget);
                RenderTexture.ReleaseTemporary(baseTarget);
                Object.DestroyImmediate(composite);
                Object.DestroyImmediate(baseMaterial);
            }
        }

        private static void SetLayer(Material composite, Material source, string prefix, string layer, Texture mask)
        {
            SetMask(composite, source, "_Mask" + layer, prefix + "BlendMask", mask);
            var color = SampleHighlight(source.GetTexture(prefix + "Tex"), composite);
            composite.SetVector("_MatCapHighlight" + layer, color * source.GetFloat(prefix + "Blend"));
            composite.SetColor("_Tint" + layer, source.GetColor(prefix + "Color"));
        }

        private static void SetReflection(Material composite, Material source, Texture reflectionMask, Texture metallicMap)
        {
            var cube = source.GetTexture("_ReflectionCubeTex");
            var roughness = 1f - Mathf.Clamp01(source.GetFloat("_Smoothness"));
            composite.SetTexture("_ReflectionCubeTex", cube);
            // Match lilToon's roughness-to-mip calculation for custom reflections.
            composite.SetFloat("_CubeMip", roughness * (10.2f - 4.2f * roughness));
            composite.SetVector("_CubeHighlight", SampleHighlight(cube, composite));
            composite.SetColor("_CubeTint", source.GetColor("_ReflectionCubeColor"));
            composite.SetColor("_ReflectionTint", source.GetColor("_ReflectionColor"));
            composite.SetFloat("_Metallic", source.GetFloat("_Metallic"));
            composite.SetFloat("_Reflectance", source.GetFloat("_Reflectance"));
            SetMask(composite, source, "_ReflectionMask", "_ReflectionColorTex", reflectionMask);
            SetMask(composite, source, "_MetallicMask", "_MetallicGlossMap", metallicMap);
        }

        private static void SetMask(Material target, Material source, string targetProperty, string sourceProperty, Texture mask)
        {
            if (!mask) return;
            target.SetTexture(targetProperty, mask);
            target.SetTextureScale(targetProperty, source.GetTextureScale(sourceProperty));
            target.SetTextureOffset(targetProperty, source.GetTextureOffset(sourceProperty));
        }

        private static Vector3 SampleHighlight(Texture texture, Material composite)
        {
            var isCube = texture is Cubemap;
            var width = isCube ? SampleSize * 2 : SampleSize;
            var target = RenderTexture.GetTemporary(width, SampleSize, 0, RenderTextureFormat.ARGBHalf,
                RenderTextureReadWrite.Linear);
            var samples = new Texture2D(width, SampleSize, TextureFormat.RGBAHalf, false, true);
            var previousTarget = RenderTexture.active;
            try
            {
                GL.sRGBWrite = false;
                if (isCube) Graphics.Blit(Texture2D.whiteTexture, target, composite, 1);
                else Graphics.Blit(texture, target);
                RenderTexture.active = target;
                samples.ReadPixels(new Rect(0, 0, width, SampleSize), 0, 0);
                var pixels = samples.GetPixels();
                var colors = new List<(float Luminance, Vector3 Color)>(pixels.Length);
                for (var y = 0; y < SampleSize; y++)
                for (var x = 0; x < width; x++)
                {
                    var center = new Vector2(x + 0.5f - width / 2f, y + 0.5f - SampleSize / 2f);
                    if (!isCube && center.sqrMagnitude > SampleSize * SampleSize / 4f) continue;
                    var pixel = pixels[y * width + x];
                    colors.Add((pixel.grayscale * pixel.a, new Vector3(pixel.r, pixel.g, pixel.b) * pixel.a));
                }
                // The bright quartile keeps the hue of highlights without baking a single peak texel.
                colors.Sort((a, b) => b.Luminance.CompareTo(a.Luminance));
                var sum = Vector3.zero;
                var count = Mathf.CeilToInt(colors.Count * 0.25f);
                for (var index = 0; index < count; index++) sum += colors[index].Color;
                return sum / count;
            }
            finally
            {
                RenderTexture.active = previousTarget;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(samples);
            }
        }

        private static bool IsSupported(string name)
        {
            var shader = Shader.Find(name);
            return shader && shader.isSupported;
        }
    }
}
