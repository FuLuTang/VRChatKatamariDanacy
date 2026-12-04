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
Shader "VRCKatamari/HubWindowGlass"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.86, 0.92, 0.95, 1)
        _CenterAlpha ("Alpha looking straight through", Range(0, 1)) = 0.05
        _EdgeAlpha ("Extra alpha at grazing angles", Range(0, 1)) = 0.35
        _FresnelPower ("Fresnel power", Range(0.5, 8)) = 5
        _ReflectionStrength ("Reflection strength", Range(0, 1)) = 0.3
        _ReflectionMip ("Reflection blur (mip)", Range(0, 8)) = 2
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
            half _ReflectionMip;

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
                half3 rgb = lit * a + refl * (_ReflectionStrength * (0.15 + 0.85 * f));
                return fixed4(rgb, a);
            }
            ENDCG
        }
    }
}
