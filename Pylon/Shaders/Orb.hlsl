#include "Common.hlsli"

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float t = C0.x;
    float ph = C0.y;
    float aspect = C0.z / C0.w;
    float bass = C1.x;
    float high = C1.z;
    float kick = C1.w;
    float idle = C5.w;
    float bright = C8.x;
    float flux = C8.y;
    float tempo = C8.z;
    float beat = C8.w;
    float arousal = C9.z;
    float tonal = C9.w;

    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 cov = (C5.xy - 0.5) * float2(aspect, 1.0);
    float covR = C5.z;
    float2 d = p - cov;
    float rd = length(d);
    float ang = atan2(d.y, d.x);
    float an = ang / TAU + 0.5;

    float pulse = pow(1.0 - beat, 3.0);
    float R = covR * (1.3 + 0.02 * sin(t * (0.5 + tempo)) + lerp(0.1 * bass + 0.1 * kick + 0.05 * pulse * arousal, 0.0, idle));
    float w = lerp(0.03, 0.012, arousal) * (1.0 + 0.6 * bass);
    w *= 1.0 + 0.25 * (1.0 - tonal) * sin(ang * 9.0 + t * 2.0 * tempo);
    float x = rd - R;
    float core = exp(-x * x / (w * w));
    float hal = exp(-abs(x) * lerp(9.0, 16.0, arousal));

    float sp = ph * 0.05 * (0.5 + tempo) + t * 0.02;
    float hue = frac(an + sp) * 2.0;
    hue = abs(hue - 1.0) + 0.1 * simplex2(float2(an * 5.0, t * 0.1)) + (bright - 0.5) * 0.2;
    float3 rc = pal(hue);
    rc = lerp(rc, rc.bgr, saturate(bright * 0.3));

    float head = frac(sp * 6.0 * (0.6 + tempo) + t * 0.05 * (0.5 + tempo));
    float da = frac(an - head);
    float tail = exp(-da * lerp(4.0, 9.0, arousal)) * step(0.0001, da);
    float spot = exp(-min(da, 1.0 - da) * min(da, 1.0 - da) * 6000.0);

    float bnd = bandAt(abs(frac(an * 2.0) * 2.0 - 1.0));
    float3 warm = lerp(float3(1.0, 0.85, 0.65), float3(0.75, 0.9, 1.0), bright);
    float3 col = rc * core * (0.55 + 0.35 * bnd + 0.3 * pulse);
    col += rc * hal * (0.22 + 0.2 * bass + 0.12 * flux);
    col += rc * hal * 0.12 * (1.0 - step(0.0, x)) * 1.5;
    col += warm * (tail * core * 0.8 + tail * hal * 0.3 + spot * hal * 1.2) * (0.5 + 0.5 * arousal);
    col += warm * core * flux * 0.3 * high;
    col *= lerp(1.0, 0.7, idle);
    col *= smoothstep(covR * 0.95, covR * 1.15, rd);

    float2 q = uv - 0.5;
    col *= 0.85 * (1.0 - 1.1 * dot(q, q));
    return finish(col, uv);
}
