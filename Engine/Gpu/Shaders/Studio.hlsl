// Staged transitions: cut-outs, a paper heart, a relay of crops, spinning slats and a walk past columns.
// After skwd-paper's Studio transitions (MIT, (c) liixini); the lighting model follows three.js (MIT).
// Instead of skwd's baked environment map, the sky here is a simple gradient with one soft sun.

static const float STUDIO_FIRST = 0.015;
static const float STUDIO_LAST = 0.985;
static const float3 IVORY = float3(0.94509804, 0.92156863, 0.86274510);
static const float3 INK = float3(0.12549020, 0.12549020, 0.11764706);

float Span(float t, float2 interval) { return saturate((t - interval.x) / (interval.y - interval.x)); }
float Ease(float t) { float p = saturate(t); return p < 0.5 ? 4.0 * p * p * p : 1.0 - pow(-2.0 * p + 2.0, 3.0) * 0.5; }
float Out(float t) { return 1.0 - pow(1.0 - saturate(t), 3.0); }
float Settle(float t)
{
    float p = saturate(t);
    return p < 0.72 ? Out(p / 0.72) * 1.025 : lerp(1.025, 1.0, Ease((p - 0.72) / 0.28));
}
float Pulse(float t, float3 interval) { return t < interval.y ? Out(Span(t, interval.xy)) : 1.0 - Ease(Span(t, interval.yz)); }
float2 Turn(float2 p, float angle) { float c = cos(angle), s = sin(angle); return float2(c * p.x - s * p.y, s * p.x + c * p.y); }
float2 Camera(float2 uv, float scale, float2 offset) { return (uv - 0.5 - offset) / scale + 0.5; }
float4 OldThrough(float2 uv, float scale, float2 offset) { return A(Camera(uv, scale, offset)); }
float4 NewThrough(float2 uv, float scale, float2 offset) { return B(Camera(uv, scale, offset)); }
float3 Mono(float3 color, float contrast) { return saturate((dot(color, float3(0.2126, 0.7152, 0.0722)) - 0.5) * contrast + 0.5); }
float4 Over(float4 below, float4 above, float alpha) { return lerp(below, above, saturate(alpha)); }

// ---- The 3D world ----
static const float WORLD_HEIGHT = 6.0;
static const float HALF_FOV = PI / 9.0;
static const float NEAR = 0.05;
static const float FAR = 100.0;
static const float TINY = 0.000001;
static const float DIELECTRIC = 0.04;
static const float MIN_ROUGHNESS = 0.0525;

// Columns are given as in GLSL, so that mul(M, v) is GLSL's M * v.
float3x3 Columns(float3 c0, float3 c1, float3 c2) { return transpose(float3x3(c0, c1, c2)); }

float WorldEase(float t) { float p = saturate(t); return p < 0.5 ? 8.0 * pow(p, 4.0) : 1.0 - pow(-2.0 * p + 2.0, 4.0) * 0.5; }
float Bell(float t, float3 interval) { return t < interval.y ? 1.0 - pow(1.0 - Span(t, interval.xy), 4.0) : 1.0 - WorldEase(Span(t, interval.yz)); }

float3x3 Rotation(float3 angle)
{
    float3 c = cos(angle), s = sin(angle);
    float3x3 x = Columns(float3(1, 0, 0), float3(0, c.x, s.x), float3(0, -s.x, c.x));
    float3x3 y = Columns(float3(c.y, 0, -s.y), float3(0, 1, 0), float3(s.y, 0, c.y));
    float3x3 z = Columns(float3(c.z, s.z, 0), float3(-s.z, c.z, 0), float3(0, 0, 1));
    return mul(mul(x, y), z);
}

float3 Ray(float2 uv)
{
    float distance = WORLD_HEIGHT * 0.5 / tan(HALF_FOV);
    return normalize(float3((uv.x - 0.5) * WORLD_HEIGHT * Res.x / Res.y, (0.5 - uv.y) * WORLD_HEIGHT, -distance));
}

