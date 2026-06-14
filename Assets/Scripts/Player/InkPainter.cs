using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// GPU vector drawing (UI Toolkit <see cref="Painter2D"/>) for the hand-drawn ink UI: wavy rounded
	/// buttons, the paper panel, separators and the back-arrow. Drawn straight into each element's
	/// <c>generateVisualContent</c>, so there are no baked textures — it's resolution-independent
	/// (crisp at any DPI), costs nothing to "bake" (no latency), and re-draws live when params change.
	///
	/// The "distortion" is in the geometry: each outline point is nudged along its normal by a smooth
	/// 1D noise of the perimeter distance, so the edge wavers like a marker stroke.
	/// </summary>
	public static class InkPainter
	{
		// ---------- shape drawers (call from generateVisualContent) ----------

		/// A solid, uniform-colour button with a wavy rounded-rect edge.
		public static void Button(MeshGenerationContext mgc, Rect r, Color fill, float rough, float wave, float radius, int seed)
		{
			var pts = RoundedRect(r, radius, rough + 0.5f);
			FillWavy(mgc.painter2D, pts, rough, wave, seed, fill, false, default, 0f);
		}

		/// A wavy rounded-rect outline with no fill — the focus ring drawn behind the active element.
		public static void Outline(MeshGenerationContext mgc, Rect r, Color color, float thickness, float rough, float wave, float radius, int seed)
		{
			var pts = RoundedRect(r, radius, rough + thickness * 0.5f + 0.5f);
			FillWavy(mgc.painter2D, pts, rough, wave, seed, Color.clear, true, color, thickness);
		}

		/// The paper card: paper fill + a wavy ink border.
		public static void Panel(MeshGenerationContext mgc, Rect r, Color paper, Color ink, float rough, float wave, float border, float radius, int seed)
		{
			var pts = RoundedRect(r, radius, rough + border + 1f);
			FillWavy(mgc.painter2D, pts, rough, wave, seed, paper, true, ink, border);
		}

		/// A drawn input box: faint wash + thin wavy outline.
		public static void Field(MeshGenerationContext mgc, Rect r, Color ink, float rough, float radius, int seed)
		{
			var pts = RoundedRect(r, radius, rough + 2f);
			var wash = new Color(ink.r, ink.g, ink.b, 0.05f);
			FillWavy(mgc.painter2D, pts, rough, 24f, seed, wash, true, ink, 1.4f);
		}

		/// A chunky up-arrow (rounded triangle head + rounded shaft, both filled the same colour).
		public static void Arrow(MeshGenerationContext mgc, Rect r, Color color, float rough, int seed)
		{
			var p = mgc.painter2D;
			float margin = rough + 2f;
			float cx = r.center.x;
			float top = r.y + margin, bot = r.yMax - margin;
			float headBot = Mathf.Lerp(top, bot, 0.5f);          // head occupies the top half
			float hw = (r.width * 0.5f - margin) * 0.74f;         // head half-width
			float sw = hw * 0.44f;                                 // shaft half-width
			float shaftTop = Mathf.Lerp(headBot, top, 0.2f);      // overlap up into the head

			var shaft = RoundedRect(new Rect(cx - sw, shaftTop, sw * 2f, bot - shaftTop), 3.5f, rough + 0.5f);
			var head = RoundedPoly(new[] {
				new Vector2(cx, top),
				new Vector2(cx + hw, headBot),
				new Vector2(cx - hw, headBot),
			}, 3.5f);
			FillWavy(p, shaft, rough, 18f, seed, color, false, default, 0f);
			FillWavy(p, head, rough, 18f, seed + 7, color, false, default, 0f);
		}

		/// A horizontal hand-drawn separator line (a gently wavering stroke).
		public static void Separator(MeshGenerationContext mgc, Rect r, Color color, float thickness, float rough, int seed)
		{
			var p = mgc.painter2D;
			float cy = r.center.y;
			float x0 = r.x + 6f, x1 = r.xMax - 6f;
			if (x1 - x0 < 4f) {
				return;
			}
			int steps = Mathf.Max(2, Mathf.RoundToInt((x1 - x0) / 6f));
			p.strokeColor = color;
			p.lineWidth = thickness;
			p.lineCap = LineCap.Round;
			p.BeginPath();
			for (int i = 0; i <= steps; i++) {
				float t = i / (float)steps;
				float x = Mathf.Lerp(x0, x1, t);
				float y = cy + rough * Noise1(x / 40f, seed);
				if (i == 0) {
					p.MoveTo(new Vector2(x, y));
				} else {
					p.LineTo(new Vector2(x, y));
				}
			}
			p.Stroke();
		}

		// ---------- geometry ----------

		// Samples the clean outline of a rounded rect (inset so the wave + border stay inside the rect).
		private static List<Vector2> RoundedRect(Rect r, float radius, float inset)
		{
			float x0 = r.x + inset, y0 = r.y + inset, x1 = r.xMax - inset, y1 = r.yMax - inset;
			float rad = Mathf.Clamp(radius, 0.5f, Mathf.Min(x1 - x0, y1 - y0) * 0.5f);
			var pts = new List<Vector2>(96);
			const float step = 5f;

			void Line(Vector2 a, Vector2 b)
			{
				float len = Vector2.Distance(a, b);
				int s = Mathf.Max(1, Mathf.RoundToInt(len / step));
				for (int i = 0; i < s; i++) {
					pts.Add(Vector2.Lerp(a, b, i / (float)s));
				}
			}
			void Arc(Vector2 c, float a0, float a1)
			{
				float al = rad * Mathf.Abs(a1 - a0);
				int s = Mathf.Max(2, Mathf.RoundToInt(al / step));
				for (int i = 0; i < s; i++) {
					float a = Mathf.Lerp(a0, a1, i / (float)s);
					pts.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rad);
				}
			}

			Line(new Vector2(x0 + rad, y0), new Vector2(x1 - rad, y0));
			Arc(new Vector2(x1 - rad, y0 + rad), -Mathf.PI * 0.5f, 0f);
			Line(new Vector2(x1, y0 + rad), new Vector2(x1, y1 - rad));
			Arc(new Vector2(x1 - rad, y1 - rad), 0f, Mathf.PI * 0.5f);
			Line(new Vector2(x1 - rad, y1), new Vector2(x0 + rad, y1));
			Arc(new Vector2(x0 + rad, y1 - rad), Mathf.PI * 0.5f, Mathf.PI);
			Line(new Vector2(x0, y1 - rad), new Vector2(x0, y0 + rad));
			Arc(new Vector2(x0 + rad, y0 + rad), Mathf.PI, Mathf.PI * 1.5f);
			return pts;
		}

		// Samples a polygon outline with rounded corners (corner = quadratic bend through the vertex).
		private static List<Vector2> RoundedPoly(Vector2[] c, float radius)
		{
			int n = c.Length;
			var pts = new List<Vector2>(64);
			const float step = 5f;
			var t1 = new Vector2[n];
			var t2 = new Vector2[n];
			for (int i = 0; i < n; i++) {
				Vector2 prev = c[(i - 1 + n) % n], cur = c[i], nxt = c[(i + 1) % n];
				Vector2 din = (cur - prev).normalized, dout = (nxt - cur).normalized;
				float ri = Mathf.Min(radius, Mathf.Min(Vector2.Distance(prev, cur), Vector2.Distance(cur, nxt)) * 0.4f);
				t1[i] = cur - din * ri;
				t2[i] = cur + dout * ri;
			}
			for (int i = 0; i < n; i++) {
				Vector2 a = t2[(i - 1 + n) % n], b = t1[i];
				float len = Vector2.Distance(a, b);
				int s = Mathf.Max(1, Mathf.RoundToInt(len / step));
				for (int k = 0; k < s; k++) {
					pts.Add(Vector2.Lerp(a, b, k / (float)s));
				}
				int cs = Mathf.Max(2, Mathf.RoundToInt((Vector2.Distance(t1[i], c[i]) + Vector2.Distance(c[i], t2[i])) / step));
				for (int k = 0; k < cs; k++) {
					float t = k / (float)cs;
					Vector2 p1 = Vector2.Lerp(t1[i], c[i], t), p2 = Vector2.Lerp(c[i], t2[i], t);
					pts.Add(Vector2.Lerp(p1, p2, t));
				}
			}
			return pts;
		}

		// Builds a closed path from the clean points, each nudged along its outward normal by noise.
		private static void FillWavy(Painter2D p, List<Vector2> clean, float amp, float wave, int seed, Color fill, bool stroke, Color strokeCol, float lineW)
		{
			int n = clean.Count;
			if (n < 3) {
				return;
			}
			Vector2 centroid = Vector2.zero;
			for (int i = 0; i < n; i++) {
				centroid += clean[i];
			}
			centroid /= n;

			p.BeginPath();
			float d = 0f;
			for (int i = 0; i < n; i++) {
				Vector2 cur = clean[i], prev = clean[(i - 1 + n) % n], nxt = clean[(i + 1) % n];
				Vector2 tan = nxt - prev;
				if (tan.sqrMagnitude > 1e-6f) {
					tan.Normalize();
				}
				Vector2 nor = new Vector2(tan.y, -tan.x);
				if (Vector2.Dot(nor, cur - centroid) < 0f) {
					nor = -nor;
				}
				Vector2 pt = cur + nor * (amp * Noise1(d / wave, seed));
				if (i == 0) {
					p.MoveTo(pt);
				} else {
					p.LineTo(pt);
				}
				d += Vector2.Distance(cur, nxt);
			}
			p.ClosePath();
			p.fillColor = fill;
			p.Fill();
			if (stroke) {
				p.strokeColor = strokeCol;
				p.lineWidth = lineW;
				p.lineJoin = LineJoin.Round;
				p.Stroke();
			}
		}

		private static float Noise1(float x, int seed)
		{
			int xi = Mathf.FloorToInt(x);
			float xf = x - xi;
			float u = xf * xf * (3f - 2f * xf);
			return Mathf.Lerp(Hash(xi, seed), Hash(xi + 1, seed), u);
		}

		private static float Hash(int n, int seed)
		{
			unchecked {
				uint h = (uint)(n * 374761393 + seed * 668265263);
				h = (h ^ (h >> 13)) * 1274126177u;
				h ^= h >> 16;
				return (h & 0xFFFFFFu) / (float)0x1000000 * 2f - 1f; // [-1, 1]
			}
		}
	}
}
