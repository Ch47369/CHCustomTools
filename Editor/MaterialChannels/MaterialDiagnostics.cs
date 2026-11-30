using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ASEShaderConverter.Editor
{
    // Scene-camera-only overrides on the actual renderer retain its lighting and shader.
    internal static class MaterialDiagnostics
    {
        internal struct Parameter
        {
            public string name, label;
            public bool color, range, hdr;
            public Vector2 limits;
        }

        internal struct Value
        {
            public bool color;
            public float number;
            public Color tint;
            public bool Matches(Value other) => color == other.color && (color ? tint == other.tint : number == other.number);

            public static Value Read(Material material, Parameter parameter) => parameter.color
                ? new Value { color = true, tint = material.GetColor(parameter.name) }
                : new Value { number = material.GetFloat(parameter.name) };

            public void Set(MaterialPropertyBlock block, string name)
            {
                if (color) block.SetColor(name, tint);
                else block.SetFloat(name, number);
            }

            public void Set(Material material, string name)
            {
                if (color) material.SetColor(name, tint);
                else material.SetFloat(name, number);
            }
        }

        sealed class Draft
        {
            internal Shader shader;
            internal Dictionary<string, Value> values = new Dictionary<string, Value>();
        }

        sealed class SavedBlock
        {
            internal Renderer renderer;
            internal int slot;
            internal MaterialPropertyBlock block;
        }

        static readonly Dictionary<Material, Draft> Drafts = new Dictionary<Material, Draft>();
        static readonly List<SavedBlock> Saved = new List<SavedBlock>();
        static readonly MaterialPropertyBlock working = new MaterialPropertyBlock();
        internal static bool CompareOriginal { get; private set; }

        static readonly string[][] Keywords =
        {
            new[] { "basecolor", "basemap", "albedo", "bodycolor", "maptint", "maintexcolor", "tint", "颜色", "色调" },
            new[] { "normal", "bump", "microstrength", "法线" },
            new[] { "smooth", "rough", "gloss", "粗糙", "光滑" },
            new[] { "metal", "金属" },
            new[] { "occlusion", "aostrength", "aoremap", "遮蔽" },
            new[] { "curvature", "曲率" },
            new[] { "height", "parallax", "displacement", "高度", "视差" },
            new[] { "opacity", "alpha", "transparency", "透明" }
        };

        internal static Parameter[] Parameters(Material material, MaterialChannel channel, bool all)
        {
            if (material == null || material.shader == null) return Array.Empty<Parameter>();
            var shader = material.shader;
            var list = new List<Parameter>();
            for (int index = 0; index < shader.GetPropertyCount(); index++)
            {
                var type = shader.GetPropertyType(index);
                if (type != ShaderPropertyType.Range && type != ShaderPropertyType.Float && type != ShaderPropertyType.Color) continue;
                var flags = shader.GetPropertyFlags(index);
                if ((flags & (ShaderPropertyFlags.HideInInspector | ShaderPropertyFlags.PerRendererData)) != 0) continue;
                if (shader.GetPropertyAttributes(index).Any(a => a.StartsWith("Toggle", StringComparison.OrdinalIgnoreCase) ||
                    a.StartsWith("Enum", StringComparison.OrdinalIgnoreCase) || a.StartsWith("KeywordEnum", StringComparison.OrdinalIgnoreCase))) continue;
                string name = shader.GetPropertyName(index), label = shader.GetPropertyDescription(index);
                string search = (name + label).Replace("_", "").Replace(" ", "").ToLowerInvariant();
                bool related = Keywords[(int)channel].Any(k => search.Contains(k));
                if (channel == MaterialChannel.BaseColor && name == "_Color") related = true;
                if (channel == MaterialChannel.Opacity && type == ShaderPropertyType.Color &&
                    (name == "_Color" || name == "_BaseColor" || name == "_MainTexColor")) related = true;
                if (!all && !related) continue;
                list.Add(new Parameter { name = name, label = label, color = type == ShaderPropertyType.Color,
                    hdr = (flags & ShaderPropertyFlags.HDR) != 0, range = type == ShaderPropertyType.Range, limits = type == ShaderPropertyType.Range ? shader.GetPropertyRangeLimits(index) : Vector2.zero });
            }
            return list.ToArray();
        }

        internal static Value Get(Material material, Parameter parameter)
        {
            return Drafts.TryGetValue(material, out var draft) && draft.shader == material.shader &&
                draft.values.TryGetValue(parameter.name, out var value) ? value : Value.Read(material, parameter);
        }

        internal static void Change(Material material, Parameter parameter, Value value)
        {
            if (material == null || (!value.color && !float.IsFinite(value.number))) return;
            if (!Drafts.TryGetValue(material, out var draft) || draft.shader != material.shader)
                Drafts[material] = draft = new Draft { shader = material.shader };
            if (value.Matches(Value.Read(material, parameter))) draft.values.Remove(parameter.name);
            else draft.values[parameter.name] = value;
            CompareOriginal = false;
            SceneView.RepaintAll();
        }

        internal static int Count(Material material) => material != null && Drafts.TryGetValue(material, out var draft) &&
            draft.shader == material.shader ? draft.values.Count : 0;

        internal static void Compare(bool original)
        {
            CompareOriginal = original;
            SceneView.RepaintAll();
        }

        internal static void Reset(Material material)
        {
            Drafts.Remove(material);
            Compare(false);
        }

        internal static void Clear()
        {
            Restore();
            Drafts.Clear();
            CompareOriginal = false;
        }

        internal static bool CanApply(Material material) => Count(material) > 0 && EditorUtility.IsPersistent(material) &&
            AssetDatabase.IsOpenForEdit(material);

        internal static void Apply(Material material)
        {
            if (!CanApply(material)) return;
            Undo.RecordObject(material, "Apply material diagnostic adjustments");
            foreach (var entry in Drafts[material].values)
                if (material.HasProperty(entry.Key)) entry.Value.Set(material, entry.Key);
            EditorUtility.SetDirty(material);
            Reset(material);
        }

        internal static void Begin(Camera camera)
        {
            Restore();
            if (CompareOriginal || Drafts.Count == 0) return;
            foreach (var renderer in MaterialChannelPreview.SelectedRenderers())
            {
                if (!renderer.enabled || renderer.forceRenderingOff || SceneVisibilityManager.instance.IsHidden(renderer.gameObject) ||
                    (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0) continue;
                var materials = renderer.sharedMaterials;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    var material = materials[slot];
                    if (material == null || !Drafts.TryGetValue(material, out var draft) || draft.shader != material.shader ||
                        draft.values.Count == 0) continue;
                    var saved = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(saved, slot);
                    Saved.Add(new SavedBlock { renderer = renderer, slot = slot, block = saved });
                    working.Clear();
                    if (saved.isEmpty) renderer.GetPropertyBlock(working);
                    else renderer.GetPropertyBlock(working, slot);
                    foreach (var entry in draft.values)
                        if (material.HasProperty(entry.Key)) entry.Value.Set(working, entry.Key);
                    renderer.SetPropertyBlock(working, slot);
                }
            }
        }

        internal static void Restore()
        {
            foreach (var saved in Saved)
                if (saved.renderer != null)
                    saved.renderer.SetPropertyBlock(saved.block.isEmpty ? null : saved.block, saved.slot);
            Saved.Clear();
        }
    }
}
