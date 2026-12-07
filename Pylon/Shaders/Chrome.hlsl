#include "Common.hlsli"

float hf(float2 p, float f, float a)
{
    p += a * 0.6 * float2(sin(p.y * 1.6 + f), cos(p.x * 1.4 - f * 0.8));
    p += a * 0.4 * float2(sin(p.y * 2.7 - f * 1.3 + 1.7), cos(p.x * 2.3 + f * 1.1));
    return 0.5 * sin(p.x * 2.1 + p.y * 1.3 + f * 0.5) + 0.5 * sin(length(p) * 2.7 - f * 0.7);
}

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
    float scale = 2.2;

    float2 p = (uv - 0.5) * float2(aspect, 1.0) * scale;
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0) * scale;
    float covR = C5.z * scale;

    float2 d = p - cov;
    float rd = length(d);
    float2 dir = d / max(rd, 0.001);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR + age * 1.5);
        rip += C7[k] * exp(-age * 1.7) * exp(-x * x * 40.0) * sin(x * 22.0);
    }

    float flow = ph * 0.45 + t * 0.03;
    float a = lerp(0.8 + 0.7 * bass + 0.4 * kick, 0.7, idle) * (1.0 + 0.3 * mid);
    float2 q = p + dir * rip * 0.1;

    float e = 0.02;
    float h0 = hf(q, flow, a);
    float hx = hf(q + float2(e, 0.0), flow, a);
    float hy = hf(q + float2(0.0, e), flow, a);
    float2 g = float2(hx - h0, hy - h0) / e;

    float3 n = normalize(float3(-g * 0.12, 1.0));
    float3 r = 2.0 * n.z * n - float3(0.0, 0.0, 1.0);

    float sky = saturate(r.y * 0.5 + 0.5);
    float3 env = pal(0.5 + 0.5 * r.x) * (0.1 + 0.6 * sky * sky);
    env += lerp(C3.rgb, float3(1, 1, 1), 0.6) * exp(-pow((r.y - 0.15) * 4.0, 2.0)) * 0.45;
    env += lerp(C2.rgb, float3(1, 1, 1), 0.5) * pow(saturate(dot(r, normalize(float3(-0.4, 0.6, 0.7)))), 24.0 + 60.0 * high) * (0.6 + 1.2 * high + 0.5 * kick);

    float fres = 0.5 + 0.5 * pow(1.0 - saturate(n.z), 2.0);
    float3 col = env * fres * 0.8;
    col += pal(0.85) * abs(rip) * 0.3;

    col *= lerp(0.55, 1.0, smoothstep(covR * 0.8, covR * 1.8, rd));
    float2 vq = uv - 0.5;
    col *= 0.8 * (1.0 - 1.1 * dot(vq, vq));
    col *= lerp(1.0, 0.7, idle);

    return finish(col, uv);
}
