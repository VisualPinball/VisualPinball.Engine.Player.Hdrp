using UnityEngine;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// Generates hand-drawn, ink-on-paper UI backgrounds as textures: rough rounded rectangles with a
	/// wobbly pen outline, an uneven "hand-coloured" ink fill and an optional soft drop shadow. The
	/// settings screen uses these so its panel and buttons read as drawn by hand rather than as flat
	/// rectangles. Everything is procedural — no art assets — and theme-coloured from the menu's
	/// paper/ink colours. Each element passes its own seed so no two buttons look pixel-identical.
	/// </summary>
	public static class HandDrawnInk
	{
		/// <summary>Knobs for one generated shape. Distances marked "display px" are scaled by the
		/// texture's pixels-per-point so the visual roughness stays constant at any resolution.</summary>
		public struct Style
		{
			public Color Fill;          // interior colour (ink for a filled chip, paper for the panel)
			public Color Ink;           // outline colour
			public float BodyAlpha;     // base interior opacity (filled chip ~0.97, outline chip ~0.06, panel 1)
			public float BodyAlphaVar;  // how much the coarse grain lightens the interior (the hand-coloured look)
			public bool  GrainOnColor;  // grain mottles the fill RGB (paper) instead of its alpha (ink)
			public float Outline;       // outline strength 0..1
			public float Rough;         // edge wobble amplitude, display px
			public float Wave;          // edge wobble wavelength, display px
			public float Stroke;        // outline half-thickness, display px
			public float Radius;        // corner radius, display px (clamped to fit)
			public float Shadow;        // drop-shadow strength 0..1 (0 = none)
			public float ShadowOffset;  // display px
			public float ShadowBlur;    // display px
			public int   Seed;
		}

		// ---------- presets ----------

		/// A solid, hand-coloured button used for tabs, segmented options and actions. `fill` is the
		/// button colour — deep ink when inactive, the bright accent when active — and `ink` the
		/// slightly darker pen outline. The fill is left a little uneven, as if coloured in by hand.
		public static Texture2D Button(float wPt, float hPt, Color fill, Color ink, int seed)
		{
			var (w, h, ppp) = Res(wPt, hPt, 2f, 1400f);
			return Make(w, h, ppp, new Style {
				// solid fill, single uniform colour: no outline band (it was a translucent rim that
				// blended with the paper) and no shadow. Just the opaque body with a rough edge.
				Fill = fill, Ink = ink, Seed = seed,
				BodyAlpha = 1f, GrainOnColor = true, Outline = 0f,
				Rough = 1.2f, Wave = 18f, Stroke = 1.7f,
				Radius = Mathf.Min(Mathf.Min(wPt, hPt) * 0.26f, 6f),
				Shadow = 0f,
			});
		}

		/// A drawn input box for the table-folder text field (outline only, paper showing through).
		public static Texture2D Field(float wPt, float hPt, Color ink, int seed)
		{
			var (w, h, ppp) = Res(wPt, hPt, 2f, 1500f);
			return Make(w, h, ppp, new Style {
				Ink = ink, Fill = ink, Seed = seed,
				BodyAlpha = 0.05f, Outline = 0.7f,
				Rough = 0.5f, Wave = 26f, Stroke = 1.3f,
				Radius = 5f,
			});
		}

		/// A subtle inset "tray" that sits behind the tab row (see the mockup): just a soft filled
		/// shape with a faint lift — no outline.
		public static Texture2D Tray(float wPt, float hPt, Color fill, Color ink, int seed)
		{
			var (w, h, ppp) = Res(wPt, hPt, 1.6f, 1300f);
			return Make(w, h, ppp, new Style {
				Fill = fill, Ink = ink, Seed = seed,
				BodyAlpha = 1f, GrainOnColor = true, Outline = 0f,
				Rough = 0.35f, Wave = 32f, Stroke = 1.5f,
				Radius = 8f, Shadow = 0.1f, ShadowOffset = 2.5f, ShadowBlur = 6f,
			});
		}

		/// A horizontal hand-drawn separator line: a little thick, gently wavering, slightly uneven —
		/// the same fine roughness as the borders. Transparent everywhere but the line.
		public static Texture2D Line(int w, int h, float ppp, Color color, float thickness, int seed)
		{
			w = Mathf.Max(4, w);
			h = Mathf.Max(2, h);
			var px = new Color32[w * h];
			float half = Mathf.Max(0.5f, thickness * ppp * 0.5f);
			float amp = 0.7f * ppp;                       // vertical waver
			float invWave = 1f / Mathf.Max(2f, 48f * ppp);
			float invTh = 1f / Mathf.Max(2f, 80f * ppp);
			float cy0 = h * 0.5f;
			const float aa = 1.0f;
			byte cr = (byte)(Mathf.Clamp01(color.r) * 255f);
			byte cg = (byte)(Mathf.Clamp01(color.g) * 255f);
			byte cb = (byte)(Mathf.Clamp01(color.b) * 255f);

			for (int x = 0; x < w; x++) {
				float cy = cy0 + (Fbm(x * invWave, 3.1f, seed, 2) - 0.5f) * 2f * amp;
				float th = half * (0.8f + 0.45f * Fbm(x * invTh, 9.7f, seed + 13, 2));
				// soft fade at the very ends so the line doesn't butt hard into the edge
				float endFade = Mathf.Clamp01(Mathf.Min(x, w - 1 - x) / (10f * ppp));
				for (int y = 0; y < h; y++) {
					float d = Mathf.Abs(y + 0.5f - cy) - th;
					float a = SStep(aa, -aa, d) * color.a * endFade;
					px[y * w + x] = new Color32(cr, cg, cb, (byte)(Mathf.Clamp01(a) * 255f));
				}
			}

			var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false) {
				name = "HandDrawnInkLine",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave,
			};
			tex.SetPixels32(px);
			tex.Apply(false, false);
			return tex;
		}

		/// The paper card: opaque, faintly mottled paper with a soft pencil edge and a drop shadow.
		public static Texture2D Panel(float wPt, float hPt, Color paper, Color ink, int seed)
		{
			var (w, h, px) = BakePanel(wPt, hPt, paper, ink, seed);
			return BuildTexture(w, h, px);
		}

		/// Pure compute (Res + pixels) for the paper card — safe to run on a background thread; pair
		/// with BuildTexture on the main thread so the heavy generation doesn't hitch the UI.
		public static (int w, int h, Color32[] px) BakePanel(float wPt, float hPt, Color paper, Color ink, int seed)
		{
			// high resolution so the border stays crisp up to 4k; the cost is hidden by the async bake
			var (w, h, ppp) = Res(wPt, hPt, 2.0f, 2400f);
			return (w, h, ComputeMake(w, h, ppp, new Style {
				Fill = paper, Ink = ink, Seed = seed,
				BodyAlpha = 1f,
				// a near-straight pen border with only the faintest waver, plus a soft lift off the backdrop
				Outline = 0.8f, Rough = 0.45f, Wave = 26f, Stroke = 2.2f,
				Radius = 5f, Shadow = 0.24f, ShadowOffset = 5f, ShadowBlur = 14f,
			}));
		}

		/// A chunky, hand-drawn up-arrow (triangular head + rounded shaft) for back-navigation, with a
		/// gently rough ink edge — like a thick marker stroke.
		public static Texture2D Arrow(float wPt, float hPt, Color color, int seed)
		{
			var (w, h, ppp) = Res(wPt, hPt, 2f, 400f);
			w = Mathf.Max(8, w);
			h = Mathf.Max(8, h);
			var px = new Color32[w * h];

			float cx = w * 0.5f;
			float rough = 0.85f * ppp;                   // more distortion
			float rCorner = 3.5f * ppp;                  // same small radius for the head and the shaft
			float margin = rough + rCorner + 2f;
			// array row 0 is the displayed BOTTOM, so the tip sits at high y to point up
			float yApex = h - margin;                    // arrow tip (displayed top)
			float headBase = h * 0.54f;                  // base of the head (smaller, shorter triangle)
			float headSpan = Mathf.Max(1f, yApex - headBase);
			float hw = (w * 0.5f - margin) * 0.74f;     // arrow-head half-width (narrower)
			float sw = hw * 0.44f;                        // shaft half-width (relatively thicker)
			float slope = hw / headSpan;
			float sideScale = 1f / Mathf.Sqrt(1f + slope * slope);
			float shaftBottom = margin;                  // displayed bottom
			float shaftTop = headBase + 0.22f * headSpan; // overlap up into the head so the shaft's top corners hide
			float shCy = (shaftBottom + shaftTop) * 0.5f;
			float shHalfH = (shaftTop - shaftBottom) * 0.5f;
			float shRad = Mathf.Min(rCorner, Mathf.Min(sw, shHalfH));
			float invWave = 1f / Mathf.Max(2f, 18f * ppp);
			float invGrain = 1f / Mathf.Max(2f, 16f * ppp);
			const float aa = 1.0f;

			for (int y = 0; y < h; y++) {
				float py = y + 0.5f;
				for (int x = 0; x < w; x++) {
					float pxc = x + 0.5f;

					// triangular head with rounded corners (subtract the radius)
					float tFrac = (yApex - py) / headSpan;
					float halfAtY = hw * tFrac;
					float sideDist = (Mathf.Abs(pxc - cx) - halfAtY) * sideScale;
					float triSdf = Mathf.Max(sideDist, headBase - py) - rCorner;

					// shaft below the head, small corner radius, overlapping up into the head
					float shaftSdf = Sdf(pxc - cx, py - shCy, sw, shHalfH, shRad);

					float d = Mathf.Min(triSdf, shaftSdf);
					d += (Fbm(x * invWave, y * invWave, seed, 2) - 0.5f) * 2f * rough;

					float a = SStep(aa, -aa, d);
					float g = 1f - 0.05f * (1f - Fbm(x * invGrain + 5f, y * invGrain + 9f, seed + 31, 1));
					px[y * w + x] = new Color32(
						(byte)(Mathf.Clamp01(color.r * g) * 255f),
						(byte)(Mathf.Clamp01(color.g * g) * 255f),
						(byte)(Mathf.Clamp01(color.b * g) * 255f),
						(byte)(Mathf.Clamp01(a) * 255f));
				}
			}

			return BuildTexture(w, h, px);
		}

		// ---------- core ----------

		public static Texture2D Make(int w, int h, float ppp, in Style s)
		{
			w = Mathf.Max(4, w);
			h = Mathf.Max(4, h);
			return BuildTexture(w, h, ComputeMake(w, h, ppp, s));
		}

		/// Creates the Texture2D from a baked pixel buffer. Must run on the main thread.
		public static Texture2D BuildTexture(int w, int h, Color32[] px)
		{
			var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false) {
				name = "HandDrawnInk",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave,
			};
			tex.SetPixels32(px);
			tex.Apply(false, false);
			return tex;
		}

		/// Pure pixel computation — uses no Unity API, so it is safe to run on a background thread.
		public static Color32[] ComputeMake(int w, int h, float ppp, in Style s)
		{
			w = Mathf.Max(4, w);
			h = Mathf.Max(4, h);
			var px = new Color32[w * h];

			float hw = w * 0.5f, hh = h * 0.5f;
			float rough = s.Rough * ppp;
			float stroke = Mathf.Max(0.5f, s.Stroke * ppp);
			float shOff = s.ShadowOffset * ppp;
			float shBlur = Mathf.Max(0.5f, s.ShadowBlur * ppp);
			float shadowReach = s.Shadow > 0f ? shOff + shBlur : 0f;
			// keep the wobble, stroke and shadow inside the texture so nothing clips at the edges
			float margin = rough + stroke * 1.4f + shadowReach + 1.5f;
			float bhw = Mathf.Max(1f, hw - margin);
			float bhh = Mathf.Max(1f, hh - margin);
			float r = Mathf.Clamp(s.Radius * ppp, 1f, Mathf.Min(bhw, bhh));
			float poolDist = 6f * ppp;
			const float aa = 1.0f;

			float invWave = 1f / Mathf.Max(2f, s.Wave * ppp);
			float invGrain = 1f / Mathf.Max(2f, 30f * ppp);
			Color ink = s.Ink;
			var shCol = new Color(ink.r * 0.55f, ink.g * 0.55f, ink.b * 0.55f, 1f);

			for (int y = 0; y < h; y++) {
				float py = y + 0.5f - hh;
				for (int x = 0; x < w; x++) {
					float pxc = x + 0.5f - hw;

					// wobble the outline contour in/out along its normal for a hand-drawn edge
					float nEdge = Fbm(x * invWave, y * invWave, s.Seed, 2);
					float d = Sdf(pxc, py, bhw, bhh, r) + (nEdge - 0.5f) * 2f * rough;

					float inside = SStep(aa, -aa, d);
					float strokeHalf = stroke * (0.62f + 0.76f * nEdge); // pen pressure varies the line width
					float outlineCov = SStep(strokeHalf + aa, strokeHalf - aa, Mathf.Abs(d)) * s.Outline;

					float bodyA = inside * s.BodyAlpha;
					float fr = s.Fill.r, fg = s.Fill.g, fb = s.Fill.b;
					if (s.GrainOnColor) {
						float grain = Fbm(x * invGrain + 13f, y * invGrain + 7f, s.Seed + 51, 1);
						float g = 1f - 0.06f * (1f - grain); // subtle paper mottling
						fr *= g; fg *= g; fb *= g;
					} else if (s.BodyAlphaVar > 0f) {
						float grain = Fbm(x * invGrain + 13f, y * invGrain + 7f, s.Seed + 51, 3);
						bodyA *= 1f - s.BodyAlphaVar * (1f - grain);
						// ink pools a touch denser near the drawn edge
						float pool = SStep(poolDist, 0f, Mathf.Abs(d)) * inside;
						bodyA = Mathf.Min(inside, bodyA + pool * 0.18f);
					}

					// outline (ink) over body (fill)
					float m1A = outlineCov + bodyA * (1f - outlineCov);
					float inv = m1A > 1e-4f ? 1f / m1A : 0f;
					float m1R = (ink.r * outlineCov + fr * bodyA * (1f - outlineCov)) * inv;
					float m1G = (ink.g * outlineCov + fg * bodyA * (1f - outlineCov)) * inv;
					float m1B = (ink.b * outlineCov + fb * bodyA * (1f - outlineCov)) * inv;

					float outA = m1A, oR = m1R, oG = m1G, oB = m1B;
					if (s.Shadow > 0f) {
						float sd = Sdf(pxc - shOff, py - shOff, bhw, bhh, r);
						float sA = SStep(shBlur, -shBlur, sd) * s.Shadow;
						outA = m1A + sA * (1f - m1A);
						float invo = outA > 1e-4f ? 1f / outA : 0f;
						oR = (m1R * m1A + shCol.r * sA * (1f - m1A)) * invo;
						oG = (m1G * m1A + shCol.g * sA * (1f - m1A)) * invo;
						oB = (m1B * m1A + shCol.b * sA * (1f - m1A)) * invo;
					}

					px[y * w + x] = new Color32(
						(byte)(Mathf.Clamp01(oR) * 255f),
						(byte)(Mathf.Clamp01(oG) * 255f),
						(byte)(Mathf.Clamp01(oB) * 255f),
						(byte)(Mathf.Clamp01(outA) * 255f));
				}
			}

			return px;
		}

		// ---------- helpers ----------

		// Choose a texture size: render at `ppp` pixels per layout point, capped so the longest edge
		// stays under maxDim. Returns the (possibly reduced) pixels-per-point so display-px params scale.
		private static (int, int, float) Res(float wPt, float hPt, float ppp, float maxDim)
		{
			float tw = Mathf.Max(1f, wPt) * ppp;
			float th = Mathf.Max(1f, hPt) * ppp;
			float m = Mathf.Max(tw, th);
			if (m > maxDim) {
				float k = maxDim / m;
				tw *= k; th *= k; ppp *= k;
			}
			return (Mathf.Max(4, Mathf.RoundToInt(tw)), Mathf.Max(4, Mathf.RoundToInt(th)), ppp);
		}

		// Signed distance to a rounded rectangle of half-extents (hw,hh) and corner radius r (<0 inside).
		private static float Sdf(float px, float py, float hw, float hh, float r)
		{
			float qx = Mathf.Abs(px) - (hw - r);
			float qy = Mathf.Abs(py) - (hh - r);
			float ax = Mathf.Max(qx, 0f), ay = Mathf.Max(qy, 0f);
			return Mathf.Sqrt(ax * ax + ay * ay) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
		}

		private static float SStep(float e0, float e1, float x)
		{
			float t = Mathf.Clamp01((x - e0) / (e1 - e0));
			return t * t * (3f - 2f * t);
		}

		private static float Hash(int x, int y, int seed)
		{
			unchecked {
				uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
				h = (h ^ (h >> 13)) * 1274126177u;
				h ^= h >> 16;
				return (h & 0xFFFFFFu) / (float)0x1000000;
			}
		}

		private static float ValueNoise(float x, float y, int seed)
		{
			int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
			float xf = x - xi, yf = y - yi;
			float u = xf * xf * (3f - 2f * xf);
			float v = yf * yf * (3f - 2f * yf);
			float a = Hash(xi, yi, seed), b = Hash(xi + 1, yi, seed);
			float c = Hash(xi, yi + 1, seed), e = Hash(xi + 1, yi + 1, seed);
			return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, e, u), v);
		}

		private static float Fbm(float x, float y, int seed, int oct)
		{
			float sum = 0f, amp = 0.5f, f = 1f, norm = 0f;
			for (int o = 0; o < oct; o++) {
				sum += amp * ValueNoise(x * f, y * f, seed + o * 37);
				norm += amp;
				f *= 2.03f;
				amp *= 0.5f;
			}
			return sum / Mathf.Max(norm, 1e-4f);
		}
	}
}
