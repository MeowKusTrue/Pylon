cbuffer Frame : register(b0)
{
    float2 uRes;
    float uTime;
    float uFlow;
    float3 uOrb;
    float uCoverOn;
    float uGain;
    float3 uPad;
    float4 uBands;
    float4 uRhythm;
    float4 uExtra;
    float4 uVar;
    float4 uDrums;
    float4 uH4[2];
    float4 uP4[2];
    float4 uBF4[2];
    float4 uC0;
    float4 uC1;
    float4 uC2;
    float4 uPal[5];
};

Texture2D uCover : register(t2);
SamplerState uSmp : register(s0);

#define G uGain

float uH(int i) { return uH4[i >> 2][i & 3]; }
float uP(int i) { return uP4[i >> 2][i & 3]; }
float uBF(int i) { return uBF4[i >> 2][i & 3]; }

float gmod(float x, float y) { return x - y * floor(x / y); }
float2 rot2(float a, float2 v) { float c = cos(a), s = sin(a); return float2(c * v.x - s * v.y, s * v.x + c * v.y); }
float2 fragCoord(float4 pos) { return float2(pos.x, uRes.y - pos.y); }

uint3 pcg3(uint3 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    return v;
}
float3 g3(float3 i) { uint3 h = pcg3((uint3)((int3)i + 4096)); return float3(h & 0xffffu) / 32767.5 - 1.0; }
float gnoise(float3 p)
{
    float3 i = floor(p), f = frac(p);
    float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float n000 = dot(g3(i), f);
    float n100 = dot(g3(i + float3(1, 0, 0)), f - float3(1, 0, 0));
    float n010 = dot(g3(i + float3(0, 1, 0)), f - float3(0, 1, 0));
    float n110 = dot(g3(i + float3(1, 1, 0)), f - float3(1, 1, 0));
    float n001 = dot(g3(i + float3(0, 0, 1)), f - float3(0, 0, 1));
    float n101 = dot(g3(i + float3(1, 0, 1)), f - float3(1, 0, 1));
    float n011 = dot(g3(i + float3(0, 1, 1)), f - float3(0, 1, 1));
    float n111 = dot(g3(i + float3(1, 1, 1)), f - float3(1, 1, 1));
    return lerp(lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y), lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y), u.z);
}
float fbm(float3 p)
{
    float s = 0.0, a = 0.5;
    [unroll] for (int i = 0; i < 4; i++) { s += a * gnoise(p); p = p * 2.02 + float3(3.1, 1.7, 5.3); a *= 0.5; }
    return s;
}
float3 ring(float x);
float3 pal(float x)
{
    x = saturate(x);
    float3 c = x < 0.5 ? lerp(uC0.rgb, uC1.rgb, x * 2.0) : lerp(uC1.rgb, uC2.rgb, x * 2.0 - 1.0);
    return lerp(c, ring(x + uTime * 0.015) * lerp(0.3, 1.0, x), 0.55 * uPad.x);
}
float3 ring(float x)
{
    x = frac(x) * 5.0;
    uint i = (uint)floor(x);
    float f = frac(x);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(uPal[i % 5u].rgb, uPal[(i + 1u) % 5u].rgb, f);
}
float snap() { return (uDrums.y + uDrums.z) * G; }
float vox() { return uDrums.w * (1.2 + 0.8 * G); }
float3 warm() { return lerp(uC2.rgb, float3(1.0, 0.72, 0.46), 0.45 * (1.0 - uPad.x)); }
float3 bandCol(int i) { float x = (float)i / 8.0; return lerp(ring(x), ring(x + uExtra.z), uExtra.w * 0.6); }
float3 coverAt(float2 q, float z)
{
    float2 cuv = 0.5 + 0.5 * q * (0.86 + 0.14 * z);
    return pow(abs(uCover.Sample(uSmp, float2(cuv.x, 1.0 - cuv.y)).rgb), 2.2);
}
float bassH() { return (uH(0) + uH(1)) * 0.5 * G; }
float bassP() { return (uP(0) + uP(1)) * 0.5 * G; }
float orbRadius(float2 dir, float base)
{
    float kick = uRhythm.x, pulse = uRhythm.y, calm = uRhythm.w;
    float def = gnoise(float3(dir * 1.1, uBF(0) * 0.6)) * (0.015 + 0.09 * bassH() + 0.05 * bassP())
              + gnoise(float3(dir * 2.3, uBF(2) * 0.8 + 3.0)) * (0.006 + 0.045 * (uH(2) + uH(3) + uP(2)) * 0.5 * G)
              + gnoise(float3(dir * 7.0, uBF(7) * 1.5 + 9.0)) * (0.002 + 0.012 * (uH(7) + uP(7)) * G);
    return base + 0.06 * bassH() + 0.07 * bassP() + 0.03 * kick * G + 0.025 * pulse * G + def + 0.025 * calm * (0.5 + 0.5 * sin(uTime * 1.15));
}
float3 bandHalo(float ang)
{
    float3 hc = 0.0;
    [unroll] for (int i = 0; i < 8; i++)
    {
        float a = uBF(i) * 0.25 + (float)i * 0.785;
        float l = 0.5 + 0.5 * cos(ang - a);
        l *= l;
        hc += bandCol(i) * l * (0.08 + (uH(i) * 0.6 + uP(i)) * G * 0.7);
    }
    return hc;
}
float3 sparks(float2 q, float z, float scale)
{
    float2 g = q * scale + float2(uBF(7) * 0.25, -uBF(6) * 0.18);
    float2 c = floor(g), f = frac(g);
    uint3 h = pcg3(uint3((uint2)((int2)c + 4096), 3u));
    float2 o2 = float2(h.xy & 0xffffu) / 65535.0 * 0.7 + 0.15;
    float tw = 0.5 + 0.5 * sin(uTime * (3.0 + (float)(h.z & 7u)) + (float)(h.x & 63u));
    float m = 1.0 - smoothstep(0.0, 0.09, length(f - o2));
    float on = (float)(((h.z >> 4u) & 255u) < 90u);
    float e = (1.0 * uP(7) + 0.7 * uP(6) + 0.4 * uH(7) + 0.25 * uH(6)) * G;
    return lerp(bandCol(7), 1.0, 0.6) * m * on * tw * e * 4.0 * z;
}