// The normal and the distance to a box around the origin, or FAR.
float4 Box(float3 origin, float3 ray, float3 half)
{
    float3 direction = (ray >= 0) * 2.0 - 1.0;
    float3 inverse = direction / max(abs(ray), TINY);
    float3 first = (-half - origin) * inverse, last = (half - origin) * inverse;
    float3 nearFace = min(first, last), farFace = max(first, last);
    float enter = max(max(nearFace.x, nearFace.y), nearFace.z);
    float leave = min(min(farFace.x, farFace.y), farFace.z);
    if (leave < max(enter, NEAR)) return float4(0, 0, 0, FAR);
    bool inside = enter < NEAR;
    float distance = inside ? leave : enter;
    float3 face = inside ? farFace : nearFace;
    float3 normal = 0;
    if (face.x == distance) normal.x = direction.x;
    else if (face.y == distance) normal.y = direction.y;
    else normal.z = direction.z;
    return float4(inside ? normal : -normal, distance);
}

float Plane(float3 origin, float3 ray, float2 size)
{
    if (abs(ray.z) < TINY) return FAR;
    float distance = -origin.z / ray.z;
    float2 p = origin.xy + ray.xy * distance;
    return distance >= NEAR && all(abs(p) <= size * 0.5) ? distance : FAR;
}

float3 ToLinear(float3 c) { return lerp(pow((c + 0.055) / 1.055, 2.4), c / 12.92, (float3)(c <= 0.04045)); }

float3 ToScreen(float3 color)
{
    float3x3 input = Columns(float3(0.59719, 0.07600, 0.02840), float3(0.35458, 0.90834, 0.13383), float3(0.04823, 0.01566, 0.83777));
    float3x3 output = Columns(float3(1.60475, -0.10208, -0.00327), float3(-0.53108, 1.10813, -0.07276), float3(-0.07367, -0.00605, 1.07602));
    float3 v = mul(input, color * (1.12 / 0.6));
    float3 numerator = v * (v + 0.0245786) - 0.000090537;
    float3 denominator = v * (0.983729 * v + 0.4329510) + 0.238081;
    v = saturate(mul(output, numerator / denominator));
    return lerp(1.055 * pow(v, 1.0 / 2.4) - 0.055, v * 12.92, (float3)(v <= 0.0031308));
}

static const float3 SKY = float3(0.863157, 0.887923, 1.0);
static const float3 GROUND = float3(0.015996, 0.014444, 0.023153);

// A bright studio: a sky above, a dark floor, and a soft sun that blurs with roughness.
float3 Radiance(float3 direction, float roughness)
{
    float up = saturate(direction.y * 0.5 + 0.5);
    float3 sky = lerp(GROUND * 4.0, SKY * 1.3, smoothstep(0.25, 0.75, up));
    float3 sun = normalize(float3(-0.45, 0.65, 0.6));
    float sharpness = lerp(900.0, 3.0, saturate(roughness));
    float lobe = pow(saturate(dot(direction, sun)), sharpness) * lerp(9.0, 0.6, saturate(roughness));
    return sky + lobe;
}

float2 Dfg(float dotView, float roughness)
{
    float4 response = roughness * float4(-1.0, -0.0275, -0.572, 0.022) + float4(1.0, 0.0425, 1.04, -0.04);
    float grazing = min(response.x * response.x, exp2(-9.28 * dotView)) * response.x + response.y;
    return float2(-1.04, 1.04) * grazing + response.zw;
}

float3 Reflection(float3 normal, float3 view, float roughness)
{
    return Radiance(normalize(lerp(reflect(-view, normal), normal, roughness * roughness)), roughness);
}

float3 Indirect(float3 normal, float3 view, float3 diffuse, float3 specular, float roughness)
{
    float2 response = Dfg(saturate(dot(normal, view)), roughness);
    float3 single = specular * response.x + response.y;
    float missing = 1.0 - response.x - response.y;
    float3 average = specular + (1.0 - specular) * 0.047619;
    float3 multiple = single * average / (1.0 - missing * average) * missing;
    float3 total = single + multiple;
    float3 residual = diffuse * (1.0 - max(max(total.r, total.g), total.b));
    return Reflection(normal, view, roughness) * single + (multiple + residual) * Radiance(normal, 1.0);
}

