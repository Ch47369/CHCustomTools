Shader "Hidden/CH/DrawCallHeatmap"
{
    Properties
    {
        _CHHeatColor ("DrawCall Color", Vector) = (0,1,0,1)
        _CHHeatBlend ("Destination Blend", Float) = 0
        _CHHeatDepthWrite ("Depth Write", Float) = 1
        _CHHeatCull ("Cull", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Cull [_CHHeatCull]
            ZWrite [_CHHeatDepthWrite]
            ZTest LEqual
            Blend One [_CHHeatBlend]
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            float4 _CHHeatColor;
            float4 Vert(float4 position : POSITION) : SV_POSITION { return UnityObjectToClipPos(position); }
            float4 Frag() : SV_Target { return float4(_CHHeatColor.rgb, 1.0); }
            ENDCG
        }
    }
    Fallback Off
}
