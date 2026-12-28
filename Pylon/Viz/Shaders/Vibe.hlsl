#include "Common.hlsli"

float3 burst(float2 p)
{
    float r = length(p), a = atan2(p.y, p.x);
    float rot = uBF(0) * 0.12 + uBF(4) * 0.05 + uTime * 0.03;
    float s = frac((a + rot) / 6.2831853) * 8.0;
    int i0 = (int)floor(s) & 7, i1 = (i0 + 1) & 7;
    float fs = frac(s);
    fs = fs * fs * (3.0 - 2.0 * fs);
    float e = lerp(uH(i0) * 0.6 + uP(i0), uH(i1) * 0.6 + uP(i1), fs) * G;
    float2 cs = float2(cos(a), sin(a));
    float rays = pow(abs(0.5 + 0.5 * sin(a * 14.0 + rot * 3.0 + 2.0 * gnoise(float3(cs * 1.5, uBF(3) * 0.3)))), 6.0)
               + 0.6 * pow(abs(0.5 + 0.5 * sin(a * 23.0 - rot * 5.0 + 1.3)), 10.0)
               + 0.4 * pow(abs(0.5 + 0.5 * sin(a * 7.0 + rot * 1.7 + 2.1)), 4.0);
    float hue = frac((a + rot) / 6.2831853 + r * 0.04);
    float3 rainbow = 0.5 + 0.5 * cos(6.2831853 * (hue + float3(0.0, 0.33, 0.67)));
    float3 c = lerp(rainbow * rainbow, ring(hue), lerp(0.5, 1.0, uPad.x));
    float len = 1.0 + 1.8 * e + 0.6 * uRhythm.x * G;
    float fall = exp(-max(r - 0.6, 0.0) / len) * smoothstep(0.15, 0.9, r);
    return c * rays * fall * (0.08 + 0.6 * e + 0.3 * uRhythm.x * G);
}

float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 p0 = (fragCoord(pos) - uOrb.xy) / uOrb.z;
    float lvl = uBands.w, kick = uRhythm.x, pulse = uRhythm.y, calm = uRhythm.w;
    float t = uFlow;
    float2 p = p0;
    float2 wv = float2(fbm(float3(p * 0.35, t * 0.08)), fbm(float3(p * 0.35 + float2(4.7, 1.9), t * 0.08 + 3.1)));
    p += wv * (0.3 + 0.35 * uBands.y * G);
    float3 bst = burst(p0);
    float3 col = pal(0.3 + 0.15 * p.y) * 0.015 + bst * 0.8;
    float3 glow = 0.0;
    [loop] for (int i = 0; i < 10; i++)
    {
        float fi = (float)i, k = fi / 9.0;
        int b = (int)floor(fi * 0.78 + 0.5);
        float h = uH(b) * G, pp = uP(b) * G, bf = uBF(b);
        float2 off = (1.0 - k) * 0.18 * float2(cos(t * 0.19 + fi * 1.9 + uVar.x), sin(t * 0.15 + fi * 2.7 + uVar.y));
        float2 q = p - off;
        float r = length(q);
        float2 dir = q / max(r, 1e-4);
        float ang = atan2(dir.y, dir.x);
        float Ri = lerp(1.75, 0.95, pow(abs(k), 0.9)) * (1.0 + 0.05 * pp + 0.03 * h + 0.04 * kick * G * (1.0 - 0.5 * k) + 0.02 * pulse * G + 0.02 * calm * sin(uTime * 1.1 + fi * 0.7));
        float n = (0.03 + 0.08 * h + 0.05 * pp) * gnoise(float3(dir * (1.6 + 0.6 * uVar.z + fi * 0.15), bf * 0.35 + fi * 1.7))
                + (0.015 + 0.05 * h) * gnoise(float3(dir * (3.6 + 1.2 * uVar.w + fi * 0.2), bf * 0.6 - fi * 2.3))
                + (0.006 + 0.03 * pp + 0.02 * uH(7) * G) * gnoise(float3(dir * (7.0 + fi * 0.3), uBF(7) * 0.9 + fi * 3.9));
        float m = 3.0 + gmod(fi * 2.0, 5.0);
        float sgn = gmod(fi, 2.0) < 0.5 ? 1.0 : -1.0;
        n += sin(m * ang + sgn * bf * 0.5 + fi) * (0.006 + 0.03 * h) * (0.6 + 0.8 * (0.5 + 0.5 * sin(uVar.z * 2.0 + fi)));
        n += 0.008 * snap() * sin(ang * 14.0 + uTime * 6.0 + fi * 2.0) + 0.01 * vox() * k * sin(ang * 5.0 - uTime * 2.6 + fi);
        float rc = Ri * (1.0 + n);
        float soft = 0.035 * Ri + 0.015;
        float fill = 1.0 - smoothstep(rc - soft, rc + soft, r);
        float shadow = exp(-max(r - rc, 0.0) / (0.06 * Ri)) * (1.0 - fill);
        col *= 1.0 - 0.25 * shadow;
        float3 lc = lerp(pal(0.08 + 0.8 * k + 0.15 * sin(ang + bf * 0.3 + fi * 1.3 + uVar.w)), bandCol(b), 0.4);
        float inner = 1.0 - smoothstep(0.0, rc, r);
        float3 layer = lc * (0.08 + 0.2 * k + 0.3 * inner * inner) * (0.8 + 0.5 * h);
        float rim = exp(-abs(r - rc) / (0.02 * Ri + 0.008));
        layer += lerp(lc, 1.0, 0.3) * rim * (0.05 + 0.25 * h + 0.6 * pp + 0.35 * snap()) * (0.4 + 0.6 * k);
        col = lerp(col, layer, fill * 0.55);
        glow += lerp(lc, bandCol(b), 0.5) * exp(-abs(r - rc) / (0.1 * Ri)) * (0.03 + 0.08 * h + 0.12 * pp + 0.05 * snap()) * (0.5 + 0.5 * k);
    }
    col += bst * 0.08;
    col += glow * 0.55 + pal(0.6) * exp(-max(length(p0) - 1.6, 0.0) * 1.8) * 0.03 * (0.6 + lvl * G);
    col += warm() * exp(-dot(p0, p0) * 2.2) * 0.3 * vox();
    col *= 0.65 + 0.35 * lvl * G;
    return float4(col, 0.0);
}
