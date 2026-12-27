// Paints the clouds onto a dome (stereographic map of the sky), one band of rows at a time. LamarioSky keeps two
// paintings and fades between them, so each can take its time: 110 steps along every ray, with the sun's way through
// the cloud measured at each. rgb = light from the cloud, a = how much sky shows through.
Shader "Hidden/Lamario/Clouds"
{
    Properties { [NoScaleOffset] _CloudNoise ("Cloud noise (3D)", 3D) = "white" {} }
    SubShader
    {
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Include/LamarioCommon.hlsl"
            TEXTURE3D(_CloudNoise); SAMPLER(sampler_CloudNoise);
            float4 _SunDirection, _SunColor, _WindOffset, _Band;      // _Band: first and last row, 0..1
            float _CloudCoverage, _Storm, _LightningFlash;
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; };
            V Vert(uint id : SV_VertexID)
            {
                V o;
                float2 c = float2(id == 1 || id == 4 || id == 5, id == 2 || id == 3 || id == 5);
                o.uv = float2(c.x, lerp(_Band.x, _Band.y, c.y));
                o.p = float4(o.uv * 2.0 - 1.0, 0.0, 1.0);
                #if UNITY_UV_STARTS_AT_TOP
                o.p.y = -o.p.y;
                #endif
                return o;
            }

            #define BASE 1400.0
            #define TOP  3100.0
            #define R    6371000.0

            float CloudDensity(float3 p, float detail)
            {
                float h = saturate((p.y - BASE) / (TOP - BASE));
                float3 q = p; q.xz += _WindOffset.xz;
                // Weather: where clouds gather at all, over several kilometres.
                float gather = SAMPLE_TEXTURE3D_LOD(_CloudNoise, sampler_CloudNoise, float3(q.x, 0.37 / 0.000036, q.z) * 0.000036, 0).r;
                float cover = lerp(_CloudCoverage * 1.30 - 0.14, 1.0, _Storm * 0.4) + (gather - 0.5) * lerp(1.15, 0.35, _CloudCoverage);
                if (cover < 0.02) return 0.0;
                float4 n = SAMPLE_TEXTURE3D_LOD(_CloudNoise, sampler_CloudNoise, q * float3(1, 1.35, 1) * 0.000135, 0);
                float shape = n.r * 0.70 + n.g * 0.22 + n.b * 0.08;
                // Flat bottoms, billowing tops: thin cover makes low cumulus, thick cover fills the layer.
                float tall = lerp(0.34, 1.0, saturate(cover * 1.1 + (n.r - 0.45) * 0.9));      // where the air rises fastest a cloud towers
                float profile = saturate(h * 14.0) * saturate((tall - h) / (tall * 0.75));
                float d = saturate((shape - (1.0 - saturate(cover)) * 0.835 - (1.0 - profile) * 0.40) * 2.4);
                if (d > 0.0 && detail > 0.5)
                {
                    float3 e = SAMPLE_TEXTURE3D_LOD(_CloudNoise, sampler_CloudNoise, q * 0.00105 + float3(0, n.g * 0.2, 0), 0).gba;
                    float3 f = SAMPLE_TEXTURE3D_LOD(_CloudNoise, sampler_CloudNoise, q * 0.0047, 0).gba;
                    float bite = e.x * 0.40 + e.y * 0.28 + f.x * 0.20 + f.y * 0.12;
                    // Cauliflower: small firm heads on large ones. Frayed only underneath, where the cloud dissolves.
                    float3 g = SAMPLE_TEXTURE3D_LOD(_CloudNoise, sampler_CloudNoise, q * 0.0135, 0).gba; bite = bite * 0.91 + (g.x * 0.6 + g.y * 0.4) * 0.09;
                    d = saturate((d - (1.0 - bite) * 0.95 * (1.0 - d * 0.40)) * lerp(1.5, 2.6, saturate(h * 2.5))) ; d *= smoothstep(0.02, 0.34, d);      // no loose crumbs
                }
                return d;
            }

            float Phase(float mu, float g) { return 0.0795775 * (1.0 - g * g) / pow(max(1.0 + g * g - 2.0 * g * mu, 1e-4), 1.5); }

            float4 Clouds(float3 dir, float2 pix, float3 skyLow, float3 skyUp)
            {
                if (dir.y < 0.012 || _CloudCoverage < 0.01) return float4(0, 0, 0, 1);
                // The layer curves with the Earth, so clouds sink towards the horizon.
                float b = R * dir.y;
                float t0 = -b + sqrt(b * b + 2.0 * R * BASE), t1 = -b + sqrt(b * b + 2.0 * R * TOP);
                float far01 = saturate(t0 / 42000.0);
                if (far01 >= 1.0) return float4(0, 0, 0, 1);
                t1 = min(t1, t0 + 9000.0);
                const int N = 110;
                float dt = (t1 - t0) / N;
                float t = t0 + dt * (0.35 + 0.3 * frac(52.9829189 * frac(dot(pix, float2(0.06711056, 0.00583715)))));
                float3 L = _SunDirection.xyz;
                float mu = dot(dir, L);
                float ph = lerp(Phase(mu, 0.72), Phase(mu, -0.18), 0.45) * 12.566371;
                float through = 1.0;
                float3 light = 0.0;
                const float ext = 0.034;
                for (int i = 0; i < N && through > 0.02; i++, t += dt)
                {
                    float3 p = dir * t;
                    float drop = dot(p.xz, p.xz) / (2.0 * R);
                    p.y += drop;
                    float d = CloudDensity(p, 1.0);
                    if (d <= 0.001) continue;
                    float h = saturate((p.y - BASE) / (TOP - BASE));
                    float od = 0.0, ls = 55.0;
                    float3 lp = p;
                    for (int k = 0; k < 6; k++) { lp += L * ls; od += CloudDensity(lp, k < 2 ? 1.0 : 0.0) * ls; ls *= 1.55; }
                    od *= ext;
                    // Single scattering plus two softer octaves standing in for light that bounced many times.
                    float beer = exp(-od) * ph * 0.34 + exp(-od * 0.22) * 0.20 + exp(-od * 0.05) * 0.07;
                    // How much sky a point sees: little in the folds between two heads, much on their tops.
                    float roof = (CloudDensity(p + float3(35, 90, 20), 1.0) * 90.0 + CloudDensity(p + float3(-60, 260, -40), 0.0) * 220.0) * ext, open_ = 0.30 + 0.70 * exp(-roof * 0.35);
                    float powder = 1.0 - 0.55 * exp(-d * 9.0);
                    float3 amb = lerp(skyLow * 0.42, skyUp * 1.05, 0.2 + h * 0.8) * lerp(1.0, 0.5, _Storm * (1.0 - h)) * open_;
                    float3 s = _SunColor.rgb * beer * powder * 0.80 * lerp(1.0, 0.35, _Storm) + amb;
                    s += _LightningFlash * float3(0.9, 1.0, 1.25) * 3.0 * (1.0 - h);
                    float a = exp(-d * ext * dt * 1.0);
                    light += through * (1.0 - a) * s;
                    through *= a;
                }
                // Ice far above: thin combed streaks, barely there.
                float2 ice = dir.xz * (8200.0 / max(dir.y + 0.09, 0.05)); ice = float2(dot(ice, float2(0.8, 0.6)), dot(ice, float2(-0.6, 0.8)));
                float comb = SAMPLE_TEXTURE3D_LOD(_CloudNoise, sampler_CloudNoise, float3(ice.x * 0.000021, 0.2, ice.y * 0.00013), 0).r;
                float2 kink = ice + (comb - 0.5) * 700.0;
                float hair = SAMPLE_TEXTURE3D_LOD(_CloudNoise, sampler_CloudNoise, float3(kink.x * 0.00005, 0.7, kink.y * 0.00046), 0).g, veil = SAMPLE_TEXTURE3D_LOD(_CloudNoise, sampler_CloudNoise, float3(ice.x * 0.000012, 0.5, ice.y * 0.000017), 0).r;
                float thin = smoothstep(0.42, 0.75, veil) * smoothstep(0.25, 1.0, comb * 0.6 + hair * 0.4) * 0.13 * (1.0 - _Storm);
                light += through * thin * (_SunColor.rgb * (0.10 + 0.05 * ph) + skyLow * 0.35); through *= 1.0 - thin;
                float fade = smoothstep(1.0, 0.35, far01) * smoothstep(0.012, 0.05, dir.y);
                return float4(light * fade, lerp(1.0, through, fade));
            }

            float4 Frag(V i) : SV_Target
            {
                float2 s = i.uv * 2.0 - 1.0;
                float r2 = dot(s, s);
                if (r2 > 1.05) return float4(0, 0, 0, 1);
                float3 dir = normalize(float3(2.0 * s.x, max(1.0 - r2, 0.0), 2.0 * s.y) / (1.0 + r2));
                float3 low = SAMPLE_TEXTURE2D_LOD(_LamarioSkyView, sampler_LamarioSkyView, LamSkyUV(normalize(float3(dir.x, 0.08, dir.z))), 0).rgb;
                float3 up = SAMPLE_TEXTURE2D_LOD(_LamarioSkyView, sampler_LamarioSkyView, LamSkyUV(float3(0, 1, 0)), 0).rgb;
                return Clouds(dir, i.p.xy, low, up);
            }
            ENDHLSL
        }
    }
}
