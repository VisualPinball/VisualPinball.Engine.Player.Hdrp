using System;
using System.IO;
using System.Threading.Tasks;
using StbImageSharp;
using UnityEngine;
using VisualPinball.Unity;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// Produces a table's carousel thumbnails as raw RGBA pixels, entirely off the main thread:
	/// a cache hit reads + zstd-decompresses the cached thumbnails; a miss opens the .vpe once,
	/// decodes the screenshots with StbImageSharp (thread-safe), crops + bilinear-downscales them on
	/// the CPU, and writes the cache. The caller turns the returned pixels into <see cref="Texture2D"/>s
	/// on the main thread (a cheap upload — no GPU readback, no image decode on the UI thread).
	/// </summary>
	public static class TableThumbnailLoader
	{
		public const int BackglassMaxWidth = 1024;

		private const string LightsOnName = "table-lights-on";
		private const string LightsOffName = "table-lights-off";
		private const string HdriName = "table-hdri";
		private const string BackglassName = "backglass";
		private const string BoundsName = "table-bounds";

		/// <summary>Runs <see cref="LoadOrBuild"/> on a worker thread.</summary>
		public static Task<ThumbSet> LoadOrBuildAsync(string vpePath, int targetWidth)
			=> Task.Run(() => LoadOrBuild(vpePath, targetWidth));

		/// <summary>
		/// Returns the table's thumbnails from the cache, or builds + caches them from the .vpe. Returns
		/// null if the path is gone or the package has no screenshots. Safe to call off the main thread.
		/// </summary>
		public static ThumbSet LoadOrBuild(string vpePath, int targetWidth)
		{
			if (string.IsNullOrEmpty(vpePath)) {
				return null;
			}
			FileInfo fi;
			try {
				fi = new FileInfo(vpePath);
				if (!fi.Exists) {
					return null;
				}
			} catch {
				return null;
			}

			if (TableThumbnailCache.TryLoad(vpePath, fi.Length, fi.LastWriteTimeUtc.Ticks, targetWidth, out var cached)) {
				return cached;
			}

			ThumbSet built;
			try {
				built = BuildFromPackage(vpePath, targetWidth);
			} catch (Exception e) {
				Debug.LogWarning($"TableThumbnailLoader: failed building thumbnails for '{vpePath}': {e.Message}");
				return null;
			}

			if (built != null && built.Shots.Count > 0) {
				TableThumbnailCache.Write(vpePath, fi.Length, fi.LastWriteTimeUtc.Ticks, targetWidth, built);
			}
			return built;
		}

		private static ThumbSet BuildFromPackage(string vpePath, int targetWidth)
		{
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
			var set = new ThumbSet();

			AddCropped(set, folder, HdriName, ThumbKind.Hdri, hasBounds, bounds, targetWidth);
			AddCropped(set, folder, LightsOnName, ThumbKind.LightsOn, hasBounds, bounds, targetWidth);
			AddCropped(set, folder, LightsOffName, ThumbKind.LightsOff, hasBounds, bounds, targetWidth);
			AddFull(set, folder, BackglassName, ThumbKind.Backglass, BackglassMaxWidth);

			if (set.Shots.Count == 0) {
				return null;
			}

			// Aspect for the carousel: the crop's aspect when known, else the first cropped shot's.
			if (hasBounds && bounds.cropHeight > 0) {
				set.Aspect = (float)bounds.cropWidth / bounds.cropHeight;
			} else {
				set.Aspect = FirstCroppedAspect(set);
			}
			return set;
		}

		private static void AddCropped(ThumbSet set, IPackageFolder folder, string name, ThumbKind kind,
			bool hasBounds, ScreenshotBounds bounds, int targetWidth)
		{
			if (!TryDecode(folder, name, out var img)) {
				return;
			}
			var fw = img.Width;
			var fh = img.Height;
			var cx = hasBounds ? Mathf.Clamp(bounds.cropX, 0, fw - 1) : 0;
			var cy = hasBounds ? Mathf.Clamp(bounds.cropY, 0, fh - 1) : 0;
			var cw = hasBounds ? Mathf.Clamp(bounds.cropWidth, 1, fw - cx) : fw;
			var ch = hasBounds ? Mathf.Clamp(bounds.cropHeight, 1, fh - cy) : fh;

			var dw = Mathf.Max(1, targetWidth);
			var dh = Mathf.Max(1, Mathf.RoundToInt(targetWidth * (float)ch / cw));
			set.Shots.Add(new ThumbPixels {
				Kind = kind, Width = dw, Height = dh,
				Rgba = CropResizeFlipY(img.Data, fw, fh, cx, cy, cw, ch, dw, dh),
			});
		}

		private static void AddFull(ThumbSet set, IPackageFolder folder, string name, ThumbKind kind, int maxWidth)
		{
			if (!TryDecode(folder, name, out var img)) {
				return;
			}
			var fw = img.Width;
			var fh = img.Height;
			var dw = Mathf.Min(fw, maxWidth);
			var dh = Mathf.Max(1, Mathf.RoundToInt(dw * (float)fh / fw));
			set.Shots.Add(new ThumbPixels {
				Kind = kind, Width = dw, Height = dh,
				Rgba = CropResizeFlipY(img.Data, fw, fh, 0, 0, fw, fh, dw, dh),
			});
		}

		private static bool TryDecode(IPackageFolder folder, string name, out ImageResult image)
		{
			image = null;
			if (!folder.TryGetFile(name, out var file, ".jpg")) {
				return false;
			}
			var data = file.GetData();
			if (data == null || data.Length == 0) {
				return false;
			}
			using var ms = new MemoryStream(data, false);
			image = ImageResult.FromStream(ms, ColorComponents.RedGreenBlueAlpha);
			return image?.Data != null && image.Width > 0 && image.Height > 0;
		}

		// Crops the source RGBA (top-left origin) to [cx,cy,cw,ch], bilinearly resizes to dw×dh, and
		// writes the result bottom-up so it uploads straight into a Texture2D the right way round.
		private static byte[] CropResizeFlipY(byte[] src, int sw, int sh, int cx, int cy, int cw, int ch, int dw, int dh)
		{
			var dst = new byte[dw * dh * 4];
			var fx = cw <= 1 ? 0f : (cw - 1f) / Mathf.Max(1, dw - 1);
			var fy = ch <= 1 ? 0f : (ch - 1f) / Mathf.Max(1, dh - 1);

			for (var dy = 0; dy < dh; dy++) {
				// dst row 0 is the texture's bottom; map it to the bottom of the crop (image y grows down).
				var srcYf = cy + (ch - 1) - dy * fy;
				var y0 = (int)srcYf;
				var wy = srcYf - y0;
				var y1 = Mathf.Min(y0 + 1, sh - 1);
				y0 = Mathf.Clamp(y0, 0, sh - 1);

				var dstRow = dy * dw * 4;
				for (var dx = 0; dx < dw; dx++) {
					var srcXf = cx + dx * fx;
					var x0 = (int)srcXf;
					var wx = srcXf - x0;
					var x1 = Mathf.Min(x0 + 1, sw - 1);
					x0 = Mathf.Clamp(x0, 0, sw - 1);

					var i00 = (y0 * sw + x0) * 4;
					var i10 = (y0 * sw + x1) * 4;
					var i01 = (y1 * sw + x0) * 4;
					var i11 = (y1 * sw + x1) * 4;
					var d = dstRow + dx * 4;
					for (var c = 0; c < 4; c++) {
						var top = src[i00 + c] * (1f - wx) + src[i10 + c] * wx;
						var bot = src[i01 + c] * (1f - wx) + src[i11 + c] * wx;
						dst[d + c] = (byte)(top * (1f - wy) + bot * wy + 0.5f);
					}
				}
			}
			return dst;
		}

		private static float FirstCroppedAspect(ThumbSet set)
		{
			foreach (var s in set.Shots) {
				if (s.Kind != ThumbKind.Backglass && s.Height > 0) {
					return (float)s.Width / s.Height;
				}
			}
			return 0.5f;
		}

		private struct ScreenshotBounds
		{
			public int cropX, cropY, cropWidth, cropHeight;
		}

		private static bool TryReadBounds(IPackageFolder folder, out ScreenshotBounds bounds)
		{
			bounds = default;
			if (!folder.TryGetFile(BoundsName, out var file, ".json")) {
				return false;
			}
			try {
				var json = System.Text.Encoding.UTF8.GetString(file.GetData());
				// Parsed by hand (not JsonUtility) so this stays safe to run off the main thread.
				TryGetInt(json, "cropX", out bounds.cropX);
				TryGetInt(json, "cropY", out bounds.cropY);
				return TryGetInt(json, "cropWidth", out bounds.cropWidth)
					&& TryGetInt(json, "cropHeight", out bounds.cropHeight)
					&& bounds.cropWidth > 0 && bounds.cropHeight > 0;
			} catch {
				return false;
			}
		}

		private static bool TryGetInt(string json, string field, out int value)
		{
			value = 0;
			var key = "\"" + field + "\"";
			var idx = json.IndexOf(key, StringComparison.Ordinal);
			if (idx < 0) {
				return false;
			}
			idx = json.IndexOf(':', idx + key.Length);
			if (idx < 0) {
				return false;
			}
			idx++;
			while (idx < json.Length && (json[idx] == ' ' || json[idx] == '\t')) {
				idx++;
			}
			var start = idx;
			if (idx < json.Length && (json[idx] == '-' || json[idx] == '+')) {
				idx++;
			}
			while (idx < json.Length && json[idx] >= '0' && json[idx] <= '9') {
				idx++;
			}
			return idx > start && int.TryParse(json.Substring(start, idx - start), out value);
		}
	}
}
