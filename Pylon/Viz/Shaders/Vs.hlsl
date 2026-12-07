#include "Post.hlsli"

V2P main(uint id : SV_VertexID)
{
    float2 p = float2((id << 1) & 2, id & 2);
    V2P o;
    o.uv = p;
    o.pos = float4(p.x * 2.0 - 1.0, 1.0 - p.y * 2.0, 0.0, 1.0);
    return o;
}
