#ifndef LAMARIO_COMMON_INCLUDED
#define LAMARIO_COMMON_INCLUDED
// Shared by every Lamario surface shader. Include after URP's Core.hlsl.

// ---- set by LamarioWeatherDirector
float4 _LamarioWind;               // xy = direction, z = strength 0..1 (1 = gale), w = gust travel speed (m/s)
float  _LamarioWeatherWetness;     // 0 dry .. 1 soaked
float  _LamarioWeatherRain;        // 0 none .. 1 cloudburst
float  _LamarioTideOffset;
float4 _LamarioHaze;               // x = extinction at sea level (1/m), y = height falloff (1/m), z = sun glow
TEXTURE2D(_LamarioSkyView);        // the clear sky as seen from the ground: u = azimuth, v = elevation (see LamSkyUV)
SAMPLER(sampler_LamarioSkyView);

// ---- set by LamarioWorldMap; one texel is about two metres of the 2 km world
// r = canopy cover 0..1, g = distance to the waterline (m, negative = under water), b = height of that water (m)
TEXTURE2D(_LamarioWorldMap);
SAMPLER(sampler_LamarioWorldMap);
float4 _LamarioWorldMapST;         // uv = xz * xy + zw; all zero until the map exists

// ---- set by LamarioTouch: what feet and moving things have done within ten metres of the walker
// rg = the way stalks are bent and how far (0..1), b = ground pressed in (0..1), a = just swept over
TEXTURE2D(_LamarioTouch);
SAMPLER(sampler_LamarioTouch);
float4 _LamarioTouchInfo;          // xy = middle, z = 1 / metres across, w = 1 when there is a map

float4 LamTouch(float2 xz)
{
    float2 d = abs(xz - _LamarioTouchInfo.xy);
    if (_LamarioTouchInfo.w < 0.5 || max(d.x, d.y) * _LamarioTouchInfo.z > 0.48) return 0.0;
    return SAMPLE_TEXTURE2D_LOD(_LamarioTouch, sampler_LamarioTouch, xz * _LamarioTouchInfo.z, 0);
}

// Where each plant, tree or stone of a call stands: see LamarioDraw.cs.
#if defined(UNITY_PROCEDURAL_INSTANCING_ENABLED)
StructuredBuffer<float4x4> _LamPlaces;
int _LamFirst; float _LamFade;      // _LamFade: metres at which the last of a kind is gone, 0 = never
void LamPlace()
{
    float4x4 m = _LamPlaces[_LamFirst + unity_InstanceID];
    if (_LamFade > 0.0)
    {
        // Every plant has a distance of its own at which it rises out of the ground, only a few pixels tall: nothing appears in blocks.
        float3 at = m._m03_m13_m23; float own = frac(sin(dot(floor(at.xz * 16.0), float2(12.9898, 78.233))) * 43758.5453), edge = _LamFade * (0.70 + 0.30 * own);
        float s = max(smoothstep(0.0, 1.0, (edge - distance(at, _WorldSpaceCameraPos)) / (edge * 0.16)), 0.0005);
        m._m00_m10_m20 *= s; m._m01_m11_m21 *= s; m._m02_m12_m22 *= s;
    }
    unity_ObjectToWorld = m;
    float3 a = m._m00_m10_m20, b = m._m01_m11_m21, c = m._m02_m12_m22, t = m._m03_m13_m23;
    float3 bc = cross(b, c), ca = cross(c, a), ab = cross(a, b); float d = 1.0 / dot(a, bc);
    unity_WorldToObject = float4x4(float4(bc, -dot(bc, t)) * d, float4(ca, -dot(ca, t)) * d, float4(ab, -dot(ab, t)) * d, float4(0, 0, 0, 1));
}
#endif

// Whoever walks: where the feet are, and the way the body presses twigs along (a spring: they swing back when it has passed).
float4 _LamarioBody[4], _LamarioBodyPush[4];

