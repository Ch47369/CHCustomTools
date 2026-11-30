// URP 17 forward-pass adaptation of the bundled Custom2TexV2 ASE graph.
Shader "CH/Paths/Custom2TexV2/URP17"
{
	Properties
	{
		[Enum(UnityEngine.Rendering.BlendMode)] _Src( "Src", Float ) = 5
		[Enum(UnityEngine.Rendering.BlendMode)] _Dst( "Dst", Float ) = 10
		[Enum(Off,0,On,1)] _ZWriteMode( "ZWriteMode", Float ) = 0
		[Enum(UnityEngine.Rendering.CullMode)] _CullMode( "CullMode", Float ) = 2
		[Header(MainTexSetting)] _MainTex( "MainTex", 2D ) = "white" {}
		[HDR] _MainTexColor( "MainTexColor", Color ) = ( 1, 1, 1, 1 )
		_MainTexIntensity( "MainTexIntensity", Float ) = 1
		_MainTexPanner( "MainTexPanner", Vector ) = ( 0, 0, 0, 0 )
		[Enum(R,0,A,1)] _RA( "R/A", Float ) = 1
		[Enum(OFF,0,Multiply,1,Add,2)] _TexBlendMode( "TexBlendMode", Float ) = 0
		_AddTex( "AddTex", 2D ) = "white" {}
		[HDR] _AddTexColor( "AddTexColor", Color ) = ( 1, 1, 1, 1 )
		_AddTexIntensity( "AddTexIntensity", Float ) = 1
		_AddTexPanner( "AddTexPanner", Vector ) = ( 0, 0, 0, 0 )
		[Enum(OFF,0,ON,1)] _DisturbanceONOFF( "DisturbanceON/OFF", Float ) = 0
		_DisturbanceTex( "DisturbanceTex", 2D ) = "white" {}
		_DisturbanceTexIntensity( "DisturbanceTexIntensity", Float ) = 0.1
		_DisturbancePanner( "DisturbancePanner", Vector ) = ( 0.1, 0.1, 0, 0 )
		[Header(DissolveSetting)] _DissolveMap( "DissolveMap", 2D ) = "white" {}
		[HDR] _EdgeColor( "EdgeColor", Color ) = ( 1, 1, 1, 1 )
		_EdgeWidth( "EdgeWidth", Range( 0, 1 ) ) = 0.1
		_Dissolve_Int( "Dissolve_Int", Range( 0, 1 ) ) = 0.4
		[Header(MaskTexSetting)] _MaskTex( "MaskTex", 2D ) = "white" {}
		_Mask_pow( "Mask_pow", Float ) = 1
		[Enum(Off,0,On,1)] _VertexColor( "VertexColor", Float ) = 1
		[Enum(Off,0,On,1)] _CustomDate1( "CustomDate", Float ) = 0
		[Enum(On,0,Off,1)] _DistanceOnOff( "DistanceOn/Off", Float ) = 1
		_DistanceMin( "DistanceMin", Float ) = 1
		_DistanceMax( "DistanceMax", Float ) = 2
		_DistanceA( "DistanceA", Vector ) = ( 0, 1, 0, 0 )
		[Enum(Off,0,Alpha,1,AlphaRGB,2)] _SoftParticleOnARGBA( "SoftParticleOn/A/RGBA", Float ) = 0
		_SoftParticleDistance( "SoftParticleDistance", Float ) = 0.2


		//_TessPhongStrength( "Tess Phong Strength", Range( 0, 1 ) ) = 0.5
		//_TessValue( "Tess Max Tessellation", Range( 1, 32 ) ) = 16
		//_TessMin( "Tess Min Distance", Float ) = 10
		//_TessMax( "Tess Max Distance", Float ) = 25
		//_TessEdgeLength ( "Tess Edge length", Range( 2, 50 ) ) = 16
		//_TessMaxDisp( "Tess Max Displacement", Float ) = 25

		[HideInInspector] _QueueOffset("_QueueOffset", Float) = 0
        [HideInInspector] _QueueControl("_QueueControl", Float) = -1

        [HideInInspector][NoScaleOffset] unity_Lightmaps("unity_Lightmaps", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset] unity_LightmapsInd("unity_LightmapsInd", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset] unity_ShadowMasks("unity_ShadowMasks", 2DArray) = "" {}

		[HideInInspector][ToggleUI] _ReceiveShadows("Receive Shadows", Float) = 1.0

		//[HideInInspector] _AlphaClip("__clip", Float) = 0.0
	}

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Name "Unlit"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_CullMode]
            ZWrite [_ZWriteMode]
            Blend [_Src] [_Dst], One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_AddTex);
            SAMPLER(sampler_AddTex);
            TEXTURE2D(_DisturbanceTex);
            SAMPLER(sampler_DisturbanceTex);
            TEXTURE2D(_DissolveMap);
            SAMPLER(sampler_DissolveMap);
            TEXTURE2D(_MaskTex);
            SAMPLER(sampler_MaskTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST, _AddTex_ST, _DisturbanceTex_ST, _DissolveMap_ST, _MaskTex_ST;
                float4 _MainTexPanner, _AddTexPanner, _DisturbancePanner, _DistanceA;
                half4 _MainTexColor, _AddTexColor, _EdgeColor;
                half _MainTexIntensity, _AddTexIntensity, _RA, _TexBlendMode;
                half _DisturbanceONOFF, _DisturbanceTexIntensity, _Dissolve_Int, _EdgeWidth;
                half _Mask_pow, _VertexColor, _CustomDate1, _DistanceOnOff;
                float _DistanceMin, _DistanceMax, _SoftParticleOnARGBA, _SoftParticleDistance;
                float _Src, _Dst, _CullMode, _ZWriteMode;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;
                float4 customData : TEXCOORD1;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float3 customData : TEXCOORD2;
                half fog : TEXCOORD3;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.position.xyz);
                output.position = TransformWorldToHClip(output.positionWS);
                output.uv = input.uv;
                output.customData = input.customData.xyz;
                output.color = input.color;
                output.fog = ComputeFogFactor(output.position.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 offsetUv = TRANSFORM_TEX(input.uv, _DisturbanceTex) + _Time.y * _DisturbancePanner.xy;
                half distortion = SAMPLE_TEXTURE2D(_DisturbanceTex, sampler_DisturbanceTex, offsetUv).r;
                float2 mainUv = TRANSFORM_TEX(input.uv, _MainTex) + _Time.y * _MainTexPanner.xy +
                    distortion * _DisturbanceTexIntensity * _DisturbanceONOFF + input.customData.xy * _CustomDate1;
                float2 addUv = TRANSFORM_TEX(input.uv, _AddTex) + _Time.y * _AddTexPanner.xy;
                half4 mainColor = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, mainUv) * _MainTexColor * _MainTexIntensity;
                half4 addColor = SAMPLE_TEXTURE2D(_AddTex, sampler_AddTex, addUv) * _AddTexColor * _AddTexIntensity;
                half4 color = lerp(mainColor, lerp(mainColor * addColor, mainColor + addColor, step(1.9, _TexBlendMode)), step(.9, _TexBlendMode));

                half dissolveMap = SAMPLE_TEXTURE2D(_DissolveMap, sampler_DissolveMap, TRANSFORM_TEX(input.uv, _DissolveMap)).r;
                half cutoff = lerp(_Dissolve_Int, input.customData.z, _CustomDate1);
                half dissolve = smoothstep(0.0, max(_EdgeWidth, .0001), dissolveMap + 1.0 - 2.0 * cutoff);
                half mask = SAMPLE_TEXTURE2D(_MaskTex, sampler_MaskTex, TRANSFORM_TEX(input.uv, _MaskTex)).r;
                half4 vertexColor = lerp(1.0, input.color, _VertexColor);
                half alpha = lerp(color.r, color.a, _RA) * vertexColor.a * dissolve * pow(saturate(mask), max(_Mask_pow, .001));
                float range = max(_DistanceMax - _DistanceMin, .0001);
                half distanceFade = lerp(_DistanceA.y, _DistanceA.x, saturate((distance(input.positionWS, GetCameraPositionWS()) - _DistanceMin) / range));
                alpha *= lerp(distanceFade, 1.0, _DistanceOnOff);
                color.rgb = lerp(dissolve * _EdgeColor.rgb, color.rgb, dissolve) * vertexColor.rgb;
                if (_SoftParticleOnARGBA > .0)
                {
                    float sceneDepth = SampleSceneDepth(input.position.xy / _ScaledScreenParams.xy);
                    float eyeDepth = LinearEyeDepth(sceneDepth, _ZBufferParams);
                    float particleDepth = -TransformWorldToView(input.positionWS).z;
                    half fade = saturate((eyeDepth - particleDepth) / max(_SoftParticleDistance, .0001));
                    alpha *= lerp(1.0, fade, saturate(_SoftParticleOnARGBA));
                    color.rgb *= lerp(1.0, fade, saturate(_SoftParticleOnARGBA - 1.0));
                }
                return half4(MixFog(color.rgb, input.fog), alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
