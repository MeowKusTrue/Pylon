#include "Common.hlsli"

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float t = C0.x;
    float ph = C0.y;
    float aspect = C0.z / C0.w;
    float mid = C1.y;
    float high = C1.z;
    float kick = C1.w;
    float idle = C5.w;

    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0);
    float rd = length(p - cov);

    float flow = ph * 0.25 + t * 0.03;
    float3 col = 0.0;

    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float fi = i;
        float sway = sin(p.x * (2.1 + 0.7 * fi) + flow * (4.0 + fi) + fi * 2.0) * 0.5 + sin(p.x * 3.7 - flow * 3.0 + fi) * 0.5;
        float xx = p.x * (1.0 + 0.35 * fi) + sway * 0.45;
        float rays = vnoise(float2(xx * 7.0, fi * 3.1 + flow * 1.5));
        rays = rays * rays * 1.6;
        float edge = 0.42 + 0.14 * sway + 0.08 * fi;
        float v = saturate(1.0 - uv.y / edge);
        v = v * v * (3.0 - 2.0 * v);
        float lo = exp(-max(uv.y - 0.03, 0.0) * 1.5);
        float bd = bandAt(frac(xx * 0.5 + 0.25 + fi * 0.2));
        float k = rays * v * (0.28 + 0.6 * mid + 0.7 * bd) * (0.5 + 0.5 * lo);
        col += pal(0.15 + 0.35 * fi + 0.25 * v) * k * (0.75 - 0.12 * fi);
    }

    col *= (1.0 + high * 0.6 * (vnoise(float2(p.x * 14.0, t * 6.0)) - 0.4)) * lerp(1.0, 0.75, idle) * (1.0 + 0.35 * kick);
    col *= lerp(0.35, 1.0, smoothstep(C5.z * 0.9, C5.z * 1.6, rd));

    float2 q = uv - 0.5;
    col *= 0.85 * (1.0 - 1.1 * dot(q, q));

    return finish(col, uv);
}