// Branches within reach of a body swing as a whole, more the further out they are; leaves and bark call this alike, so they stay together.
float3 LamBrush(float3 p, float3 pivot)
{
    float3 o = 0.0;
    float out_ = saturate((length(p.xz - pivot.xz) - 0.3) * 0.75);
    if (out_ <= 0.0 || _LamarioTouchInfo.w < 0.5) return o;
    [loop] for (int i = 0; i < 4; i++)
    {
        float4 b = _LamarioBody[i];
        if (b.w < 0.5) continue;
        float2 d = p.xz - b.xz;
        float near = smoothstep(1.9, 0.25, length(d)) * smoothstep(3.1, 1.9, p.y - b.y);
        o.xz += _LamarioBodyPush[i].xy * near; o.y -= length(_LamarioBodyPush[i].xy) * near * 0.22;
    }
    return o * out_;
}

// Leans a point of a plant that stands at foot height y0 the way it was pushed; the stalk keeps its length.
float3 LamLean(float3 p, float y0, float give)
{
    float h = p.y - y0;
    if (h <= 0.0 || _LamarioTouchInfo.w < 0.5) return p;
    // No two stalks give way alike: the edge of a trodden patch is ragged, and stalks fan out instead of lying in a neat ring.
    float2 q = p.xz * 5.3; float2 fq = frac(q); fq = fq * fq * (3.0 - 2.0 * fq); float2 iq = floor(q);
    #define LAM_R(c) (frac(sin(float2(dot(iq + c, float2(127.1, 311.7)), dot(iq + c, float2(269.5, 183.3)))) * 43758.5453))
    float2 any2 = lerp(lerp(LAM_R(float2(0, 0)), LAM_R(float2(1, 0)), fq.x), lerp(LAM_R(float2(0, 1)), LAM_R(float2(1, 1)), fq.x), fq.y);
    float2 v = LamTouch(p.xz + (any2 - 0.5) * 0.34).xy * give * lerp(0.45, 1.15, any2.y);
    float sn, cs; sincos((any2.x - 0.5) * 2.2, sn, cs); v = float2(v.x * cs - v.y * sn, v.x * sn + v.y * cs);
    float b = min(length(v), 0.96);
    if (b < 0.004) return p;
    float over = h / (1.0 + h * 0.8);                       // tall ones only give way, small ones lie down
    p.xz += v / max(length(v), 1e-4) * b * over;
    p.y -= over * (1.0 - sqrt(1.0 - b * b));
    return p;
}

float LamHash(float2 p)
{
    // The small shift keeps whole numbers away from the point where frac() jumps from 1 to 0: rounding put the same corner on
    // either side of it there, which drew straight seams through everything that uses noise.
    float3 q = frac(float3(p.xyx) * 0.1031 + 0.00005);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float2 LamHash2(float2 p)
{
    float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973) + 0.00005);
    q += dot(q, q.yzx + 33.33);
    return frac((q.xx + q.yz) * q.zy);
}

float LamNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    return lerp(lerp(LamHash(i), LamHash(i + float2(1, 0)), u.x),
                lerp(LamHash(i + float2(0, 1)), LamHash(i + float2(1, 1)), u.x), u.y);
}

float LamFbm(float2 p)
{
    float s = LamNoise(p) * 0.5333;
    p = float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8) * 2.03 + 17.1;
    s += LamNoise(p) * 0.2667;
    p = float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8) * 2.01 + 5.7;
    s += LamNoise(p) * 0.1333;
    return s + LamNoise(p * 2.02 + 9.2) * 0.0667;
}

// How many metres the gravel of a bank reaches inland: a bar in one place, none in the next, where turf hangs over the water.
// The same sums as Waterways.Beach, which lays the stones and the grass.
float LamBeach(float2 xz)
{
    float n = LamNoise(xz * 0.055 + 3.0) * 0.68 + LamNoise(xz * 0.19 + 41.0) * 0.32;
    float s = saturate((n - 0.40) / 0.36); s = s * s * (3.0 - 2.0 * s);
    return lerp(-1.8, 2.7, s * s) + (LamNoise(xz * 0.83 + 7.0) - 0.5) * 0.9;
}