float3 Specular(float3 normal, float3 view, float3 light, float3 specular, float roughness)
{
    float3 halfway = normalize(light + view);
    float dl = max(dot(normal, light), 0.0), dv = max(dot(normal, view), 0.0), dh = max(dot(normal, halfway), 0.0), dvh = max(dot(view, halfway), 0.0);
    float a2 = roughness * roughness * roughness * roughness;
    float fresnel = exp2((-5.55473 * dvh - 6.98316) * dvh);
    float visibility = 0.5 / max(dv * sqrt(a2 + (1.0 - a2) * dl * dl) + dl * sqrt(a2 + (1.0 - a2) * dv * dv), TINY);
    float d = dh * dh * (a2 - 1.0) + 1.0;
    return lerp(specular, 1.0, fresnel) * visibility * (a2 / (PI * d * d));
}

static const float3 LIGHT_AT[3] = { float3(-3, 5, 6), float3(5, 0, 3), float3(0, -4, 2) };
static const float3 LIGHT_COLOR[3] = { float3(1, 1, 1), float3(0.462077, 0.597202, 1.0), float3(1.0, 0.871367, 0.610496) };
static const float LIGHT_POWER[3] = { 4.0, 3.0, 2.0 };

// finish: roughness, metalness, clear coat.
float3 Material(float3 normal, float3 view, float3 color, float3 finish)
{
    float3 linearColor = ToLinear(color);
    float3 diffuse = linearColor * (1.0 - finish.y);
    float3 specular = lerp(DIELECTRIC, linearColor, finish.y);
    float roughness = max(finish.x, MIN_ROUGHNESS);
    float3 shaded = lerp(GROUND, SKY, dot(normal, float3(0, 1, 0)) * 0.5 + 0.5) * 2.0 * diffuse / PI;
    float3 coat = 0;
    [unroll] for (int i = 0; i < 3; i++)
    {
        float3 light = normalize(LIGHT_AT[i]);
        float3 incident = LIGHT_COLOR[i] * LIGHT_POWER[i] * max(dot(normal, light), 0.0);
        shaded += incident * (diffuse / PI + Specular(normal, view, light, specular, roughness));
        coat += incident * Specular(normal, view, light, DIELECTRIC, MIN_ROUGHNESS);
    }
    shaded += Indirect(normal, view, diffuse, specular, roughness);
    float dv = max(dot(normal, view), 0.0);
    float2 response = Dfg(dv, MIN_ROUGHNESS);
    coat += Reflection(normal, view, MIN_ROUGHNESS) * (DIELECTRIC * response.x + response.y);
    float coatFresnel = lerp(DIELECTRIC, 1.0, exp2((-5.55473 * dv - 6.98316) * dv));
    return ToScreen(shaded * (1.0 - finish.z * coatFresnel) + coat * finish.z);
}

// ---- Photo cutout: a scalloped frame holds the old picture in black and white, then the new one in color. ----
float4 PhotoCutout(VsOut input) : SV_Target
{
    float t = Progress;
    float2 uv = input.Uv;
    if (t <= STUDIO_FIRST) return A(uv);
    if (t >= STUDIO_LAST) return B(uv);
    const float3 blue = float3(0.72549020, 0.78431373, 1.0);
    float enter = Ease(Span(t, float2(0.025, 0.17)));
    float shift = Settle(Span(t, float2(0.32, 0.44)));
    float release = Ease(Span(t, float2(0.68, 0.965)));
    float media = Ease(Span(t, float2(0.31, 0.37)));
    float colour = Ease(Span(t, float2(0.51, 0.57)));
    float unit = min(Res.x, Res.y);
    float2 p = uv * Res;
    float4 result = Over(A(uv), float4(IVORY, 1), enter);
    if (p.x >= Res.x * (1.0 - media)) result = Over(result, float4(blue, 1), enter);
    if (p.y >= Res.y * (1.0 - colour)) result = Over(result, float4(Accent.rgb, 1), enter);
    float radius = lerp(unit * 0.455, length(Res), release);
    float2 center = float2(Res.x * (0.44 + 0.12 * shift) * (1.0 - release) + Res.x * 0.5 * release,
                           Res.y * (0.52 - 0.04 * shift) * (1.0 - release) + Res.y * 0.5 * release);
    float rotation = (-0.095 + 0.155 * shift) * (1.0 - release) * enter;
    float2 scale = float2(lerp(1.0, Res.x / unit * 0.79, enter) * (1.0 - 0.035 * shift) * (1.0 - release) + release, lerp(1.0, 0.97, enter));
    float2 shape = Turn(p - center, -rotation) / scale;
    float edge = radius * (1.0 + 0.075 * cos(atan2(shape.y, shape.x) * 12.0));
    float signedEdge = length(shape) - edge;
    float soft = max(fwidth(signedEdge), 0.0001);
    float coverage = 1.0 - smoothstep(-soft, soft, signedEdge);
    if (coverage > 0.0)
    {
        float2 crop = float2((-0.025 + 0.045 * shift) * enter * (1.0 - release), 0.015 * enter * (1.0 - release));
        float4 outside = result;
        float4 oldImage = OldThrough(uv, 1.0 + 0.11 * enter, crop);
        float4 inside = Over(oldImage, float4(Mono(oldImage.rgb, 1.3), 1), enter);
        if (p.x >= Res.x * (1.0 - media)) inside = float4(Mono(NewThrough(uv, lerp(1.11, 1.0, release), crop).rgb, 1.25), 1);
        if (p.y >= Res.y * (1.0 - colour)) inside = NewThrough(uv, lerp(1.11, 1.0, release), crop);
        result = Over(outside, inside, coverage);
    }
    return Over(result, B(uv), Ease(Span(t, float2(0.91, 0.985))));
}

