#include "Post.hlsli"

float3 s(float2 uv, float2 d) { return uTex.Sample(uSmp, uv + d * uTexel).rgb; }

float4 main(V2P i) : SV_Target
{
    float3 c = s(i.uv, float2(0, 0)) * 0.125
        + (s(i.uv, float2(-2, 2)) + s(i.uv, float2(2, 2)) + s(i.uv, float2(-2, -2)) + s(i.uv, float2(2, -2))) * 0.03125
        + (s(i.uv, float2(0, 2)) + s(i.uv, float2(-2, 0)) + s(i.uv, float2(2, 0)) + s(i.uv, float2(0, -2))) * 0.0625
        + (s(i.uv, float2(-1, 1)) + s(i.uv, float2(1, 1)) + s(i.uv, float2(-1, -1)) + s(i.uv, float2(1, -1))) * 0.125;
    if (uPre > 0.5)
    {
        float b = max(c.r, max(c.g, c.b));
        float knee = uThresh * 0.5;
        float q = clamp(b - uThresh + knee, 0.0, 2.0 * knee);
        q = q * q / (4.0 * knee + 1e-5);
        c *= max(q, b - uThresh) / max(b, 1e-5);
    }
    return float4(c, 1.0);
}
