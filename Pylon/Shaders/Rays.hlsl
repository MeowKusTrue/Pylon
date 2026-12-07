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
    float ang = atan2(d.y, d.x) / TAU + 0.5;
    float rot = ph * 0.02 + t * 0.004;

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR + age * 0.8);
        rip += C7[k] * exp(-age * 1.8) * exp(-x * x * 120.0);
    }

    float a1 = ang * 26.0 + rot * 26.0;
    float a2 = ang * 11.0 - rot * 17.0;
    float n1 = 0.5 + 0.5 * simplex2(float2(a1, t * 0.05 + ph * 0.1));
    float n2 = 0.5 + 0.5 * simplex2(float2(a2 + 9.0, -t * 0.03));
    float ray = pow(saturate(0.65 * n1 + 0.45 * n2), 2.2);

    float bnd = bandAt(abs(frac(ang * 2.0 + rot) * 2.0 - 1.0));
    float reach = covR * 1.15 + lerp(0.15 + 0.7 * bnd * (0.6 + 0.6 * bass) + 0.25 * kick, 0.12 + 0.1 * n1, idle);
    float ex = max(rd - covR, 0.0);
    float fall = exp(-ex / max(reach - covR, 0.05) * 2.2);
    float fade = smoothstep(covR * 0.9, covR * 1.25, rd);

    float3 rc = pal(0.25 + 0.6 * n2 + 0.2 * ex);
    float3 col = rc * ray * fall * fade * (0.55 + 0.6 * bnd + 0.3 * mid);
    col += lerp(C2.rgb, float3(1, 1, 1), 0.4) * ray * ray * fall * fade * high * 0.4;
    col += pal(0.5) * exp(-ex * 5.0) * fade * (0.12 + 0.3 * bass + 0.25 * kick);
    col += pal(0.85) * rip * 0.4;

    float2 qq = uv - 0.5;
    col *= 0.85 * (1.0 - 1.1 * dot(qq, qq));
    col *= lerp(1.0, 0.7, idle);

    return finish(col, uv);
}