// ---- Crop relay: the screen splits, and a strip carries the new picture across. ----
// Played mirrored at random, so the strip comes from either side and runs high or low; the pictures themselves stay the right way round.
float2 Mirror(float2 uv, float2 flip) { return lerp(uv, 1.0 - uv, flip); }
float4 OldMirrored(float2 uv, float scale, float2 offset, float2 flip) { return A(Mirror(Camera(uv, scale, offset), flip)); }
float4 NewMirrored(float2 uv, float scale, float2 offset, float2 flip) { return B(Mirror(Camera(uv, scale, offset), flip)); }

float4 CropRelay(VsOut input) : SV_Target
{
    float t = Progress;
    if (t <= STUDIO_FIRST) return A(input.Uv);
    if (t >= STUDIO_LAST) return B(input.Uv);
    float2 flip = float2(Seed < 0.5 ? 1.0 : 0.0, frac(Seed * 7.13) < 0.5 ? 1.0 : 0.0);
    float lane = lerp(0.16, 0.34, frac(Seed * 3.71));
    float2 uv = Mirror(input.Uv, flip);
    float enter = Settle(Span(t, float2(0.04, 0.27)));
    float reframe = Settle(Span(t, float2(0.36, 0.5)));
    float breath = Ease(Span(t, float2(0.55, 0.68)));
    float release = Ease(Span(t, float2(0.73, 0.97)));
    float presence = Ease(Span(t, float2(0.04, 0.23))) * (1.0 - release);
    float seam = Res.x * lerp(1.0, 0.5, enter) * (1.0 - release);
    float scale = 1.0 + presence * (0.075 + 0.09 * reframe - 0.025 * breath);
    float align = 1.0 - Ease(Span(t, float2(0.19, 0.29)));
    float offset = presence * (0.045 * align - 0.025 * reframe + 0.008 * breath);
    float2 camera = float2(offset, -0.018 * presence * reframe);
    float2 p = uv * Res;
    float4 result = p.x >= seam ? NewMirrored(uv, scale, float2(-camera.x, camera.y), flip) : OldMirrored(uv, scale, camera, flip);
    if (abs(p.x - seam) <= 0.5) result = Over(result, float4(IVORY, 1), presence * 0.55);
    if (t > 0.29 && t < 0.73)
    {
        float carry = Settle(Span(t, float2(0.29, 0.49)));
        float handoff = Ease(Span(t, float2(0.49, 0.57)));
        float depart = Ease(Span(t, float2(0.59, 0.73)));
        float2 size = Res * float2(0.64, 0.48);
        float2 origin = float2(lerp(-size.x, Res.x * 0.18, carry) + depart * Res.x * 1.15, Res.y * lane);
        if (all(p >= origin) && all(p < origin + size))
        {
            float2 crop = float2((origin.x + size.x * 0.5 - Res.x * 0.5) / Res.x, 0.035);
            result = p.x < origin.x + size.x * handoff ? NewMirrored(uv, 1.22, crop, flip) : OldMirrored(uv, 1.22, crop, flip);
        }
    }
    return result;
}

