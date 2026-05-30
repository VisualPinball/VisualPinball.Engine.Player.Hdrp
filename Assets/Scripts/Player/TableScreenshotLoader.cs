using System;
using System.Text;
using UnityEngine;
using VisualPinball.Unity;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// The three packaged screenshots of a table, cropped to the table bounds and downscaled
	/// for display in the carousel. Any of them may be null if the package lacks that shot.
	/// </summary>
	public sealed class TableShots : IDisposable
	{
		public Texture2D LightsOn;
		public Texture2D LightsOff;
		public Texture2D Hdri;
		public Texture2D Backglass;

		public bool HasAny => LightsOn || LightsOff || Hdri;

		public void Dispose()
		{
			DestroyTexture(ref LightsOn);
			DestroyTexture(ref LightsOff);
			DestroyTexture(ref Hdri);
			DestroyTexture(ref Backglass);
		}

		private static void DestroyTexture(ref Texture2D tex)
		{
			TableScreenshotLoader.SafeDestroy(tex);
			tex = null;
		}
	}

	/// <summary>
	/// Reads a table's "screenshots/" folder from its .vpe package: decodes the JPG shots
	/// (Unity's ImageConversion handles JPG natively at runtime), crops them to the table
	/// bounds described by screenshots/table-bounds.json, and downscales them to a display size.
	/// </summary>
	public static class TableScreenshotLoader
	{
		private const string LightsOnName = "table-lights-on";
		private const string LightsOffName = "table-lights-off";
		private const string HdriName = "table-hdri";
		private const string BackglassName = "backglass";
		private const string BoundsName = "table-bounds";
		private const int BackglassMaxWidth = 1024;

		// Mirrors the sidecar written by PackageScreenshotGenerator.ScreenshotBounds.
		[Serializable]
		private struct ScreenshotBounds
		{
			public int imageWidth;
			public int imageHeight;
			public int cropX;
			public int cropY;
			public int cropWidth;
			public int cropHeight;
		}

		/// <summary>
		/// Loads + crops + downscales the three screenshots from a .vpe. Returns null when the
		/// package has no screenshots folder; individual shots are null when missing/undecodable.
		/// </summary>
		public static TableShots Load(string vpePath, int targetWidth = 512)
		{
			if (string.IsNullOrEmpty(vpePath) || !System.IO.File.Exists(vpePath)) {
				return null;
			}

			try {
				using var storage = PackageApi.StorageManager.OpenStorage(vpePath);

				IPackageFolder folder;
				try {
					folder = storage.GetFolder(PackageApi.ScreenshotsFolder);
				} catch {
					return null; // package predates screenshots
				}
				if (folder == null) {
					return null;
				}

				var hasBounds = TryReadBounds(folder, out var bounds);
				return new TableShots {
					LightsOn = LoadCropped(folder, LightsOnName, hasBounds, bounds, targetWidth),
					LightsOff = LoadCropped(folder, LightsOffName, hasBounds, bounds, targetWidth),
					Hdri = LoadCropped(folder, HdriName, hasBounds, bounds, targetWidth),
					Backglass = LoadFull(folder, BackglassName, BackglassMaxWidth),
				};

			} catch (Exception e) {
				Debug.LogWarning($"Failed reading screenshots from '{vpePath}': {e.Message}");
				return null;
			}
		}

		private static bool TryReadBounds(IPackageFolder folder, out ScreenshotBounds bounds)
		{
			bounds = default;
			if (!folder.TryGetFile(BoundsName, out var file, ".json")) {
				return false;
			}
			try {
				bounds = JsonUtility.FromJson<ScreenshotBounds>(Encoding.UTF8.GetString(file.GetData()));
				return bounds.cropWidth > 0 && bounds.cropHeight > 0;
			} catch {
				return false;
			}
		}

		private static Texture2D LoadCropped(IPackageFolder folder, string baseName, bool hasBounds, ScreenshotBounds bounds, int targetWidth)
		{
			if (!folder.TryGetFile(baseName, out var file, ".jpg")) {
				return null;
			}

			var full = new Texture2D(2, 2, TextureFormat.RGBA32, false);
			if (!ImageConversion.LoadImage(full, file.GetData(), markNonReadable: false)) {
				SafeDestroy(full);
				return null;
			}

			var fw = full.width;
			var fh = full.height;
			var cx = hasBounds ? Mathf.Clamp(bounds.cropX, 0, fw - 1) : 0;
			var cy = hasBounds ? Mathf.Clamp(bounds.cropY, 0, fh - 1) : 0;
			var cw = hasBounds ? Mathf.Clamp(bounds.cropWidth, 1, fw - cx) : fw;
			var ch = hasBounds ? Mathf.Clamp(bounds.cropHeight, 1, fh - cy) : fh;

			var targetHeight = Mathf.Max(1, Mathf.RoundToInt(targetWidth * (float)ch / cw));

			// Crop + downscale in one GPU blit. Bounds are image-space (top-left origin); Unity
			// textures are bottom-left, so flip Y in the source offset.
			var rt = RenderTexture.GetTemporary(targetWidth, targetHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			var scale = new Vector2((float)cw / fw, (float)ch / fh);
			var offset = new Vector2((float)cx / fw, 1f - (cy + ch) / (float)fh);
			var previousActive = RenderTexture.active;
			Graphics.Blit(full, rt, scale, offset);

			var result = new Texture2D(targetWidth, targetHeight, TextureFormat.RGBA32, false) { name = baseName };
			RenderTexture.active = rt;
			result.ReadPixels(new Rect(0, 0, targetWidth, targetHeight), 0, 0);
			result.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			RenderTexture.active = previousActive;
			RenderTexture.ReleaseTemporary(rt);
			SafeDestroy(full);
			return result;
		}

		// Decodes an image from the folder as-is (no crop), downscaling so its width is at most
		// maxWidth while preserving aspect. Used for the backglass.
		private static Texture2D LoadFull(IPackageFolder folder, string baseName, int maxWidth)
		{
			if (!folder.TryGetFile(baseName, out var file, ".jpg")) {
				return null;
			}

			var full = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = baseName };
			if (!ImageConversion.LoadImage(full, file.GetData(), markNonReadable: false)) {
				SafeDestroy(full);
				return null;
			}

			if (full.width <= maxWidth) {
				return full;
			}

			var targetHeight = Mathf.Max(1, Mathf.RoundToInt(maxWidth * (float)full.height / full.width));
			var rt = RenderTexture.GetTemporary(maxWidth, targetHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			var previousActive = RenderTexture.active;
			Graphics.Blit(full, rt);

			var result = new Texture2D(maxWidth, targetHeight, TextureFormat.RGBA32, false) { name = baseName };
			RenderTexture.active = rt;
			result.ReadPixels(new Rect(0, 0, maxWidth, targetHeight), 0, 0);
			result.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			RenderTexture.active = previousActive;
			RenderTexture.ReleaseTemporary(rt);
			SafeDestroy(full);
			return result;
		}

		/// <summary>Destroy that works in both play mode and the editor (e.g. preview tooling).</summary>
		internal static void SafeDestroy(UnityEngine.Object obj)
		{
			if (obj == null) {
				return;
			}
			if (Application.isPlaying) {
				UnityEngine.Object.Destroy(obj);
			} else {
				UnityEngine.Object.DestroyImmediate(obj);
			}
		}
	}
}
