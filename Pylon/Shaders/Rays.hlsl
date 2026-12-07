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

    float2 src = float2(0.0 + 0.12 * sin(ph * 0.05 * (0.5 + tempo)), -0.58);
    float2 d = p - src;
    float dist = length(d);
    float ang = atan2(d.x, d.y);

    float pulse = pow(1.0 - beat, 3.0);
    float sw = 0.18 * sin(t * 0.3 * (0.5 + tempo) + ang * 2.0) + 0.1 * sin(beat * TAU) * arousal;
    float s = ang + sw;
    float freq = lerp(9.0, 20.0, tilt);
    float n1 = vnoise(float2(s * freq + 9.0, t * 0.15 * (0.5 + tempo)));
    float n2 = vnoise(float2(s * freq * 0.5 + 30.0, -t * 0.1));
    float st = 0.5 + 0.5 * sin(s * freq * 1.6 + n2 * 4.0);
    float ray = saturate((0.55 * n1 + 0.45 * st) * 1.5 - 0.15);
    ray = pow(ray, lerp(1.4, 2.6, arousal));
    float bnd = bandAt(abs(frac(s * 0.8 + 0.5) * 2.0 - 1.0));
    float len = 0.7 + 0.4 * energy + 0.3 * bass + 0.25 * kick + 0.2 * pulse * arousal;
    float fall = exp(-dist / len * 1.3) * smoothstep(0.0, 0.1, dist);
    float cone = smoothstep(1.2, 0.3, abs(ang));
    float3 warm = lerp(float3(1.0, 0.8, 0.55), float3(0.7, 0.88, 1.0), bright);
    float3 rc = lerp(pal(0.2 + 0.6 * n2), warm, 0.3);
    float3 col = rc * ray * fall * cone * (1.5 + 0.8 * bnd + 0.4 * mid);
    col += warm * ray * ray * fall * cone * (0.5 * high + 0.8 * flux);
    float glow = exp(-dist * lerp(2.0, 3.2, arousal)) * (0.35 + 0.4 * bass + 0.4 * kick + 0.2 * pulse);
    float haze = (0.6 + 0.4 * sin(p.x * 4.0 + t * 0.1) * sin(p.y * 3.0 - ph * 0.02)) * exp(-dist * 1.1) * 0.18;
    col += pal(0.5) * (glow + haze * (0.5 + energy));
    col += warm * exp(-dist * 10.0) * (0.6 + 0.8 * kick);

    col *= lerp(1.0, 0.5, smoothstep(0.35, 0.55, uv.x));
    col *= lerp(0.35, 1.0, smoothstep(C5.z * 0.9, C5.z * 1.6, rd));
    col *= lerp(1.0, 0.7, idle) * lerp(0.9, 1.1, arousal);
    float2 q = uv - 0.5;
    col *= 0.85 * (1.0 - 1.1 * dot(q, q));
    return finish(col, uv);
}
