// The controller ray: a warm, glowing beam with small beads of light running out along it.
// Drawn additively by the XR line visual's LineRenderer (stretched UVs: x along the line,
// y across it). The colour and alpha come from the line's colour gradient (brighter while the
// ray is on something it can use); _Length is the line's length in metres, set per frame,
// so the beads keep their spacing whatever the length.
// It lives in a Resources folder so builds always include it for Shader.Find.
Shader "CogVR/Ray"
{
    Properties
    {
        _Length ("Line Length (m)", Float) = 1
        _Spacing ("Bead Spacing (m)", Float) = 0.12
        _Speed ("Bead Speed (m/s)", Float) = 0.35
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One One
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float _Length;
            float _Spacing;
            float _Speed;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float across = abs(i.uv.y * 2.0 - 1.0);            // 0 on the centre line, 1 at the edge
                float core = 1.0 - smoothstep(0.0, 0.32, across);
                float glow = (1.0 - across) * (1.0 - across);

                float dist = i.uv.x * _Length;                      // metres from the start
                float phase = frac((dist - _Time.y * _Speed) / max(_Spacing, 0.001));
                float bead = 1.0 - smoothstep(0.0, 0.09, abs(phase - 0.5));

                float fadeIn = saturate(dist / 0.03);               // soft start just past the controller
                float k = (core * (0.55 + 1.1 * bead) + glow * 0.35) * fadeIn * i.color.a;
                return fixed4(i.color.rgb * k, 1.0);
            }
            ENDCG
        }
    }
}
