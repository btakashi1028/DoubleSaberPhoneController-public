// Neon grid. Lines follow world space (picked by the dominant normal axis) or,
// with _UseUV = 1, the mesh UVs. Blend mode is set from script: opaque or additive.
Shader "Arcade/Grid"
{
    Properties
    {
        _Color ("Base Color", Color) = (0.02,0.03,0.06,1)
        _LineColor ("Line Color", Color) = (0,1,1,1)
        _Scale ("Cells per unit", Float) = 1
        _Width ("Line width (cells)", Float) = 0.03
        _UseUV ("Use UV", Float) = 0
        _Scroll ("Scroll (cells)", Vector) = (0,0,0,0)
        _Glow ("Line brightness", Float) = 1
        _SrcBlend ("Src Blend", Float) = 1
        _DstBlend ("Dst Blend", Float) = 0
        _ZWrite ("ZWrite", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Blend [_SrcBlend] [_DstBlend]
        ZWrite [_ZWrite]
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _Color;
            float4 _LineColor;
            float _Scale;
            float _Width;
            float _UseUV;
            float4 _Scroll;
            float _Glow;
            float _DstBlend;
            float4 _ArcFogColor;
            float _ArcFogDensity;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.texcoord.xy;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float3 an = abs(normalize(i.normal));
                float2 planar = i.worldPos.xy;
                if (an.y >= an.x && an.y >= an.z) planar = i.worldPos.xz;
                else if (an.x >= an.z) planar = i.worldPos.zy;
                float2 cell = lerp(planar, i.uv, _UseUV) * _Scale + _Scroll.xy;
                float2 toLine = 0.5 - abs(frac(cell) - 0.5);
                float2 aa = fwidth(cell);
                float2 lines = 1.0 - smoothstep(_Width, _Width + aa * 1.5, toLine);
                float m = max(lines.x, lines.y) * saturate(1.3 - max(aa.x, aa.y) * 2.5);
                float fog = exp(-_ArcFogDensity * distance(_WorldSpaceCameraPos, i.worldPos));
                float3 c = _Color.rgb + _LineColor.rgb * m * _Glow;
                // In additive mode (_DstBlend = One) fade to black instead of to the fog colour.
                float3 fogTarget = _ArcFogColor.rgb * (1.0 - saturate(_DstBlend));
                c = lerp(fogTarget, c, fog);
                return float4(c, 1);
            }
            ENDCG
        }
    }
}
