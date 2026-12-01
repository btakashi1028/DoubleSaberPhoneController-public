// Self-lit surface. Colors above 1 are picked up by the bloom pass.
Shader "Arcade/Unlit"
{
    Properties
    {
        _FogScale ("Fog amount", Float) = 1
        _Color ("Color", Color) = (1,1,1,1)
        _RimColor ("Rim Color", Color) = (1,1,1,1)
        _Rim ("Rim Strength", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _Color;
            float4 _RimColor;
            float _Rim;
            float4 _ArcFogColor;
            float _ArcFogDensity;
            float _FogScale;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 view : TEXCOORD1;
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.view = _WorldSpaceCameraPos - worldPos;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float3 n = normalize(i.normal);
                float dist = length(i.view);
                float3 v = i.view / max(dist, 1e-4);
                float rim = pow(1.0 - saturate(abs(dot(n, v))), 3.0) * _Rim;
                float3 c = _Color.rgb + _RimColor.rgb * rim;
                c = lerp(_ArcFogColor.rgb, c, exp(-_ArcFogDensity * _FogScale * dist));
                return float4(c, 1);
            }
            ENDCG
        }
    }
}
