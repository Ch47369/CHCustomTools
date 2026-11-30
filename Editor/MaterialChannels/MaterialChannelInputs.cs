using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ASEShaderConverter.Editor
{
    internal enum MaterialChannel { BaseColor, Normal, Roughness, Metallic, AO, Curvature, Height, Opacity }
    internal enum TextureComponent { Red, Green, Blue, Alpha }

    internal static class MaterialChannelInputs
    {
        internal static readonly string[] Names = { "Base Color", "Normal", "Roughness", "Metallic", "AO", "Curvature", "Height", "Opacity" };
        static readonly string[][] Properties =
        {
            new[] { "_BaseMap", "_BaseColorMap", "_BaseColorTexture", "_BaseTex", "_AlbedoMap", "_MainTex" },
            new[] { "_BumpMap", "_NormalMap", "_NormalTexture", "_NormalTex", "_MicroNormal" },
            new[] { "_RoughnessMap", "_RoughnessTex", "_RoughnessTexture" },
            new[] { "_MetallicMap", "_MetallicGlossMap", "_MetallicTex", "_MetalnessMap" },
            new[] { "_OcclusionMap", "_AOMap", "_AmbientOcclusionMap", "_OcclusionTex" },
            new[] { "_CurvatureMap", "_CurvatureTex", "_CurvatureTexture" },
            new[] { "_HeightMap", "_ParallaxMap", "_DisplacementMap", "_HeightTex" },
            new[] { "_OpacityMap", "_AlphaMap", "_TransparencyMap", "_OpacityTex" }
        };
        static readonly string[][] Terms =
        {
            new[] { "basecolor", "base", "basetex", "basemap", "albedo", "diffuse", "maintex", "diff", "color", "bc", "基础色", "底色", "颜色" },
            new[] { "normal", "normalmap", "bump", "nrm", "法线" },
            new[] { "roughness", "rough", "粗糙度" },
            new[] { "metallic", "metalness", "metal", "金属度", "金属" },
            new[] { "ambientocclusion", "occlusion", "ao", "遮蔽" },
            new[] { "curvature", "curv", "曲率" },
            new[] { "height", "parallax", "displacement", "高度", "视差", "置换" },
            new[] { "opacity", "alpha", "transparency", "不透明度", "透明度" }
        };

        internal static string[] DisplayNames => new[]
        {
            CHToolLanguage.Pick("基础色", "Base Color"), CHToolLanguage.Pick("法线", "Normal"),
            CHToolLanguage.Pick("粗糙度", "Roughness"), CHToolLanguage.Pick("金属度", "Metallic"),
            "AO", CHToolLanguage.Pick("曲率", "Curvature"), CHToolLanguage.Pick("高度", "Height"),
            CHToolLanguage.Pick("不透明度", "Opacity")
        };

        static string Normalize(string name) => new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        internal static string[] TextureProperties(Material material)
        {
            if (material == null || material.shader == null) return Array.Empty<string>();
            var shader = material.shader;
            var names = new List<string>();
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if (shader.GetPropertyType(i) == ShaderPropertyType.Texture && shader.GetPropertyTextureDimension(i) == TextureDimension.Tex2D)
                    names.Add(shader.GetPropertyName(i));
            return names.ToArray();
        }

        static int Match(string text, string[] terms)
        {
            string name = Normalize(text);
            if (terms.Contains(name)) return 2;
            foreach (string suffix in new[] { "texture", "map", "tex" })
                if (name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length)
                    name = name.Substring(0, name.Length - suffix.Length);
            return terms.Any(term => name == term) ? 2 :
                terms.Any(term => term.Length >= 4 && name.EndsWith(term, StringComparison.Ordinal)) ? 1 : 0;
        }

        static string FindSemanticTexture(Material source, string[] terms, MaterialChannel? channel = null)
        {
            string best = null;
            int score = 0;
            bool ambiguous = false;
            foreach (string property in TextureProperties(source))
            {
                if (!(source.GetTexture(property) is Texture2D texture)) continue;
                int i = source.shader.FindPropertyIndex(property);
                var flags = source.shader.GetPropertyFlags(i);
                string label = source.shader.GetPropertyDescription(i);
                string name = Normalize(property + label);
                if (name.Contains("detail") || name.Contains("matcap") || name.Contains("emission") ||
                    name.Contains("dissolve") || name.Contains("lightmap")) continue;
                bool normal = (flags & ShaderPropertyFlags.Normal) != 0;
                if (!normal && channel == MaterialChannel.Normal)
                    normal = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture)) is TextureImporter importer &&
                        importer.textureType == TextureImporterType.NormalMap;
                if (channel.HasValue && channel != MaterialChannel.Normal && normal) continue;
                int propertyMatch = Math.Max(Match(property, terms), Match(label, terms));
                // A filename can identify a generically named slot, but should not override a
                // slot explicitly described as a different material channel.
                bool otherChannel = channel.HasValue && Terms.Where((_, index) => index != (int)channel.Value)
                    .Any(other => Match(property, other) > 0 || Match(label, other) > 0);
                int rank = propertyMatch * 3;
                if (!otherChannel) rank = Math.Max(rank, Match(texture.name, terms));
                if (channel == MaterialChannel.BaseColor && (flags & ShaderPropertyFlags.MainTexture) != 0) rank = 9;
                if (channel == MaterialChannel.Normal && normal) rank = Math.Max(rank, 7);
                if (rank == 0 || rank < score) continue;
                if (rank > score)
                {
                    best = property;
                    score = rank;
                    ambiguous = false;
                }
                else if (source.GetTexture(best) != texture) ambiguous = true;
            }
            return ambiguous ? null : best;
        }

        static string FindChannelTexture(Material source, MaterialChannel channel)
        {
            if (channel == MaterialChannel.BaseColor)
            {
                // Respect an explicit [MainTexture] even when the shader also exposes compatibility slots.
                foreach (string property in TextureProperties(source))
                    if ((source.shader.GetPropertyFlags(source.shader.FindPropertyIndex(property)) & ShaderPropertyFlags.MainTexture) != 0 &&
                        source.GetTexture(property) is Texture2D) return property;
            }
            return FindTexture(source, Properties[(int)channel]) ?? FindSemanticTexture(source, Terms[(int)channel], channel);
        }

        static Color BaseTint(Material source)
        {
            var shader = source.shader;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if (shader.GetPropertyType(i) == ShaderPropertyType.Color &&
                    (shader.GetPropertyFlags(i) & ShaderPropertyFlags.MainColor) != 0)
                    return source.GetColor(shader.GetPropertyName(i));
            foreach (var name in new[] { "_BaseColor", "_Color", "_MainTexColor" })
                if (source.HasColor(name)) return source.GetColor(name);
            return Color.white;
        }

        static bool ResolvePacked(Material source, MaterialChannel channel, ref Input data)
        {
            if (channel != MaterialChannel.Roughness && channel != MaterialChannel.Metallic && channel != MaterialChannel.AO) return false;
            // Explicit packed conventions. ORM = Occlusion/Roughness/Metallic.
            foreach (string layout in new[] { "orm", "arm", "rma", "mra" })
            {
                string property = FindSemanticTexture(source, new[] { layout });
                if (property == null) continue;
                char letter = channel == MaterialChannel.Roughness ? 'r' : channel == MaterialChannel.Metallic ? 'm' : layout == "orm" ? 'o' : 'a';
                data.property = property;
                data.component = (TextureComponent)layout.IndexOf(letter);
                if (channel == MaterialChannel.Roughness)
                {
                    float min = Value(source, 0, "_MinSmoothness");
                    float max = Value(source, 1, "_MaxSmoothness");
                    data.scale = max - min;
                    data.bias = 1 - max;
                }
                else if (channel == MaterialChannel.Metallic)
                {
                    data.bias = Value(source, 0, "_MinMetallic");
                    data.scale = Value(source, 1, "_MaxMetallic") - data.bias;
                }
                else
                {
                    data.scale = Value(source, 1, "_OcclusionStrength");
                    data.bias = 1 - data.scale;
                }
                return true;
            }
            return false;
        }
        internal struct Input
        {
            public Texture texture;
            public string property;
            public TextureComponent component;
            public float scale, bias, strength;
            public Color tint;

            Vector4 ComponentMask
            {
                get
                {
                    var mask = Vector4.zero;
                    mask[(int)component] = 1;
                    return mask;
                }
            }

            public void ApplyHeight(Material preview, Material source, int uv)
            {
                preview.SetFloat("_HasHeightMap", texture != null ? 1 : 0);
                if (texture == null) return;
                preview.SetTexture("_HeightPreviewMap", texture);
                preview.SetTextureScale("_HeightPreviewMap", property == null ? Vector2.one : source.GetTextureScale(property));
                preview.SetTextureOffset("_HeightPreviewMap", property == null ? Vector2.zero : source.GetTextureOffset(property));
                preview.SetVector("_HeightComponent", ComponentMask);
                preview.SetVector("_HeightSettings", new Vector4(scale, bias, strength, uv));
            }

            public void Apply(Material preview, Material source, MaterialChannel channel, bool effect, int uv)
            {
                preview.SetFloat("_Channel", (float)channel);
                preview.SetFloat("_Effect", effect ? 1 : 0);
                preview.SetFloat("_UvChannel", uv);
                preview.SetFloat("_HasMap", texture != null ? 1 : 0);
                preview.SetTexture("_Map", texture);
                preview.SetTextureScale("_Map", property == null ? Vector2.one : source.GetTextureScale(property));
                preview.SetTextureOffset("_Map", property == null ? Vector2.zero : source.GetTextureOffset(property));
                preview.SetVector("_Component", ComponentMask);
                preview.SetVector("_Scalar", new Vector4(scale, bias, 0, 0));
                preview.SetColor("_Tint", tint);
                preview.SetFloat("_Strength", strength);
                bool importedNormal = channel == MaterialChannel.Normal && texture != null &&
                    AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture)) is TextureImporter importer &&
                    importer.textureType == TextureImporterType.NormalMap;
                preview.SetFloat("_NormalEncoding", importedNormal ? 1 : 0);
                bool transparent = effect && channel == MaterialChannel.Opacity;
                preview.SetFloat("_Src", (int)(transparent ? BlendMode.SrcAlpha : BlendMode.One));
                preview.SetFloat("_Dst", (int)(transparent ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
                preview.SetFloat("_ZWrite", transparent ? 0 : 1);
                preview.renderQueue = (int)(transparent ? RenderQueue.Transparent : RenderQueue.Geometry);
            }
        }

        static float Value(Material material, float fallback, params string[] names)
        {
            foreach (var name in names) if (material.HasFloat(name)) return material.GetFloat(name);
            return fallback;
        }

        static string FindTexture(Material material, params string[] names)
        {
            foreach (var name in names)
                if (material.HasTexture(name) && material.GetTexture(name) is Texture2D) return name;
            return null;
        }

        internal static Input Resolve(Material source, MaterialChannel channel)
        {
            var data = new Input { scale = 1, strength = 1, tint = Color.white };
            if (source == null) return data;
            data.property = FindChannelTexture(source, channel);
            if (data.property == null && ResolvePacked(source, channel, ref data))
            {
                data.texture = source.GetTexture(data.property);
                return data;
            }
            switch (channel)
            {
                case MaterialChannel.BaseColor:
                    data.tint = BaseTint(source);
                    break;
                case MaterialChannel.Normal:
                    data.strength = data.property == "_MicroNormal"
                        ? Value(source, 1, "_MicroStrength")
                        : Value(source, 1, "_BumpScale", "_NormalScale", "_NormalStrength");
                    break;
                case MaterialChannel.Roughness:
                    if (data.property != null) break;
                    if (source.HasFloat("_Roughness"))
                    {
                        data.scale = 0;
                        data.bias = source.GetFloat("_Roughness");
                        break;
                    }
                    bool albedoAlpha = Value(source, 0, "_SmoothnessTextureChannel") > .5f ||
                        source.IsKeywordEnabled("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
                    data.property = albedoAlpha ? FindChannelTexture(source, MaterialChannel.BaseColor) : FindTexture(source, "_MaskMap", "_MetallicGlossMap", "_SpecGlossMap");
                    if (data.property == null)
                    {
                        data.property = FindSemanticTexture(source, new[] { "smoothness", "glossiness", "gloss", "光滑度" });
                        if (data.property != null)
                        {
                            data.scale = -1;
                            data.bias = 1;
                            break;
                        }
                    }
                    data.component = TextureComponent.Alpha;
                    if (data.property == "_MaskMap")
                    {
                        float min = Value(source, 0, "_SmoothnessRemapMin");
                        data.scale = min - Value(source, 1, "_SmoothnessRemapMax");
                        data.bias = 1 - min;
                    }
                    else if (data.property != null)
                    {
                        data.scale = -Value(source, 1, "_Smoothness", "_GlossMapScale", "_Glossiness");
                        data.bias = 1;
                    }
                    else
                    {
                        data.scale = 0;
                        data.bias = 1 - Value(source, .5f, "_Smoothness", "_Glossiness");
                    }
                    break;
                case MaterialChannel.Metallic:
                    if (data.property == null)
                    {
                        data.property = FindTexture(source, "_MaskMap");
                        if (data.property == null)
                        {
                            data.scale = 0;
                            data.bias = Value(source, 0, "_Metallic", "_Metalness");
                        }
                        else
                        {
                            data.bias = Value(source, 0, "_MetallicRemapMin");
                            data.scale = Value(source, 1, "_MetallicRemapMax") - data.bias;
                        }
                    }
                    break;
                case MaterialChannel.AO:
                    if (data.property == "_OcclusionMap") data.component = TextureComponent.Green;
                    if (data.property == null)
                    {
                        data.property = FindTexture(source, "_MaskMap");
                        data.component = TextureComponent.Green;
                        if (data.property != null)
                        {
                            data.bias = Value(source, 0, "_AORemapMin");
                            data.scale = Value(source, 1, "_AORemapMax") - data.bias;
                        }
                    }
                    data.strength = Value(source, 1, "_OcclusionStrength");
                    break;
                case MaterialChannel.Curvature:
                    if (data.property == null) { data.scale = 0; data.bias = .5f; }
                    break;
                case MaterialChannel.Height:
                    if (data.property == "_ParallaxMap") data.component = TextureComponent.Green;
                    data.strength = Mathf.Clamp(Value(source, .05f, "_Parallax", "_HeightStrength"), -.2f, .2f);
                    break;
                case MaterialChannel.Opacity:
                    if (data.property == null)
                    {
                        data.property = FindChannelTexture(source, MaterialChannel.BaseColor);
                        data.component = TextureComponent.Alpha;
                    }
                    data.scale = BaseTint(source).a;
                    break;
            }
            if (data.property != null) data.texture = source.GetTexture(data.property);
            return data;
        }
    }
}
