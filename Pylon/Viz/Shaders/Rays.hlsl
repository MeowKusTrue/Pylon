#include "Common.hlsli"

float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 uv = fragCoord(pos) / uRes.y;
    float lvl = uBands.w, kick = uRhythm.x, pulse = uRhythm.y, calm = uRhythm.w;
    float sx = lerp(uOrb.x, 0.5 * uRes.x, 0.35) / uRes.y + 0.12 * sin(uTime * 0.05 + uVar.x) + 0.08 * uVar.y;
    float2 src = float2(sx, 1.18);
    float2 d = uv - src;
    float dist = length(d);
    float ang = atan2(d.x, -d.y) + 0.07 * sin(uBF(2) * 0.15 + uVar.z) + 0.03 * sin(uTime * 0.31);
    float eB = (uH(1) * 0.6 + uP(1) + uP(0)) * G, eM = (uH(4) + uH(5)) * 0.5 * G, eH = (uH(6) + uP(6)) * 0.6 * G;
    float r1 = gnoise(float3(ang * 9.0, uBF(1) * 0.12, 1.0)) * 0.5 + 0.5;
    float r2 = gnoise(float3(ang * 23.0 + 3.0, uBF(6) * 0.2, 4.0)) * 0.5 + 0.5;
    float r3 = gnoise(float3(ang * (4.0 + 0.8 * uVar.w) - 1.0, uBF(4) * 0.08, 9.0)) * 0.5 + 0.5;
    float rays = r1 * r1 * (0.4 + 0.8 * eB) + r2 * r2 * r2 * (0.15 + 0.7 * eH) + r3 * (0.25 + 0.5 * eM);
    float fan = exp(-ang * ang * (2.2 - 0.4 * uVar.w));
    float fall = exp(-dist * (0.95 - 0.3 * lvl * G));
    float haze = fbm(float3(uv * float2(1.2, 2.0) + float2(0.0, -uFlow * 0.03), uFlow * 0.04)) * 0.5 + 0.5;
    float I = rays * fan * fall * (0.55 + 0.6 * haze);
    float3 cRay = lerp(lerp(pal(0.85), bandCol(1), 0.3), lerp(pal(0.35), bandCol(5), 0.3), saturate(dist * 0.6));
    cRay = lerp(cRay, ring(0.75 * uv.x * uRes.y / uRes.x + 0.2 * dist + uTime * 0.01), 0.7 * uPad.x);
    float3 col = cRay * I * (0.3 + 0.4 * lvl * G + 0.3 * kick * G + 0.15 * pulse * G + 0.3 * snap() + 0.2 * vox() + 0.05 * calm * sin(uTime * 1.1));
    float g = exp(-dist * 3.2) * 0.8 + exp(-dist * 8.0) * 1.3;
    col += lerp(lerp(pal(0.9), bandCol(0), 0.4), 1.0, 0.25) * g * (0.4 + 0.5 * bassP() + 0.3 * bassH() + 0.25 * kick * G);
    col += pal(0.2) * haze * 0.035 * fall;
    col += warm() * g * 0.3 * vox();
    [unroll] for (int L = 0; L < 2; L++)
    {
        float fl = (float)L, sc = 22.0 + fl * 16.0;
        float2 mp = uv * sc + float2(uFlow * (0.12 + 0.05 * fl), -uFlow * (0.22 + 0.12 * fl)) + float2(0.3 * sin(uTime * 0.2 + fl), 0.0);
        float2 cell = floor(mp), f = frac(mp);
        uint3 h = pcg3(uint3((uint2)((int2)cell + 4096), (uint)L + 7u));
        float2 o2 = float2(h.xy & 0xffffu) / 65535.0 * 0.6 + 0.2;
        float present = (float)((h.z & 255u) < 70u);
        float twk = 0.5 + 0.5 * sin(uTime * (0.8 + (float)((h.z >> 8u) & 7u) * 0.25) + (float)(h.x & 63u));
        float m = 1.0 - smoothstep(0.0, 0.09, length(f - o2));
        col += lerp(float3(1.0, 0.95, 0.85), bandCol(7), lerp(0.3, 1.0, uPad.x)) * m * present * twk * (I * 2.5 + 0.025) * (0.3 + 1.2 * (uP(7) + uP(6) + uH(7)) * G);
    }
    return float4(col, 0.0);
}
