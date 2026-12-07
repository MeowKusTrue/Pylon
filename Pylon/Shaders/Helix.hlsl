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
    float cy = C5.y - 0.5;
    float2 cov = float2((C5.x - 0.5) * aspect, cy);
    float covR = C5.z;
    float rd = length(p - cov);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR + age * 0.7);
        rip += C7[k] * exp(-age * 1.7) * exp(-x * x * 90.0);
    }

    float spin = ph * 0.9 + t * 0.25;
    float freq = 5.5 + 1.2 * sin(t * 0.07);
    float amp = lerp(0.16 + 0.12 * bass + 0.06 * kick, 0.15, idle);
    float2 o = p - float2(0.0, cy * 0.5);

    float a1 = o.x * freq + spin;
    float y1 = amp * sin(a1);
    float y2 = -y1;
    float z1 = cos(a1);

    float th = 0.012 + 0.01 * mid;
    float d1 = abs(o.y - y1);
    float d2 = abs(o.y - y2);
    float w1 = th * (1.3 + 0.7 * z1);
    float w2 = th * (1.3 - 0.7 * z1);
    float g1 = exp(-d1 * d1 / (w1 * w1)) * (0.6 + 0.4 * z1);
    float g2 = exp(-d2 * d2 / (w2 * w2)) * (0.6 - 0.4 * z1);
    float h1 = exp(-d1 * 14.0) * 0.18;
    float h2 = exp(-d2 * 14.0) * 0.18;

    float n = 22.0;
    float xr = (floor(o.x * n) + 0.5) / n;
    float yr = amp * sin(xr * freq + spin);
    float bl = bandAt(frac(xr * 1.3 + 0.5));
    float dx = o.x - xr;
    float rung = exp(-dx * dx * 9000.0) * smoothstep(abs(yr), abs(yr) - 0.03, abs(o.y));
    rung *= 0.25 + 0.9 * bl + 0.4 * kick;

    float3 cA = pal(0.1 + 0.2 * z1);
    float3 cB = pal(0.9 - 0.2 * z1);
    float3 col = cA * (g1 + h1) + cB * (g2 + h2);
    col += pal(0.5 + 0.5 * sin(o.x * 3.0)) * rung * 0.8;
    col += lerp(C2.rgb, float3(1, 1, 1), 0.5) * (g1 + g2) * (0.15 * high + 0.2 * kick);
    col += pal(0.5) * (0.05 + 0.1 * bass) * exp(-o.y * o.y * 5.0);
    col += pal(0.85) * rip * 0.5;
    col += pal(0.15) * 0.05;

    float2 u = uv - 0.5;
    col *= 1.0 - 1.1 * dot(u, u);
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
