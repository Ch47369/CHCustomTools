using System;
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
            new[] { "_BaseMap", "_BaseColorMap", "_BaseColorTexture", "_AlbedoMap", "_MainTex" },
            new[] { "_BumpMap", "_NormalMap", "_NormalTexture", "_NormalTex", "_MicroNormal" },
            new[] { "_RoughnessMap", "_RoughnessTex", "_RoughnessTexture" },
            new[] { "_MetallicMap", "_MetallicGlossMap", "_MetallicTex" },
            new[] { "_OcclusionMap", "_AOMap", "_AmbientOcclusionMap", "_OcclusionTex" },
            new[] { "_CurvatureMap", "_CurvatureTex", "_CurvatureTexture" },
            new[] { "_HeightMap", "_ParallaxMap", "_DisplacementMap", "_HeightTex" },
            new[] { "_OpacityMap", "_AlphaMap", "_TransparencyMap", "_OpacityTex" }
        };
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
            data.property = FindTexture(source, Properties[(int)channel]);
            switch (channel)
            {
                case MaterialChannel.BaseColor:
                    foreach (var name in new[] { "_BaseColor", "_Color", "_MainTexColor" })
                        if (source.HasColor(name)) { data.tint = source.GetColor(name); break; }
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
                    data.property = albedoAlpha ? FindTexture(source, Properties[0]) : FindTexture(source, "_MaskMap", "_MetallicGlossMap", "_SpecGlossMap");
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
                        data.property = FindTexture(source, Properties[0]);
                        data.component = TextureComponent.Alpha;
                    }
                    foreach (var name in new[] { "_BaseColor", "_Color", "_MainTexColor" })
                        if (source.HasColor(name)) { data.scale = source.GetColor(name).a; break; }
                    break;
            }
            if (data.property != null) data.texture = source.GetTexture(data.property);
            return data;
        }
    }
}