// ---- Spinning slats: the picture splits into slats that turn over to the new one. ----
float4 SpinningSlats(VsOut input) : SV_Target
{
    const int count = 12;
    const float depth = 0.045;
    const float faceOffset = depth * 0.5 + 0.001;
    const float3 split3 = float3(0.075, 0.31, 0.87);
    float t = Progress;
    float2 uv = input.Uv;
    if (t <= split3.x) return A(uv);
    if (t >= split3.z) return B(uv);
    float width = WORLD_HEIGHT * Res.x / Res.y;
    float slatWidth = width / count;
    float split = Bell(t, split3);
    float turn = WorldEase(Span(t, float2(0.18, 0.84)));
    float lift = sin(PI * Span(t, split3.xz));
    float drift = sin(PI * Span(t, float2(0.15, 0.86)));
    float3x3 assembly = Rotation(float3(-0.17 * lift, PI * turn, 0.12 * drift));
    float3 position = float3(width * 0.075 * sin(2.0 * PI * Span(t, float2(0.12, 0.84))) * split, 0.13 * lift, 0.18 * lift);
    float3 camera = float3(0, 0, WORLD_HEIGHT * 0.5 / tan(HALF_FOV) + faceOffset + 0.37 * split);
    float3 ray = Ray(uv);
    float3 origin = mul(transpose(assembly), camera - position);
    float3 direction = mul(transpose(assembly), ray);
    float nearest = FAR;
    float3 normal = 0;
    // Between the slats, a dim, soft copy of the wallpapers rather than a bright blank.
    float3 color = 0;
    [unroll] for (int k = 0; k < 9; k++)
    {
        float2 at = saturate(uv + (float2(k % 3, k / 3) - 1.0) * float2(0.018, 0.032));
        color += lerp(A(at).rgb, B(at).rgb, turn);
    }
    float2 fromMiddle = uv - 0.5;
    color *= (0.26 - 0.18 * dot(fromMiddle, fromMiddle)) / 9.0;
    bool edge = false;
    [loop] for (int i = 0; i < count; i++)
    {
        float slat = i;
        float home = (slat + 0.5) * slatWidth - width * 0.5;
        float phase = (slat - (count - 1) * 0.5) / (count - 1);
        float spin = WorldEase(Span(t, float2(0.12, 0.76) + slat * 0.008));
        float3 center = float3(home * (1.0 + 0.24 * split), sin(slat * 2.35) * 0.11 * split, sin(slat * 1.89) * 0.2 * split);
        float3x3 rotation = Rotation(float3(phase * 0.14 * split, 2.0 * PI * spin, phase * 0.085 * split));
        float3 localOrigin = mul(transpose(rotation), origin - center);
        float3 localRay = mul(transpose(rotation), direction);
        float4 body = Box(localOrigin, localRay, float3(slatWidth, WORLD_HEIGHT, depth) * 0.5);
        if (body.w < nearest) { nearest = body.w; normal = mul(mul(assembly, rotation), body.xyz); edge = true; }
        float side = localRay.z < 0.0 ? 1.0 : -1.0;
        float face = Plane(localOrigin - float3(0, 0, side * faceOffset), localRay, float2(slatWidth, WORLD_HEIGHT));
        if (face < nearest)
        {
            nearest = face;
            float2 hit = localOrigin.xy + localRay.xy * face;
            float2 at = float2((slat + hit.x / slatWidth + 0.5) / count, 0.5 - hit.y / WORLD_HEIGHT);
            color = side > 0.0 ? A(at).rgb : B(float2(1.0 - at.x, at.y)).rgb;
            edge = false;
        }
    }
    if (edge) color = Material(normal, -ray, float3(233, 228, 216) / 255.0, float3(0.28, 0.05, 0.32));
    return float4(color, 1);
}

// ---- Sunlit arcade: the camera walks from one picture to the next past a row of columns. ----
struct Hit { float Distance; float3 Normal; int Surface; };

void Solid(float3 origin, float3 ray, float3 size, int surface, inout Hit nearest)
{
    float4 hit = Box(origin, ray, size * 0.5);
    if (hit.w >= nearest.Distance) return;
    nearest.Distance = hit.w; nearest.Normal = hit.xyz; nearest.Surface = surface;
}

