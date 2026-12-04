// 液面层的「以 Sprite 为蒙版」着色器。
//
// 干什么：把物品图标的 alpha 当作实心块，向内腐蚀 N 像素得到内腔，然后用 Image.color
// （= LiquidMix 混出来的液体色）填进去。纹理自己的 RGB 默认丢掉 —— 实心图标是棕的、
// 绿的，乘上去液体永远发脏，这跟"蒙版"的本意正好相反。
//
// 和 Image.Type.Filled 的分工：
//   · 液位（装了多少）→ Filled 裁几何体，本 shader 不参与；
//   · 形状（能装到哪）→ 本 shader 腐蚀 alpha；
//   · 颜色（什么液体）→ Image.color → 顶点色，本 shader 直接拿来用。
//
// 为什么颜色走顶点色而不是 material 属性：Image.color 本来就编进顶点色，
// 于是一份材质能被所有容器共享，不会因为"每个瓶子一个材质"把 UGUI 合批打断。
//
// 基于 Unity 内置 UI/Default 改的，Stencil / 裁剪 / AlphaClip 那套原样保留 ——
// 少了它们，放进带 Mask 的窗口里就会漏出来。
Shader "PSInventory/UI-LiquidMask"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        [Header(LiquidMask)]
        _ErodePx ("Erode Pixels", Range(0, 8)) = 2
        [Toggle] _UseTexRGB ("Keep Texture RGB", Float) = 0

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255

        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
        CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex        : SV_POSITION;
                fixed4 color         : COLOR;
                float2 texcoord      : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;   // Unity 自动给，单位 = 一个纹理像素
            fixed4 _Color;
            float _ErodePx;
            float _UseTexRGB;
            float4 _ClipRect;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord = v.texcoord;
                OUT.color = v.color * _Color;
                return OUT;
            }

            // 形态学腐蚀 = 邻域 alpha 取最小。周围一圈只要有一个透明，这个像素就被吃掉，
            // 整块图形于是向内收缩 _ErodePx 像素。
            //
            // 8 方向（十字 4 + 对角 4）而不是完整 5x5 的 24 采样：16x32 的像素图，
            // 8 方向已经看不出方形化，采样数省 2/3。斜向要多走 1.414 倍才等价，
            // 这里不修正 —— 像素风要的就是硬边，修了反而糊。
            float ErodeAlpha(float2 uv)
            {
                float2 t = _MainTex_TexelSize.xy * _ErodePx;

                float a = tex2D(_MainTex, uv).a;      // 含自己：_ErodePx = 0 时退化成普通 alpha 乘

                a = min(a, tex2D(_MainTex, uv + float2( t.x,    0)).a);
                a = min(a, tex2D(_MainTex, uv + float2(-t.x,    0)).a);
                a = min(a, tex2D(_MainTex, uv + float2(   0,  t.y)).a);
                a = min(a, tex2D(_MainTex, uv + float2(   0, -t.y)).a);

                a = min(a, tex2D(_MainTex, uv + float2( t.x,  t.y)).a);
                a = min(a, tex2D(_MainTex, uv + float2(-t.x,  t.y)).a);
                a = min(a, tex2D(_MainTex, uv + float2( t.x, -t.y)).a);
                a = min(a, tex2D(_MainTex, uv + float2(-t.x, -t.y)).a);

                return a;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                half4 color = IN.color;   // 液体色 + 透明度（占位条那种 110/255 也在这）

                // 默认丢掉纹理 RGB：液体颜色只由顶点色决定，这才是"当蒙版用"。
                if (_UseTexRGB > 0.5)
                {
                    color.rgb *= tex2D(_MainTex, IN.texcoord).rgb;
                }

                color.a *= ErodeAlpha(IN.texcoord);

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip (color.a - 0.001);
                #endif

                return color;
            }
        ENDCG
        }
    }
}
