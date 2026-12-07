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

    float breathe = 0.02 * sin(t * 0.6);
    float R = covR * (1.35 + breathe + lerp(0.1 * bass + 0.12 * kick, 0.0, idle));
    float rn = rd / R;

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (R + age * 0.35);
        rip += C7[k] * exp(-age * 1.8) * exp(-x * x * 400.0);
    }

    float inside = step(rn, 1.0);
    float z = sqrt(saturate(1.0 - rn * rn));
    float3 n = float3(d / R, z);

    float flow = ph * 0.35 + t * 0.03;
    float3 q = n * (1.6 + 0.8 * mid) + float3(flow, -flow * 0.7, flow * 0.5);
    float a = simplex3(q);
    float nz = 0.5 + 0.5 * a;

    float3 L = normalize(float3(-0.5, 0.6, 0.65));
    float diff = saturate(dot(n, L) * 0.5 + 0.5);
    float fres = (1.0 - z) * (1.0 - z);

    float3 body = pal(0.15 + 0.7 * nz) * (0.25 + 0.55 * diff) * (0.6 + 0.6 * nz);
    body += C3.rgb * fres * (0.5 + 0.6 * bass + 0.4 * high);
    body *= smoothstep(0.0, 0.75, rn) * 0.9 + 0.1;
    float3 col = body * inside * 0.75;

    float out_ = max(rd - R, 0.0);
    float glow = exp(-out_ * (7.0 - 3.0 * bass)) * (1.0 - inside);
    float edge = exp(-abs(rd - R) * 40.0);
    col += pal(0.5 + 0.4 * nz) * glow * (0.35 + 0.5 * bass + 0.4 * kick);
    col += lerp(C2.rgb, float3(1, 1, 1), 0.4) * edge * (0.25 + 0.4 * high);
    col += pal(0.85) * rip * 0.5;

    float ang = atan2(d.y, d.x) / TAU + 0.5;
    float bnd = bandAt(abs(frac(ang * 2.0) * 2.0 - 1.0));
    col += C3.rgb * exp(-out_ * 12.0) * bnd * 0.35 * (1.0 - inside);

    float2 qq = uv - 0.5;
    col *= 0.8 * (1.0 - 1.1 * dot(qq, qq));
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
