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
    float2 dc = p - cov;
    float rd = length(dc);

    float rip = 0.0;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float age = C6[k];
        float x = rd - (covR + age * 1.0);
        rip += C7[k] * exp(-age * 1.7) * exp(-x * x * 30.0) * sin(x * 16.0);
    }

    float cm = lerp(0.3, 1.0, smoothstep(covR * 0.75, covR * 1.6, rd));
    float3 col = 0.0;
    float calm = lerp(1.0, 0.5, idle);

    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float fi = i;
        float sgn = 1.0 - 2.0 * fmod(fi, 2.0);
        float f = 1.3 + 0.32 * fi;
        float sp = ph * (0.45 + 0.1 * fi) * sgn;
        float b = band(fi * 9.0);
        float amp = (0.09 + 0.02 * fi) * (0.8 + 1.3 * b + 0.5 * kick) * calm;
        float y = amp * sin(p.x * f + sp + fi * 1.7);
        y += 0.5 * amp * sin(p.x * f * 2.3 - sp * 0.7 + fi * 2.9);
        y += (fi - 2.5) * 0.045 + (C5.y - 0.5) * 0.4 + rip * 0.03;

        float sl = ddx(y) * C0.w;
        float d = abs(p.y - y) / sqrt(1.0 + sl * sl);
        float tw = (0.014 + 0.024 * abs(cos(p.x * f * 0.8 + sp * 1.3 + fi))) * (1.0 + 0.5 * mid + 0.3 * kick);
        float u = (p.y - y) / tw;
        float a = smoothstep(tw, tw * 0.35, d) * cm;
        float shade = 0.5 + 0.5 * sqrt(saturate(1.0 - u * u));
        shade += pow(saturate(1.0 - abs(u)), 6.0) * high * 0.6;
        float3 c = pal(fi / 5.0 * 0.9 + 0.05) * shade * 0.7;
        col = lerp(col, c, a);
        col += pal(fi / 5.0) * exp(-d * d / (tw * tw * 9.0)) * 0.08 * cm * (1.0 - a);
    }

    float2 q = uv - 0.5;
    col *= 0.9 * (1.0 - 1.1 * dot(q, q));
    col *= lerp(1.0, 0.75, idle);

    return finish(col, uv);
}