float4 SunlitArcade(VsOut input) : SV_Target
{
    float t = Progress;
    float2 uv = input.Uv;
    if (t <= 0.0) return A(uv);
    if (t >= 1.0) return B(uv);
    float width = WORLD_HEIGHT * Res.x / Res.y;
    float distance = width + 5.0;
    float progress = WorldEase(t);
    float swoop = sin(progress * PI);
    float3 origin = float3(distance * progress, swoop * 0.25, WORLD_HEIGHT * 0.5 / tan(HALF_FOV) - swoop * 1.7);
    float3 ray = mul(Rotation(float3(0, 0, sin(progress * PI * 2.0) * -0.035)), Ray(uv));
    float2 photoSize = float2(width, WORLD_HEIGHT);
    float photoA = Plane(origin, ray, photoSize);
    float photoB = Plane(origin - float3(distance, 0, 0), ray, photoSize);
    Hit nearest;
    nearest.Distance = min(photoA, photoB); nearest.Normal = 0; nearest.Surface = -1;
    Solid(origin - float3(0, -3.3, -10), ray, float3(50, 0.25, 60), 0, nearest);
    [loop] for (int i = 0; i < 3; i++)
    {
        float x = width * 0.5 + 1.0 + i * 1.5;
        Solid(origin - float3(x, 0, 3), ray, float3(0.7, 12, 1.8), 1, nearest);
        Solid(origin - float3(x, -2.65, 3), ray, float3(1.1, 0.5, 2.1), 2, nearest);
        Solid(origin - float3(x, 2.65, 3), ray, float3(1.1, 0.4, 2.1), 2, nearest);
    }
    float3 cornice = float3(2.5 + width * 0.5, 5.0, 3.0);
    Solid(origin - cornice, ray, float3(5, 4, 2.2), 1, nearest);
    [loop] for (int j = 0; j < 12; j++)
        Solid(origin - float3(cornice.x + (j - 5.5) * 0.3, 3.3, 4.2), ray, float3(0.12, 0.6, 0.2), 2, nearest);
    // The colors come from the new picture's glow color, like a theme.
    float3 surface = lerp(IVORY, Accent.rgb, 0.12);
    float3 color = surface;
    if (nearest.Surface >= 0)
    {
        float3 pigment = nearest.Surface == 0 ? lerp(Accent.rgb, INK, 0.55) : nearest.Surface == 1 ? lerp(IVORY, Accent.rgb, 0.3) : lerp(IVORY, Accent.rgb, 0.55);
        float3 finish = nearest.Surface == 0 ? float3(0.23, 0.35, 0) : nearest.Surface == 1 ? float3(0.9, 0, 0) : float3(0.8, 0, 0);
        color = Material(nearest.Normal, -ray, pigment, finish);
    }
    else if (nearest.Distance < FAR)
    {
        float2 hit = origin.xy + ray.xy * nearest.Distance;
        bool incoming = photoB < photoA;
        if (incoming) hit.x -= distance;
        float2 at = float2(hit.x / width + 0.5, 0.5 - hit.y / WORLD_HEIGHT);
        color = incoming ? B(at).rgb : A(at).rgb;
    }
    return float4(color, 1);
}

// ---- Paper heart: a paper heart rises, prints the new picture, and opens to fill the screen. ----
float2 Bezier(float t, float2 p0, float2 p1, float2 p2, float2 p3)
{
    float q = 1.0 - t;
    return q * q * q * p0 + 3.0 * q * q * t * p1 + 3.0 * q * t * t * p2 + t * t * t * p3;
}

float2 HeartPoint(float t)
{
    const float2 tip = float2(0, 0.83), cleft = float2(0, -0.48);
    if (t < 0.5) return Bezier(t * 2.0, tip, float2(-1.55, -0.05), float2(-0.87, -1.22), cleft);
    return Bezier((t - 0.5) * 2.0, cleft, float2(0.87, -1.22), float2(1.55, -0.05), tip);
}

