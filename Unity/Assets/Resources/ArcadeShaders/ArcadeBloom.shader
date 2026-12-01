// Image effect used by ArcadeBloom.cs: prefilter, downsample, additive upsample, composite.
Shader "Hidden/ArcadeBloom"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    sampler2D _BloomTex;
    float _Threshold;
    float _Intensity;
    float _Vignette;

    struct v2f
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    v2f vert (appdata_img v)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = v.texcoord;
        return o;
    }

    float3 box (float2 uv, float spread)
    {
        float4 o = _MainTex_TexelSize.xyxy * float4(-spread, -spread, spread, spread);
        float3 s = tex2D(_MainTex, uv + o.xy).rgb + tex2D(_MainTex, uv + o.zy).rgb
                 + tex2D(_MainTex, uv + o.xw).rgb + tex2D(_MainTex, uv + o.zw).rgb;
        return s * 0.25;
    }

    float4 fragPrefilter (v2f i) : SV_Target
    {
        float3 c = min(box(i.uv, 1.0), 8.0);
        float brightness = max(c.r, max(c.g, c.b));
        float keep = max(brightness - _Threshold, 0.0) / max(brightness, 1e-4);
        return float4(c * keep, 1);
    }

    float4 fragDown (v2f i) : SV_Target
    {
        return float4(box(i.uv, 1.0), 1);
    }

    float4 fragUp (v2f i) : SV_Target
    {
        return float4(box(i.uv, 0.5), 1);
    }

    float4 fragComposite (v2f i) : SV_Target
    {
        float4 src = tex2D(_MainTex, i.uv);
        float3 c = src.rgb + tex2D(_BloomTex, i.uv).rgb * _Intensity;
        float2 q = i.uv - 0.5;
        c *= 1.0 - dot(q, q) * _Vignette;
        return float4(c, src.a);
    }
    ENDCG

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragPrefilter
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragDown
            ENDCG
        }
        Pass
        {
            Blend One One
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragUp
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragComposite
            ENDCG
        }
    }
}
