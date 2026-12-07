#include "Common.hlsli"

float zig(float a, float n, float tick)
{
    float s = a * n;
    float i = floor(s);
    return lerp(hash21(float2(i, tick)), hash21(float2(i + 1.0, tick)), frac(s)) - 0.5;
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
    float an = atan2(d.y, d.x) / TAU + 0.5;

    float pulse = pow(1.0 - beat, 3.0);
    float R = covR * 1.5 * (1.0 + 0.02 * sin(t * (0.5 + tempo)) + 0.025 * bass + 0.02 * kick);
    float rn = rd / R;
    float z = sqrt(saturate(1.0 - rn * rn));
    float inside = smoothstep(1.0, 0.985, rn);

    float spd = 8.0 + 14.0 * tempo;
    float tick = floor(t * spd);
    float tick2 = floor(t * spd * 0.7 + 5.0);
    float amp = (0.012 + 0.03 * arousal) * (0.5 + 0.8 * energy + 1.2 * flux + 0.8 * kick) * (1.0 - 0.6 * tonal);
    float sh = 1.0 + 0.5 * tilt;
    float j1 = zig(an + ph * 0.01, 18.0 * sh, tick) * amp * 2.0;
    float j2 = zig(an - ph * 0.013, 31.0 * sh, tick2) * amp * 1.2;
    float x1 = rd - R - j1;
    float x2 = rd - R * 0.985 - j2;
    float bolt = exp(-x1 * x1 / (0.00002 + 0.00006 * (1.0 - arousal)));
    float bolt2 = exp(-x2 * x2 / 0.00003);
    float warm = bright;
    float3 hot = lerp(float3(1.0, 0.8, 0.6), float3(0.7, 0.9, 1.0), warm);

    float3 col = 0.0;
    col += hot * (bolt + 0.6 * bolt2) * (0.7 + 1.2 * kick + 0.8 * flux);
    col += lerp(C3.rgb, hot, 0.3) * (exp(-abs(rd - R) * 22.0) * (0.12 + 0.2 * bass + 0.12 * pulse));
    col += pal(0.5) * exp(-max(rd - R, 0.0) * 8.0) * (1.0 - inside) * (0.1 + 0.2 * bass + 0.15 * kick);

    float3 glass = lerp(C4.rgb, C2.rgb, 0.5 + 0.3 * sin(an * TAU * 3.0 + ph * 0.1)) * (0.05 + 0.12 * pow(1.0 - z, 2.0)) + 0.015;
    float facet = vnoise(d * 9.0 / R + ph * 0.02) - 0.5;
    glass += pal(0.7) * saturate(facet) * 0.1 * (1.0 - z) * (0.5 + arousal);
    glass *= smoothstep(covR * 0.95, covR * 1.2, rd);
    col = col * (0.5 + 0.5 * inside) + glass * inside;

    float sw = ph * 0.04 * (0.5 + tempo);
    [unroll]
    for (int i = 0; i < 2; i++)
    {
        float fi = i;
        float rr = rd * (7.0 + 5.0 * fi);
        float a = an * (14.0 + 8.0 * fi) + rr * 0.9 * (1.0 - 2.0 * fi) + sw * (1.0 + fi);
        float2 id = float2(floor(a), floor(rr) + fi * 11.0);
        float h = hash21(id);
        float2 f = float2(frac(a), frac(rr)) - 0.5 - 0.3 * float2(frac(h * 7.0) - 0.5, frac(h * 13.0) - 0.5);
        float tw = 0.5 + 0.5 * sin(t * (2.0 + 3.0 * h) + h * TAU);
        float m = step(0.55, h) * smoothstep(0.1, 0.0, dot(f, f) - 0.002);
        float fade = smoothstep(covR * 1.05, covR * 1.4, rd) * exp(-max(rd - R, 0.0) * 4.0);
        col += lerp(pal(0.4 + 0.5 * fi), hot, 0.4) * m * tw * fade * (0.6 + 0.8 * flux + 0.4 * high);
    }

    col *= lerp(1.0, 0.75, idle);
    float2 q = uv - 0.5;
    col *= 0.9 * (1.0 - 1.1 * dot(q, q));
    return finish(col, uv);
}