float3 LamWorldMap(float2 xz)
{
    if (_LamarioWorldMapST.x == 0.0) return float3(0.0, 1000.0, -1000.0);
    return SAMPLE_TEXTURE2D_LOD(_LamarioWorldMap, sampler_LamarioWorldMap, xz * _LamarioWorldMapST.xy + _LamarioWorldMapST.zw, 0).rgb;
}

// Strength of the gust passing over a point: slow fronts rolling downwind with smaller eddies on them. 0..1
float LamGust(float2 xz, float t)
{
    float2 d = _LamarioWind.xy;
    float along = dot(xz, d) - t * _LamarioWind.w;
    float across = dot(xz, float2(-d.y, d.x));
    float front = sin(along * 0.045 + sin(across * 0.021) * 1.7) * 0.5 + 0.5;
    float eddy = sin(along * 0.19 + across * 0.11 + sin(across * 0.07) * 2.0) * 0.5 + 0.5;
    return saturate(front * 0.7 + eddy * 0.3);
}

// Water on a surface: it fills the pores (darker, richer colour) and lies on top (smoother).
void LamWet(inout float3 baseColor, inout float smoothness, float wet, float porosity)
{
    float lum = dot(baseColor, float3(0.2126, 0.7152, 0.0722));
    float3 soaked = max(lerp(lum.xxx, baseColor, 1.18), 0.0) * lerp(1.0, 0.45, porosity);
    baseColor = lerp(baseColor, soaked, wet);
    smoothness = lerp(smoothness, max(smoothness, lerp(0.86, 0.62, porosity)), wet);
}

// Smoothness that averages the bumps too small for a pixel, so wet stones and leaves do not sparkle (Tokuyoshi & Kaplanyan).
float LamStableSmoothness(float smoothness, float3 n)
{
    float3 dx = ddx(n), dy = ddy(n);
    float rough = (1.0 - smoothness) * (1.0 - smoothness);
    float variance = min(0.35 * (dot(dx, dx) + dot(dy, dy)), 0.22);
    return 1.0 - sqrt(sqrt(saturate(rough * rough + variance)));
}

float2 LamSkyUV(float3 dir)
{
    float el = asin(clamp(dir.y, -1.0, 1.0)) / 1.5707963;              // -1..1, most rows near the horizon
    return float2(atan2(dir.x, dir.z) * 0.15915494 + 0.5, 0.5 + 0.5 * sign(el) * sqrt(abs(el)));
}

// Air between the eye and a point. The haze takes the colour of the sky behind it, so far hills melt into the real horizon.
float _LamarioEyeShade;            // how deep in the wood the eye is, 0..1

// Mist in wisps and pockets: thick in one hollow, gone in the next, torn at the edges, drifting slowly. About 0.1 to 2
float LamDrift(float3 p)
{
    float2 q = p.xz - _LamarioWind.xy * _Time.y * 0.35;
    float big = LamNoise(q * 0.017 + p.y * 0.021), mid = LamNoise(q * float2(0.061, 0.083) - p.y * 0.09 + 11.0), fine = LamNoise(q * 0.31 + p.y * 0.43 + 23.0);
    return 0.10 + 2.3 * smoothstep(0.30, 0.78, big * 0.55 + mid * 0.33 + fine * 0.12);
}

// A camera's sensor gives way gently: the brightest parts of the sky crowd together below white and keep their shapes.
float _LamExposure;      // what the camera multiplies by, 0 = not known
float3 LamRoll(float3 c)
{
    float l = dot(c, float3(0.2126, 0.7152, 0.0722)) * _LamExposure;
    return l > 0.70 ? c * ((0.70 + 1.10 * (1.0 - exp((0.70 - l) * 0.42))) / l) : c;
}

TEXTURE2D(_LamMeadowGround);      // height of the ground, 1 m
float4 _LamMeadowInfo;            // x = 1 when there are maps, y = metres across
float LamMeadowHeight(float2 xz) { return SAMPLE_TEXTURE2D_LOD(_LamMeadowGround, sampler_LinearClamp, (xz + 1000.5) / 2001.0, 0).r * 220.0 - 90.0; }

