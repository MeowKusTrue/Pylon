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
    float scale = 3.0;

    float2 p = (uv - 0.5) * float2(aspect, 1.0) * scale;
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0) * scale;
    float covR = C5.z * scale;
    float2 d = p - cov;
    float rd = length(d);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR + age * 2.0);
        rip += C7[k] * exp(-age * 1.6) * exp(-x * x * 20.0) * sin(x * 14.0);
    }

    float flow = ph * 0.5 + t * 0.05;
    float f = 1.0 + 0.45 * mid;
    float2 q = p + normalize(d + 0.001) * rip * 0.18;

    float v = sin(q.x * 1.7 * f + flow);
    v += sin(q.y * 2.1 * f - flow * 1.3);
    v += sin((q.x + q.y) * 1.3 * f + flow * 0.7);
    float2 c1 = float2(sin(flow * 0.6), cos(flow * 0.8)) * 1.3;
    v += sin(length(q - c1) * 2.6 * f - flow);
    v += sin(length(q - cov) * 1.8 - flow * 0.9 + bass * 1.5);
    v *= 0.2;

    float depth = lerp(1.0 + 1.6 * bass + 1.0 * kick, 1.0, idle);
    float s = 0.5 + 0.5 * sin(v * 3.1416 * depth + flow * 0.4);
    float3 col = pal(0.5 + 0.5 * v + 0.25 * (s - 0.5));
    float lum = 0.18 + 0.4 * s * s + 0.25 * high * s;
    col *= lum + 0.25 * kick;
    col += pal(0.85) * abs(rip) * 0.3;

    float2 u = uv - 0.5;
    col *= 0.85 * (1.0 - 1.1 * dot(u, u));
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
