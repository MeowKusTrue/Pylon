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

    float flow = ph * 0.5 + t * 0.03;
    float2 q = p + dir * rip * 0.08;
    float amp = lerp(0.7 + 0.8 * mid + 0.4 * kick, 0.6, idle);

    float nz = simplex2(float2(q.y * 0.8, flow * 0.6));
    float3 col = 0.0;
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float fi = i;
        float sway = nz * (0.4 - 0.12 * fi) * amp;
        float x = q.x + sway + 0.22 * sin(q.y * 1.7 + flow * (1.0 + 0.3 * fi) + fi * 2.0);
        float f = 3.0 + fi * 1.9;
        float w = x * f + flow * (fi - 1.0) * 0.8 + 1.3 * sin(x * 0.9 + q.y * 0.7 + flow * 0.5 + fi);
        float fold = 0.5 + 0.5 * sin(w);
        fold *= fold;
        float hang = smoothstep(-1.3, 0.8, q.y + 0.35 * sin(x * 1.3 + flow + fi));
        float en = bandAt(0.04 + fi * 0.3 + uv.x * 0.25);
        float lvl = 0.3 + 0.55 * bass + 0.35 * kick + 0.9 * en + 0.5 * high * fold;
        col += pal(0.1 + 0.32 * fi + 0.35 * fold) * fold * hang * lvl;
    }
    col *= 0.55;

    col *= lerp(0.5, 1.0, smoothstep(covR * 0.8, covR * 1.8, rd));
    float2 vq = uv - 0.5;
    col *= 0.85 * (1.0 - 1.1 * dot(vq, vq));
    col *= lerp(1.0, 0.7, idle);
    col += pal(0.85) * abs(rip) * 0.3;

    return finish(col, uv);
}