TEXTURE2D(_LamarioCloudsA); SAMPLER(sampler_LamarioCloudsA); TEXTURE2D(_LamarioCloudsB); float _LamarioCloudBlend;
float _LamarioCloudShadow;       // how much of the sky the clouds close, from the weather
// The sky low above the land. Under a closed cover that is the cloud, not the bright air above it: mist lit by a sky nobody sees made hills paler than the clouds behind them.
float3 LamLowSky(float3 dir, float up)
{
    float3 d = normalize(float3(dir.x, max(dir.y, up), dir.z)), sky = SAMPLE_TEXTURE2D_LOD(_LamarioSkyView, sampler_LamarioSkyView, LamSkyUV(d), 0).rgb;
    float closed = smoothstep(0.12, 0.36, _LamarioCloudShadow);
    [branch] if (closed > 0.0)
    {
        d = normalize(float3(d.x, 0.16, d.z)); float2 uv = d.xz / (1.0 + d.y) * 0.5 + 0.5;
        float4 c = lerp(SAMPLE_TEXTURE2D_LOD(_LamarioCloudsA, sampler_LamarioCloudsA, uv, 0), SAMPLE_TEXTURE2D_LOD(_LamarioCloudsB, sampler_LamarioCloudsA, uv, 0), _LamarioCloudBlend);
        sky = lerp(sky, sky * c.a + c.rgb, closed);
    }
    return sky;
}
float3 LamHaze(float3 color, float3 positionWS)
{
    float3 v = positionWS - _WorldSpaceCameraPos;
    float dist = length(v);
    float3 dir = v / max(dist, 1e-3);
    float k = max(_LamarioHaze.y, 1e-5);
    float rise = v.y * k;
    float slab = abs(rise) > 1e-3 ? (1.0 - exp(-rise)) / rise : 1.0;
    float depth = _LamarioHaze.x * exp(-(_WorldSpaceCameraPos.y + 42.0) * k) * dist * slab;
    float3 through = exp(-depth * float3(0.86, 1.0, 1.22));
    float3 sky = LamLowSky(dir, 0.03);
    // Air glows with the light that falls on it. Under a closed roof of leaves that is little, for the first stretch at least.
    sky *= lerp(1.0, float3(0.20, 0.21, 0.165), _LamarioEyeShade * exp(-dist * 0.006));
    color = color * through + LamRoll(sky) * (1.0 - through);
    // Moist air between the trees, thickest while the sun is low: the next row of trunks is a little paler than this one. Its drops are
    // large, so it is white, not blue, and it takes its light from all around.
    // It lies on the land and climbs the hills with it: measured from the ground at both ends of the view, never from the height of the eye.
    // Half as thick as before: on a clear morning the next row of trunks is only a shade paler, and a white veil over every
    // shadow is what makes a picture look milky and rendered.
    float2 lift = _LamMeadowInfo.x > 0.5 ? max(float2(_WorldSpaceCameraPos.y - LamMeadowHeight(_WorldSpaceCameraPos.xz), positionWS.y - LamMeadowHeight(positionWS.xz)), 0.0) : float2(1.6, max(v.y, 0.0));
    float moist = 1.0 - exp(-(1.0 - exp(-max(dist - 12.0, 0.0) / 210.0)) * 210.0 * lerp(0.00010, 0.00030, saturate(1.0 - _MainLightPosition.y * 1.7)) * (exp(-lift.x * 0.06) + exp(-lift.y * 0.06)) * 0.5
        * LamDrift(_WorldSpaceCameraPos + v * 0.45));      // it lies in banks, never as a sheet
    float3 round_ = LamLowSky(float3(dir.x, 0.0, dir.z), 0.12);
    round_ = lerp(dot(round_, float3(0.2126, 0.7152, 0.0722)) * float3(1.02, 1.0, 0.93), round_, 0.25) * lerp(1.0, 0.17, _LamarioEyeShade * exp(-dist * 0.006));
    return lerp(color, LamRoll(round_), moist);
}
#endif
