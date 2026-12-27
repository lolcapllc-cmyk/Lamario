// Rivers, lakes and the sea for URP. What a camera sees in water: the bed refracted and tinted by the depth it is seen through,
// the real surroundings mirrored in a rippled surface (traced on screen, sky where the trace leaves it), sun glitter, and foam where it breaks.
// Needs the depth and opaque textures of the URP asset.
Shader "Lamario/StreamWater"
{
    Properties
    {
        [NoScaleOffset] _Ripples ("Ripple normals", 2D) = "bump" {}
        [NoScaleOffset] _Foam ("Foam", 2D) = "black" {}
        _Absorb ("Absorption per metre (rgb), x river", Vector) = (0.42, 0.17, 0.24, 0)
        _Scatter ("Light scattered back by the water", Color) = (0.026, 0.034, 0.018, 1)
        _Murk ("Scattering per metre", Float) = 0.20
        _Ripple ("Ripple strength", Float) = 1
        _Refraction ("Refraction", Float) = 0.33
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-10" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "Assets/Shaders/Include/LamarioCommon.hlsl"
            #include "Assets/Shaders/Include/LamarioMeadow.hlsl"

            TEXTURE2D(_Ripples); SAMPLER(sampler_Ripples);
            TEXTURE2D(_Foam);    SAMPLER(sampler_Foam);
            float4 _WaterImpacts[16];     // x, z, start time, energy
            int _WaterImpactCount;
            TEXTURE2D(_LamMirror); SAMPLER(sampler_LamMirror);
            float4x4 _LamMirrorVP; float4 _LamMirrorInfo;      // on, height of the water, rows

            CBUFFER_START(UnityPerMaterial)
                float4 _Absorb, _Scatter;
                float _Murk, _Ripple, _Refraction;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 flow : TEXCOORD1;      // metres per second (world x, z)
                float2 fall : TEXCOORD2;      // x = rapids 0..1, y < -0.5 on the open sea
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 flow : TEXCOORD1;
                float2 kind : TEXCOORD2;      // x = rapids, y = sea
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float sea = max(step(v.fall.y, -0.5), step(o.positionWS.y, -41.6));
                o.positionWS.y += _LamarioTideOffset * sea;
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.flow = v.flow;
                o.kind = float2(v.fall.x, sea);
                return o;
            }

            // Rings from things that touch the water.
            float2 Impacts(float2 xz)
            {
                float2 slope = 0.0;
                for (int n = 0; n < min(_WaterImpactCount, 16); n++)
                {
                    float4 hit = _WaterImpacts[n];
                    float age = max(_Time.y - hit.z, 0.0);
                    if (age > 5.0) continue;
                    float2 d = xz - hit.xy;
                    float r = max(length(d), 1e-3), x = r - age * 1.4;
                    slope += d / r * cos(x * 14.0) * exp(-abs(x) * 3.2 - age * 0.9) * hit.w * 0.35;
                }
                return slope;
            }

            float2 Rain(float2 xz)
            {
                float2 tilt = 0.0;
                [unroll] for (int k = 0; k < 2; k++)
                {
                    float2 g = xz * (4.6 + k * 2.1) + k * 13.7, cell = floor(g), f = frac(g) - 0.5;
                    float clock = _Time.y * 1.4 + LamHash(cell) * 7.0;
                    float2 d = f - (LamHash2(cell + floor(clock) * 3.1) - 0.5) * 0.5;
                    float len = max(length(d), 1e-3), ph = frac(clock), x = len - ph * 0.45;
                    tilt += d / len * sin(x * 60.0) * exp(-abs(x) * 28.0) * (1.0 - ph) * step(1.0 - _LamarioWeatherRain, LamHash(cell + floor(clock)));
                }
                return tilt * 0.22;
            }

            // Slope of one octave of ripples, carried along by the current (two staggered copies hide the reset).
            float2 Wave(float2 xz, float2 vel, float metres, float turn)
            {
                float s, c; sincos(turn, s, c);
                float2x2 R = float2x2(c, -s, s, c);
                const float cycle = 3.0;
                float phase = _Time.y / cycle + turn * 0.37 + LamNoise(xz * 0.07) * 0.8;
                float a = frac(phase), b = frac(phase + 0.5);
                float2 uv = mul(R, xz) / metres, mv = mul(R, vel) * cycle / metres;
                float2 n0 = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, uv - mv * a + turn).wy * 2.0 - 1.0;
                float2 n1 = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, uv - mv * b + turn + 0.43).wy * 2.0 - 1.0;
                #if defined(UNITY_NO_DXT5nm)
                n0 = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, uv - mv * a + turn).xy * 2.0 - 1.0;
                n1 = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, uv - mv * b + turn + 0.43).xy * 2.0 - 1.0;
                #endif
                return mul(lerp(n0, n1, abs(a * 2.0 - 1.0)), R);
            }

            // Walks the reflected ray across the screen until it goes behind something. a = how sure the hit is.
            float4 Trace(float3 p, float3 dir, float dither)
            {
                float3 vp = TransformWorldToView(p), vd = TransformWorldToViewDir(dir);
                float reach = vd.z > 0.0 ? min(160.0, (-vp.z - _ProjectionParams.y) / max(vd.z, 1e-4) * 0.98) : 160.0;
                float last = 0.0;
                const int N = 64;
                for (int k = 1; k <= N; k++)
                {
                    float f = (k - 1 + dither) / N;
                    float t = reach * f * f + 0.05;
                    float3 q = vp + vd * t;
                    float4 cs = mul(UNITY_MATRIX_P, float4(q, 1.0));
                    float2 uv = cs.xy / cs.w * float2(0.5, 0.5 * _ProjectionParams.x) + 0.5;
                    if (any(abs(uv - 0.5) > 0.5)) return 0.0;
                    float scene = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                    float behind = -q.z - scene;
                    if (behind > 0.0 && behind < 0.4 + (t - last) * 1.6 + saturate(t * 0.05 - 0.3) * 7.0)     // a wood far off is thick, a reed close by is not
                    {
                        float lo = last, hi = t;
                        [unroll] for (int j = 0; j < 5; j++)
                        {
                            float m = (lo + hi) * 0.5;
                            float3 qm = vp + vd * m;
                            float4 cm = mul(UNITY_MATRIX_P, float4(qm, 1.0));
                            uv = cm.xy / cm.w * float2(0.5, 0.5 * _ProjectionParams.x) + 0.5;
                            if (-qm.z > LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams)) hi = m; else lo = m;
                        }
                        float2 e = saturate((0.5 - abs(uv - 0.5)) * float2(9.0, 9.0));
                        return float4(SAMPLE_TEXTURE2D_X_LOD(_CameraOpaqueTexture, sampler_CameraOpaqueTexture, UnityStereoTransformScreenSpaceTex(uv), 0).rgb, e.x * e.y);
                    }
                    last = t;
                }
                return 0.0;
            }

            // Hills and woods the ray would meet, wherever they are: 0 = open sky, 1 = hidden.
            float Shore(float3 p, float3 d)
            {
                if (_LamMeadowInfo.x < 0.5) return 0.0;
                float hidden = 0.0, t = 5.0;
                [unroll] for (int k = 0; k < 11; k++) { float3 q = p + d * t; if (max(abs(q.x), abs(q.z)) < 990.0) { float crown = LamWorldMap(q.xz).r; float top = LamMeadowHeight(q.xz) + smoothstep(0.10, 0.45, crown) * (13.0 + 7.0 * LamNoise(q.xz * 0.35)); hidden = max(hidden, saturate((top - q.y) / (0.8 + t * 0.03) + 0.5)); } t *= 1.42; }
                return hidden;
            }

            // The true mirror image (LamarioMirror.cs). Slopes too small to see tilt the mirror this way and that within one pixel: the
            // image is drawn out towards the eye, as every lamp and trunk over water is.
            float4 Mirror(float3 p, float3 V, float2 slope, float sigma, float dist)
            {
                float3 sum = 0.0; float all = 0.0, inside = 0.0;
                float2 to = V.xz / max(length(V.xz), 1e-3);
                [unroll] for (int k = -3; k <= 3; k++)
                {
                    float w = exp(-k * k * 0.22);
                    float2 s = slope + to * (k * 0.75 * sigma);
                    float3 n = normalize(float3(-s.x, 1.0, -s.y)), r = reflect(-V, n); r.y = max(abs(r.y), 0.003);
                    float3 q = p + r * (25.0 + dist);
                    float4 cs = mul(_LamMirrorVP, float4(q, 1.0));
                    float2 uv = cs.xy / max(cs.w, 1e-3) * 0.5 + 0.5, e = saturate((0.5 - abs(uv - 0.5)) * 24.0);
                    float mip = log2(max(sigma * 0.6 * _LamMirrorInfo.z, 1.0));
                    sum += w * min(SAMPLE_TEXTURE2D_LOD(_LamMirror, sampler_LamMirror, saturate(uv), min(mip, 5.0)).rgb, 30.0);
                    all += w; inside += w * e.x;
                }
                return float4(sum / all, inside / all);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 screen = GetNormalizedScreenSpaceUV(i.positionCS);
                float3 p = i.positionWS;
                float3 toEye = _WorldSpaceCameraPos - p;
                float dist = length(toEye);
                float3 V = toEye / dist;
                float eye = i.positionCS.w;
                float straight = LinearEyeDepth(SampleSceneDepth(screen), _ZBufferParams) - eye;
                clip(straight);
                clip(_LamMirrorInfo.x > 0.5 && _WorldSpaceCameraPos.y < _LamMirrorInfo.y ? -1.0 : 1.0);      // the eye below the surface that draws the mirror image has no pictures to look through water with: it would be black
                float slant = dist / max(eye, 1e-3);                          // eye depth -> metres along the ray
                float column = straight * slant * max(V.y, 0.06);             // rough depth of water straight down

                float sea = i.kind.y, speed = length(i.flow);
                float rough = saturate(i.kind.x) * (1.0 - sea);
                float wind = saturate(_LamarioWind.z);
                float gust = LamGust(p.xz, _Time.y);
                float open = saturate(LamWorldMap(p.xz).g * -0.06);          // wind finds the middle of a lake, not its edge
                open = max(open, sea);

                // ---- shape of the surface: wind ripples where it is open, current where it runs, almost glass where it is still
                float2 drift = i.flow + _LamarioWind.xy * (0.10 + 0.35 * wind) * open;
                // Even on a still day breaths of air roughen it here and there, with glass between.
                float breath = smoothstep(0.42, 0.70, LamNoise(p.xz * 0.045 + _LamarioWind.xy * _Time.y * 0.05 + 21.0) * 0.6 + LamNoise(p.xz * 0.16 + 5.0) * 0.4);
                float calm = 0.010 + 0.030 * breath + 0.10 * wind * (0.35 + 0.65 * gust) * (0.25 + 0.75 * open);
                float run = saturate(speed * 0.8) * 0.13 * smoothstep(0.02, 0.35, column);
                float2 slope = 0.0;
                float fade = 1.0 / (1.0 + dist * 0.02);
                slope += Wave(p.xz, drift * 0.8, 0.55, 0.3) * (calm * 0.7 + run * 0.8 + rough * 0.20) * saturate(1.4 - dist * 0.03);
                slope += Wave(p.xz, drift, 1.7, 1.9) * (calm + run + rough * 0.30) * fade;
                slope += Wave(p.xz, drift * 1.1, 6.3, 4.1) * (calm * 0.9 + run * 0.6 + rough * 0.22);
                slope += Wave(p.xz, _LamarioWind.xy * (1.2 + 3.0 * wind), 23.0, 5.2) * (0.03 + 0.10 * wind) * open;
                slope += Wave(p.xz, _LamarioWind.xy * 5.0, 71.0, 2.6) * 0.09 * sea;
                slope = slope * _Ripple + Impacts(p.xz) + (_LamarioWeatherRain > 0.02 ? Rain(p.xz) * saturate(1.5 - dist * 0.05) : 0.0);
                // Ripples too small for a pixel do not vanish, they blur the mirror.
                float spread = calm * calm * 0.5 + (run + rough * 0.3) * (run + rough * 0.3) * 0.4;
                float alpha2 = 0.0004 + spread * saturate(dist * 0.02) + min(dot(fwidth(slope), fwidth(slope)) * 0.25, 0.02);
                float3 N = normalize(float3(-slope.x, 1.0, -slope.y));

                // ---- below: refracted bed, tinted by every metre of water in between
                float2 off = slope * _Refraction * saturate(column * 1.2) / max(eye * 0.35, 1.0);
                off.x *= _ScreenParams.y / _ScreenParams.x;
                float2 bent = screen + mul((float3x3)UNITY_MATRIX_V, float3(off.x, 0, off.y)).xz * float2(1, -1);
                float under = LinearEyeDepth(SampleSceneDepth(bent), _ZBufferParams) - eye;
                if (under < 0.02) { bent = screen; under = straight; }
                float path = min(under * slant, 60.0);
                float bedDepth = path * max(V.y, 0.06);
                Light sun = GetMainLight(TransformWorldToShadowCoord(p), p, half4(1, 1, 1, 1));
                float3 sunlight = sun.color * sun.shadowAttenuation * sun.distanceAttenuation;
                float3 ambient = SampleSH(float3(0, 1, 0));
                float3 absorb = _Absorb.rgb * lerp(float3(1.75, 1.95, 2.5), 1.0, sea) + _Murk * lerp(0.35, 1.0, saturate(column * 0.4 + sea));
                // The picture of the bed already has the air in front of it: taken off here, put back with the water's own light below.
                float2 dim = float2(_ScreenParams.y / _ScreenParams.x, 1.0) * min(bedDepth * 0.0009, 0.0022) / max(eye * 0.18, 0.6);      // what lies deep is soft: water is never quite clear nor quite still
                float3 bed = max((SampleSceneColor(bent) * 2.0 + SampleSceneColor(bent + dim) + SampleSceneColor(bent - dim) + SampleSceneColor(bent + dim * float2(1, -1)) + SampleSceneColor(bent + dim * float2(-1, 1))) / 6.0 - LamHaze(0.0, p), 0.0);
                // Sun focused by the ripples dances on a shallow bed.
                float2 cp = p.xz - V.xz / max(V.y, 0.2) * bedDepth;
                float c1 = LamNoise(cp * 3.1 + slope * 6.0 + _Time.y * float2(0.55, 0.32)), c2 = LamNoise(cp * 3.7 - _Time.y * float2(0.41, 0.6) + 9.1);
                float web = pow(saturate(1.0 - abs(c1 - c2) * 3.2), 5.0);
                float focus = saturate(bedDepth * 3.5) * exp(-bedDepth * 0.8);
                bed *= 1.0 + (web * 2.6 - 0.35) * focus * saturate(sun.direction.y * 1.5) * dot(sunlight, 0.333) / max(dot(sunlight + ambient, 0.333), 1e-3);
                float3 through = exp(-absorb * (path + bedDepth * 0.6));
                float3 body = _Scatter.rgb * lerp(0.36, 1.0, sea) * (sunlight * saturate(sun.direction.y + 0.1) + ambient) * lerp(1.0, 1.5, sea);
                float3 below = bed * through + body * (1.0 - exp(-(absorb + 0.05) * path));

                // ---- above: what the surface mirrors
                float NoV = saturate(dot(N, V));
                float F = 0.02 + 0.98 * pow(1.0 - NoV, 5.0) / (1.0 + alpha2 * 60.0);
                float3 Rn = reflect(-V, N);
                Rn.y = abs(Rn.y) + 0.004;
                Rn = normalize(Rn);
                half3 sky = GlossyEnvironmentReflection(Rn, sqrt(sqrt(alpha2)) * 0.8, 1.0h);
                // Off screen, low rays of inland water meet the wooded bank, not the sky.
                sky = lerp(sky, LamHaze(ambient * float3(0.050, 0.066, 0.030) + sun.color * float3(0.014, 0.019, 0.006), p + Rn * 30.0), Shore(p, Rn) * 0.94);      // with the mist that hangs before the trees, or the river turns black in rain
                float dither = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                float still = _LamMirrorInfo.x * (1.0 - smoothstep(0.15, 0.6, abs(p.y - _LamMirrorInfo.y))) * (1.0 - sea);
                float3 mirror = sky;
                if (still < 0.99 && F > 0.025) { float4 hit = Trace(p + N * 0.02, Rn, dither); mirror = lerp(sky, hit.rgb, hit.a); }
                if (still > 0.01) { float4 image = Mirror(p, V, slope, sqrt(alpha2) * 0.15, dist); mirror = lerp(mirror, image.rgb, image.a * still); }

                // Drops break the mirror: every ring throws the light of the whole sky at the eye, and black water turns the grey of the clouds.
                mirror = lerp(mirror, LamRoll(LamLowSky(float3(-V.x, 0.0, -V.z), 0.25)) * 0.8, 0.38 * saturate(_LamarioWeatherRain * 1.5) * (1.0 - sea));

                // ---- sun glitter (GGX)
                float3 H = normalize(sun.direction + V);
                // The path of the sun is made of thousands of wavelets that flash one by one, in gusts, with dark water between them: never one white slab.
                float2 flash = Wave(p.xz, _LamarioWind.xy * 0.35 + drift, 0.42, 7.7) * 0.22 + Wave(p.xz, _LamarioWind.xy * 0.5 + drift, 0.15, 9.1) * 0.18;
                flash *= lerp(0.35, 1.0, smoothstep(0.30, 0.65, LamNoise(p.xz * float2(0.11, 0.17) + 3.0))) / (1.0 + dist * 0.03);
                float3 Ng = normalize(float3(-slope.x - flash.x, 1.0, -slope.y - flash.y));
                float NoH = saturate(dot(Ng, H)), NoL = saturate(dot(N, sun.direction));
                float2 fw = fwidth(flash); float tight = 0.00006 + min(dot(fw, fw) * 0.05, 0.0012), tilt = (1.0 - NoH * NoH) / max(NoH * NoH, 1e-3);
                float spec = exp(-tilt / tight) / tight * 0.25 / max(lerp(NoV, 1.0, 0.1), 0.05) * (0.02 + 0.98 * pow(1.0 - saturate(dot(H, V)), 5.0));
                float3 glitter = min(sunlight * spec * NoL, 16.0);

                float3 color = LamHaze(below, p) * (1.0 - F) + mirror * F + glitter;      // what is mirrored has its air already

                // ---- foam: broken water in rapids, a thin broken line where waves touch the shore
                float2 fv = i.flow;
                float fa = frac(_Time.y * 0.45), fb = frac(_Time.y * 0.45 + 0.5);
                // Whitewater is torn into lace and drawn out along the current; it never lies on the water in sheets.
                float2 along = speed > 0.02 ? i.flow / speed : float2(1, 0);
                // The pattern keeps its place on the map and is carried by the current. (Turning it with the current turned it
                // about the middle of the map, hundreds of metres away: the slightest bend tore it into stripes across the river.)
                float2 fuv = p.xz * 0.62 + slope * 0.30, trail = along * 0.17 * saturate(speed * 1.5);
                float2 goneA = i.flow * (fa * 1.38), goneB = i.flow * (fb * 1.38);
                #define LAM_FOAM(uv) (SAMPLE_TEXTURE2D(_Foam, sampler_Foam, uv).r * 0.45 + SAMPLE_TEXTURE2D(_Foam, sampler_Foam, (uv) * 2.9 + 0.17).r * 0.35 + SAMPLE_TEXTURE2D(_Foam, sampler_Foam, (uv) * 7.3 + 0.61).r * 0.20)
                #define LAM_TORN(uv) (LAM_FOAM((uv) - trail) * 0.3 + LAM_FOAM(uv) * 0.4 + LAM_FOAM((uv) + trail) * 0.3)
                float turn = abs(fa * 2.0 - 1.0);
                float ft = lerp(LAM_TORN(fuv - goneA), LAM_TORN(fuv - goneB + 0.31), turn);
                float2 ca = (p.xz - goneA * 1.6) * 0.85, cb = (p.xz - goneB * 1.6) * 0.85 + 7.0;
                float churn = lerp(LamFbm(ca) * 0.65 + LamFbm(ca * 3.3 + 5.0) * 0.35, LamFbm(cb) * 0.65 + LamFbm(cb * 3.3 + 5.0) * 0.35, turn);
                float swash = sea * exp(-column * 2.2) * smoothstep(0.35, 0.8, sin(column * 5.0 + _Time.y * 0.9 + LamNoise(p.xz * 0.15) * 6.0) * 0.5 + 0.5);
                float amount = saturate(rough * (0.25 + 0.75 * smoothstep(0.42, 0.70, churn)) + swash * 0.8);
                amount += sea * smoothstep(0.55, 0.95, wind) * smoothstep(0.62, 0.75, LamFbm(p.xz * 0.12 - _LamarioWind.xy * _Time.y * 0.6)) * 0.5;
                amount = saturate(amount);
                float foam = smoothstep(1.0 - amount * 0.80, 1.45 - amount * 0.70, ft) * 0.85 + amount * amount * 0.10;
                float3 foamLit = 0.72 * (sunlight * saturate(sun.direction.y) + ambient);
                color = lerp(color, LamHaze(foamLit, p), foam);

                // The far sea has no hard edge: miles of air lie on it, and it ends in the very sky that stands above it, clouds and all.
                float gone = sea * smoothstep(250.0, 3200.0, dist);
                [branch] if (gone > 0.0)
                {
                    float3 low = normalize(float3(-V.x, 0.0, -V.z)); low = normalize(low + float3(0, 0.012, 0)); float2 cu = low.xz / (1.0 + low.y) * 0.5 + 0.5;
                    float4 cl = lerp(SAMPLE_TEXTURE2D_LOD(_LamarioCloudsA, sampler_LamarioCloudsA, cu, 0), SAMPLE_TEXTURE2D_LOD(_LamarioCloudsB, sampler_LamarioCloudsA, cu, 0), _LamarioCloudBlend);
                    float3 rim = SAMPLE_TEXTURE2D_LOD(_LamarioSkyView, sampler_LamarioSkyView, LamSkyUV(low), 0).rgb * cl.a + cl.rgb;
                    color = lerp(LamRoll(color), LamRoll(rim), gone * 0.96);
                }
                // The sheet of water reaches a little into the bank. Where only a film of it would lie on dry land there is none.
                float ashore = smoothstep(-0.1, 0.5, LamWorldMap(p.xz).g) * (1.0 - sea);
                return float4(color, smoothstep(0.0, 0.05, straight * slant) * lerp(1.0, smoothstep(0.05, 0.16, column), ashore));
            }
            ENDHLSL
        }
    }
}
