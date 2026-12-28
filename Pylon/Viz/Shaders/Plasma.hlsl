#include "Common.hlsli"

float fbm2(float3 p) { return 0.5 * gnoise(p) + 0.25 * gnoise(p * 2.02 + float3(3.1, 1.7, 5.3)); }
float Rad() { return 0.82 + 0.07 * bassH() + 0.05 * uRhythm.x * G + 0.03 * uRhythm.y * G + 0.04 * vox() + 0.02 * uRhythm.w * sin(uTime * 1.1); }
float occ(float2 p)
{
    float n = gnoise(float3(p * 8.0, uFlow * 0.25));
    return smoothstep(-0.05, 0.15, n);
}

float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 p = (fragCoord(pos) - uOrb.xy) / uOrb.z;
    float mid = uBands.y, lvl = uBands.w, kick = uRhythm.x, calm = uRhythm.w;
    float t = uFlow, R = Rad(), r = length(p);
    float3 col = 0.0;
    float T = 1.0;
    if (uCoverOn > 0.5)
    {
        float2 q = p / (R * 1.05);
        float m = 1.0 - smoothstep(0.25, 0.95, length(q));
        col += coverAt(clamp(q, -1.0, 1.0), 1.0) * m * 0.2;
    }
    [loop] for (int i = 3; i >= 0; i--)
    {
        float fi = (float)i, k = fi / 3.0;
        int b = 1 + i;
        float hb = uH(b) * G, pb = uP(b) * G;
        float2 q = rot2(t * (0.06 + 0.03 * fi) * (gmod(fi, 2.0) < 0.5 ? 1.0 : -1.0) + uBF(b) * 0.03 + uVar.x * 0.3, p) * (1.0 + 0.12 * fi);
        float3 P = float3(q * (1.1 + 0.15 * uVar.w), fi * 1.9 + t * 0.12);
        float2 w = float2(fbm2(P + float3(0.0, 0.0, uBF(2) * 0.05)), fbm2(P + float3(5.2, 1.3, 2.8 - uBF(3) * 0.05))) * 1.6;
        float n = fbm(float3(q * 1.5 + w * (1.4 + 0.8 * mid * G + 0.25 * snap() + 0.3 * vox()), fi * 2.7 - t * 0.18));
        float rr = length(q) / (R * (1.0 + 0.1 * fi));
        float d = exp(-rr * rr * (2.6 - 0.4 * k)) * smoothstep(-0.1, 0.45, n + 0.15 * (lvl - 0.3) + 0.1 * hb + 0.08 * pb);
        d *= 0.55 + 0.25 * k;
        float3 c = lerp(ring(0.2 * fi + 0.25 * n + t * 0.01), bandCol(b), 0.35);
        c *= 0.55 + 0.6 * hb + 0.8 * pb + 0.25 * kick * G + 0.2 * snap();
        col = col * (1.0 - d * 0.5) + c * d * (0.4 + 1.4 * max(n, 0.0));
        T *= 1.0 - d * 0.45;
    }
    float core = exp(-r * r * (9.0 - 2.5 * kick * G - 3.0 * vox())) * (0.35 + 0.35 * lvl * G + 0.4 * kick * G + 0.35 * vox() + 0.08 * calm * sin(uTime * 1.1));
    float3 cc = lerp(lerp(uC2.rgb, ring(0.1), 0.4), float3(1.0, 0.85, 0.7), 0.18 * (1.0 - uPad.x));
    col += cc * core * (0.15 + 0.3 * T);
    float2 dp = -p / 16.0 * 0.85;
    float2 s = p;
    float ill = 0.0, decay = 1.0;
    [loop] for (int j = 0; j < 16; j++)
    {
        s += dp;
        float L = exp(-dot(s, s) * 35.0) * (1.0 - occ(s));
        ill += L * decay;
        decay *= 0.9;
    }
    ill /= 16.0;
    float rayE = 0.25 + 0.9 * kick * G + 0.7 * snap() + 0.7 * vox() + 0.25 * lvl * G;
    float3 rc = lerp(cc, ring(atan2(p.y, p.x) / 6.2831853 + t * 0.01), 0.45);
    col += rc * ill * rayE * smoothstep(0.05, 0.3, r) * exp(-r * 0.7) * 2.6;
    col += lerp(uC1.rgb, ring(0.5), 0.5) * exp(-max(r - R, 0.0) * 2.5) * 0.03 * (0.5 + lvl * G) * smoothstep(0.4, 1.0, r / R);
    return float4(col, saturate((1.0 - T) * 0.85));
}
