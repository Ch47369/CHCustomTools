Shader "Hidden/CH/MaterialChannels"
{
    Properties
    {
        _Map ("Channel", 2D) = "white" {}
        _Channel ("Channel Index", Float) = 0
        _Effect ("Show Effect", Float) = 0
        _Component ("Component", Vector) = (1,0,0,0)
        _Scalar ("Scale and Bias", Vector) = (1,0,0,0)
        _Tint ("Color", Color) = (1,1,1,1)
        _HasMap ("Has Texture", Float) = 0
        _NormalEncoding ("Unity Normal Encoding", Float) = 0
        _CompositeNormal ("Combined Normal Preview", Float) = 0
        _HeightPreviewMap ("Height Map", 2D) = "white" {}
        _HasHeightMap ("Has Height Map", Float) = 0
        _HeightComponent ("Height Component", Vector) = (1,0,0,0)
        _HeightSettings ("Height Scale, Bias, Strength and UV Set", Vector) = (1,0,0.05,0)
        _Strength ("Strength", Float) = 1
        _UvChannel ("UV Set", Float) = 0
        _Src ("Source Blend", Float) = 1
        _Dst ("Destination Blend", Float) = 0
        _ZWrite ("Depth Write", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Name "CHANNEL"
            Cull Off
            ZWrite [_ZWrite]
            Blend [_Src] [_Dst]
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            sampler2D _Map, _HeightPreviewMap;
            float4 _Map_ST, _Component, _Scalar, _Tint;
            float _Channel, _Effect, _HasMap, _NormalEncoding, _Strength, _UvChannel;
            float _CompositeNormal, _HasHeightMap;
            float4 _HeightPreviewMap_ST, _HeightComponent, _HeightSettings;

            struct Vertex
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float4 tangent : TEXCOORD2;
                float2 uv : TEXCOORD3;
                float2 heightUV : TEXCOORD4;
            };

            Varyings Vert(Vertex v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.position);
                o.world = mul(unity_ObjectToWorld, v.position).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.tangent = float4(mul((float3x3)unity_ObjectToWorld, v.tangent.xyz), v.tangent.w * unity_WorldTransformParams.w);
                o.uv = TRANSFORM_TEX(lerp(v.uv, v.uv1, _UvChannel), _Map);
                o.heightUV = TRANSFORM_TEX(lerp(v.uv, v.uv1, _HeightSettings.w), _HeightPreviewMap);
                return o;
            }

            float3 NormalMap(float4 sample)
            {
                if (_HasMap < 0.5) return float3(0,0,1);
                float3 n = _NormalEncoding > 0.5 ? UnpackNormal(sample) : sample.xyz * 2.0 - 1.0;
                return normalize(float3(n.xy * _Strength, max(n.z, 0.001)));
            }

            float3 MapNormal(Varyings i, float3 normal, float3 map)
            {
                // Valid mesh tangents keep mirrored UV islands and imported tangent bases intact.
                float3 tangent = i.tangent.xyz - normal * dot(normal, i.tangent.xyz);
                if (_UvChannel < .5 && dot(tangent, tangent) > 1e-5 && abs(i.tangent.w) > 0.5)
                {
                    tangent = normalize(tangent);
                    return normalize(tangent * map.x + cross(normal, tangent) * i.tangent.w * map.y + normal * map.z);
                }

                float3 dx = ddx(i.world), dy = ddy(i.world);
                float2 ux = ddx(i.uv), uy = ddy(i.uv);
                float3 t = cross(dy, normal) * ux.x + cross(normal, dx) * uy.x;
                float3 b = cross(dy, normal) * ux.y + cross(normal, dx) * uy.y;
                float scale = rsqrt(max(max(dot(t,t), dot(b,b)), 1e-8));
                return normalize((t * map.x + b * map.y) * scale + normal * map.z);
            }

            float3 HeightNormal(float3 worldPosition, float3 meshNormal, float3 normal, float height, float strength)
            {
                float3 dx = ddx(worldPosition), dy = ddy(worldPosition);
                float3 r1 = cross(dy, meshNormal), r2 = cross(meshNormal, dx);
                float determinant = dot(dx, r1);
                float3 gradient = (r1 * ddx(height) + r2 * ddy(height)) * (determinant < 0.0 ? -1.0 : 1.0);
                return normalize(max(abs(determinant), 1e-8) * normal - gradient * strength);
            }

            float3 StudioLight(float3 n, float3 v, float3 l, float3 color, float3 baseColor, float roughness, float metallic)
            {
                float3 h = normalize(v + l);
                float nl = saturate(dot(n,l));
                float nv = max(saturate(dot(n,v)), .001);
                float nh = saturate(dot(n,h));
                float vh = saturate(dot(v,h));
                float a2 = pow(max(roughness,.12), 4.0);
                float denominator = nh * nh * (a2 - 1.0) + 1.0;
                float d = a2 / max(3.14159 * denominator * denominator, .00001);
                float k = pow(roughness + 1.0, 2.0) / 8.0;
                float g = nl / (nl * (1.0 - k) + k) * nv / (nv * (1.0 - k) + k);
                float3 f0 = lerp(.04.xxx, baseColor, metallic);
                float3 f = f0 + (1.0 - f0) * pow(1.0 - vh, 5.0);
                return color * nl * (baseColor * (1.0 - metallic) * (1.0 - f) + min(d * g * f / max(4.0 * nl * nv, .0001), 5.0));
            }

            float4 Frag(Varyings i, float face : VFACE) : SV_Target
            {
                float4 texel = _HasMap > .5 ? tex2D(_Map, i.uv) : 1.0;
                float v = saturate(dot(texel, _Component) * _Scalar.x + _Scalar.y);
                float3 baseColor = texel.rgb * _Tint.rgb;
                // A raw normal view uses the decoded tangent-space vector without strength.
                float3 rawNormal = _HasMap < .5 ? float3(0,0,1) :
                    (_NormalEncoding > .5 ? UnpackNormal(texel) : texel.xyz * 2.0 - 1.0);
                if (_Effect < .5)
                {
                    if (_Channel < .5) return float4(baseColor, 1);
                    if (_Channel < 1.5)
                    {
                        float3 displayNormal = rawNormal;
                        if (_CompositeNormal > .5)
                        {
                            float3 meshNormal = normalize(i.normal) * (face < 0.0 ? -1.0 : 1.0);
                            float3 combined = MapNormal(i, meshNormal, NormalMap(texel));
                            if (_HasHeightMap > .5)
                            {
                                float height = saturate(dot(tex2D(_HeightPreviewMap, i.heightUV), _HeightComponent) *
                                    _HeightSettings.x + _HeightSettings.y);
                                combined = HeightNormal(i.world, meshNormal, combined, height, _HeightSettings.z);
                            }
                            displayNormal = mul((float3x3)UNITY_MATRIX_V, combined);
                        }
                        float3 rgb = saturate(displayNormal * .5 + .5);
                        #ifndef UNITY_COLORSPACE_GAMMA
                        rgb = GammaToLinearSpace(rgb);
                        #endif
                        return float4(rgb, 1);
                    }
                    #ifndef UNITY_COLORSPACE_GAMMA
                    v = GammaToLinearSpace(v);
                    #endif
                    return float4(v.xxx, 1);
                }

                float3 n = normalize(i.normal) * (face < 0.0 ? -1.0 : 1.0);
                if (_Channel > .5 && _Channel < 1.5) n = MapNormal(i, n, NormalMap(texel));
                if (_Channel > 5.5 && _Channel < 6.5) n = HeightNormal(i.world, n, n, v, _Strength);
                if (_Channel > .5) baseColor = float3(.62, .62, .62);
                if (_Channel > 4.5 && _Channel < 5.5)
                    baseColor = lerp(baseColor * .5, baseColor * 1.25, v);
                float roughness = _Channel > 1.5 && _Channel < 2.5 ? v : .38;
                float metallic = _Channel > 2.5 && _Channel < 3.5 ? v : 0.0;
                float ao = _Channel > 3.5 && _Channel < 4.5 ? lerp(1.0, v, _Strength) : 1.0;
                float3 view = unity_OrthoParams.w > .5 ? normalize(UNITY_MATRIX_V[2].xyz) : normalize(_WorldSpaceCameraPos - i.world);
                float3 key = normalize(mul(float3(-.48,.64,.62), (float3x3)UNITY_MATRIX_V));
                float3 rim = normalize(mul(float3(.8,.3,-.52), (float3x3)UNITY_MATRIX_V));
                float3 lit = baseColor * (.22 * ao) * lerp(1.0,.55,metallic);
                lit += StudioLight(n, view, key, float3(.9,.87,.82), baseColor, roughness, metallic);
                lit += StudioLight(n, view, rim, float3(.34,.42,.60), baseColor, roughness, metallic);
                return float4(lit, _Channel > 6.5 ? v : 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
