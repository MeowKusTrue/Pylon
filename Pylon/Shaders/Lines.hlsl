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

    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0);
    float covR = C5.z;
    float2 d = p - cov;
    float rd = length(d);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR + age * 1.0);
        rip += C7[k] * exp(-age * 1.7) * exp(-x * x * 30.0) * sin(x * 18.0);
    }

    float mx = abs(uv.x * 2.0 - 1.0);
    float cm = lerp(0.35, 1.0, smoothstep(covR * 0.8, covR * 1.7, rd));
    float3 col = 0.0;

    [unroll]
    for (int i = 0; i < 8; i++)
    {
        float fi = i;
        float b = bandAt(saturate(mx * 0.9 + fi * 0.015));
        float sgn = 1.0 - 2.0 * fmod(fi, 2.0);
        float calm = lerp(1.0, 0.45, idle);
        float a1 = (0.035 + 0.006 * fi) * calm * (1.0 + 0.8 * mid);
        float y = (fi - 3.5) * 0.075 * (1.0 + 0.6 * kick);
        y += a1 * sin(p.x * (3.0 + 0.5 * fi) + ph * (0.7 + 0.12 * fi) * sgn + fi * 1.3);
        y += 0.02 * calm * sin(p.x * 9.0 - ph * 0.9 + fi * 2.1);
        y += sgn * (b - 0.1) * (0.14 + 0.03 * fi) * (1.0 - 0.6 * idle);
        y += rip * 0.025 * sgn;
        y += (C5.y - 0.5) * 0.4;

        float sl = ddx(y) * C0.w;
        float dp = abs(p.y - y) * C0.w / sqrt(1.0 + sl * sl);
        float lw = 1.0 + 1.2 * high + 0.6 * kick;
        float ln = smoothstep(lw + 0.8, lw * 0.4, dp);
        float glow = exp(-dp * 0.09) * (0.1 + 0.25 * b);
        float3 c = pal(fi / 7.0 * 0.9 + 0.05);
        col += c * (ln *(0.55 + 0.6 * b + 0.3 * bass) + glow) * 0.6;
    }

    col *= cm;
    float2 q = uv - 0.5;
    col *= 0.85 * (1.0 - 1.1 * dot(q, q));
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
