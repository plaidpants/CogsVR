// CogVR's backdrop: the puzzle's background picture, unlit, dimmed, with its edges faded to
// black so the panel melts into the dark stage instead of ending in a visible rectangle.
// Drawn first and without depth, far behind everything.
// It lives in a Resources folder so builds always include it for Shader.Find.
Shader "CogVR/Backdrop"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "black" {}
        _Color ("Color", Color) = (1, 1, 1, 1)
        _EdgeFade ("Edge Fade", Range(0.01, 0.5)) = 0.2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Background" }
        Pass
        {
            ZWrite Off
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _EdgeFade;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 edgeUv : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.edgeUv = v.uv;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 e = min(i.edgeUv, 1.0 - i.edgeUv);
                float fade = smoothstep(0.0, _EdgeFade, e.x) * smoothstep(0.0, _EdgeFade, e.y);
                fixed4 c = tex2D(_MainTex, i.uv) * _Color;
                return fixed4(c.rgb * fade, 1.0);
            }
            ENDCG
        }
    }
}
