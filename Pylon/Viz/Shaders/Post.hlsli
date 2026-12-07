cbuffer Post : register(b1)
{
    float2 uTexel;
    float uPre;
    float uThresh;
    float2 uRes;
    float uBloomK;
    float uExp;
    float4 uOrb;
    float4 uText;
    float4 uBg0;
    float4 uBg1;
};

Texture2D uTex : register(t0);
Texture2D uBloom : register(t1);
SamplerState uSmp : register(s0);

struct V2P { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
