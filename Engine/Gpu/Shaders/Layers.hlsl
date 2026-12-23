// The new picture is drawn up in layers, as in skwd-wall's previews: blue pencil lines over the old picture, then
// paper with the pencil drawing, then ink, then flat colour, then the picture itself. The layers sweep across in
// leaning bands, each a little ahead of or behind the next.

float Luma(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)); }

// How strongly an edge of the new picture runs through this point, 0 to 1.
float Lines(float2 uv)
{
    float2 px = 1.0 / Res;
    float a = Luma(B(uv + px * float2(-1, -1)).rgb), b = Luma(B(uv + px * float2(0, -1)).rgb), c = Luma(B(uv + px * float2(1, -1)).rgb);
    float d = Luma(B(uv + px * float2(-1, 0)).rgb), f = Luma(B(uv + px * float2(1, 0)).rgb);
    float g = Luma(B(uv + px * float2(-1, 1)).rgb), h = Luma(B(uv + px * float2(0, 1)).rgb), i = Luma(B(uv + px * float2(1, 1)).rgb);
    float gx = (c + 2.0 * f + i) - (a + 2.0 * d + g);
    float gy = (g + 2.0 * h + i) - (a + 2.0 * b + c);
    return saturate((sqrt(gx * gx + gy * gy) - 0.09) * 4.0);
}

// The new picture in a few flat colours, as a painter's first pass.
float3 Flat(float2 uv)
{
    float2 px = 3.0 / Res;
    float3 c = B(uv).rgb * 2.0 + B(uv + float2(px.x, 0)).rgb + B(uv - float2(px.x, 0)).rgb + B(uv + float2(0, px.y)).rgb + B(uv - float2(0, px.y)).rgb;
    return floor(c / 6.0 * 4.0 + 0.5) / 4.0;
}

static const float3 Pencil = float3(0.33, 0.55, 0.96);
static const float3 Ink = float3(0.05, 0.05, 0.07);

// The new picture at a stage of being drawn up, over what was there: 0 to 1 pencil lines come over it, 1 paper under the drawing,
// 2 ink and grey shading, 3 flat colour, past 4 the picture itself.
float3 Drawn(float2 uv, float3 below, float stage, float lines, float sketched)
{
    float3 sheet = float3(0.92, 0.95, 0.99), cream = float3(0.96, 0.94, 0.89);
    float3 sketch = lerp(below, Pencil, lines * sketched * 0.9);
    float3 paper = lerp(sheet, Pencil, lines);
    float tone = Luma(B(uv).rgb);
    float3 inked = lerp(lerp(cream, cream * (0.45 + 0.55 * tone), 0.55), Ink, saturate(lines * 1.3));
    float3 flat = lerp(Flat(uv), Ink, lines * 0.7);
    float3 colour = sketch;
    colour = lerp(colour, paper, smoothstep(0.98, 1.02, stage));
    colour = lerp(colour, inked, smoothstep(1.98, 2.02, stage));
    colour = lerp(colour, flat, smoothstep(2.98, 3.02, stage));
    return lerp(colour, B(uv).rgb, smoothstep(3.9, 4.15, stage));
}

// How far along the leaning bands a point is, 0 at the left of the screen to 1 at its right, and its band's own delay.
float2 Bands(float2 uv, float width, float delay)
{
    float aspect = Res.x / Res.y;
    float2 across = normalize(float2(0.93, 0.36));
    float x = dot(float2(uv.x * aspect, uv.y), across) / dot(float2(aspect, 1.0), across);
    float band = floor(x / width + Seed * 7.0);
    return float2(x, Hash(float2(band, Seed * 13.0)) * delay);
}

// Ahead of the drawing, blue sparks crackle along the new picture's lines, flickering in and out.
float Crackle(float2 uv, float t, float lines)
{
    float ahead = smoothstep(-0.45, -0.3, t) * (1.0 - smoothstep(-0.12, 0.0, t));
    float flicker = step(Hash(floor(uv * float2(70.0, 40.0)) + floor(Progress * 24.0)), 0.18);
    return ahead * flicker * smoothstep(0.45, 0.9, lines);
}

float4 Layers(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float2 band = Bands(uv, 0.07, 0.35);
    const float span = 0.8;
    float t = Progress * (1.0 + span + 0.35) - band.x * span - band.y;
    float lines = Lines(uv);
    // The lines come a little ahead of their band, so the drawing seems to be sketched before the paper is laid.
    float3 colour = Drawn(uv, A(uv).rgb, saturate(t) * 4.2, lines, saturate((t + 0.18) / 0.18));
    colour = lerp(colour, float3(0.75, 0.88, 1.0), Crackle(uv, t, lines));
    // A thin white line runs along the front of the paper.
    colour = lerp(colour, float3(1, 1, 1), (1.0 - smoothstep(0.0, 0.006, abs(t))) * 0.8);
    return float4(colour, 1);
}

