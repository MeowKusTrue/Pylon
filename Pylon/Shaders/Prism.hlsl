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
    float2 d = p - cov;
    float rd = length(d);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (C5.z + age * 0.8);
        rip += C7[k] * exp(-age * 1.7) * exp(-x * x * 80.0);
    }

    float tilt = 0.12 * sin(ph * 0.4 + t * 0.06);
    float2 e = float2(d.x * cos(tilt) + d.y * sin(tilt), d.y * cos(tilt) - d.x * sin(tilt));

    float r = C5.z * 1.25;
    float tri = max(max(dot(e, float2(0.866, 0.5)), dot(e, float2(-0.866, 0.5))), -e.y) - r * 0.5;
    float edge = exp(-tri * tri * 700.0) * (0.25 + 0.5 * mid + 0.3 * kick);

    float spread = lerp(0.3 + 0.35 * bass + 0.15 * kick, 0.3, idle);
    float a = atan2(e.y, max(e.x, 0.0001));
    float s = a / spread * 0.5 + 0.5;
    float inside = smoothstep(0.0, 0.08, s) * smoothstep(1.0, 0.92, s) * step(0.0, e.x);
    float3 rb = 0.5 + 0.5 * cos(TAU * (saturate(s) * 0.8 + float3(0.0, 0.33, 0.67)));
    rb = lerp(rb, pal(saturate(s)), 0.35);
    float stripe = 0.7 + 0.3 * sin(s * 40.0 + ph * 1.5 + t * 0.3);
    float fall = exp(-max(rd - r * 0.5, 0.0) * 0.9);
    float3 col = rb * inside * stripe * fall * (0.35 + 0.3 * bass + 0.25 * high + 0.3 * kick);

    float inb = smoothstep(0.03 + 0.02 * bass, 0.0, abs(e.y)) * step(e.x, 0.0) * exp(e.x * 0.8);
    col += float3(1, 1, 1) * inb * (0.45 + 0.4 * kick);
    col += lerp(C2.rgb, float3(1, 1, 1), 0.5) * edge;
    col += pal(0.5) * 0.06 * exp(-rd * 0.8);
    col += pal(0.85) * rip * 0.4;
    col += pal(0.1) * 0.03;

    float2 u = uv - 0.5;
    col *= 1.0 - 1.1 * dot(u, u);
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
