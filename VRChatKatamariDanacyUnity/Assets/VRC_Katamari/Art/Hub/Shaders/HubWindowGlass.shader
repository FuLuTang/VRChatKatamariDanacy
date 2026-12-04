// The hub windows' glass (owner 2026-11-30): almost clear when looked through (_CenterAlpha), a
// little more at grazing angles (_EdgeAlpha, Fresnel), with the room's reflection probe mirrored
// faintly on top (_ReflectionStrength) and a slight tint lit by the light probes. The view out to
// the backdrop stays readable: no GrabPass, no screen reads, no depth write.
// Premultiplied blend: the tint covers alpha of the view, the reflection only adds light.
// Render queue: from the material record (Tools/hubart/hub_props.json renderQueue 2503), after
// the backdrop's blended layers (village 2501, orchard 2502) and its cut-out near layer (2450),
// so the pane is drawn over everything seen through it. Both sides are drawn (Cull Off): the
// pane is a single sheet; its back faces turn their normal round (VFACE).
// Single-pass stereo instancing: the instancing and stereo macros below, as Unity 2022.3's
// Built-in pipeline asks of a vertex/fragment shader.
// Reflection share = _ReflectionStrength x (_ReflectionFloor + (1 - _ReflectionFloor) x Fresnel),
// Fresnel = (1 - cos(view angle))^_FresnelPower. Not physical (Schlick's power 5 keeps a pane
// clear until grazing angles, and a bright view outside hides what little it reflects): the
// owner wants the glass seen when looked at aslant (2026-12-04), so the power is low and the
// floor - the share looking straight through - small, which keeps the view clear head-on.
// Streaks: two parallel diagonal highlight bands (a wide one and a thin one beside it) repeating
// across the pane, the stylised-game sign for "glass" (owner 2026-12-04: a reflection of the
// room alone is not seen at a glance over a bright view). They are laid in world space along the
// wall (no UVs needed, the same in both eyes, they do not swim), anti-aliased with fwidth, a
// little stronger aslant (x (0.6 + 0.4 Fresnel)); each adds white light and a little cover.
Shader "VRCKatamari/HubWindowGlass"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.86, 0.92, 0.95, 1)
        _CenterAlpha ("Alpha looking straight through", Range(0, 1)) = 0.05
        _EdgeAlpha ("Extra alpha at grazing angles", Range(0, 1)) = 0.35
        _FresnelPower ("Fresnel power", Range(0.5, 8)) = 5
        _ReflectionStrength ("Reflection strength", Range(0, 1)) = 0.3
        _ReflectionFloor ("Reflection share looking straight through", Range(0, 1)) = 0.15
        _ReflectionMip ("Reflection blur (mip)", Range(0, 8)) = 2
        _StreakStrength ("Streak strength (0 = none)", Range(0, 1)) = 0
        _StreakSpacingM ("Streak repeat (m)", Float) = 1.1
        _StreakWidthM ("Wide streak width (m); the thin one is 0.35 of it", Float) = 0.1
        _StreakAngleDeg ("Streak angle from horizontal (degrees)", Float) = 55
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 3.0
            #include "UnityCG.cginc"

            fixed4 _Tint;
            half _CenterAlpha;
            half _EdgeAlpha;
            half _FresnelPower;
            half _ReflectionStrength;
            half _ReflectionFloor;
            half _ReflectionMip;
            half _StreakStrength;
            float _StreakSpacingM;
            float _StreakWidthM;
            float _StreakAngleDeg;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            // 1 inside [a, b] of the repeat (in metres along the streak's normal), soft over one pixel
            float Band(float t, float a, float b, float aa)
            {
                return saturate((t - a) / aa + 0.5) * saturate((b - t) / aa + 0.5);
            }

            fixed4 frag (v2f i, fixed facing : VFACE) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = normalize(i.worldNormal) * (facing > 0 ? 1.0 : -1.0);
                float3 v = normalize(UnityWorldSpaceViewDir(i.worldPos));
                float f = pow(1.0 - saturate(dot(n, v)), _FresnelPower);
                half3 refl = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, reflect(-v, n), _ReflectionMip),
                    unity_SpecCube0_HDR);
                half a = saturate(_CenterAlpha + _EdgeAlpha * f);
                half3 lit = _Tint.rgb * max(ShadeSH9(half4(n, 1)), 0);
                half3 rgb = lit * a + refl * (_ReflectionStrength * (_ReflectionFloor + (1.0 - _ReflectionFloor) * f));

                // streaks along the pane: the wall's horizontal (from the mesh normal, not the
                // flipped one, so both sides agree) and up, turned by the angle
                float3 along = normalize(cross(float3(0, 1, 0), normalize(i.worldNormal)) + float3(1e-5, 0, 0));
                float ang = radians(_StreakAngleDeg);
                float t = dot(i.worldPos, along) * cos(ang) + i.worldPos.y * sin(ang);
                float aa = max(fwidth(t), 1e-4);
                float local = t - floor(t / _StreakSpacingM) * _StreakSpacingM;
                float w = _StreakWidthM;
                float streak = max(Band(local, 0.0, w, aa), Band(local, 1.5 * w, 1.85 * w, aa));
                half k = _StreakStrength * streak * (0.6 + 0.4 * f);
                rgb += k;
                a = saturate(a + 0.5 * k);
                return fixed4(rgb, a);
            }
            ENDCG
        }
    }
}
