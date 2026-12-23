// Drift: every pixel becomes a grain of sand that lifts into a drifting cloud and lands as part of the new picture.
// After skwd-paper's sand transitions (MIT, (c) liixini) and skwd-wall's previews.

uint MixBits(uint x)
{
    x ^= x >> 16; x *= 0x7feb352du;
    x ^= x >> 15; x *= 0x846ca68bu;
    x ^= x >> 16;
    return x;
}
float Chance(uint id, uint salt) { return MixBits(id * 0x9e3779b9u + salt * 0x85ebca6bu) / 4294967296.0; }

// The grains lift from left to right, gather in a cloud that drifts across a darkened screen,
// take on the new picture's colors, and settle into it.
float DriftLift(float2 uvp, float h) { return (uvp.x * 0.6 + h * 0.4) * 0.22; }
float DriftLand(float2 uvp, float h) { return 0.66 + uvp.x * 0.22 + h * 0.1; }

struct Grain
{
    float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
    float Alpha : TEXCOORD1;
    float Bright : TEXCOORD2;
    float Mix : TEXCOORD3;
};

static const float2 Corners[6] = { float2(-0.5, -0.5), float2(0.5, -0.5), float2(-0.5, 0.5), float2(-0.5, 0.5), float2(0.5, -0.5), float2(0.5, 0.5) };

Grain Hidden(float2 uv)
{
    Grain g;
    g.Position = float4(2, 2, 0, 1);
    g.Uv = uv; g.Alpha = 0; g.Bright = 1; g.Mix = 0;
    return g;
}

Grain Place(float2 at, float2 size, float2 off, float2 uvp, float bright, float mix, float alpha)
{
    Grain g;
    float2 world = at + off * size;
    g.Position = float4(world.x / Res.x * 2.0 - 1.0, 1.0 - world.y / Res.y * 2.0, 0, 1);
    g.Uv = uvp + off * (1.15 / Grid);
    g.Alpha = alpha; g.Bright = bright; g.Mix = mix;
    return g;
}

Grain Grains(uint vertex : SV_VertexID)
{
    int gw = (int)Grid.x;
    uint id = vertex / 6;
    float2 off = Corners[vertex % 6];
    float2 uvp = (float2(id % gw, id / gw) + 0.5) / Grid;
    float h = Chance(id, 1);
    float lift = DriftLift(uvp, h), land = DriftLand(uvp, h);
    if (Progress <= lift || Progress >= land) return Hidden(uvp);
    float h2 = Chance(id, 2), h3 = Chance(id, 3), h4 = Chance(id, 4);
    float drift = Smooth(saturate(Progress / 0.8));
    float2 middle = Res * float2(lerp(0.36, 0.56, drift), lerp(0.47, 0.5, drift));
    // A long cloud, thicker in the middle, leaning a little and breathing as it goes.
    float a = h3 * TAU, r = pow(h2, 0.7);
    float2 e = float2(cos(a) * 0.36 * Res.x, sin(a) * 0.16 * Res.y) * r * (0.85 + 0.15 * sin(Progress * 6.0 + h * TAU));
    float lean = -0.22;
    e = float2(e.x * cos(lean) - e.y * sin(lean), e.x * sin(lean) + e.y * cos(lean));
    float2 spot = middle + e + float2(sin(Progress * 9.0 + h * TAU), cos(Progress * 7.0 + h2 * TAU)) * Res.y * 0.02;
    float up = Smooth(saturate((Progress - lift) / 0.2));
    float down = Smooth(saturate((Progress - (land - 0.2)) / 0.2));
    float2 home = uvp * Res;
    float2 p = lerp(lerp(home, spot, up), home, down);
    float mix = smoothstep(0.36, 0.56, Progress + (h - 0.5) * 0.08);
    float aloft = up * (1.0 - down);
    return Place(p, Res / Grid * 1.15 * lerp(1.0, 0.5, aloft), off, uvp, lerp(1.0, 1.1 + 0.9 * h4, aloft), mix, 1.0);
}

float4 GrainColor(Grain input) : SV_Target
{
    if (input.Alpha < 0.004) discard;
    float2 uv = saturate(input.Uv);
    float k = saturate(input.Mix);
    float3 rgb = k < 0.001 ? A(uv).rgb : k > 0.999 ? B(uv).rgb : lerp(A(uv).rgb, B(uv).rgb, k);
    return float4(rgb * input.Bright, input.Alpha);
}

// What is left in place: the old picture until a grain lifts off, the new one once it has landed.
float4 SandBase(VsOut input) : SV_Target
{
    float2 uvp = input.Uv;
    uint id = (uint)(min(floor(uvp.y * Grid.y), Grid.y - 1.0) * Grid.x + min(floor(uvp.x * Grid.x), Grid.x - 1.0));
    float h = Chance(id, 1);
    float lift = DriftLift(uvp, h), land = DriftLand(uvp, h);
    if (Progress <= lift) return A(uvp);
    if (Progress >= land) return B(uvp);
    // The screen goes dark, then the new picture's own color seeps in behind the cloud.
    float dark = smoothstep(lift, lift + 0.1, Progress);
    float3 ground = lerp(A(uvp).rgb, float3(0.02, 0.02, 0.025), dark);
    return float4(lerp(ground, B(uvp).rgb * 0.35, smoothstep(0.5, 0.8, Progress)), 1);
}
