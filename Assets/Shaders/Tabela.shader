// Dünyadaki yazılar: tek yüzlü, derinliğe uyar
Shader "SwertQ/Tabela"
{
    Properties { _MainTex ("Yazı", 2D) = "white" {} _Color ("Renk", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Back ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex; fixed4 _Color, _TextureSampleAdd;
            struct a { float4 vertex : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            v2f vert(a v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.color = v.color * _Color; o.uv = v.uv; return o; }
            fixed4 frag(v2f i) : SV_Target { return (tex2D(_MainTex, i.uv) + _TextureSampleAdd) * i.color; }
            ENDCG
        }
    }
}
