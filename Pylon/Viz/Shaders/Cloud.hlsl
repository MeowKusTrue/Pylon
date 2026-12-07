#include "Common.hlsli"

float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 p = (fragCoord(pos) - uOrb.xy) / uOrb.z;
    float low = uBands.x, mid = uBands.y, high = uBands.z, lvl = uBands.w;
    float kick = uRhythm.x, pulse = uRhythm.y, calm = uRhythm.w, atk = uExtra.x;
    float t = uFlow;
    float br = 0.5 + 0.5 * sin(uTime * 1.1);
    float ang = atan2(p.y, p.x);
    float2 dir = float2(cos(ang), sin(ang));
    float wob = gnoise(float3(dir * 1.3, t * 0.5 + uBF(3) * 0.15)) * (0.008 + 0.035 * mid * G) + gnoise(float3(dir * 3.0, t * 0.9 + uBF(6) * 0.2 + 7.0)) * (0.003 + 0.012 * high * G)
              + gnoise(float3(dir * 1.1, uBF(0) * 0.4 + 3.0)) * 0.03 * bassH() + 0.01 * vox() * sin(ang * 5.0 - uTime * 2.6);
    float R = 0.9 + 0.045 * low * G + 0.04 * kick * G + 0.012 * pulse * G + wob + 0.025 * calm * br;
    float r = length(p), rr = r / R;
    float aa = 1.5 / (uOrb.z * R);
    float inside = 1.0 - smoothstep(1.0 - aa, 1.0, rr);
    float halo = exp(-max(rr - 1.0, 0.0) * (7.0 - 2.0 * kick * G)) * (0.1 + 0.4 * lvl * G + 0.35 * kick * G + 0.3 * snap() + 0.25 * vox() + 0.05 * calm * br);
    float3 hc = lerp(lerp(uC0.rgb, uC1.rgb, 0.5 + 0.5 * dir.y), bandHalo(ang) * 0.5, 0.35);
    float3 col = hc * halo * (1.0 - inside) * 0.6;
    float a = 0.0;
    [branch] if (rr < 1.0 + aa)
    {
        float2 q = p / R;
        q /= max(1.0, length(q));
        float z = sqrt(max(0.0, 1.0 - dot(q, q)));
        float3 n = float3(q, z);
        float swirl = uBF(2) * 0.05 + (0.35 * (uH(2) + uH(3)) * G + 0.25 * snap()) * length(q);
        float3 ns = float3(rot2(swirl, q), z);
        float3 P = ns * (1.25 + 0.3 * uVar.x) + float3(uVar.y * 0.8, -t * 0.22 - uBF(1) * 0.04, t * 0.12 + uVar.z * 0.8);
        float3 w = float3(fbm(P), fbm(P + float3(5.2, 1.3, 2.8)), fbm(P + float3(1.7, 9.2, 4.1)));
        float d = fbm(P * 1.4 + w * (1.3 + 0.9 * mid * G + 0.2 * snap() + 0.4 * uVar.w) + float3(0.0, t * 0.1 + uBF(4) * 0.03, 0.0));
        float cloud = smoothstep(0.0, 0.4, d + 0.12 * q.y + 0.15 * (lvl - 0.3) + 0.08 * bassH() + 0.06 * kick * G + 0.05 * vox());
        float h = saturate(0.5 + 0.55 * q.y + 0.35 * d);
        float3 base = lerp(uC0.rgb * 0.22, uC1.rgb * 0.8, smoothstep(0.0, 0.85, h));
        float3 bright = lerp(uC2.rgb, 1.0, 0.2);
        float3 c = lerp(base, bright, cloud * (0.35 + 0.5 * h));
        c *= 0.45 + 0.55 * max(dot(n, normalize(float3(-0.35, 0.65, 0.68))), 0.0);
        c *= 0.8 + 0.5 * lvl + 0.3 * kick * G + 0.15 * atk * G + 0.15 * snap() + 0.1 * calm * br;
        c += warm() * exp(-dot(q, q) * 3.5) * 0.32 * vox() * (0.6 + 0.4 * cloud);
        float fr = pow(abs(1.0 - z), 2.5);
        c += bright * fr * 0.22;
        if (uCoverOn > 0.5)
        {
            float3 cv = coverAt(q, z) * lerp(0.25, 0.75, pow(abs(z), 0.7));
            float mist = saturate(cloud * 0.7 + fr * 1.4 + 0.15);
            c = lerp(cv, c, mist);
        }
        col += c * inside;
        a = inside;
    }
    return float4(col, a);
}
