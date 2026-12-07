#include "Common.hlsli"

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float t = C0.x;
    float ph = C0.y;
    float aspect = C0.z / C0.w;
    float bass = C1.x;
    float high = C1.z;
    float kick = C1.w;
    float idle = C5.w;
    float bright = C8.x;
    float tempo = C8.z;
    float beat = C8.w;
    float arousal = C9.z;
    float tonal = C9.w;
    float pulse = pow(1.0 - beat, 3.0);

    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0);
    float covR = C5.z;

    float2 d = p - cov;
    float rd = length(d);
    float ang = atan2(d.y, d.x) / TAU + 0.5;
    float jit = (bandAt(abs(frac(ang * 3.0) * 2.0 - 1.0)) - 0.3) * 0.025 * (1.2 - tonal);
    float r = rd + jit + 0.004 * sin(ang * TAU * 6.0 + t * 0.8);

    float3 col = 0.0;
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float fi = i;
        float sp = 0.012 + 0.01 * fi;
        float gap = 0.11 + 0.05 * fi;
        float u = (r - covR * 1.15) / gap - (t * sp / gap * (0.5 + tempo) + ph * 0.02) * (i == 1 ? -1.0 : 1.0);
        float f = abs(frac(u) - 0.5);
        float ln = exp(-f * f * (1200.0 - 300.0 * fi + 600.0 * arousal)) * (0.35 + 0.35 * high + 0.3 * pulse * arousal);
        float fade = exp(-max(rd - covR, 0.0) * (1.6 + 0.6 * fi)) * step(covR * 1.05, rd);
        col += pal(0.2 + 0.3 * fi + (bright - 0.5) * 0.2) * ln * fade * (0.5 + 0.4 * bass) * (0.8 - 0.15 * fi);
    }

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR * 1.1 + age * 0.45);
        rip += C7[k] * exp(-age * 1.6) * exp(-x * x * 900.0);
    }
    col += lerp(C2.rgb, float3(1, 1, 1), 0.35) * rip * 0.55;

    float core = exp(-max(rd - covR, 0.0) * 5.0) * step(covR, rd);
    col += C3.rgb * core * (0.08 + 0.12 * bass + 0.1 * kick);

    float2 q = uv - 0.5;
    col *= 0.9 * (1.0 - 1.1 * dot(q, q));
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
