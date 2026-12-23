// Transitions that bend or break the pictures. Each entry point is one style.

float4 Crosswarp(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float x = smoothstep(0.0, 1.0, Progress * 2.0 + uv.x - 1.0);
    return lerp(A((uv - 0.5) * (1.0 - x) + 0.5), B((uv - 0.5) * x + 0.5), x);
}

float4 Morph(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float4 ca = A(uv), cb = B(uv);
    float2 oa = ((ca.rg + ca.b) * 0.5) * 2.0 - 1.0;
    float2 ob = ((cb.rg + cb.b) * 0.5) * 2.0 - 1.0;
    float2 oc = lerp(oa, ob, 0.5) * 0.15;
    return lerp(A(uv + oc * Progress), B(uv - oc * (1.0 - Progress)), Progress);
}

float4 Blend(float2 uv, float amount) { return lerp(A(uv), B(uv), amount); }

float4 ZoomBlur(VsOut input) : SV_Target
{
    float t = Progress;
    float2 uv = input.Uv;
    float2 center = float2(0.25 + 0.5 * t, 0.5);
    // Exponential in and out.
    float dissolve = t <= 0.0 ? 0.0 : t >= 1.0 ? 1.0 : t < 0.5 ? 0.5 * pow(2.0, 20.0 * t - 10.0) : 1.0 - 0.5 * pow(2.0, 10.0 - 20.0 * t);
    float strength = -0.2 * (cos(PI * t / 0.5) - 1.0); // Up to 0.4 halfway, back to none.
    if (strength < 0.005) return Blend(uv, dissolve);
    float4 color = 0;
    float total = 0;
    float2 toCenter = center - uv;
    float offset = Rand(uv);
    [loop] for (float step = 0.0; step <= 12.0; step += 1.0)
    {
        float percent = (step + offset) / 12.0;
        float weight = 4.0 * (percent - percent * percent);
        color += Blend(uv + toCenter * percent * strength, dissolve) * weight;
        total += weight;
    }
    return color / total;
}

float3 Permute(float3 x) { return Mod(((x * 34.0) + 1.0) * x, 289.0); }
float SimplexNoise(float2 v)
{
    const float4 C = float4(0.211324865405187, 0.366025403784439, -0.577350269189626, 0.024390243902439);
    float2 i = floor(v + dot(v, C.yy));
    float2 x0 = v - i + dot(i, C.xx);
    float2 i1 = x0.x > x0.y ? float2(1, 0) : float2(0, 1);
    float4 x12 = x0.xyxy + C.xxzz;
    x12.xy -= i1;
    i = Mod(i, 289.0);
    float3 p = Permute(Permute(i.y + float3(0, i1.y, 1)) + i.x + float3(0, i1.x, 1));
    float3 m = max(0.5 - float3(dot(x0, x0), dot(x12.xy, x12.xy), dot(x12.zw, x12.zw)), 0.0);
    m = m * m; m = m * m;
    float3 x = 2.0 * frac(p * C.www) - 1.0;
    float3 h = abs(x) - 0.5;
    float3 a0 = x - floor(x + 0.5);
    m *= 1.79284291400159 - 0.85373472095314 * (a0 * a0 + h * h);
    float3 g;
    g.x = a0.x * x0.x + h.x * x0.y;
    g.yz = a0.yz * x12.xz + h.yz * x12.yw;
    return 130.0 * dot(m, g);
}

// Dark parts of the old picture run down first, like wax.
float4 HeatMelt(VsOut input) : SV_Target
{
    float2 p = input.Uv;
    if (Progress <= 0.0) return A(p);
    if (Progress >= 1.0) return B(p);
    float4 old = A(p);
    float dist = distance(float2(1, 1), p) - Progress * exp(SimplexNoise(float2(p.x + Seed * 13.0, 0.0)));
    float r = Progress - Rand(float2(p.x, 0.1));
    float luminance = dot(old.rgb, float3(0.299, 0.587, 0.114));
    float m = dist <= r && luminance < 0.65 ? 1.0 : Progress * Progress * Progress;
    return lerp(old, B(p), m);
}

float Fbm(float2 p, int octaves)
{
    float v = 0.0, amp = 0.5;
    [loop] for (int i = 0; i < octaves; i++) { v += amp * Noise(p); p *= 2.0; amp *= 0.5; }
    return v;
}

