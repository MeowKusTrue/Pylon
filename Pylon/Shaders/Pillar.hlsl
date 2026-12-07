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

    float n = 32.0;
    float fx = uv.x * n;
    float ci = floor(fx);
    float lx = frac(fx) - 0.5;
    float bl = band(min(ci, 63.0));
    float calm = 0.18 + 0.1 * sin(ci * 0.7 + t * 0.5 + ph);
    float lvl = lerp(bl, calm, idle * 0.8);
    float h = 0.12 + 0.72 * lvl + 0.1 * kick;

    float yy = abs(uv.y - 0.5) * 2.0;
    float prof = exp(-lx * lx * 38.0);
    float body = smoothstep(h, h * 0.2, yy);
    float cap = exp(-(yy - h) * (yy - h) * 260.0) * (0.6 + high);
    float core = exp(-lx * lx * 220.0);

    float pt = ci / n;
    float3 pc = pal(pt);
    float3 col = pc * prof * body * (0.3 + 0.7 * lvl);
    col += lerp(pc, float3(1, 1, 1), 0.5) * core * body * 0.35;
    col += lerp(pc, float3(1, 1, 1), 0.6) * prof * cap * 0.5;
    col += pal(0.5) * 0.05 * exp(-yy * 2.0) * (1.0 + bass);
    col += pal(0.85) * rip * 0.4;
    col += pal(0.1) * 0.03;
    col *= 1.0 + 0.5 * kick;

    float2 u = uv - 0.5;
    col *= 1.0 - 1.1 * dot(u, u);
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
