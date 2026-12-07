#include "Post.hlsli"

float3 s(float2 uv, float2 d) { return uTex.Sample(uSmp, uv + d * uTexel).rgb; }

float4 main(V2P i) : SV_Target
{
    float3 c = (s(i.uv, float2(-1, 1)) + s(i.uv, float2(1, 1)) + s(i.uv, float2(-1, -1)) + s(i.uv, float2(1, -1)))
             + (s(i.uv, float2(0, 1)) + s(i.uv, float2(-1, 0)) + s(i.uv, float2(1, 0)) + s(i.uv, float2(0, -1))) * 2.0
             + s(i.uv, float2(0, 0)) * 4.0;
    return float4(c / 16.0, 1.0);
}
