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

    float2 p = (uv - C5.xy) * float2(aspect, 1.0);
    float covR = C5.z;
    float rd = length(p);

    float v = abs(p.y) + 0.012;
    float Z = 2.0 / v;
    float x = p.x * Z;

    float amp = lerp(0.3 + 0.9 * bass + 0.5 * kick, 0.25, idle);
    float zs = Z + ph * 1.5 + t * 0.25;
    zs += amp * sin(x * 0.55 + Z * 0.35 - t * 1.2) * (1.0 + 0.5 * mid);

    float pulse = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float zf = 45.0 - age * 70.0;
        float dz = Z - zf;
        pulse += C7[k] * exp(-age * 1.4) * exp(-dz * dz * 0.03);
    }

    float w = 0.03 + 0.004 * min(Z, 25.0);
    float gz = abs(frac(zs + 0.5) - 0.5);
    float gx = abs(frac(x + 0.5) - 0.5);
    float sb = bandAt(saturate(abs(uv.x - C5.x) * 1.8));
    float lz = exp(-gz * gz / (w * w));
    float lx = exp(-gx * gx / (w * w)) * (0.5 + 1.6 * sb);
    float ln = max(lx, lz);

    float fog = smoothstep(0.05, 0.4, v);
    float lvl = lerp(0.35 + 0.5 * bass + 0.4 * kick + 0.2 * high, 0.3, idle);
    float3 base = pal(0.2 + 0.6 * saturate(Z / 60.0));
    float3 col = base * ln * lvl * fog;
    col += pal(0.85) * pulse * ln * 0.5 * fog;
    col += pal(0.2) * exp(-v * 10.0) * 0.03;

    col *= lerp(0.3, 1.0, smoothstep(covR * 0.8, covR * 1.8, rd));

    float2 q = uv - 0.5;
    col *= 0.6 * (1.0 - 1.1 * dot(q, q));
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
