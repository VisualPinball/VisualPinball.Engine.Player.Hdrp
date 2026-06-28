using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace VisualPinball.Engine.Player.Editor
{
	/// <summary>
	/// Drives the main menu via synthetic Input System keyboard events, so automated
	/// tooling can navigate the table carousel and launch a table in play mode.
	/// </summary>
	public static class LoadTestDriver
	{
		[MenuItem("VPE/Load Test/Nav Right")]
		public static void NavRight() => Tap(Key.RightShift);

		[MenuItem("VPE/Load Test/Nav Left")]
		public static void NavLeft() => Tap(Key.LeftShift);

		[MenuItem("VPE/Load Test/Launch")]
		public static void Launch() => Tap(Key.Enter);

		private static void Tap(Key key)
		{
			// make sure the game view has focus, otherwise keyboard events are routed to the editor
			EditorApplication.ExecuteMenuItem("Window/General/Game");
			// the editor app itself may be in the background (e.g. another Unity instance has OS
			// focus); without these, queued keyboard events never reach the game in play mode
			InputSystem.settings.editorInputBehaviorInPlayMode =
				InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
			InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
			var keyboard = Keyboard.current;
			if (keyboard == null) {
				Debug.LogError("LoadTestDriver: no keyboard device available.");
				return;
			}
			InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
			InputSystem.QueueStateEvent(keyboard, new KeyboardState());
			Debug.Log($"LoadTestDriver: tapped {key}.");
		}

		// Drives the main menu directly (reflection on MainMenuScreen), bypassing synthetic
		// keyboard input which is unreliable when the editor runs in the background. Selects the
		// table whose file name contains the given needle and launches it through the same code
		// path the Enter key uses.
		[MenuItem("VPE/Load Test/Launch T2 Direct")]
		public static void LaunchT2Direct() => LaunchDirect("Terminator 2");

		// Launches the Volley table (Visual Scripting game logic) through the real player flow
		// (RuntimePackageReader via the main menu), so the visual scripting graphs are restored the
		// same way the shipped player does it. Uses an explicit path so the launch doesn't depend on
		// the player's configured table folder / populated carousel.
		[MenuItem("VPE/Load Test/Launch Volley Direct")]
		public static void LaunchVolleyDirect()
			=> LaunchPathDirect(@"E:\_vpe-2025\_tables\Volley (Gottlieb 1976).vpe", "Volley");

		// Loads a .vpe by explicit path through the menu's real runtime load path
		// (MainMenuScreen.LaunchAsync -> RuntimePackageReader.ImportIntoScene), bypassing the
		// carousel so automated launches work regardless of the configured tables folder.
		private static void LaunchPathDirect(string path, string title)
		{
			var menu = Object.FindFirstObjectByType<MainMenuScreen>();
			if (!menu) {
				Debug.LogError("LoadTestDriver: no MainMenuScreen in scene (is the game running?).");
				return;
			}
			if (!System.IO.File.Exists(path)) {
				Debug.LogError($"LoadTestDriver: table not found at {path}.");
				return;
			}
			var launchAsync = typeof(MainMenuScreen).GetMethod("LaunchAsync",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			if (launchAsync == null) {
				Debug.LogError("LoadTestDriver: MainMenuScreen.LaunchAsync not found; update LoadTestDriver.");
				return;
			}
			Debug.Log($"LoadTestDriver: launching '{path}' directly via LaunchAsync.");
			launchAsync.Invoke(menu, new object[] { path, title });
		}

		// Logs the resolved layout of the menu's top-level elements for debugging.
		[MenuItem("VPE/Load Test/Dump Menu Layout")]
		public static void DumpMenuLayout()
		{
			var menu = Object.FindFirstObjectByType<MainMenuScreen>();
			var doc = menu ? menu.GetComponent<UnityEngine.UIElements.UIDocument>() : null;
			var root = doc?.rootVisualElement;
			if (root == null) {
				Debug.LogError("LoadTestDriver: no menu root.");
				return;
			}
			foreach (var name in new[] { "main-menu-screen", "top-nav", "nav-games", "stage", "settings-screen", "settings-panel", "loading-overlay", "status-label" }) {
				var el = root.Q<UnityEngine.UIElements.VisualElement>(name);
				Debug.Log(el == null
					? $"LoadTestDriver: '{name}' NOT FOUND"
					: $"LoadTestDriver: '{name}' display={el.resolvedStyle.display} layout={el.layout} childCount={el.childCount}");
			}
		}

		// Opens the settings section as if the nav item was clicked.
		[MenuItem("VPE/Load Test/Open Settings")]
		public static void OpenSettings()
		{
			var menu = Object.FindFirstObjectByType<MainMenuScreen>();
			if (!menu) {
				Debug.LogError("LoadTestDriver: no MainMenuScreen in scene (is the game running?).");
				return;
			}
			var method = typeof(MainMenuScreen).GetMethod("ShowSection",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			if (method == null) {
				Debug.LogError("LoadTestDriver: MainMenuScreen.ShowSection not found.");
				return;
			}
			method.Invoke(menu, new object[] { true });
			Debug.Log("LoadTestDriver: settings opened.");
		}

		private static void LaunchDirect(string fileNameNeedle)
		{
			var menu = Object.FindFirstObjectByType<MainMenuScreen>();
			if (!menu) {
				Debug.LogError("LoadTestDriver: no MainMenuScreen in scene (is the game running?).");
				return;
			}

			var type = typeof(MainMenuScreen);
			var tablesField = type.GetField("_tables", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			var selectedField = type.GetField("_selectedIndex", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			var launchMethod = type.GetMethod("LaunchSelected", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			if (tablesField == null || selectedField == null || launchMethod == null) {
				Debug.LogError("LoadTestDriver: MainMenuScreen internals changed; update LoadTestDriver.");
				return;
			}

			var tables = (System.Collections.IList)tablesField.GetValue(menu);
			if (tables == null || tables.Count == 0) {
				Debug.LogError("LoadTestDriver: menu has no tables.");
				return;
			}

			for (var i = 0; i < tables.Count; i++) {
				var entry = tables[i];
				var path = (string)entry.GetType().GetField("Path").GetValue(entry);
				if (path != null && path.Contains(fileNameNeedle)) {
					selectedField.SetValue(menu, i);
					Debug.Log($"LoadTestDriver: launching '{path}' (index {i}).");
					launchMethod.Invoke(menu, null);
					return;
				}
			}

			Debug.LogError($"LoadTestDriver: no table matching '{fileNameNeedle}' found.");
		}

		// Imports the T2 package into a fresh scene through the editor import path (source-layer
		// textures become assets, materials are rebuilt from the v1 payload). Heavy: the asset
		// pipeline imports/compresses every texture. Creates Assets/Resources/T2ImportTest.
		[MenuItem("VPE/Load Test/Editor Import T2")]
		public static async void EditorImportT2()
		{
			UnityEditor.SceneManagement.EditorSceneManager.NewScene(
				UnityEditor.SceneManagement.NewSceneSetup.DefaultGameObjects,
				UnityEditor.SceneManagement.NewSceneMode.Single);
			var reader = new VisualPinball.Unity.Editor.PackageReader(@"E:\_vpe-2025\_tables\Terminator 2 (Williams 1991).vpe");
			await reader.ImportIntoScene("T2ImportTest");
			Debug.Log("LoadTestDriver: editor import finished.");
		}

		// End-to-end validation of the runtime texture cook: builds PNG sources, runs the full
		// decode → mip → GPU BC7 encode → readback pipeline, re-uploads the cooked payload and
		// GPU-decodes it back to compare pixels against the original.
		[MenuItem("VPE/Load Test/Validate Texture Cook")]
		public static async void ValidateTextureCook()
		{
			// gradient color texture (sRGB-ish content) and a bumpy tangent-space normal map
			const int size = 256;
			var colorPixels = new Color32[size * size];
			var normalPixels = new Color32[size * size];
			for (var y = 0; y < size; y++) {
				for (var x = 0; x < size; x++) {
					colorPixels[y * size + x] = new Color32((byte)x, (byte)y, (byte)((x + y) / 2), (byte)(255 - (x / 2)));
					var nx = Mathf.Sin(x * 0.2f) * 0.4f;
					var ny = Mathf.Cos(y * 0.2f) * 0.4f;
					var nz = Mathf.Sqrt(Mathf.Max(0f, 1f - nx * nx - ny * ny));
					normalPixels[y * size + x] = new Color32(
						(byte)((nx * 0.5f + 0.5f) * 255), (byte)((ny * 0.5f + 0.5f) * 255), (byte)((nz * 0.5f + 0.5f) * 255), 255);
				}
			}

			var colorTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
			colorTex.SetPixels32(colorPixels);
			var colorPng = colorTex.EncodeToPNG();
			var normalTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
			normalTex.SetPixels32(normalPixels);
			var normalPng = normalTex.EncodeToPNG();
			Object.DestroyImmediate(colorTex);
			Object.DestroyImmediate(normalTex);

			var blob = new byte[colorPng.Length + normalPng.Length];
			System.Buffer.BlockCopy(colorPng, 0, blob, 0, colorPng.Length);
			System.Buffer.BlockCopy(normalPng, 0, blob, colorPng.Length, normalPng.Length);

			var textures = new[] {
				new VisualPinball.Unity.VpeTexturePayload {
					Id = "color", FileName = "c.png", ByteOffset = 0, ByteLength = colorPng.Length,
					MimeType = "image/png", ColorSpace = VisualPinball.Unity.VpeColorSpaces.SRgb,
					GenerateMipMaps = true, Width = size, Height = size,
				},
				new VisualPinball.Unity.VpeTexturePayload {
					Id = "norm", FileName = "n.png", ByteOffset = colorPng.Length, ByteLength = normalPng.Length,
					MimeType = "image/png", ColorSpace = VisualPinball.Unity.VpeColorSpaces.Linear,
					GenerateMipMaps = true, Width = size, Height = size,
				},
			};
			var normalIds = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal) { "norm" };

			var result = await VisualPinball.Unity.VpeTextureCook.CookAsync(textures, normalIds, blob, null, System.Threading.CancellationToken.None);
			if (result == null) {
				Debug.LogError("LoadTestDriver: texture cook FAILED.");
				return;
			}

			Debug.Log($"LoadTestDriver: cook produced {result.CookedData.Length} bytes, " +
				$"{result.Manifest.Textures.Length} entries, {result.Manifest.AgPackedNormalIds.Length} AG normals.");

			foreach (var entry in result.Manifest.Textures) {
				var format = entry.PixelFormat == VisualPinball.Unity.VpePixelFormats.Bc7 ? TextureFormat.BC7 : TextureFormat.RGBA32;
				// linear:true on purpose — together with the Linear RT below this gives a raw
				// byte pass-through so the comparison sees no colorspace conversion.
				var tex = new Texture2D(entry.Width, entry.Height, format, entry.MipCount, linear: true);
				var slice = new byte[entry.ByteLength];
				System.Buffer.BlockCopy(result.CookedData, entry.ByteOffset, slice, 0, entry.ByteLength);
				tex.LoadRawTextureData(slice);
				tex.Apply(false, false);

				// GPU-decode the BC7 data back to RGBA and compare against the original input
				var rt = RenderTexture.GetTemporary(entry.Width, entry.Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
				Graphics.Blit(tex, rt);
				var prev = RenderTexture.active;
				RenderTexture.active = rt;
				var readback = new Texture2D(entry.Width, entry.Height, TextureFormat.RGBA32, false, true);
				readback.ReadPixels(new Rect(0, 0, entry.Width, entry.Height), 0, 0);
				readback.Apply(false, false);
				RenderTexture.active = prev;
				RenderTexture.ReleaseTemporary(rt);

				var decoded = readback.GetPixels32();
				var reference = entry.Id == "color" ? colorPixels : normalPixels;
				long maxError = 0;
				double sumError = 0;
				for (var i = 0; i < decoded.Length; i++) {
					Color32 expected;
					if (entry.Id == "color") {
						expected = reference[i];
					} else {
						// normals were AG-repacked at cook: expect (255, g, 255, r)
						var p = reference[i];
						expected = new Color32(255, p.g, 255, p.r);
					}
					var e = Mathf.Max(
						Mathf.Abs(decoded[i].r - expected.r),
						Mathf.Max(Mathf.Abs(decoded[i].g - expected.g),
						Mathf.Max(Mathf.Abs(decoded[i].b - expected.b), Mathf.Abs(decoded[i].a - expected.a))));
					maxError = System.Math.Max(maxError, e);
					sumError += e;
				}
				Debug.Log($"LoadTestDriver: '{entry.Id}' {entry.PixelFormat} {entry.Width}x{entry.Height} mips={entry.MipCount}: " +
					$"maxError={maxError}, avgError={sumError / decoded.Length:F2} {(maxError <= 24 ? "OK" : "TOO HIGH")}");

				Object.DestroyImmediate(tex);
				Object.DestroyImmediate(readback);
			}
		}

		// Validates the cooked-texture contract used by the .vpe format: bytes produced by
		// EditorUtility.CompressTexture + GetRawTextureData must round-trip through
		// LoadRawTextureData on a texture created with the same (format, mipCount) — including the
		// full mip chain and non-square sizes.
		[MenuItem("VPE/Load Test/Validate Cooked Texture Roundtrip")]
		public static void ValidateCookedTextureRoundtrip()
		{
			ValidateRoundtrip(512, 512, TextureFormat.BC7, linear: false);
			ValidateRoundtrip(1024, 256, TextureFormat.BC7, linear: true);
			ValidateRoundtrip(512, 512, TextureFormat.DXT5, linear: true);
			ValidateRoundtrip(252, 132, TextureFormat.DXT5, linear: true); // multiple-of-4, non-pow2 → mip chain has odd sizes
			Debug.Log("LoadTestDriver: cooked texture roundtrip validation passed.");
		}

		private static void ValidateRoundtrip(int width, int height, TextureFormat format, bool linear)
		{
			var source = new Texture2D(width, height, TextureFormat.RGBA32, true, linear);
			var pixels = new Color32[width * height];
			for (var y = 0; y < height; y++) {
				for (var x = 0; x < width; x++) {
					pixels[y * width + x] = new Color32((byte)(x & 0xff), (byte)(y & 0xff), (byte)((x ^ y) & 0xff), (byte)(255 - (x & 0xff)));
				}
			}
			source.SetPixels32(pixels);
			source.Apply(updateMipmaps: true, makeNoLongerReadable: false);
			EditorUtility.CompressTexture(source, format, TextureCompressionQuality.Normal);
			var raw = source.GetRawTextureData();
			var mipCount = source.mipmapCount;

			var target = new Texture2D(width, height, format, mipCount, linear);
			try {
				target.LoadRawTextureData(raw);
				target.Apply(updateMipmaps: false, makeNoLongerReadable: true);
				Debug.Log($"LoadTestDriver: roundtrip ok for {width}x{height} {format} mips={mipCount} bytes={raw.Length}.");
			} finally {
				Object.DestroyImmediate(source);
				Object.DestroyImmediate(target);
			}
		}
	}
}
