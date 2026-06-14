using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using ZstdSharp;

namespace VisualPinball.Engine.Player
{
	/// <summary>Which screenshot a cached thumbnail represents.</summary>
	public enum ThumbKind : byte
	{
		Hdri = 0,
		LightsOn = 1,
		LightsOff = 2,
		Backglass = 3,
	}

	/// <summary>
	/// One decoded, cropped, downscaled thumbnail as raw RGBA32 pixels (bottom-up, ready for
	/// <see cref="Texture2D.LoadRawTextureData(byte[])"/>). Pure data — no Unity objects — so it can be
	/// produced and cached entirely on worker threads.
	/// </summary>
	public sealed class ThumbPixels
	{
		public ThumbKind Kind;
		public int Width;
		public int Height;
		public byte[] Rgba; // Width * Height * 4
	}

	/// <summary>All cached thumbnails for one table plus the carousel aspect ratio.</summary>
	public sealed class ThumbSet
	{
		public float Aspect;
		public readonly List<ThumbPixels> Shots = new();
	}

	/// <summary>
	/// Persistent on-disk cache of a table's carousel thumbnails. Each entry holds the already
	/// cropped + downscaled RGBA pixels (zstd-compressed) plus the aspect ratio, keyed by the source
	/// .vpe path + size + mtime + target width. A cache hit lets the player skip opening the (large)
	/// .vpe and decoding its full-size screenshots entirely. Mirrors the approach of the runtime
	/// texture cook cache.
	/// </summary>
	public static class TableThumbnailCache
	{
		// "VPTT" — bump Version on any format change so stale entries are ignored, not misread.
		private static readonly byte[] Magic = { (byte)'V', (byte)'P', (byte)'T', (byte)'T' };
		private const int Version = 1;
		private const int ZstdLevel = 9;

		private static string _cacheDir;

		/// <summary>
		/// Resolves the cache directory. MUST be called once on the main thread (Application.* is not
		/// reliably accessible off-thread); after that, TryLoad/Write are thread-safe.
		/// </summary>
		public static void Initialize()
		{
			if (string.IsNullOrEmpty(_cacheDir)) {
				_cacheDir = Path.Combine(Application.persistentDataPath, "TableThumbnails");
			}
		}

		public static bool IsReady => !string.IsNullOrEmpty(_cacheDir);

		public static bool TryLoad(string vpePath, long fileSize, long mtimeTicks, int targetWidth, out ThumbSet set)
		{
			set = null;
			if (!IsReady) {
				return false;
			}
			var path = PathFor(vpePath, fileSize, mtimeTicks, targetWidth);
			if (!File.Exists(path)) {
				return false;
			}

			try {
				using var fs = File.OpenRead(path);
				using var br = new BinaryReader(fs);

				for (var i = 0; i < Magic.Length; i++) {
					if (br.ReadByte() != Magic[i]) {
						return false;
					}
				}
				if (br.ReadInt32() != Version) {
					return false;
				}

				var result = new ThumbSet { Aspect = br.ReadSingle() };
				var shotCount = br.ReadInt32();
				if (shotCount < 0 || shotCount > 8) {
					return false;
				}
				using var decompressor = new Decompressor();
				for (var i = 0; i < shotCount; i++) {
					var kind = (ThumbKind)br.ReadByte();
					var w = br.ReadInt32();
					var h = br.ReadInt32();
					var rawLen = br.ReadInt32();
					var compLen = br.ReadInt32();
					if (w <= 0 || h <= 0 || rawLen != w * h * 4 || compLen <= 0) {
						return false;
					}
					var comp = br.ReadBytes(compLen);
					var raw = new byte[rawLen];
					// Unwrap validates the decompressed size against the frame header (checkDecompressedSize
					// defaults true) and throws on mismatch — caught below, so we just treat it as a miss.
					decompressor.Unwrap(new ReadOnlySpan<byte>(comp), new Span<byte>(raw));
					result.Shots.Add(new ThumbPixels { Kind = kind, Width = w, Height = h, Rgba = raw });
				}
				set = result;
				return true;

			} catch (Exception e) {
				Debug.LogWarning($"TableThumbnailCache: failed reading '{path}': {e.Message}");
				return false;
			}
		}

		public static void Write(string vpePath, long fileSize, long mtimeTicks, int targetWidth, ThumbSet set)
		{
			if (!IsReady || set == null) {
				return;
			}
			var path = PathFor(vpePath, fileSize, mtimeTicks, targetWidth);
			var tmp = path + ".tmp";
			try {
				Directory.CreateDirectory(_cacheDir);
				using (var fs = File.Create(tmp))
				using (var bw = new BinaryWriter(fs)) {
					bw.Write(Magic);
					bw.Write(Version);
					bw.Write(set.Aspect);
					bw.Write(set.Shots.Count);
					using var compressor = new Compressor(ZstdLevel);
					foreach (var shot in set.Shots) {
						var comp = compressor.Wrap(new ReadOnlySpan<byte>(shot.Rgba)).ToArray();
						bw.Write((byte)shot.Kind);
						bw.Write(shot.Width);
						bw.Write(shot.Height);
						bw.Write(shot.Rgba.Length);
						bw.Write(comp.Length);
						bw.Write(comp);
					}
				}
				// Atomic-ish swap so a crash mid-write never leaves a half file that reads as valid.
				if (File.Exists(path)) {
					File.Delete(path);
				}
				File.Move(tmp, path);

			} catch (Exception e) {
				Debug.LogWarning($"TableThumbnailCache: failed writing '{path}': {e.Message}");
				TryDelete(tmp);
			}
		}

		private static string PathFor(string vpePath, long fileSize, long mtimeTicks, int targetWidth)
		{
			var key = $"{vpePath.ToLowerInvariant()}|{fileSize}|{mtimeTicks}|{targetWidth}|v{Version}";
			using var sha1 = SHA1.Create();
			var hash = sha1.ComputeHash(Encoding.UTF8.GetBytes(key));
			var sb = new StringBuilder(hash.Length * 2);
			foreach (var b in hash) {
				sb.Append(b.ToString("x2"));
			}
			return Path.Combine(_cacheDir, sb.ToString() + ".vptt");
		}

		private static void TryDelete(string path)
		{
			try {
				if (File.Exists(path)) {
					File.Delete(path);
				}
			} catch {
				// ignore
			}
		}
	}
}
