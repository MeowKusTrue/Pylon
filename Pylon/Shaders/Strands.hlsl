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
    float covR = C5.z;
    float2 d = p - cov;
    float rd = length(d);
    float R = covR * 1.55 * (1.0 + 0.02 * bass + 0.02 * kick);
    float rn = rd / R;

    float pulse = pow(1.0 - beat, 3.0);
    float bulge = (0.12 * bass + 0.1 * kick + 0.05 * pulse * arousal) * lerp(1.0, 0.4, idle);
    float2 e = d / R;
    float2 w = e * (1.0 - bulge * exp(-rn * rn * 3.0) * 2.5);
    float sp = ph * 0.35 * (0.5 + tempo);
    float calm = lerp(1.0, 0.5, idle);

    float inside = smoothstep(1.0, 0.985, rn);
    float z = sqrt(saturate(1.0 - rn * rn));
    float3 col = 0.0;

    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float fi = i;
        float sgn = 1.0 - 2.0 * fmod(fi, 2.0);
        float f = 2.2 + 0.7 * fi + 2.0 * tilt;
        float b = band(fi * 14.0);
        float amp = (0.22 + 0.04 * fi) * (0.7 + 1.1 * b + 0.4 * kick) * calm * lerp(0.7, 1.2, arousal);
        float ph2 = sp * sgn + fi * 1.9;
        float y = amp * sin(w.x * f + ph2);
        y += amp * sin(w.x * f * 2.3 - ph2 * 0.7 + fi * 2.9) * (0.6 - 0.3 * tonal);
        y += (fi - 1.5) * 0.08;
        float tw = (0.055 + 0.05 * cos(w.x * f * 0.8 + ph2 * 1.3) * cos(w.x * f * 0.8 + ph2 * 1.3)) * (1.0 + 0.4 * mid);
        float dy = abs(w.y - y) * rsqrt(1.0 + 0.5 * amp * amp * f * f);
        float u = (w.y - y) / tw;
        float a = smoothstep(tw, tw * 0.3, dy);
        float shade = 0.45 + 0.55 * sqrt(saturate(1.0 - u * u)) + pow(saturate(1.0 - abs(u)), 6.0) * (0.4 * high + 0.5 * flux);
        float3 c = pal(fi / 4.0 * 0.9 + 0.05 + (bright - 0.5) * 0.15) * shade * 1.7;
        col = lerp(col, c, a);
        col += pal(fi / 4.0) * saturate(1.0 - dy / (tw * 3.0)) * 0.25 * (1.0 - a);
    }

    float3 glass = lerp(C4.rgb, C2.rgb, 0.5) * (0.1 + 0.2 * (1.0 - z)) + 0.04;
    float fres = pow(1.0 - z, 3.0);
    float3 warm = lerp(float3(1.0, 0.85, 0.7), float3(0.75, 0.9, 1.0), bright);
    float3 body = (glass + col) * smoothstep(covR * 0.95, covR * 1.2, rd);
    float3 rim = lerp(C3.rgb, warm, 0.4) * (exp(-abs(rn - 1.0) * 45.0) * (1.4 + 0.8 * bass + 0.4 * flux) + fres * (0.15 + 0.2 * energy));
    float3 outg = pal(0.5) * exp(-max(rd - R, 0.0) * 9.0) * (1.0 - inside) * (0.15 + 0.25 * bass + 0.15 * kick);
    float3 res = body * inside + rim * (0.6 + 0.4 * inside) + outg;
    res *= lerp(1.0, 0.75, idle);

    float2 q = uv - 0.5;
    res *= 0.9 * (1.0 - 1.1 * dot(q, q));
    return finish(res, uv);
}
