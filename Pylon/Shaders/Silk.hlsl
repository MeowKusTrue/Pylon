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
        float s = C7[k];
        float x = rd - (covR + age * 1.5);
        float front = exp(-x * x * 40.0);
        rip += s * exp(-age * 1.7) * front * sin(x * 22.0);
    }

    float flow = ph * 0.55 + t * 0.04;
    float2 w = p + dir * rip * 0.09;
    w += 0.55 * float2(simplex2(p * 0.45 + float2(0.0, flow * 0.5)), simplex2(p * 0.45 + float2(5.2, 1.3 - flow * 0.5)));

    float amp = lerp(0.6 + 0.9 * bass + 0.4 * kick, 0.55, idle);
    float freq = 1.0 + 0.6 * mid;
    float tilt = 0.6 + 0.25 * sin(t * 0.05);

    float h = 0.0;
    float hs = 0.0;
    float2 g = 0.0;
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float a = tilt + (i - 1) * 0.42;
        float2 dv = float2(cos(a), sin(a));
        float f = freq * (4.0 + 2.6 * i);
        float sp = flow * (1.2 + 0.35 * i) * (i == 1 ? -1.0 : 1.0);
        float arg = dot(w, dv) * f + sp;
        float wt = 1.0 / (1.0 + i * 0.8);
        h += wt * sin(arg);
        hs += wt;
        g += wt * f * cos(arg) * dv;
    }
    h /= hs;

    float3 n = normalize(float3(-g * 0.09 * amp, 1.0));
    float3 L = normalize(float3(-0.45, 0.55, 0.7));
    float3 H = normalize(L + float3(0.0, 0.0, 1.0));
    float diff = saturate(dot(n, L));
    float nh = saturate(dot(n, H));
    float spec = pow(nh, 48.0 + 80.0 * high) * (0.9 + 1.4 * high + 0.6 * kick);
    float sheen = pow(nh, 7.0) * 0.18;
    float rim = pow(1.0 - saturate(n.z), 2.0);
    float occ = 0.12 + 0.88 * pow(saturate(0.5 + 0.55 * h), 1.6);

    float3 base = pal(0.2 + 0.55 * saturate(0.5 + 0.5 * h) + 0.2 * diff);
    float3 col = base * (0.04 + 0.9 * diff * diff) * occ;
    col += lerp(C2.rgb, float3(1, 1, 1), 0.5) * (spec + sheen) * occ;
    col += C3.rgb * rim * 0.3;
    col += pal(0.85) * abs(rip) * 0.45;

    float2 q = uv - 0.5;
    col *= 0.75 * (1.0 - 1.1 * dot(q, q));
    col *= lerp(1.0, 0.7, idle);

    return finish(col, uv);
}