float4 Smoke(VsOut input) : SV_Target
{
    float p = Progress;
    float2 uv = input.Uv;
    float t = p * 12.0;
    float2 at = uv * 2.0 + Seed * 7.0;
    float2 q = float2(Fbm(at, 6), Fbm(at + float2(5.2, 1.3), 6));
    float2 warp = float2(Fbm(at + 6.0 * q + float2(1.7, 9.2) + 0.25 * t, 6), Fbm(at + 6.0 * q + float2(8.3, 2.8) + 0.22 * t, 6));
    float fluid = Fbm(at + 5.0 * warp, 6);
    float dist = length((uv - 0.5) * float2(1.0, 0.7));
    float visibility = (1.0 - dist) * 1.2 + fluid * 0.7;
    float reveal = smoothstep(visibility - 0.4, visibility + 0.4, p * 2.5 - 0.4);
    float2 warped = uv + (warp - 0.5) * sin(p * PI) * 0.35;
    return lerp(A(warped), B(warped), reveal);
}

float4 SoftWarp(VsOut input) : SV_Target
{
    float p = Progress;
    float2 uv = input.Uv;
    float2 warp = float2(Noise(uv * 3.0 + float2(0, p * 0.5)), Noise(uv * 3.0 + float2(p * 0.5, 0))) - 0.5;
    float2 warped = uv + warp * sin(p * PI) * 0.025;
    float t = Smooth(smoothstep(0.05, 0.95, p));
    return lerp(A(warped), B(warped), t);
}

float4 Plasma(VsOut input) : SV_Target
{
    float p = Progress;
    float2 uv = input.Uv;
    float2 flow = float2(Noise(uv * 5.0 + float2(p * 2.0, 0)), Noise(uv * 5.0 + float2(0, p * 2.0))) - 0.5;
    float2 warped = uv + flow * sin(p * PI) * 0.18;
    return lerp(A(warped), B(warped), smoothstep(0.2, 0.8, p));
}

// A drop lands and its rings carry the new picture out.
float4 Ripple(VsOut input) : SV_Target
{
    float p = Progress;
    float2 uv = input.Uv;
    float2 impact = float2(0.3 + Seed * 0.4, 0.35 + frac(Seed * 7.0) * 0.3);
    float2 c = uv - impact;
    c.x *= Res.x / Res.y;
    float d = length(c);
    float front = p * 1.5;
    float ring = sin((d - front) * 80.0) * exp(-abs(d - front) * 6.0)
        + sin((d - front + 0.08) * 80.0) * exp(-abs(d - front + 0.08) * 8.0) * 0.6
        + sin((d - front + 0.16) * 80.0) * exp(-abs(d - front + 0.16) * 10.0) * 0.4;
    float2 direction = d > 0.001 ? normalize(c) * float2(Res.y / Res.x, 1) : 0;
    float2 warped = uv + direction * ring * 0.05 * (1.0 - p);
    float4 mixed = lerp(A(warped), B(warped), smoothstep(0.05, -0.02, d - front));
    mixed.rgb += Light.rgb * exp(-abs(d - front) * 25.0) * (1.0 - p) * 0.5;
    return mixed;
}

// The old picture slides up, shrinking a little in flight, and the new one follows.
float4 Push(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float eased = pow(sin(Progress * PI / 2.0), 3.0);
    float2 p = uv + float2(0, eased);
    float2 f = frac(p);
    float s = 1.0 - (1.0 - 1.0 / 0.7) * sin(Progress * PI);
    f = (f - 0.5) * s + 0.5;
    float inOld = step(0.0, p.y) * step(p.y, 1.0);
    float4 color = lerp(B(f), A(f), inOld);
    float border = step(0.0, f.x) * step(0.0, 1.0 - f.x) * step(0.0, f.y) * step(0.0, 1.0 - f.y);
    return float4(lerp(Accent.rgb * 0.25, color.rgb, border), 1);
}

