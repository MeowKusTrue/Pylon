#include "Common.hlsli"

float ns(float3 p) { return clamp(gnoise(p) * 1.55, -1.0, 1.0); }

float rays(float2 dir, float i)
{
    float t = uFlow * 0.42 + i * 17.0;
    float a = gnoise(float3(dir * 5.5 + i * 9.0, t)), b = gnoise(float3(dir * 15.0 - i * 5.0, t * 1.25 + 30.0));
    float gate = smoothstep(-0.12, 0.42, gnoise(float3(dir * 1.7 + i * 3.0, t * 0.6 + 11.0)));
    float s = smoothstep(0.06, 0.62, a + 0.75 * b);
    return s * s * gate;
}

float4 layer(float2 p, float2 dir, float L, float i, float wob, float3 ca, float3 cb, float au)
{
    float ph = i * 1.57, spin = uFlow * (i < 1.5 ? 0.2 : -0.2) + i * 1.9;
    float2 q = p + 0.42 * float2(cos(spin), sin(spin));
    float n = 0.5 + 0.5 * ns(float3(q * 1.55 + ph * 2.3, uFlow * 0.62 + ph * 3.1));
    float D = length(q), soft = 0.14 + 0.98 * (1.0 + sin(uFlow + ph));
    float a = 1.0 - smoothstep(n, n + soft, D);
    float reach = 1.30 - 0.22 * i + 0.24 * wob + rays(dir, i) * (1.0 - 0.25 * i) * (0.55 + 2.1 * au);
    a *= 1.0 - smoothstep(0.46, reach, L);
    float e = abs(D - n), k = 0.13 * (1.0 - 0.6 * sin(uFlow * 2.0 + ph * 0.5)) + 0.30 * au;
    k *= 1.0 - 0.6 * uRhythm.w;
    float ln = k * (0.90 * exp(-e * 26.0) + 0.60 * exp(-e * 5.5)) * (1.0 - 0.85 * smoothstep(0.80, 1.30, L));
    float3 c = lerp(ca, cb, smoothstep(-0.55, 0.65, q.y));
    return float4(min(c + ln * lerp(float3(1.0, 0.93, 0.90), c / max(max(c.r, max(c.g, c.b)), 0.01), 0.62 + 0.38 * smoothstep(0.45, 0.95, L)), 1.0), a);
}

float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 fc = fragCoord(pos);
    float2 p = (fc - uOrb.xy) / uOrb.z * 0.98;
    float L = length(p);
    float3 hit = saturate(float3(max(uP(0), uP(1)), max(uP(2), max(uP(3), uP(4))), max(uP(5), max(uP(6), uP(7)))) * G);
    float3 au = uBands.xyz * (0.22 + 0.78 * hit);
    float2 dir = p / max(L, 1e-4);
    float wob = ns(float3(p * 1.45, uFlow * 0.6 + 80.0));
    float3 A = sqrt(uPal[0].rgb), B = sqrt(uPal[1].rgb), D = sqrt(uPal[2].rgb), B2 = sqrt(uPal[3].rgb), D2 = sqrt(uPal[4].rgb), A2 = A;
    if (uPad.x > 0.5)
    {
        float t = atan2(p.y, p.x) / 6.2831853 + 0.16 * wob + uFlow * 0.03;
        D = sqrt(ring(t)); D2 = sqrt(ring(t + 0.2));
        B = sqrt(ring(t + 0.4)); B2 = sqrt(ring(t + 0.6));
        float m = 0.8 * ns(float3(p * 1.5 + 4.0, uFlow * 0.16)) + 0.22 * p.x + uFlow * 0.03;
        A = sqrt(ring(m)); A2 = sqrt(ring(m + 0.24));
    }
    float4 s = layer(p, dir, L, 0.0, wob, D, D2, au.x);
    float3 c = s.rgb * s.a;
    float a = s.a;
    s = layer(p, dir, L, 1.0, wob, B, B2, au.y);
    c = lerp(c, s.rgb, s.a);
    a = lerp(a, 1.0, s.a);
    s = layer(p, dir, L, 2.0, wob, A, A2, au.z);
    c = lerp(c, s.rgb, s.a);
    a = lerp(a, 1.0, s.a);
    c += (frac(52.9829189 * frac(dot(fc, float2(0.06711056, 0.00583715)))) - 0.5) / 255.0;
    float3 y = saturate(c);
    y = min(y * y, 0.975);
    float3 qa = 2.43 * y - 2.51, qb = 0.59 * y - 0.03, qc = 0.14 * y;
    float3 x = (-qb - sqrt(max(qb * qb - 4.0 * qa * qc, 0.0))) / (2.0 * qa);
    return float4(max(x, 0.0) / 1.3, a);
}