// The signed distance to the heart's edge, and how far along the edge the nearest point is.
float2 HeartEdge(float2 p, float radius)
{
    float2 q = p / radius;
    float closest = 100.0, phase = 0.0, travelled = 0.0;
    bool inside = false;
    float2 previous = HeartPoint(0.0);
    [loop] for (int i = 1; i <= 48; i++)
    {
        float2 next = HeartPoint(i / 48.0);
        float2 edge = next - previous;
        float side = saturate(dot(q - previous, edge) / dot(edge, edge));
        float distance = length(q - previous - edge * side);
        if (distance < closest) { closest = distance; phase = (travelled + length(edge) * side) / 6.2; }
        if ((previous.y > q.y) != (next.y > q.y))
        {
            float crossX = previous.x + (q.y - previous.y) * edge.x / edge.y;
            if (q.x < crossX) inside = !inside;
        }
        travelled += length(edge);
        previous = next;
    }
    return float2((inside ? -closest : closest) * radius, phase);
}

float4 PaperHeart(VsOut input) : SV_Target
{
    float t = Progress;
    float2 uv = input.Uv;
    if (t <= STUDIO_FIRST) return A(uv);
    if (t >= STUDIO_LAST) return B(uv);
    const float3 wash = float3(0.10588235, 0.09411765, 0.14117647);
    const float3 pink = float3(1.0, 0.74509804, 0.70196078);
    float unit = min(Res.x, Res.y);
    float p = Span(t, float2(0.08, 0.78));
    float rise = Out(Span(t, float2(0.02, 0.22)));
    float expand = Ease(Span(t, float2(0.47, 0.94)));
    float radius = lerp(unit * lerp(0.25, 0.43, Out(Span(t, float2(0.1, 0.48)))), length(Res) * 1.5, expand);
    float2 center = float2(Res.x * (0.4 + 0.1 * Out(Span(t, float2(0.12, 0.48)))) + (1.0 - rise) * Res.x * 0.35,
                           Res.y * (0.54 - 0.045 * sin(p * PI)) + (1.0 - rise) * Res.y * 0.9);
    float rotation = (-0.14 + sin(p * 7.0) * 0.11) * (1.0 - expand);
    float print = Ease(Span(t, float2(0.265, 0.345)));
    float colour = Ease(Span(t, float2(0.435, 0.515)));
    float visibility = Ease(Span(t, float2(0.03, 0.16)));
    float2 local = Turn(uv * Res - center, -rotation);
    float4 result = OldThrough(uv, 1.0 + 0.09 * p * (1.0 - expand), 0);
    result = Over(result, float4(wash, 1), Pulse(t, float3(0.15, 0.43, 0.94)) * 0.44);
    float finish = Ease(Span(t, float2(0.94, 0.985)));
    if (visibility == 0.0) return Over(result, B(uv), finish);
    float paper = 1.0 - print;
    // Derivatives are taken before any branch, so that every pixel of a quad has them.
    float2 shadow = HeartEdge(local - unit * float2(0.015, 0.025), radius);
    float2 boundary = HeartEdge(local, radius);
    float edgeSoft = max(fwidth(boundary.x), 0.0001);
    float shadowSoft = max(fwidth(shadow.x), 0.0001);
    result = Over(result, float4(0, 0, 0, 1), visibility * paper * 0.33333333 * (1.0 - smoothstep(-shadowSoft, shadowSoft, shadow.x)));
    float fill = 1.0 - smoothstep(-edgeSoft, edgeSoft, boundary.x);
    float4 next = B(uv);
    float4 body = Over(float4(lerp(float3(0.91372549, 0.29411765, 0.25882353), Accent.rgb, 0.35), 1), float4(Mono(next.rgb, 1.15), 1), print);
    body = Over(body, next, colour);
    result = Over(result, body, visibility * fill);
    float paperLine = unit * 0.006;
    result = Over(result, float4(pink, 1), visibility * paper * (1.0 - smoothstep(paperLine * 0.5 - edgeSoft, paperLine * 0.5 + edgeSoft, abs(boundary.x))));
    float inkLine = unit * 0.012;
    result = Over(result, float4(IVORY, 1), visibility * print * (1.0 - smoothstep(inkLine * 0.5 - edgeSoft, inkLine * 0.5 + edgeSoft, abs(boundary.x))));
    if (print > 0.0)
    {
        float2 outer = HeartEdge(local, radius * 1.045);
        if (outer.y <= Out(Span(t, float2(0.28, 0.43))))
            result = Over(result, float4(INK, 1), visibility * print * (1.0 - smoothstep(1.0 - edgeSoft, 1.0 + edgeSoft, abs(outer.x))));
    }
    return Over(result, B(uv), finish);
}
