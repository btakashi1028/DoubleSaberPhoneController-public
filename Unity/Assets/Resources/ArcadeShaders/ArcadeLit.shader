// Hull material: one global key light, specular, coloured rim and emission.
// Light and fog come from globals set by Fx.Atmosphere, not from scene lights.
Shader "Arcade/Lit"
{
    Properties
    {
        _FogScale ("Fog amount", Float) = 1
        _Color ("Color", Color) = (0.5,0.5,0.5,1)
        _Emission ("Emission", Color) = (0,0,0,1)
        _RimColor ("Rim Color", Color) = (0,0,0,1)
        _RimPower ("Rim Power", Float) = 3
        _Spec ("Specular", Float) = 0.4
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
            float4 _Emission;
            float4 _RimColor;
            float _RimPower;
            float _Spec;
            float4 _ArcLightDir;
            float4 _ArcLightColor;
            float4 _ArcAmbient;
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
                float3 l = normalize(_ArcLightDir.xyz);
                float diffuse = saturate(dot(n, l) * 0.8 + 0.2);
                float spec = pow(saturate(dot(n, normalize(l + v))), 48.0) * _Spec;
                float rim = pow(1.0 - saturate(dot(n, v)), _RimPower);
                float3 c = _Color.rgb * (_ArcAmbient.rgb + _ArcLightColor.rgb * diffuse)
                         + _ArcLightColor.rgb * spec + _RimColor.rgb * rim + _Emission.rgb;
                c = lerp(_ArcFogColor.rgb, c, exp(-_ArcFogDensity * _FogScale * dist));
                return float4(c, 1);
            }
            ENDCG
        }
    }
}
