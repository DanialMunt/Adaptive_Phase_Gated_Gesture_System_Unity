Shader "Custom/ClipPlaneUnlit"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (1,1,1,1)
        _MainTex("Texture", 2D) = "white" {}
        _ClipPlanePoint("Clip Plane Point", Vector) = (0,0,0,1)
        _ClipPlaneNormal("Clip Plane Normal", Vector) = (0,1,0,0)
        _ClipEnabled("Clip Enabled", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _BaseColor;

            float4 _ClipPlanePoint;
            float4 _ClipPlaneNormal;
            float _ClipEnabled;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
                float3 worldPos : TEXCOORD1;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                if (_ClipEnabled > 0.5)
                {
                    float3 p0 = _ClipPlanePoint.xyz;
                    float3 n  = normalize(_ClipPlaneNormal.xyz);

                    float d = dot(i.worldPos - p0, n);
                    // if d > 0 => clipped away (you can flip sign if you want)
                    clip(-d);
                }

                fixed4 col = tex2D(_MainTex, i.uv) * _BaseColor;
                return col;
            }
            ENDCG
        }
    }
}
