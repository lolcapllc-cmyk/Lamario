#ifndef LAMARIO_ATMOSPHERE_INCLUDED
#define LAMARIO_ATMOSPHERE_INCLUDED
// Sunlight scattered in the Earth's air: Rayleigh (blue), haze (Mie) and ozone, integrated along the view ray.
// Units: the sun outside the atmosphere has strength 1; multiply by the light intensity used in the scene.

static const float3 LAM_RAYLEIGH = float3(5.802e-6, 13.558e-6, 33.1e-6);
static const float3 LAM_OZONE = float3(0.650e-6, 1.881e-6, 0.085e-6);
#define LAM_EARTH 6371000.0
#define LAM_AIR   6451000.0

float LamToSphere(float3 o, float3 d, float r)      // distance to the inside of a sphere around the Earth's centre
{
    float b = dot(o, d), c = dot(o, o) - r * r, h = b * b - c;
    return h < 0.0 ? -1.0 : -b + sqrt(h);
}

float3 LamDensity(float h) { h = max(h, 0.0); return float3(exp(-h / 8000.0), exp(-h / 1200.0), max(0.0, 1.0 - abs(h - 25000.0) / 15000.0)); }

float3 LamExtinction(float3 depth, float mie) { return exp(-(LAM_RAYLEIGH * depth.x + mie * 1.11 * depth.y + LAM_OZONE * depth.z)); }

float3 LamSunThrough(float3 p, float3 sun, float mie)
{
    float r = length(p), mu = dot(p, sun) / r;
    float horizon = -sqrt(max(0.0, 1.0 - (LAM_EARTH / r) * (LAM_EARTH / r)));
    float lit = smoothstep(horizon - 0.012, horizon + 0.012, mu);
    if (lit <= 0.0) return 0.0;
    float len = LamToSphere(p, sun, LAM_AIR);
    float3 depth = 0.0;
    const int N = 8;
    float last = 0.0;
    for (int i = 1; i <= N; i++)
    {
        float t = (float)i / N; t = t * t * len;
        depth += LamDensity(length(p + sun * (t + last) * 0.5) - LAM_EARTH) * (t - last);
        last = t;
    }
    return LamExtinction(depth, mie) * lit;
}

float3 LamSky(float3 dir, float3 sun, float mie, float height, int steps)
{
    float3 o = float3(0.0, LAM_EARTH + max(height, 10.0), 0.0);
    dir.y = max(dir.y, 0.0005);
    float len = LamToSphere(o, normalize(dir), LAM_AIR);
    dir = normalize(dir);
    float mu = dot(dir, sun);
    float pr = 0.0596831 * (1.0 + mu * mu);
    const float g = 0.78;
    float pm = 0.1193662 * (1.0 - g * g) * (1.0 + mu * mu) / ((2.0 + g * g) * pow(max(1.0 + g * g - 2.0 * g * mu, 1e-4), 1.5));
    float3 depth = 0.0, sum = 0.0;
    float last = 0.0;
    for (int i = 1; i <= steps; i++)
    {
        float t = (float)i / steps; t = t * t * len;
        float ds = t - last;
        float3 p = o + dir * (t + last) * 0.5;
        float3 d = LamDensity(length(p) - LAM_EARTH);
        depth += d * ds;
        float3 seen = LamExtinction(depth, mie);
        float3 s = LamSunThrough(p, sun, mie);
        // Light bounced more than once brightens and whitens the lower sky; approximated as an even glow.
        float3 many = s * 0.035 + 0.012 * saturate(sun.y * 4.0 + 0.45);
        sum += seen * ds * (d.x * LAM_RAYLEIGH * (s * pr + many) + d.y * mie * (s * pm + many));
        last = t;
    }
    return sum * 3.1415927;       // the scene's light intensity is irradiance / pi
}
#endif
