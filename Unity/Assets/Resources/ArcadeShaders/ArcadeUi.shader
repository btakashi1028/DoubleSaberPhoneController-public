// HUD vector shapes drawn from OnGUI with Graphics.DrawTexture: anti-aliased rings, arcs and discs.
// The quad's UV square is the shape's bounding box; arcs run clockwise from 12 o'clock.
Shader "Hidden/ArcadeUi"
{
    Properties
    {
        _MainTex ("Unused", 2D) = "white" {}
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Inner ("Inner radius (0-1)", Float) = 0.8
        _From ("Arc start (turns)", Float) = 0
        _To ("Arc end (turns)", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _Color;
            float _Inner, _From, _To;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float2 p = i.uv * 2.0 - 1.0;
                float r = length(p);
                float aa = max(fwidth(r), 1e-4);
                float outer = 1.0 - smoothstep(1.0 - aa * 2.0, 1.0, r);
                float inner = _Inner > 0.0 ? smoothstep(_Inner - aa, _Inner + aa, r) : 1.0;
                float turn = frac(atan2(p.x, p.y) / 6.2831853 + 1.0);
                float arc = step(_From, turn) * step(turn, _To);
                return float4(_Color.rgb, _Color.a * outer * inner * arc);
            }
            ENDCG
        }
    }
}
