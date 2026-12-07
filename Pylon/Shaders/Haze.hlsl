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

    float2 p = (uv - 0.5) * float2(aspect, 1.0) * 2.0;
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0) * 2.0;
    float covR = C5.z * 2.0;

    float2 d = p - cov;
    float rd = length(d);
    float2 dir = d / max(rd, 0.001);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR + age * 1.2);
        rip += C7[k] * exp(-age * 1.6) * exp(-x * x * 8.0);
    }

    float flow = ph * 0.25 + t * 0.02;
    float2 w = p + dir * rip * 0.12;
    float amp = lerp(0.8 + 0.8 * bass + 0.4 * kick, 0.7, idle);

    float2 q = w * 0.9;
    float2 warp = float2(vnoise(q + float2(flow, 3.1)), vnoise(q * 1.3 + float2(7.7, -flow)));
    float2 s = q * (1.0 + 0.4 * mid) + (warp - 0.5) * 2.2 * amp + float2(-flow * 0.6, flow * 0.4);
    float f = 0.5 * vnoise(s) + 0.3 * vnoise(s * 2.03 + 17.1) + 0.2 * vnoise(s * 4.1 + 31.7);

    float3 col = pal(f * 1.1 - 0.05 + 0.25 * (warp.x - 0.5)) * (0.15 + 0.9 * f * f);
    float lite = smoothstep(0.55, 0.9, f) * (0.25 + 0.5 * high);
    col += lerp(C2.rgb, float3(1, 1, 1), 0.35) * lite * 0.5;

    float halo = exp(-max(rd - covR, 0.0) * 2.6) * (0.2 + 0.35 * bass + 0.3 * kick);
    col += pal(0.5) * halo * (0.4 + f);
    col += pal(0.85) * rip * 0.3;

    float2 qq = uv - 0.5;
    col *= 0.7 * (1.0 - 1.0 * dot(qq, qq));
    col *= lerp(1.0, 0.7, idle);

    return finish(col, uv);
}
