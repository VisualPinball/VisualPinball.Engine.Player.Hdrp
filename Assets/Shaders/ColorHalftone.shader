Shader "VPE/ColorHalftone"
{
	// Offscreen blit shader for the menu background: takes a source image, rotates it and
	// zooms it to cover the screen (preserving the source's aspect ratio), then renders a
	// MONOCHROME halftone of its luminance between two configurable colors. Driven by
	// MainMenuScreen via Graphics.Blit into a screen-sized RenderTexture.
	Properties
	{
		_MainTex ("Source", 2D) = "white" {}
		_DotSize ("Dot Size (px)", Float) = 30
		_Angle ("Rotation (deg)", Float) = 45
		_Zoom ("Zoom / cover", Float) = 4
		_EdgeAA ("Dot Edge AA (px)", Float) = 1.5
		_Contrast ("Contrast", Range(0, 4)) = 1
		_PaperColor ("Paper Color", Color) = (0.91, 0.875, 0.83, 1)
		_InkColor ("Ink Color", Color) = (0.10, 0.06, 0.09, 1)
	}
	SubShader
	{
		Tags { "RenderType" = "Opaque" }
		Cull Off ZWrite Off ZTest Always

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			sampler2D _MainTex;
			float _DotSize;
			float _Angle;
			float _Zoom;
			float _EdgeAA;
			float _Contrast;
			float4 _PaperColor;
			float4 _InkColor;
			float _TexAspect;   // source width / height (set from script)
			float4 _Resolution; // xy = output size in px (set from script)

			struct appdata
			{
				float4 vertex : POSITION;
				float2 uv : TEXCOORD0;
			};

			struct v2f
			{
				float4 pos : SV_POSITION;
				float2 uv : TEXCOORD0;
			};

			v2f vert(appdata v)
			{
				v2f o;
				o.pos = UnityObjectToClipPos(v.vertex);
				o.uv = v.uv;
				return o;
			}

			float2 rot2(float2 p, float a)
			{
				float c = cos(a);
				float s = sin(a);
				return float2(c * p.x - s * p.y, s * p.x + c * p.y);
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float2 res = _Resolution.xy;
				float a = radians(_Angle);

				// --- sample the source: rotate + zoom to cover, keeping its aspect ratio ---
				float2 q = i.uv - 0.5;
				q.x *= res.x / max(res.y, 1.0);     // square units (1 = screen height) -> true rotation
				q = rot2(q, a);
				float2 suv;
				suv.x = q.x / (max(_TexAspect, 1e-4) * _Zoom) + 0.5; // /aspect keeps the image undistorted
				suv.y = q.y / _Zoom + 0.5;

				// Outside the image reads as paper (no streaks when zoomed out).
				float inside = step(0.0, suv.x) * step(suv.x, 1.0) * step(0.0, suv.y) * step(suv.y, 1.0);
				float3 src = tex2D(_MainTex, saturate(suv)).rgb;

				// --- 1) CONTRAST PASS on the source ---
				// Tone-map in perceptual (gamma) space so contrast behaves like an image
				// editor's (the source is linear in this HDRP project).
				float tone = dot(LinearToGammaSpace(src), float3(0.299, 0.587, 0.114));
				tone = saturate((tone - 0.5) * _Contrast + 0.5); // contrasted grayscale source
				tone = lerp(1.0, tone, inside);                  // outside the image stays paper

				// --- 2) HALFTONE the contrasted source (darker => bigger dot) ---
				float ink = saturate(1.0 - tone);
				float2 hp = rot2(i.uv * res, a);                  // dot lattice, same angle
				float2 cell = (frac(hp / _DotSize) - 0.5) * _DotSize;
				float dist = length(cell);
				float radius = 0.5 * _DotSize * sqrt(ink);
				float aa = max(_EdgeAA, 0.0001);
				float cov = smoothstep(radius + aa, radius - aa, dist); // antialiased dot edge

				float3 col = lerp(_PaperColor.rgb, _InkColor.rgb, cov);
				return fixed4(col, 1.0);
			}
			ENDCG
		}
	}
}
