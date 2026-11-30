using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace CH.CustomTools.Paths.Editor
{
    internal static class PathFenceMaterial
    {
        internal static string Pipeline()
        {
            var asset = GraphicsSettings.currentRenderPipeline;
            if (asset == null) return "Built-in";
            var type = asset.GetType().Name;
            if (type.Contains("UniversalRenderPipeline"))
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(asset.GetType().Assembly);
                var version = package?.version?.Split('.')[0];
                return int.TryParse(version, out int major) && major >= 17 ? "URP17" : "URP";
            }
            if (type.Contains("HDRenderPipeline")) return "HDRP";
            throw new InvalidOperationException("Choose a material for this render pipeline. / 请指定当前渲染管线的材质。");
        }

        internal static Material Create(PathFenceStyle style = PathFenceStyle.CyanGrid)
        {
            string pipeline = Pipeline();
            var shader = ResolveShader(pipeline);
            var material = new Material(shader) { name = "CH Electronic Fence · Custom2TexV2" };
            string texture;
            Color tint;
            float speed;
            switch (style)
            {
                case PathFenceStyle.AmberWarning:
                    texture = "FenceWarning"; tint = new Color(2.0f, .67f, .06f, .9f); speed = -.42f;
                    break;
                case PathFenceStyle.VioletEnergy:
                    texture = "FenceEnergy"; tint = new Color(.78f, .22f, 2.0f, .9f); speed = .65f;
                    break;
                default:
                    texture = "FenceGridBright"; tint = new Color(.06f, 1.4f, 2.1f, .9f); speed = -.55f;
                    break;
            }
            material.name = "CH Electronic Fence · " + style;
            material.SetColor("_MainTexColor", tint);
            const string assetFolder = "Packages/com.aseshader.handwritten-converter/Runtime/PathTools/";
            var pattern = AssetDatabase.LoadAssetAtPath<Texture2D>(assetFolder + texture + ".png");
            var scan = AssetDatabase.LoadAssetAtPath<Texture2D>(assetFolder + "FenceSweep.png");
            if (pattern != null)
            {
                material.SetTexture("_MainTex", pattern);
                material.SetTextureScale("_MainTex", Vector2.one);
                material.SetTextureOffset("_MainTex", Vector2.zero);
                material.SetVector("_MainTexPanner", Vector4.zero);
            }
            if (scan != null)
            {
                material.SetTexture("_AddTex", scan);
                material.SetTextureScale("_AddTex", Vector2.one);
                material.SetTextureOffset("_AddTex", Vector2.zero);
                material.SetColor("_AddTexColor", new Color(tint.r * .65f, tint.g * .65f, tint.b * .65f, .7f));
                material.SetFloat("_AddTexIntensity", .8f);
                material.SetVector("_AddTexPanner", new Vector4(0, speed, 0, 0));
                material.SetFloat("_TexBlendMode", 2);
            }
            Set(material, "_RA", 1);
            ApplyPipelineMaterialState(material, pipeline);
            return material;
        }

        static void ApplyPipelineMaterialState(Material material, string pipeline)
        {
            Set(material, "_Src", (int)BlendMode.SrcAlpha);
            Set(material, "_Dst", (int)BlendMode.OneMinusSrcAlpha);
            Set(material, "_ZWriteMode", 0);
            Set(material, "_CullMode", 0);
            if (pipeline == "HDRP")
            {
                // HDRP's default Unlit template owns the actual blend, depth and culling state.
                Set(material, "_SurfaceType", 1);
                Set(material, "_BlendMode", 0);
                Set(material, "_SrcBlend", (int)BlendMode.One);
                Set(material, "_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                Set(material, "_AlphaSrcBlend", (int)BlendMode.One);
                Set(material, "_AlphaDstBlend", (int)BlendMode.OneMinusSrcAlpha);
                Set(material, "_ZWrite", 0);
                Set(material, "_TransparentZWrite", 0);
                Set(material, "_CullModeForward", 0);
                Set(material, "_DoubleSidedEnable", 1);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.EnableKeyword("_DOUBLESIDED_ON");
            }
        }

        static Shader ResolveShader(string pipeline)
        {
            string shaderName = "CH/Paths/Custom2TexV2/" + pipeline;
            const string folder = "Assets/CHCustomTools/PathShaders";
            string output = folder + "/Custom2TexV2-" + pipeline + ".shader";
            // Prefer the file the tool installed. Another asset can have the same ShaderLab name.
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(output);
            if (shader == null && !File.Exists(output))
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(PathFenceMaterial).Assembly);
                string source = Path.Combine(package.resolvedPath, "Samples~", "ElectronicFenceShaders", pipeline, "Custom2TexV2.shader");
                Directory.CreateDirectory(folder);
                File.Copy(source, output);
            }
            if (!UsableShader(shader, shaderName))
            {
                AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                shader = AssetDatabase.LoadAssetAtPath<Shader>(output);
            }
            if (!UsableShader(shader, shaderName))
                throw new InvalidOperationException("Custom2TexV2 is unavailable for " + pipeline +
                    ". Inspect " + output + " in the Unity Console. / 当前管线无法使用围栏着色器，请检查控制台中的对应文件。");
            return shader;
        }

        static bool UsableShader(Shader shader, string expectedName)
        {
            return shader != null && shader.name == expectedName && shader.isSupported &&
                shader.passCount > 0 && !ShaderUtil.ShaderHasError(shader);
        }

        internal static bool IsGeneratedMaterial(Material material)
        {
            if (material == null || !AssetDatabase.IsSubAsset(material) ||
                !material.name.StartsWith("CH Electronic Fence", StringComparison.Ordinal)) return false;
            var owner = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GetAssetPath(material));
            return owner is Mesh && owner.name.StartsWith("CHPath_ElectronicFence", StringComparison.Ordinal);
        }

        internal static int RepairGeneratedMaterials(BezierPath path)
        {
            var scene = path.gameObject.scene;
            var materials = new System.Collections.Generic.HashSet<Material>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var output in root.GetComponentsInChildren<PathGeneratedOutput>(true))
                {
                    if (output.owner != path || PathAuthoring.OutputKind(output) != "Fence") continue;
                    foreach (var renderer in output.GetComponentsInChildren<MeshRenderer>(true))
                        foreach (var material in renderer.sharedMaterials)
                            if (IsGeneratedMaterial(material)) materials.Add(material);
                }
            if (materials.Count == 0) return 0;
            var pipeline = Pipeline();
            var shader = ResolveShader(pipeline);
            int repaired = 0;
            foreach (var material in materials)
            {
                if (material.shader == shader) continue;
                Undo.RecordObject(material, "Repair generated fence material");
                material.shader = shader;
                ApplyPipelineMaterialState(material, pipeline);
                EditorUtility.SetDirty(material);
                repaired++;
            }
            if (repaired > 0) AssetDatabase.SaveAssets();
            return repaired;
        }

        static void Set(Material material, string property, float value)
        {
            if (material.HasProperty(property)) material.SetFloat(property, value);
        }
    }
}