// Bands jump sideways and the colors split while the pictures swap.
float4 Glitch(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float p = Progress;
    float2 block = floor(uv * float2(12.0, 40.0));
    float tick = floor(p * 24.0);
    float shake = Rand(block + tick + Seed);
    float strength = sin(p * PI);
    float2 dist = (float2(Rand(float2(block.y, tick)), Rand(block + tick * 1.7)) - 0.5) * 0.3 * strength * step(0.55, shake);
    float swap = smoothstep(0.35, 0.65, p + (shake - 0.5) * 0.3);
    float r = lerp(A(uv + dist * 0.2).r, B(uv + dist * 0.2).r, swap);
    float g = lerp(A(uv + dist * 0.3).g, B(uv + dist * 0.3).g, swap);
    float b = lerp(A(uv + dist * 0.5).b, B(uv + dist * 0.5).b, swap);
    return float4(r, g, b, 1);
}

float4 ChromaticBloom(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float p = Progress;
    float intensity = sin(p * PI);
    float2 dir = (uv - 0.5) * intensity * 0.15;
    float3 oldColor = float3(A(uv + dir).r, A(uv).g, A(uv - dir).b);
    float3 newColor = float3(B(uv + dir).r, B(uv).g, B(uv - dir).b);
    float3 mixed = lerp(oldColor, newColor, smoothstep(0.4, 0.6, p));
    float3 bloom = 0;
    [unroll] for (int i = 1; i <= 4; i++)
    {
        float r = i * 0.01 * intensity;
        bloom += B(uv + float2(r, 0)).rgb + B(uv - float2(r, 0)).rgb + B(uv + float2(0, r)).rgb + B(uv - float2(0, r)).rgb;
    }
    mixed = lerp(mixed, mixed + bloom / 16.0 * 0.5, intensity);
    return float4(mixed, 1);
}

// The camera pulls back over a wall of tiles, crosses it and lands on the new picture.
float4 MosaicTumble(VsOut input) : SV_Target
{
    const float2 end = float2(2, -1);
    float2 rp = input.Uv - 0.5;
    float rpr = Progress * 2.0 - 1.0;
    rp *= abs(-(rpr * rpr * 2.0) + 3.0);
    float travel = -cos(Progress * PI) / 2.0 + 0.5;
    rp += lerp(float2(0.5, 0.5), end + 0.5, travel * travel);
    float2 mrp = frac(rp);
    float2 cell = floor(rp);
    if (all(cell == end)) return B(mrp);
    if (all(cell == 0)) return A(mrp);
    float angle = floor(Rand(cell + Seed) * 4.0) * 0.5 * PI;
    float2 turned = 0.5 + mul(float2x2(cos(angle), -sin(angle), sin(angle), cos(angle)), mrp - 0.5);
    float4 tile = Rand(cell + 3.1 + Seed) > 0.5 ? B(turned) : A(turned);
    // A thin gap between tiles.
    float2 gap = min(mrp, 1.0 - mrp);
    return lerp(float4(Accent.rgb * 0.2, 1), tile, step(0.012, min(gap.x, gap.y)));
}

// Shards of the old picture fly off and show the new one behind.
float4 FlyingShards(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float aspect = Res.x / Res.y;
    float2 p = uv * float2(14.0 * aspect / 1.7777, 14.0);
    float2 g = floor(p), f = frac(p);
    float nearest = 100.0;
    float2 cell = g;
    [unroll] for (int y = -1; y <= 1; y++)
        [unroll] for (int x = -1; x <= 1; x++)
        {
            float2 nb = float2(x, y);
            float2 q = nb + Hash2(g + nb + Seed * 17.0) - f;
            float d = dot(q, q);
            if (d < nearest) { nearest = d; cell = g + nb; }
        }
    float2 random = Hash2(cell + Seed * 17.0);
    float2 dir = normalize(random - 0.5 + 0.0001);
    float shard = smoothstep(random.x * 0.5, random.x * 0.5 + 0.5, Progress);
    float4 old = A(uv - dir * shard * 1.5);
    return lerp(old, B(uv), smoothstep(0.0, 0.5, shard));
}

// A wave of big pixels crosses the screen and leaves the new picture behind it.
float4 PixelWave(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float p = Progress;
    float wave = smoothstep(0.0, 1.0, p * 1.6 - (uv.x + uv.y) * 0.5 * 0.6);
    float bump = sin(wave * PI);
    float blocks = lerp(Res.x / 2.0, 8.0, bump);
    float2 count = float2(blocks, blocks * Res.y / Res.x);
    float2 q = bump < 0.02 ? uv : floor(uv * count) / count + 0.5 / count;
    return lerp(A(q), B(q), smoothstep(0.0, 1.0, wave));
}
