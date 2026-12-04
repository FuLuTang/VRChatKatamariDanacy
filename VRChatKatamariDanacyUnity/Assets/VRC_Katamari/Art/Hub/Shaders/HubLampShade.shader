// The hub's pendant lamp shade (owner 2026-11-30: the shade read as one dead-white blob, no bulb,
// no light through it). Opaque, so nothing to sort: the outside is lit like Standard (probes,
// lights), and the lamp's own bulb adds three small terms on top. Where the bulb is comes from
// the mesh, not the object transform: Tools/hubart/import_props.py (bake_bulb_data) writes per
// vertex colour R = dot(normal, direction to the bulb) * 0.5 + 0.5 and G = distance / 0.5 m. The
// hub's props are static-batched, and a batched renderer's object-to-world matrix is the identity.
//   inside glow : the side facing the bulb takes _InnerTint, lit by the bulb (falls off over _FalloffM);
//   transmission: the side facing away shows the bulb through the shade, in the shade's colour;
//   rim         : a faint Fresnel edge.
// Their sum is capped at _EmissionMax so the shade never clips to white. Values come from the
// material record in Tools/hubart/hub_props.json (shaderParams), set on import by
// Editor/Hub/HubPropImportPostprocessor.cs; nothing is tuned by hand.
// Single-pass stereo instancing: a Surface Shader; Unity's generator emits the instancing and
// stereo macros (UNITY_VERTEX_INPUT_INSTANCE_ID, UNITY_VERTEX_OUTPUT_STEREO, ...) in every pass.
Shader "VRCKatamari/HubLampShade"
{
    Properties
    {
        _Color ("Colour", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0, 1)) = 0.5
        _Metallic ("Metallic", Range(0, 1)) = 0
        _BulbColor ("Bulb colour", Color) = (1, 0.82, 0.6, 1)
        _InnerTint ("Inside colour", Color) = (0.95, 0.9, 0.8, 1)
        _InnerGlow ("Inside glow", Range(0, 2)) = 0.8
        _Transmission ("Light through the shade", Range(0, 1)) = 0.3
        _FalloffM ("Bulb falloff distance (m)", Float) = 0.15
        _RimColor ("Rim colour", Color) = (1, 0.9, 0.75, 1)
        _RimStrength ("Rim strength", Range(0, 1)) = 0.08
        _FresnelPower ("Rim power", Range(0.5, 8)) = 4
        _EmissionMax ("Glow ceiling", Range(0, 1)) = 0.9
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert
        #pragma target 3.0

        sampler2D _MainTex;
        fixed4 _Color;
        half _Glossiness;
        half _Metallic;
        fixed4 _BulbColor;
        fixed4 _InnerTint;
        half _InnerGlow;
        half _Transmission;
        float _FalloffM;
        fixed4 _RimColor;
        half _RimStrength;
        half _FresnelPower;
        half _EmissionMax;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldNormal; // o.Normal is not written, so this and viewDir are world space
            float3 viewDir;
            float2 bulb;        // (dot(normal, to bulb), distance in metres), from the vertex colour
        };

        // the vertex colour's range for the distance (Tools/hubart/import_props.py BULB_DATA_RANGE_M)
        #define BULB_DATA_RANGE_M 0.5

        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.bulb = float2(v.color.r * 2.0 - 1.0, v.color.g * BULB_DATA_RANGE_M);
        }

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 albedo = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            float3 n = normalize(IN.worldNormal);
            float3 v = normalize(IN.viewDir);
            float ndl = IN.bulb.x;
            float dist = IN.bulb.y;
            float k = dist / max(_FalloffM, 1e-3);
            float near = 1.0 / (1.0 + k * k);
            float inside = saturate(ndl * 4.0);

            o.Albedo = lerp(albedo.rgb, _InnerTint.rgb, inside);
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1;

            float3 glow = _InnerTint.rgb * _BulbColor.rgb * (_InnerGlow * saturate(ndl) * near);
            float3 through = albedo.rgb * _BulbColor.rgb * (_Transmission * saturate(-ndl) * near);
            float rim = pow(1.0 - saturate(dot(n, v)), _FresnelPower) * _RimStrength;
            o.Emission = min(glow + through + _RimColor.rgb * rim, (float3)_EmissionMax);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
