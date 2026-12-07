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
    float rd = length(p - cov);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (C5.z + age * 0.8);
        rip += C7[k] * exp(-age * 1.7) * exp(-x * x * 80.0);
    }

    float sweep = ph * 0.35 + t * 0.07;
    float sw = lerp(0.35 + 0.2 * mid, 0.3, idle);
    float3 col = 0.0;

    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float fi = i;
        float ox = (fi / 4.0 - 0.5) * aspect * 1.3;
        float2 o = float2(ox, -0.62);
        float a = sin(sweep * (0.8 + 0.15 * fi) + fi * 1.9) * sw + (ox / aspect) * -0.4;
        float2 dv = float2(sin(a), cos(a));
        float2 v = p - o;
        float al = dot(v, dv);
        float pe = dot(v, float2(dv.y, -dv.x));
        float w = 0.025 + 0.11 * saturate(al);
        float inten = exp(-pe * pe / (w * w)) * smoothstep(0.0, 0.15, al) * exp(-al * 0.55);
        float lv = lerp(band(fi * 12.0 + 3.0), 0.25, idle * 0.7);
        float pulse = 0.28 + 0.7 * lv + 0.35 * kick;
        col += pal(fi / 4.0) * inten * pulse;
    }

    float haze = vnoise(p * 2.5 + float2(0.0, sweep * 0.6));
    col *= 0.75 + 0.5 * haze;
    col += pal(0.5) * 0.04 * (0.5 + haze) * (1.0 + bass);
    col += lerp(C2.rgb, float3(1, 1, 1), 0.5) * high * 0.05 * haze;
    col += pal(0.85) * rip * 0.4;
    col += pal(0.1) * 0.03;

    float2 u = uv - 0.5;
    col *= 1.0 - 1.1 * dot(u, u);
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
