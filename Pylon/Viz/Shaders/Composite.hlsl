#include "Post.hlsli"

float sdBox(float2 p, float2 b) { float2 d = abs(p) - b; return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0); }
float3 aces(float3 x) { return saturate(x * (2.51 * x + 0.03) / (x * (2.43 * x + 0.59) + 0.14)); }
float h12(float2 p)
{
    uint2 q = (uint2)((int2)p + 8192) * uint2(1597334673u, 3812015801u);
    uint n = (q.x ^ q.y) * 1597334673u;
    return (float)n / 4294967295.0;
}

float4 main(V2P i) : SV_Target
{
    float2 fc = float2(i.pos.x, uRes.y - i.pos.y);
    float4 sc = uTex.Sample(uSmp, i.uv);
    float3 bl = uBloom.Sample(uSmp, i.uv).rgb;
    if (uBg0.w > 0.5) return float4(pow(aces(sc.rgb * uExp), 1.0 / 2.2), sc.a);
    float2 p = (fc - uOrb.xy) / uRes.y;
    float3 bg = uBg0.rgb + uBg1.rgb * (exp(-dot(p, p) * 2.5) + 0.25 * exp(-dot(p, p) * 0.4));
    float3 col = bg * (1.0 - sc.a) + sc.rgb + bl * uBloomK;
    float2 tc = (uText.xy + uText.zw) * 0.5, th = (uText.zw - uText.xy) * 0.5;
    float sd = sdBox(fc - tc, th);
    float plate = 1.0 - smoothstep(-uRes.y * 0.02, uRes.y * 0.16, sd);
    col *= 1.0 - (uBg1.w > 1.1 ? 0.0 : 0.62) * plate;
    float2 v = i.uv - 0.5;
    col *= 1.0 - 0.45 * dot(v, v);
    col = aces(col * uExp);
    col = pow(col, 1.0 / 2.2);
    float lum = dot(col, float3(0.2126, 0.7152, 0.0722));
    if (uBg1.w > 1.1) col = (1.0 - smoothstep(0.38, 1.02, lum)) * (1.0 - 0.7 * plate);
    else if (uBg1.w < -0.5) col = lerp(0.04, 1.0, smoothstep(0.22, 1.0, lum));
    col += (h12(fc) + h12(fc + float2(17.0, 31.0)) - 1.0) / 255.0;
    return float4(col, 1.0);
}
