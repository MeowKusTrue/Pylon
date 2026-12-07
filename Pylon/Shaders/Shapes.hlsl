#include "Common.hlsli"

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float t = C0.x;
    float ph = C0.y;
    float aspect = C0.z / C0.w;
    float bass = C1.x;
    float kick = C1.w;
    float high = C1.z;
    float idle = C5.w;

    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0);
    float covR = C5.z;

    float3 col = 0.0;

    [unroll]
    for (int i = 0; i < 7; i++)
    {
        float fi = i;
        float h1 = hash11(fi + 1.0);
        float h2 = hash11(fi + 31.0);
        float h3 = hash11(fi + 77.0);
        float2 pos = float2((h1 - 0.5) * aspect * 1.05, (h2 - 0.5) * 0.95);
        float sp = 0.12 + 0.2 * h3;
        pos += 0.05 * float2(sin(t * sp + fi * 2.1 + ph * 0.3), cos(t * sp * 0.8 + fi * 1.3));
        float2 dc = pos - cov;
        float dl = length(dc);
        pos += dc / max(dl, 0.001) * max(0.0, covR * 1.25 - dl);
        float b = band(fi * 6.0);
        pos.y -= kick * (0.04 + 0.06 * h3) * (1.0 - 0.6 * idle);

        float r = (0.05 + 0.07 * h2) * (1.0 + 0.6 * b + 0.35 * kick);
        float2 q = p - pos;

        int ty = i % 3;
        float sd;
        float fill = 0.0;
        if (ty == 0)
            sd = abs(length(q) - r) - 0.006 - 0.01 * b;
        else if (ty == 1)
        {
            sd = length(q) - r * 0.8;
            fill = 0.5;
        }
        else
            sd = abs(abs(q.x) + abs(q.y) - r) - 0.006 - 0.01 * b;

        float edge = smoothstep(0.004, -0.004, sd);
        float al = edge * (1.0 - fill) + fill * (edge * 0.5 + smoothstep(0.08, -0.08, sd) * 0.3);
        al += exp(-max(sd, 0.0) * 28.0) * 0.18;
        float lvl = (0.5 + 0.7 * b + 0.5 * kick + 0.2 * high) * lerp(1.0, 0.65, idle);
        col += pal(h1 * 0.9 + 0.05) * al * lvl * 0.7;
    }

    float2 q2 = uv - 0.5;
    col *= 0.9 * (1.0 - 1.1 * dot(q2, q2));

    return finish(col, uv);
}
