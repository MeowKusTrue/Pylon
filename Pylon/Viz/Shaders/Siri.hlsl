#include "Common.hlsli"

float3x3 rotY(float a) { float c = cos(a), s = sin(a); return float3x3(c, 0, s, 0, 1, 0, -s, 0, c); }
float3x3 rotX(float a) { float c = cos(a), s = sin(a); return float3x3(1, 0, 0, 0, c, -s, 0, s, c); }
float3 ribbons(float3 n)
{
    float3 acc = 0.0;
    float hi = (uH(6) + uH(7) + uP(7)) * 0.5 * G;
    [loop] for (int i = 1; i < 7; i++)
    {
        float fi = (float)i;
        float h = uH(i) * G, pp = uP(i) * G, bf = uBF(i);
        float3 ax = normalize(float3(sin(bf * 0.5 + fi * 2.1 + uVar.x * 1.2), cos(bf * 0.37 + fi * 1.3 + uVar.y), sin(bf * 0.29 + fi * 4.2 + uVar.z) + 0.3));
        float d = dot(n, ax);
        d += (0.1 + 0.28 * h + 0.22 * pp) * gnoise(n * (1.2 + 0.22 * fi + 0.35 * uVar.w) + float3(fi * 5.1, bf * 0.8, -bf * 0.5));
        d += (0.05 + 0.1 * h) * sin(dot(n, ax.yzx) * (4.0 + fi * 0.8 + 1.5 * uVar.y) + bf * 2.0);
        d += 0.05 * hi * gnoise(n * 9.0 + float3(0.0, uBF(7) * 3.0, fi));
        d += 0.035 * snap() * sin(dot(n, ax.zxy) * 22.0 + uTime * 7.0 + fi);
        float w = 0.018 + 0.04 * h + 0.05 * pp;
        float core = exp(-d * d / (w * w));
        float tail = w * 0.5 / (abs(d) + w * 0.6);
        acc += bandCol(i) * (core * (0.35 + 1.1 * h + 2.0 * pp) + tail * 0.04 * (0.3 + h + pp));
    }
    return acc / (1.0 + 0.35 * dot(acc, 0.33));
}

float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 p = (fragCoord(pos) - uOrb.xy) / uOrb.z;
    float lvl = uBands.w, kick = uRhythm.x, calm = uRhythm.w;
    float t = uFlow;
    float br = 0.5 + 0.5 * sin(uTime * 1.15);
    float r = length(p), ang = atan2(p.y, p.x);
    float2 dir = float2(cos(ang), sin(ang));
    float R = orbRadius(dir, 0.88) + 0.012 * vox() * sin(ang * 5.0 - uTime * 2.6);
    float rr = r / R, aa = 1.5 / (uOrb.z * R);
    float inside = 1.0 - smoothstep(1.0 - aa, 1.0, rr);
    float3 hc = bandHalo(ang);
    float halo = exp(-max(rr - 1.0, 0.0) * (6.0 - 2.5 * bassP())) * (0.5 + 0.6 * lvl * G + 0.5 * kick * G + 0.45 * snap() + 0.3 * vox() + 0.1 * calm * br);
    float3 col = hc * halo * 0.24 * (1.0 - inside);
    float a = 0.0;
    [branch] if (rr < 1.0 + aa)
    {
        float2 q = p / R;
        q /= max(1.0, length(q));
        float z = sqrt(max(0.0, 1.0 - dot(q, q)));
        float3x3 rot = mul(rotY(t * 0.4), rotX(0.5 * sin(t * 0.13)));
        float3 light = ribbons(mul(rot, float3(q, z))) + 0.22 * ribbons(mul(rot, float3(q, -z)));
        [unroll] for (int b = 0; b < 2; b++)
        {
            float fb = (float)b;
            float2 bp = 0.38 * float2(sin(uBF(b) * 0.7 + fb * 2.5), cos(uBF(b) * 0.53 + fb * 1.7));
            float blob = exp(-dot(q - bp, q - bp) * (6.0 - 2.5 * bassP()));
            light += bandCol(b) * blob * (0.05 + 0.25 * uH(b) * G + 0.6 * uP(b) * G);
        }
        light *= 0.8 + 0.25 * calm * br + 0.3 * snap();
        light += warm() * exp(-dot(q, q) * (5.0 - 1.5 * vox())) * 0.5 * vox();
        light += sparks(q, z, 13.0);
        float fr = pow(abs(1.0 - z), 3.0);
        float3 glass = float3(0.006, 0.007, 0.012) + hc * fr * 0.15;
        float sl = length(q - float2(-0.36, 0.46)) * 3.4;
        float spec = 0.16 * exp(-sl * sl);
        float3 under = glass;
        if (uCoverOn > 0.5)
        {
            float3 cv = coverAt(q, z) * lerp(0.08, 0.45, pow(abs(z), 0.8));
            cv /= 1.0 + dot(light, float3(0.3, 0.5, 0.2)) * 2.5;
            under = cv + glass * 0.6;
        }
        col += (under + light + spec) * inside;
        a = inside;
    }
    return float4(col, a);
}
