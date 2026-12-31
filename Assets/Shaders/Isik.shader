Shader "SwertQ/Isik"
{
    Properties { _Color ("Renk", Color) = (1,0.6,0.25,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _Color; float _Glow;
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            half4 frag() : SV_Target { return half4(_Color.rgb * (0.25 + _Glow * 3.2), 1); }
            ENDCG
        }
    }
    FallBack "Diffuse"
}
