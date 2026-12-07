sampler2D Input : register(s0);
sampler2D Bands : register(s1);

float4 C0 : register(c0);
float4 C1 : register(c1);
float4 C2 : register(c2);
float4 C3 : register(c3);
float4 C4 : register(c4);
float4 C5 : register(c5);
float4 C6 : register(c6);
float4 C7 : register(c7);
float4 C8 : register(c8);
float4 C9 : register(c9);

static const float TAU = 6.2831853;

float hash11(float p)
{
    return frac(sin(p * 127.1 + 311.7) * 43758.5453);
}

float hash21(float2 p)
{
    return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
}

float hash31(float3 p)
{
    return frac(sin(dot(p, float3(12.9898, 78.233, 37.719))) * 43758.5453);
}

float2 hash22(float2 p)
{
    float n = sin(dot(p, float2(127.1, 311.7)));
    return frac(float2(262144.0, 32768.0) * n);
}

float vnoise(float2 p)
{
    float2 i = floor(p);
    float2 f = p - i;
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = hash21(i);
    float b = hash21(i + float2(1, 0));
    float c = hash21(i + float2(0, 1));
    float d = hash21(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float grad2(float2 cell, float2 d)
{
    return dot(hash22(cell) * 2.0 - 1.0, d);
}

float simplex2(float2 p)
{
    float2 i = floor(p + (p.x + p.y) * 0.3660254);
    float2 a = p - i + (i.x + i.y) * 0.2113249;
    float2 o = a.x > a.y ? float2(1, 0) : float2(0, 1);
    float2 b = a - o + 0.2113249;
    float2 c = a - 1.0 + 0.4226498;
    float3 h = max(0.5 - float3(dot(a, a), dot(b, b), dot(c, c)), 0.0);
    h = h * h;
    h = h * h;
    float3 n = h * float3(grad2(i, a), grad2(i + o, b), grad2(i + 1.0, c));
    return dot(n, 70.0);
}

float grad3(float3 cell, float3 d)
{
    float3 g = float3(hash31(cell), hash31(cell + 17.3), hash31(cell + 41.7)) * 2.0 - 1.0;
    return dot(g, d);
}

float simplex3(float3 p)
{
    float3 i = floor(p + dot(p, 0.3333333));
    float3 a = p - i + dot(i, 0.1666667);
    float3 g = step(a.yzx, a.xyz);
    float3 l = 1.0 - g;
    float3 o1 = min(g, l.zxy);
    float3 o2 = max(g, l.zxy);
    float3 b = a - o1 + 0.1666667;
    float3 c = a - o2 + 0.3333333;
    float3 d = a - 0.5;
    float4 h = max(0.6 - float4(dot(a, a), dot(b, b), dot(c, c), dot(d, d)), 0.0);
    h = h * h;
    h = h * h;
    float4 n = h * float4(grad3(i, a), grad3(i + o1, b), grad3(i + o2, c), grad3(i + 1.0, d));
    return dot(n, 32.0);
}

float fbm(float2 p)
{
    float s = 0.0;
    float a = 0.5;
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        s += a * vnoise(p);
        p = p * 2.03 + 17.1;
        a *= 0.5;
    }
    return s;
}

float3 pal(float t)
{
    t = saturate(t);
    return lerp(lerp(C4.rgb, C2.rgb, saturate(t * 2.0)), C3.rgb, saturate(t * 2.0 - 1.0));
}

float band(float k)
{
    return tex2Dlod(Bands, float4((k + 0.5) / 64.0, 0.5, 0, 0)).r;
}

float bandAt(float x)
{
    return tex2Dlod(Bands, float4(saturate(x), 0.5, 0, 0)).r;
}

float3 tonemap(float3 c)
{
    return 1.0 - exp(-c * 1.35);
}

float4 finish(float3 c, float2 uv)
{
    c = pow(tonemap(max(c, 0.0)), 0.4545);
    c += (hash21(uv * C0.zw) - 0.5) / 255.0;
    c = saturate(c);
    float a = max(c.r, max(c.g, c.b));
    return float4(c, a);
}
