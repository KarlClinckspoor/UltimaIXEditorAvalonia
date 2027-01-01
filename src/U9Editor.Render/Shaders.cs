namespace U9Editor.Render
{
    /// <summary>
    /// The shaders, written once in the subset GLSL ES 3.00 and GLSL 3.30 share; the version line is put in
    /// front at run time (ANGLE on Windows gives GLES, other systems desktop GL).
    /// </summary>
    static class Shaders
    {
        public static string Header(bool gles) =>
            gles ? "#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp usampler2D;\nprecision highp sampler2DArray;\n" : "#version 330 core\n";

        // The terrain: a block of grid vertices, each placed by the raw point it stands on (uPoints, R32UI).
        public const string TerrainVertex = @"
layout(location = 0) in vec4 aLocal;   // the quad, then this vertex's corner of it for each diagonal
uniform mat4 uViewProj;
uniform ivec2 uOrigin;
uniform ivec2 uSize;
uniform usampler2D uPoints;
uniform int uNorthRow0;
uniform float uHeightScale;
out vec3 vWorld;
out vec3 vNormal;
out vec2 vPoint;

float heightAt(ivec2 p)
{
    p = clamp(p, ivec2(0), uSize - ivec2(1));
    return float(texelFetch(uPoints, p, 0).r & 0xFFFu) * uHeightScale;
}

void main()
{
    ivec2 quad = uOrigin + ivec2(aLocal.xy);
    uint raw = texelFetch(uPoints, clamp(quad, ivec2(0), uSize - ivec2(1)), 0).r;
    int corner = int((raw & 0x8000u) != 0u ? aLocal.w : aLocal.z);
    ivec2 p = quad + ivec2(corner & 1, corner >> 1);
    ivec2 c = clamp(p, ivec2(0), uSize - ivec2(1));
    float h = heightAt(c);
    float z = uNorthRow0 == 1 ? float(uSize.y) - float(c.y) : float(c.y);
    vWorld = vec3(float(c.x), h, z);
    float dx = heightAt(c + ivec2(1, 0)) - heightAt(c - ivec2(1, 0));
    float dr = heightAt(c + ivec2(0, 1)) - heightAt(c - ivec2(0, 1));
    float dz = uNorthRow0 == 1 ? -dr : dr;
    vNormal = normalize(vec3(-dx, 2.0, -dz));
    vPoint = vec2(p);
    gl_Position = uViewProj * vec4(vWorld, 1.0);
}";

        public const string TerrainFragment = @"
in vec3 vWorld;
in vec3 vNormal;
in vec2 vPoint;
uniform usampler2D uPoints;
uniform ivec2 uSize;
uniform int uColourMode;      // 0 height, 1 texture number, 2 flags, 3 textures, 4 footsteps
uniform vec3 uStepColour[64]; // by texture number: the colour of what steps on it sound like
uniform float uSlide;         // tint what is steeper than this (the tangent); 0 for not
uniform float uHeightScale;
uniform sampler2DArray uTerrainTex;
uniform usampler2D uLookup;   // (frame, texture) -> layer + 1
uniform int uHaveTextures;
uniform int uUvRotate;        // debug: quarter turns applied to every quad's texture
uniform int uUvFlipV;         // debug: texture rows run the other way
uniform int uHideUnseen;      // drop quads with texture 29, which the game never shows (dungeon and cave filler)
uniform int uShowTerrain;
uniform float uCut;             // nothing above this height
uniform float uWaterY;
uniform float uMaxY;
uniform int uHoleMode;        // 0 cut out, 1 show in magenta
uniform int uTileGrid;
uniform ivec2 uHover;         // point under the mouse, -1 for none
uniform ivec2 uSelected;
uniform vec3 uBrush;          // terrain brush: centre (x, row) and radius in points; radius 0 for none
uniform vec4 uRegion;         // a prefab's footprint: first and last point (x, row); x1 < x0 for none
uniform float uRegionMargin;  // its edge, in points, drawn as a second outline inside
uniform int uRegionNorth;     // which side its north (as copied) faces now: 0 north, 1 west, 2 south, 3 east
" + EffectLights + @"out vec4 fragColour;
" + SlideColour + @"
vec3 hashColour(uint n)
{
    uint h = n * 2654435761u;
    return vec3(float((h >> 24) & 255u), float((h >> 16) & 255u), float((h >> 8) & 255u)) / 255.0 * 0.75 + 0.2;
}

float cornerHeight(ivec2 p) { return float(texelFetch(uPoints, min(p, uSize - ivec2(1)), 0).r & 0xFFFu) * uHeightScale; }

// the slope (tangent) of the triangle of a square that a point is in
float slopeAt(ivec2 q, vec2 f, uint raw)
{
    float sw = cornerHeight(q), se = cornerHeight(q + ivec2(1, 0)), nw = cornerHeight(q + ivec2(0, 1)), ne = cornerHeight(q + ivec2(1, 1));
    if ((raw & 0x8000u) != 0u) return f.x + f.y < 1.0 ? length(vec2(se - sw, nw - sw)) : length(vec2(ne - nw, ne - se));
    return f.x > f.y ? length(vec2(se - sw, ne - se)) : length(vec2(ne - nw, nw - sw));
}

vec3 heightColour(float y)
{
    float d = y - uWaterY;
    if (d < 0.0) return mix(vec3(0.55, 0.50, 0.38), vec3(0.18, 0.22, 0.30), clamp(-d / 12.0, 0.0, 1.0));
    float t = clamp(d / max(1.0, uMaxY - uWaterY), 0.0, 1.0);
    vec3 a = vec3(0.30, 0.50, 0.22), b = vec3(0.45, 0.42, 0.28), c = vec3(0.55, 0.52, 0.50), w = vec3(0.95);
    if (t < 0.35) return mix(a, b, t / 0.35);
    if (t < 0.75) return mix(b, c, (t - 0.35) / 0.4);
    return mix(c, w, (t - 0.75) / 0.25);
}

void main()
{
    ivec2 q = ivec2(floor(vPoint));
    if (q.x < 0 || q.y < 0 || q.x >= uSize.x - 1 || q.y >= uSize.y - 1) discard;
    uint raw = texelFetch(uPoints, q, 0).r;
    bool hole = (raw & 0x1000u) != 0u;
    if (hole && uHoleMode == 0) discard;
    if (uShowTerrain == 0 || vWorld.y > uCut) discard;
    if (uHideUnseen == 1 && (raw >> 22) == 29u) discard;

    vec3 base = vec3(0.5);
    if (uColourMode == 3 && uHaveTextures == 1)
    {
        uint layer = texelFetch(uLookup, ivec2(int((raw >> 16) & 15u), int(raw >> 22)), 0).r;
        if (layer == 0u) base = vec3(1.0, 0.0, 1.0) * 0.6;
        else
        {
            // bits 13-14 turn the texture in quarter turns; 0 puts its top row to the north (see TerrainPoint.Rotation)
            vec2 f = fract(vPoint);
            uint rot = (raw >> 13) & 3u;
            vec2 uv = rot == 0u ? vec2(f.x, 1.0 - f.y) : rot == 1u ? vec2(1.0 - f.y, 1.0 - f.x) : rot == 2u ? vec2(1.0 - f.x, f.y) : f.yx;
            if (uUvFlipV == 1) uv.y = 1.0 - uv.y;
            for (int i = 0; i < uUvRotate; i++) uv = vec2(uv.y, 1.0 - uv.x);
            // gradients from the continuous point position, so the quad edges do not pick the smallest mipmap
            base = textureGrad(uTerrainTex, vec3(uv, float(layer - 1u)), dFdx(vPoint), dFdy(vPoint)).rgb;
        }
    }
    else if (uColourMode == 1) base = hashColour(raw >> 22);
    else if (uColourMode == 2)
        base = vec3((raw & 0x2000u) != 0u ? 0.9 : 0.25, (raw & 0x4000u) != 0u ? 0.9 : 0.25, (raw & 0x8000u) != 0u ? 0.9 : 0.25);   // rotation bits, bit 15
    else if (uColourMode == 4) base = uStepColour[min(raw >> 22, 63u)];
    else if (uColourMode == 0 || uColourMode == 3) base = heightColour(vWorld.y);

    vec3 sun = normalize(vec3(-0.45, 0.8, 0.35));
    float light = 0.35 + 0.65 * max(dot(normalize(vNormal), sun), 0.0);
    vec3 col = base * (light + effectLight(vWorld, normalize(vNormal), 0.0));

    if (uSlide > 0.0 && slopeAt(q, vPoint - vec2(q), raw) > uSlide) col = mix(col, slideColour, 0.6);
    if (hole) col = vec3(1.0, 0.0, 1.0);
    if (uTileGrid == 1)
    {
        vec2 f = fract(vPoint / 16.0) * 16.0;
        vec2 w = fwidth(vPoint) * 1.2;
        if (f.x < w.x || f.y < w.y) col = mix(col, vec3(0.0), 0.45);
    }
    if (uRegion.z >= uRegion.x && all(greaterThanEqual(vPoint, uRegion.xy)) && all(lessThanEqual(vPoint, uRegion.zw)))
    {
        // a prefab's footprint: its outline, its edge's inner outline, and its north side (as copied) in orange
        vec3 cyan = vec3(0.2, 0.9, 1.0);
        vec2 fw = fwidth(vPoint) * 1.5;
        vec2 lo = vPoint - uRegion.xy, hi = uRegion.zw - vPoint;
        vec2 d = min(lo, hi);
        float north = uRegionNorth == 0 ? hi.y : uRegionNorth == 1 ? lo.x : uRegionNorth == 2 ? lo.y : hi.x;
        float nfw = uRegionNorth == 0 || uRegionNorth == 2 ? fw.y : fw.x;
        float mg = uRegionMargin;
        if (north < nfw * 2.0) col = mix(col, vec3(1.0, 0.55, 0.1), 0.95);
        else if (d.x < fw.x || d.y < fw.y) col = mix(col, cyan, 0.9);
        else if (mg > 0.0 && ((abs(d.x - mg) < fw.x && d.y >= mg) || (abs(d.y - mg) < fw.y && d.x >= mg))) col = mix(col, cyan, 0.55);
        else col = mix(col, cyan, d.x < mg || d.y < mg ? 0.06 : 0.14);
    }
    if (uBrush.z > 0.0)
    {
        float d = distance(vPoint, uBrush.xy);
        float edge = fwidth(d) * 1.5;
        if (abs(d - uBrush.z) < edge) col = mix(col, vec3(1.0, 0.95, 0.4), 0.85);
        else if (d < uBrush.z) col = mix(col, vec3(1.0, 0.95, 0.4), 0.12 * (0.5 + 0.5 * cos(3.14159 * d / uBrush.z)));
    }
    else if (q == uSelected) col = mix(col, vec3(1.0, 0.85, 0.1), 0.7);
    else if (q == uHover) col = mix(col, vec3(1.0), 0.45);
    fragColour = vec4(col, 1.0);
}";

        // Object markers: one point per object, sized by distance, round, coloured by file.
        public const string MarkerVertex = @"
layout(location = 0) in vec3 aPos;
layout(location = 1) in float aKind;
layout(location = 2) in float aId;
uniform mat4 uViewProj;
uniform float uPointScale;
uniform int uHover;
uniform int uSelected;
uniform float uCut;
uniform int uOnlyZones;       // models are shown: mark only the map-change zones
uniform highp usampler2D uGroup;    // one texel per object id: bit 0 = in the selected group, bit 1 = stood on, bit 2 = not drawn
uniform int uGroupRows;
out vec3 vColour;
bool InGroup(int id) { return id >= 0 && (id >> 10) < uGroupRows && (texelFetch(uGroup, ivec2(id & 1023, id >> 10), 0).r & 1u) != 0u; }
void main()
{
    gl_Position = uViewProj * vec4(aPos, 1.0);
    if (uOnlyZones == 1 && aKind < 1.5) gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
    int id = int(aId + 0.5);
    if (aPos.y > uCut || (id >= 0 && (id >> 10) < uGroupRows && (texelFetch(uGroup, ivec2(id & 1023, id >> 10), 0).r & 4u) != 0u)) gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
    float size = clamp(uPointScale / gl_Position.w, 3.0, 14.0);
    vColour = aKind < 0.5 ? vec3(1.0, 0.62, 0.15) : aKind < 1.5 ? vec3(0.25, 0.9, 1.0) : aKind < 2.5 ? vec3(1.0, 0.95, 0.1) : vec3(0.7, 0.45, 1.0);   // fixed, nonfixed, map change zone, arrival
    if (aKind > 1.5) size = max(size, 9.0) + 3.0;
    if (id == uHover) { vColour = vec3(1.0); size += 4.0; }
    if (id == uSelected || InGroup(id)) { vColour = vec3(1.0, 0.2, 0.9); size += 6.0; }
    gl_PointSize = size;
}";

        public const string MarkerFragment = @"
in vec3 vColour;
out vec4 fragColour;
void main()
{
    vec2 d = gl_PointCoord - vec2(0.5);
    float r = dot(d, d);
    if (r > 0.25) discard;
    fragColour = vec4(r > 0.16 ? vColour * 0.35 : vColour, 1.0);
}";

        // Object models: instanced, one draw per model; the instance's model-to-world matrix comes in as 4 vec4s.
        public const string ModelVertex = @"
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aUv;
layout(location = 3) in float aLayer;
layout(location = 4) in vec4 aColour;
layout(location = 5) in vec4 aM0;
layout(location = 6) in vec4 aM1;
layout(location = 7) in vec4 aM2;
layout(location = 8) in vec4 aM3;
layout(location = 9) in float aId;
uniform mat4 uViewProj;
uniform int uSelected;
uniform int uHover;
uniform highp usampler2D uGroup;
uniform int uGroupRows;
out vec3 vNormal;
out vec3 vAt;
out vec2 vUv;
out float vLayer;
out vec4 vColour;
flat out int vMark;
flat out int vStoodOn;
flat out int vSides;            // 0 drawn from both sides, 1 and -1 from one: as the corners run, or mirrored
void main()
{
    mat4 m = mat4(aM0, aM1, aM2, aM3);
    vec4 at = m * vec4(aPos, 1.0);
    vAt = at.xyz;
    gl_Position = uViewProj * at;
    vNormal = mat3(m) * aNormal;
    vUv = aUv;
    vLayer = aLayer;
    vColour = aColour;
    int id = int(aId + 0.5);
    uint what = id >= 0 && (id >> 10) < uGroupRows ? texelFetch(uGroup, ivec2(id & 1023, id >> 10), 0).r : 0u;
    if ((what & 4u) != 0u) gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
    vStoodOn = (what & 2u) != 0u && aColour.a < 1.5 ? 1 : 0;
    vSides = fract(aColour.a) > 0.1 ? 0 : determinant(mat3(m)) < 0.0 ? 1 : -1;      // the editor's world is a mirror image, which the camera turns back
    vMark = id == uSelected || (what & 1u) != 0u ? 2 : (id == uHover ? 1 : 0);
}";

        const string SlideColour = "const vec3 slideColour = vec3(1.0, 0.08, 0.05);\n";

        const string EffectLights = @"uniform int uLights;            // lights of a scene's effects
uniform vec3 uLightAt[4];
uniform vec3 uLightColour[4];
uniform float uLightRadius[4];
vec3 effectLight(vec3 at, vec3 n, float twoSided)
{
    vec3 sum = vec3(0.0);
    for (int i = 0; i < uLights; i++)
    {
        vec3 d = uLightAt[i] - at;
        float far = length(d) / uLightRadius[i];
        if (far >= 1.0) continue;
        float a = dot(n, normalize(d));
        sum += uLightColour[i] * (1.0 - far) * (0.3 + 0.7 * (twoSided > 0.5 ? abs(a) : max(a, 0.0)));
    }
    return sum;
}
";

        public const string ModelFragment = @"
in vec3 vNormal;
in vec3 vAt;
in vec2 vUv;
in float vLayer;
in vec4 vColour;
flat in int vMark;
flat in int vStoodOn;
flat in int vSides;
uniform float uCut;             // nothing above this height
uniform int uAsGame;            // leave out the backs of faces, as the game does
uniform float uSlide;           // tint faces steeper than this (the tangent) that the Avatar can come to stand on; 0 for not
uniform sampler2DArray uTexA;
uniform sampler2DArray uTexB;
uniform int uSplit;
uniform vec4 uTint;             // factors for the colours; the opacity
uniform int uPiece;             // a piece of an effect: shines by itself, its texture says how much is seen
out vec4 fragColour;
" + SlideColour + EffectLights + @"void main()
{
    if (vAt.y > uCut) discard;
    // the corners of a front run clockwise as seen, the other way than in OpenGL
    bool back = gl_FrontFacing == (vSides > 0);
    vec3 face = cross(dFdx(vAt), dFdy(vAt));     // the face itself: vNormal is rounded off
    vec4 c = vec4(vColour.rgb, 1.0);
    int layer = int(vLayer + 0.5);
    if (vLayer >= -0.5)
    {
        c = layer < uSplit ? texture(uTexA, vec3(vUv, float(layer))) : texture(uTexB, vec3(vUv, float(layer - uSplit)));
        if (uPiece == 0 && c.a < 0.5) discard;
        // pictures of brightness only (grey, as see-through as dark) say how much, the face's colour says what
        if (uPiece == 1 && c.r == c.g && c.g == c.b && abs(c.r - c.a) < 0.02) c.rgb = vec3(1.0);
        c.rgb *= vColour.rgb;       // white where the game does not use the face's colour
    }
    if (uPiece == 1) { fragColour = vec4(c.rgb * uTint.rgb, c.a * uTint.a); return; }
    if (uAsGame == 1 && vSides != 0 && back) discard;
    vec3 n = normalize(vNormal);
    vec3 sun = normalize(vec3(-0.45, 0.8, 0.35));
    float light = 0.4 + 0.6 * abs(dot(n, sun));
    vec3 col = min(c.rgb * uTint.rgb * (light + effectLight(vAt, n, 1.0)), vec3(1.0));
    float up = abs(face.y), across = length(face.xz);
    if (uSlide > 0.0 && vStoodOn == 1 && across > up * uSlide && across < up * 5.67) col = mix(col, slideColour, 0.6);     // over 80 degrees it is a wall
    if (vMark == 2) col = mix(col, vec3(1.0, 0.2, 0.9), 0.55);
    else if (vMark == 1) col = mix(col, vec3(1.0), 0.35);
    fragColour = vec4(col, uTint.a);
}";

        public const string WaterVertex = @"
layout(location = 0) in vec2 aXZ;
uniform mat4 uViewProj;
uniform float uWaterY;
void main() { gl_Position = uViewProj * vec4(aXZ.x, uWaterY, aXZ.y, 1.0); }";

        public const string WaterFragment = @"
out vec4 fragColour;
void main() { fragColour = vec4(0.10, 0.30, 0.55, 0.45); }";
    }
}