// How much of the subject is at a point, 0 to 1, softened so its coarse cells do not show; 1 everywhere without a subject.
float Within(float2 uv)
{
    if (Subject.z < 0.5) return 1.0;
    float width, height;
    SubjectMask.GetDimensions(width, height);
    float2 cell = 1.0 / float2(width, height);
    float soft = SubjectMask.SampleLevel(Edge, uv, 0).r * 2.0;
    [unroll] for (int i = 0; i < 6; i++)
    {
        float angle = i * TAU / 6.0;
        soft += SubjectMask.SampleLevel(Edge, uv + float2(cos(angle), sin(angle)) * cell, 0).r;
    }
    return smoothstep(0.4, 0.6, soft / 8.0);
}

// A thin line where the subject's edge runs, from how fast Within changes across the pixel.
float Rim(float2 uv, float pixels)
{
    if (Subject.z < 0.5) return 0.0;
    float inside = Within(uv);
    float across = abs(inside - 0.5) / max(length(float2(ddx(inside), ddy(inside))), 1e-4);
    return 1.0 - smoothstep(pixels * 0.5, pixels, across);
}

// Ink and tilt, after the previews: pen lines trace the new subject, it is inked and then shaded in greys, while the old picture tips
// back into the distance and breaks into shards; behind it the new picture shows through in broken pieces.
float4 InkAndTilt(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float p = Progress;
    bool subject = Subject.z > 0.5;
    float lines = Lines(uv);

    // Behind everything: dark, with the new picture coming through in pieces.
    float pieces = Noise(uv * float2(42.0, 24.0) + Seed * 31.0) * 0.7 + Hash(floor(uv * float2(160.0, 90.0))) * 0.3;
    float through = smoothstep(pieces - 0.08, pieces, (p - 0.45) / 0.45 * 1.1);
    float3 colour = lerp(float3(0.03, 0.03, 0.035), B(uv).rgb, through);

    // The old picture on a plane that tips back about its bottom edge and shrinks into the distance.
    float tip = Smooth(saturate((p - 0.12) / 0.5)) * 1.0;   // Radians.
    float shrink = lerp(1.0, 0.82, Smooth(saturate((p - 0.12) / 0.6)));
    float2 q = (uv - float2(0.5, 0.55)) / shrink + float2(0.5, 0.55);
    float a = 1.0 - q.y;
    float b = a / max(cos(tip) - a * sin(tip) / 1.6, 1e-3);
    float2 flat = float2(0.5 + (q.x - 0.5) * (1.0 + b * sin(tip) / 1.6), 1.0 - b);
    if (b >= 0.0 && all(flat >= 0.0) && all(flat <= 1.0))
    {
        // Torn into triangles that go one by one, each with a pale edge just before.
        float2 grid = flat * float2(7.0, 4.0);
        float2 cell = floor(grid), at = frac(grid);
        float side = at.x + at.y > 1.0 ? 1.0 : 0.0;
        float gone = 0.5 + Hash(cell * 1.7 + side + Seed * 9.0) * 0.38 - (1.0 - flat.y) * 0.08;
        float left = gone - p;
        if (left > 0.0)
        {
            float3 plane = A(flat).rgb * lerp(1.0, 0.55, tip);
            colour = lerp(plane, float3(1, 1, 1), (1.0 - smoothstep(0.0, 0.04, left)) * 0.5);
        }
    }

    // The subject on top: pen lines, then ink, then grey tones, then itself. Without a subject, all of the picture, a little later.
    float inside = subject ? Within(uv) : 1.0;
    float start = subject ? 0.0 : 0.3;
    float s = saturate((p - start) / (1.0 - start));
    float sweep = 1.0 - uv.y * 0.6 + Hash(floor(uv * 90.0)) * 0.08;
    float pen = smoothstep(sweep - 0.05, sweep, s / 0.25) * smoothstep(0.35, 0.8, lines);
    float inked = smoothstep(0.18, 0.3, s);
    float tone = Luma(B(uv).rgb);
    float3 ink = lerp(float3(0.02, 0.02, 0.02), float3(0.95, 0.95, 0.95), smoothstep(0.3, 0.7, lines));
    float3 greys = lerp(floor(tone * 4.0 + 0.5) / 4.0 * float3(0.85, 0.85, 0.88), float3(1, 1, 1), smoothstep(0.45, 0.9, lines) * 0.6);
    float3 drawn = lerp(ink, greys, smoothstep(0.42, 0.55, s));
    drawn = lerp(drawn, B(uv).rgb, smoothstep(0.7, 0.9, s));
    float3 over = lerp(colour, float3(1, 1, 1), pen * (1.0 - inked));
    over = lerp(over, drawn, inked);
    colour = lerp(colour, over, inside);
    if (subject) colour = lerp(colour, float3(1, 1, 1), Rim(uv, 2.0) * smoothstep(0.02, 0.12, s) * (1.0 - smoothstep(0.6, 0.8, s)));
    return float4(colour, 1);
}

