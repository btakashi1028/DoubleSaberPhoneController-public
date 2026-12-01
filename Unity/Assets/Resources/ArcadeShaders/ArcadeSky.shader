// Procedural deep-space skybox: two star layers, a nebula and a faint galactic band.
Shader "Arcade/Sky"
{
    Properties
    {
        _TintA ("Nebula A", Color) = (0.1,0.3,0.6,1)
        _TintB ("Nebula B", Color) = (0.5,0.1,0.4,1)
        _Stars ("Star brightness", Float) = 1
        _Nebula ("Nebula amount", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _TintA;
            float4 _TintB;
            float _Stars;
            float _Nebula;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            float hash31 (float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float3 hash33 (float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float noise (float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = lerp(hash31(i), hash31(i + float3(1,0,0)), f.x);
                float b = lerp(hash31(i + float3(0,1,0)), hash31(i + float3(1,1,0)), f.x);
                float c = lerp(hash31(i + float3(0,0,1)), hash31(i + float3(1,0,1)), f.x);
                float d = lerp(hash31(i + float3(0,1,1)), hash31(i + float3(1,1,1)), f.x);
                return lerp(lerp(a, b, f.y), lerp(c, d, f.y), f.z);
            }

            float fbm (float3 p)
            {
                float sum = 0.0;
                float amp = 0.5;
                for (int k = 0; k < 4; k++)
                {
                    sum += noise(p) * amp;
                    p = p * 2.03 + 11.7;
                    amp *= 0.5;
                }
                return sum;
            }

            float3 starLayer (float3 d, float scale, float radius)
            {
                float3 p = d * scale;
                float3 cell = floor(p);
                float3 r = hash33(cell);
                float3 local = frac(p) - 0.5 - (r - 0.5) * 0.6;
                float lit = smoothstep(radius, 0.0, length(local));
                float pick = step(0.45, hash31(cell + 7.7));
                float3 tint = lerp(float3(0.65, 0.8, 1.0), float3(1.0, 0.85, 0.7), r.z);
                return tint * lit * pick * (0.35 + r.y * 1.4);
            }

            float4 frag (v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 c = starLayer(d, 55.0, 0.085) + starLayer(d, 130.0, 0.11) * 0.6;
                c *= _Stars;
                float n1 = fbm(d * 2.1 + 3.0);
                float n2 = fbm(d * 3.7 - 5.0);
                c += _TintA.rgb * pow(n1, 3.0) * 1.6 * _Nebula;
                c += _TintB.rgb * pow(n2, 3.0) * 1.6 * _Nebula;
                float band = exp(-abs(d.y * 0.9 + d.x * 0.35 - 0.1) * 5.0);
                c += float3(0.05, 0.06, 0.09) * band * (0.5 + n1);
                return float4(c, 1);
            }
            ENDCG
        }
    }
}
