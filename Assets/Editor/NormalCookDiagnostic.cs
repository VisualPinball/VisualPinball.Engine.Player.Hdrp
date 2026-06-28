using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VisualPinball.Unity;

namespace VisualPinball.Engine.Player.Editor
{
	/// <summary>
	/// Verifies the cabinet-normal cook preserves spatial DETAIL (not just a correct center pixel):
	/// cooks the real 16-bit normal through VpeTextureCook and compares the cooked BC7 (read back
	/// with AsyncGPUReadback) against the source's expected AG repack across a grid of points, and
	/// reports the value RANGE of each. A flat/constant cooked normal (the Texture2D.Load bug) shows
	/// a near-zero range; a correct cook matches the source's range.
	/// </summary>
	public static class NormalCookDiagnostic
	{
		private const string Folder = @"E:\_vpe-2025\vpe-terminator2\Assets\Terminator 2\Textures\Cabinet";

		[MenuItem("VPE/Load Test/Diagnose Lower Side Cook")]
		public static async void Diagnose()
		{
			var png = File.ReadAllBytes(Path.Combine(Folder, "Cabinet_Lower Left Side_Normal.png"));

			// Source raw bytes (conversion-free).
			var src = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear: true) { hideFlags = HideFlags.HideAndDontSave };
			ImageConversion.LoadImage(src, png, markNonReadable: false);
			int w = src.width, h = src.height;
			var srcPx = src.GetPixels32(0);
			UnityEngine.Object.DestroyImmediate(src);

			// Cook through the real path.
			var textures = new[] {
				new VpeTexturePayload {
					Id = "n", FileName = "n.png", ByteOffset = 0, ByteLength = png.Length,
					MimeType = "image/png", ColorSpace = VpeColorSpaces.Linear, GenerateMipMaps = true,
				},
			};
			var normalIds = new HashSet<string>(StringComparer.Ordinal) { "n" };
			var result = await VpeTextureCook.CookAsync(textures, normalIds, png, null, CancellationToken.None);
			if (result?.Manifest?.Textures == null || result.Manifest.Textures.Length == 0) {
				Debug.LogError("[verify] cook produced nothing."); return;
			}
			var entry = result.Manifest.Textures[0];
			var cooked = new Texture2D(entry.Width, entry.Height, TextureFormat.BC7, entry.MipCount, linear: true) { hideFlags = HideFlags.HideAndDontSave };
			cooked.LoadRawTextureData(result.CookedData);
			cooked.Apply(false, false);
			var rt = new RenderTexture(entry.Width, entry.Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { hideFlags = HideFlags.HideAndDontSave };
			rt.Create();
			Graphics.Blit(cooked, rt);
			var req = AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32);
			req.WaitForCompletion();
			if (req.hasError) { Debug.LogError("[verify] readback error"); return; }
			var ck = req.GetData<Color32>();

			// Compare a grid of points: cooked (G=y, A=x) vs source expected (g, r).
			int cw = entry.Width, ch = entry.Height;
			int matches = 0, total = 0, maxErrG = 0, maxErrA = 0;
			int srcGmin = 255, srcGmax = 0, ckGmin = 255, ckGmax = 0, ckAmin = 255, ckAmax = 0;
			for (int gy = 1; gy < 16; gy++) {
				for (int gx = 1; gx < 16; gx++) {
					int sx = gx * w / 16, sy = gy * h / 16;
					int dx = gx * cw / 16, dy = gy * ch / 16;
					var sp = srcPx[sy * w + sx];
					var cp = ck[dy * cw + dx];
					srcGmin = Mathf.Min(srcGmin, sp.g); srcGmax = Mathf.Max(srcGmax, sp.g);
					ckGmin = Mathf.Min(ckGmin, cp.g); ckGmax = Mathf.Max(ckGmax, cp.g);
					ckAmin = Mathf.Min(ckAmin, cp.a); ckAmax = Mathf.Max(ckAmax, cp.a);
					maxErrG = Mathf.Max(maxErrG, Mathf.Abs(cp.g - sp.g));   // cooked G should ~= source g (y)
					maxErrA = Mathf.Max(maxErrA, Mathf.Abs(cp.a - sp.r));   // cooked A should ~= source r (x)
					if (Mathf.Abs(cp.g - sp.g) <= 4 && Mathf.Abs(cp.a - sp.r) <= 4) matches++;
					total++;
				}
			}
			Debug.Log($"[verify] cooked {entry.Width}x{entry.Height} {entry.PixelFormat}. " +
				$"Grid match (G≈y & A≈x within 4): {matches}/{total}. maxErr G={maxErrG} A={maxErrA}.");
			Debug.Log($"[verify] VARIATION — source G range [{srcGmin}..{srcGmax}] (spread {srcGmax-srcGmin}); " +
				$"cooked G range [{ckGmin}..{ckGmax}] (spread {ckGmax-ckGmin}); cooked A(x) range [{ckAmin}..{ckAmax}] (spread {ckAmax-ckAmin}). " +
				$"A flat normal would show cooked spread ~0; a correct cook matches the source spread.");

			rt.Release(); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(cooked);
		}
	}
}