// Grain sweep, after the previews: a band of grains sweeps across, carrying the old picture away and leaving the new one behind it,
// darker; then a burst of static settles into the new picture as it is.
float4 GrainSweep(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float p = Progress;
    float2 px = uv * Res;
    float front = p / 0.72 * 1.5 - 0.25 + (uv.y - 0.5) * 0.12;
    float x = uv.x;
    float3 old = A(uv).rgb;
    float3 next = B(uv).rgb;
    float dim = lerp(0.45, 1.0, smoothstep(0.78, 0.98, p));
    float3 colour = next * dim;

    // Ahead of the front, the old picture starts to come apart into specks.
    float2 speck = floor(px / 2.0);
    float chance = Hash(speck + floor(p * 40.0) * 0.37);
    float ahead = saturate((x - front) / 0.18);
    float loosening = 1.0 - ahead;
    if (x > front) colour = chance < loosening * 0.85 ? float3(0.02, 0.02, 0.03) + old * 0.15 * loosening : old;

    // In the band behind the front: grains in the new picture's colors, thinning out.
    float band = saturate((front - x) / 0.22);
    if (x <= front && band < 1.0)
    {
        float2 pushed = uv - float2((1.0 - band) * 0.06 * Hash(speck * 0.7), 0);
        float3 grains = lerp(B(pushed).rgb * 1.4, float3(1, 0.75, 0.82), 0.25);
        float dense = (1.0 - band) * 0.9;
        colour = chance < dense ? grains : lerp(float3(0.02, 0.02, 0.03), colour, smoothstep(0.3, 1.0, band));
    }

    // The static: white noise over everything, strongest just after the sweep has passed.
    // A short, sparkly burst: scattered bright specks rather than a grey sheet.
    float stat = smoothstep(0.72, 0.78, p) * (1.0 - smoothstep(0.8, 0.94, p));
    float noise = Rand(floor(px / 2.0) + frac(p * 37.0) * 113.0);
    colour = lerp(colour, float3(0.95, 0.93, 0.96), stat * step(0.72, noise));
    return float4(colour, 1);
}

// Blueprint, after the previews: thin orange construction lines mark out the subject and its box, it fills with flat orange in blocks,
// the blocks give way to the subject itself over the old picture, and then the rest of the new picture arrives.
float4 Blueprint(VsOut input) : SV_Target
{
    float2 uv = input.Uv;
    float2 px = 1.0 / Res;
    float p = Progress;
    bool subject = Subject.z > 0.5;
    float3 orange = float3(0.89, 0.35, 0.22);
    float3 colour = A(uv).rgb;

    // The rest of the new picture arrives last, wiping down quickly in thin strips.
    float strip = Hash(float2(floor(uv.x * Res.x / 6.0), Seed * 17.0));
    colour = lerp(colour, B(uv).rgb, smoothstep(strip * 0.1, strip * 0.1 + 0.02, (p - 0.72) / 0.2 - uv.y * 0.05));

    // The subject: flat orange in blocks, top first, then itself block by block.
    float inside = Within(uv);
    float2 blocks = float2(28.0, 16.0);
    float2 block = floor(uv * blocks);
    float order = block.y / blocks.y * 0.7 + Hash(block + Seed * 5.0) * 0.3;
    float filled = step(0.24 + order * 0.24, p);
    float real = step(0.46 + order * 0.24, p);
    float3 within = lerp(colour, orange, filled);
    within = lerp(within, B(uv).rgb, real);
    colour = lerp(colour, within, inside);

    // Construction lines: the box's edges right across the screen, its corners, the outline, and a strip of marks along the top.
    float draw = smoothstep(0.0, 0.2, p);
    float fade = 1.0 - smoothstep(0.78, 0.95, p);
    float4 box = Bounds;
    float guide = 0.0;
    float2 d = abs(float2(uv.x - box.x, uv.x - box.z)) * Res.x;
    float2 e = abs(float2(uv.y - box.y, uv.y - box.w)) * Res.y;
    guide = max(guide, (1.0 - smoothstep(0.4, 1.2, min(d.x, d.y))) * step(uv.y, draw * 1.1));
    guide = max(guide, (1.0 - smoothstep(0.4, 1.2, min(e.x, e.y))) * step(uv.x, draw * 1.1));
    float2 nearCorner = min(abs(uv - box.xy), abs(uv - box.zw)) * Res;
    float corner = step(min(nearCorner.x, nearCorner.y), 2.5) * step(max(nearCorner.x, nearCorner.y), 18.0);
    float outline = subject ? Rim(uv, 1.6) : 0.0;
    float2 from = (uv - Subject.xy) * float2(Res.x / Res.y, 1.0);
    float along = frac(atan2(from.y, from.x) / TAU + 0.75 + Seed);
    outline *= smoothstep(along - 0.02, along, (p - 0.04) / 0.2);
    float top = step(uv.y, 0.012) * step(0.002, uv.y) * step(0.5, frac(uv.x * Res.x / 14.0)) * step(uv.x, draw * 1.3);
    float lines = max(max(guide * 0.55, corner), max(outline, top * 0.8));
    colour = lerp(colour, orange * 1.15, lines * fade);
    return float4(colour, 1);
}
