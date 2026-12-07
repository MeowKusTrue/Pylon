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
    float2 dc = p - cov;
    float rd = length(dc);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (C5.z + age * 0.8);
        rip += C7[k] * exp(-age * 1.7) * exp(-x * x * 80.0);
    }

    float flow = ph * 0.12 + t * 0.03;
    float3 col = 0.0;

    [unroll]
    for (int l = 0; l < 4; l++)
    {
        float fl = l;
        float cells = 6.0 + 4.0 * fl;
        float2 g = p * cells + float2(fl * 7.3, -flow * (1.0 + 0.5 * fl) * cells * 0.2);
        float2 id = floor(g);
        float2 f = frac(g);
        float h = hash21(id + fl * 31.0);
        float2 pos = 0.35 + 0.3 * hash22(id + fl * 13.0);
        pos += 0.1 * float2(sin(t * (0.4 + h) + h * 40.0), cos(t * (0.3 + h) + h * 25.0));
        float2 dd = f - pos;
        float dist2 = dot(dd, dd);

        float bl = band(floor(frac(id.x * 0.173 + h) * 40.0));
        float amp = lerp(0.3 + 0.9 * bl, 0.3, idle * 0.7);
        float size = (0.02 + 0.03 * h) * (1.0 + 1.0 * kick) / (0.5 + 0.5 * fl);
        float tw = 0.6 + 0.4 * sin(t * (1.0 + 2.0 * h) + h * 50.0);
        float glow = exp(-dist2 / (size * 0.5)) * 0.9 + size / (dist2 + size * 0.5) * 0.03;
        float vis = step(0.5, h);
        col += pal(frac(h * 3.7 + fl * 0.2)) * glow * vis * tw * (amp + 0.8 * kick) * (1.0 - 0.18 * fl);
    }

    col += pal(0.5) * 0.04 * (1.0 + bass) * exp(-rd * 0.6);
    col += lerp(C2.rgb, float3(1, 1, 1), 0.5) * high * 0.02;
    col += pal(0.85) * rip * 0.4;
    col += pal(0.1) * 0.03;
    col *= 1.0 + 0.9 * kick;

    float2 u = uv - 0.5;
    col *= 1.0 - 1.1 * dot(u, u);
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
