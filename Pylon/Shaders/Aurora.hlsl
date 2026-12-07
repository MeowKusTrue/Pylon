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
    float bright = C8.x;
    float flux = C8.y;
    float tempo = C8.z;
    float beat = C8.w;
    float energy = C9.x;
    float tilt = C9.y;
    float arousal = C9.z;
    float tonal = C9.w;

    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0);
    float rd = length(p - cov);

    float tt = ph * 0.04 * (0.5 + tempo) + t * 0.03 * (0.5 + tempo);
    float pulse = pow(1.0 - beat, 3.0);
    float3 col = 0.0;

    [unroll]
    for (int i = 0; i < 2; i++)
    {
        float fi = i;
        float x = p.x * (1.0 + 0.25 * fi) + 8.0;
        float n = vnoise(float2(x * 0.8 + fi * 5.0, tt * (1.0 + 0.3 * fi))) + 0.4 * sin(x * 2.3 + tt * 3.0 + fi * 2.0) - 0.7;
        float edge = 0.5 + 0.16 * fi + 0.32 * n * lerp(0.7, 1.3, arousal);
        float up = edge - uv.y;
        float v = exp(-max(up, 0.0) * (4.5 - 2.0 * tonal)) * (1.0 - smoothstep(0.0, 0.035, -up));
        float st = 0.5 + 0.5 * sin(x * lerp(18.0, 34.0, tilt) + fi * 7.0 + n * 8.0 + tt * 2.0);
        st = st * st;
        float bd = bandAt(frac(x * 0.2 + fi * 0.17));
        float k = v * (0.3 + 0.7 * st * (1.0 - 0.5 * tonal)) * (0.5 + 0.4 * mid + 0.4 * bd + 0.3 * energy + 0.25 * kick + 0.15 * pulse * arousal);
        k *= 1.0 + 0.3 * (high + flux) * sin(x * 40.0 + t * 9.0 * (0.5 + tempo));
        col += lerp(C2.rgb, C3.rgb, fi) * k * (1.3 - 0.3 * fi);
    }
    col *= lerp(1.0, 0.55, smoothstep(0.35, 0.55, uv.x));
    col += lerp(float3(1.0, 0.9, 0.8), float3(0.8, 0.95, 1.0), bright) * col * (high * 0.3 + flux * 0.4);
    col *= lerp(0.35, 1.0, smoothstep(C5.z * 0.9, C5.z * 1.6, rd));
    col *= lerp(1.0, 0.75, idle) * (0.9 + 0.2 * arousal);
    float2 qq = uv - 0.5;
    col *= 0.9 * (1.0 - 1.1 * dot(qq, qq));
    return finish(col, uv);
}
