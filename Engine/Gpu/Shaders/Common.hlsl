// Shared by every GPU transition. The two pictures are the same size as the target.
// Several effects follow skwd-paper's transitions (MIT, (c) liixini), some of which come from gl-transitions (MIT);
// see THIRD-PARTY-NOTICES.md.

cbuffer Frame : register(b0)
{
    float2 Res;       // Target size in pixels.
    float Progress;   // 0 to 1.
    float Alpha;      // Only for the pass that puts the frame on screen.
    float4 Accent;    // The glow color, from the picture or the settings.
    float4 Light;     // The picture's lightest color.
    float2 Grid;      // Sand: grains across and down.
    int Style;        // Unused: kept so the layout matches the C# side.
    int PidBase;      // Unused, likewise.
    float Seed;       // 0 to 1, different each time.
    float3 Subject;   // The middle of the subject in uv, and 1 when there is a subject.
    float4 Bounds;    // The box round the subject in uv: left, top, right, bottom.
};

Texture2D OldPicture : register(t0);
Texture2D NewPicture : register(t1);
Texture2D SubjectMask : register(t2); // 1 inside the subject; only for the styles that trace it.
SamplerState Edge : register(s0);

static const float PI = 3.14159265358979;
static const float TAU = 6.2831853;

struct VsOut
{
    float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
};

// One triangle that covers the screen. The top left is (0, 0).
VsOut Full(uint id : SV_VertexID)
{
    VsOut result;
    float x = (float)(id / 2) * 4.0 - 1.0;
    float y = (float)(id % 2) * 4.0 - 1.0;
    result.Position = float4(x, y, 0, 1);
    result.Uv = float2(x * 0.5 + 0.5, 0.5 - y * 0.5);
    return result;
}

float4 A(float2 uv) { return float4(OldPicture.SampleLevel(Edge, uv, 0).rgb, 1); }
float4 B(float2 uv) { return float4(NewPicture.SampleLevel(Edge, uv, 0).rgb, 1); }
float Mod(float x, float y) { return x - y * floor(x / y); }
float2 Mod(float2 x, float y) { return x - y * floor(x / y); }
float3 Mod(float3 x, float y) { return x - y * floor(x / y); }
float Rand(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
float2 Hash2(float2 p) { return frac(sin(float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)))) * 43758.5453); }
float Noise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
}
float Smooth(float t) { return t * t * (3.0 - 2.0 * t); }

// The very first and last frames are exactly the pictures, whatever the effect does in between.
float4 KeepOld(VsOut input) : SV_Target { return A(input.Uv); }
float4 KeepNew(VsOut input) : SV_Target { return B(input.Uv); }

// Puts a finished frame on screen, faded and premultiplied for the window.
float4 Show(VsOut input) : SV_Target
{
    return float4(OldPicture.SampleLevel(Edge, input.Uv, 0).rgb * Alpha, Alpha);
}
