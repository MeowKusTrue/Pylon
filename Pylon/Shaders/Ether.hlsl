#include "Common.hlsli"

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float t = C0.x;
    float ph = C0.y;
    float aspect = C0.z / C0.w;
    float bass = C1.x;
    float mid = C1.y;
    float high = C1.z;
    float kick = C1.w;
    float idle = C5.w;
    float scale = 2.0;

    float2 p = (uv - 0.5) * float2(aspect, 1.0) * scale;
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0) * scale;
    float covR = C5.z * scale;

    float2 d = p - cov;
    float rd = length(d);
    float2 dir = d / max(rd, 0.001);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR + age * 1.5);
        rip += C7[k] * exp(-age * 1.7) * exp(-x * x * 40.0) * sin(x * 22.0);
    }

    float flow = ph * 0.4 + t * 0.03;
    float amp = lerp(1.0 + 0.9 * bass + 0.5 * kick, 0.9, idle);
    float fr = 0.35 + 0.15 * mid;
    float2 s = p * fr + dir * rip * 0.1;

    float2 q = float2(simplex2(s + float2(0.0, flow)), simplex2(s + float2(5.2, 1.3 - flow)));
    float2 r = float2(simplex2(s + 1.4 * amp * q + float2(1.7, 9.2 + flow * 0.7)),
                      simplex2(s + 1.4 * amp * q + float2(8.3, 2.8 - flow * 0.7)));
    float v = simplex2(s + 1.4 * amp * r);

    float en = bandAt(0.5 + 0.5 * v);
    float tone = saturate(0.4 + 0.2 * v + 0.1 * dot(q, r));
    float3 col = pal(tone) * (0.18 + 0.2 * tone + 0.12 * en);
    float ridge = saturate(1.0 - abs(v) * 2.2);
    ridge *= ridge;
    col += lerp(C2.rgb, float3(1, 1, 1), 0.15) * ridge * (0.03 + 0.1 * high + 0.08 * kick);
    col *= 0.75 + 0.25 * bass;
    col += pal(0.85) * abs(rip) * 0.12;

    col *= lerp(0.7, 1.0, smoothstep(covR * 0.8, covR * 1.8, rd));
    float2 vq = uv - 0.5;
    col *= 0.7 * (1.0 - 1.1 * dot(vq, vq));
    col *= lerp(1.0, 0.7, idle);

    return finish(col, uv);
}
