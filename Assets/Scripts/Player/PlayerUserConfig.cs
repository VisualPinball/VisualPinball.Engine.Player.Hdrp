using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VisualPinball.Unity;

namespace VisualPinball.Engine.Player
{
	public static class PlayerUserConfigStore
	{
		private const string ConfigFileName = "player-config.json";

		public static string ConfigDirectory
		{
			get
			{
				var localProfile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
				if (string.IsNullOrWhiteSpace(localProfile)) {
					localProfile = Application.persistentDataPath;
				}

				return Path.Combine(localProfile, Application.productName);
			}
		}

		public static string ConfigPath => Path.Combine(ConfigDirectory, ConfigFileName);

		public static PlayerUserConfig Load()
		{
			try {
				if (File.Exists(ConfigPath)) {
					var json = File.ReadAllText(ConfigPath);
					var config = JsonUtility.FromJson<PlayerUserConfig>(json);
					if (config != null) {
						config.Normalize();
						return config;
					}
				}
			} catch (Exception exception) {
				Debug.LogWarning($"Failed to load player config from '{ConfigPath}': {exception.Message}");
			}

			var defaultConfig = PlayerUserConfig.CreateDefault();
			Save(defaultConfig);
			return defaultConfig;
		}

		public static bool Save(PlayerUserConfig config)
		{
			try {
				config.Normalize();
				Directory.CreateDirectory(ConfigDirectory);
				File.WriteAllText(ConfigPath, JsonUtility.ToJson(config, true));
				return true;
			} catch (Exception exception) {
				Debug.LogWarning($"Failed to save player config to '{ConfigPath}': {exception.Message}");
				return false;
			}
		}
	}

	[Serializable]
	public sealed class PlayerUserConfig
	{
		public const string TextureSizeFull = "full";
		public const string TextureSizeHalf = "half";
		public const string TextureSizeQuarter = "quarter";

		public string tableFolderPath;

		// Performance settings. Changing them re-prepares each table's textures on its next load.
		public string textureSize = TextureSizeFull;
		public bool compressTextures = true;
		// Storage-only: compress the on-disk texture cache (~60% smaller, slightly slower loads).
		// Does not change cooked content, so toggling it never forces a re-cook.
		public bool compressCache = false;

		// Custom input bindings. An entry is present only for actions the user has touched; absent
		// actions fall back to the native defaults. See KeyBindingEntry / InputBindingCatalog.
		public List<KeyBindingEntry> keyBindings = new();

		// --- graphics settings ---
		public const string PresetLow = "low";
		public const string PresetMedium = "medium";
		public const string PresetHigh = "high";
		public const string PresetUltra = "ultra";
		public const string PresetCustom = "custom";

		public string graphicsPreset = PresetHigh;
		public int qualityLevel = -1;        // QualitySettings level index; -1 = leave at project default
		public int displayMode = 0;          // 0 exclusive fullscreen, 1 borderless, 2 windowed
		public int resWidth = 0;             // 0 = current desktop resolution
		public int resHeight = 0;
		public int vSync = 1;                // 0 off, 1 on
		public int frameRateLimit = 0;       // 0 = uncapped, else target fps
		public int antiAliasing = 3;         // VpeAntiAliasing (0 none, 1 FXAA, 2 SMAA, 3 TAA)
		public bool ssr = true;
		public bool ssao = true;
		public bool ssgi = true;
		public bool bloom = true;
		public bool rtGlobalIllumination = false;
		public bool rtReflections = false;

		public static PlayerUserConfig CreateDefault()
		{
			return new PlayerUserConfig {
				tableFolderPath = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
					"VPE Tables")
			};
		}

		public void Normalize()
		{
			keyBindings ??= new List<KeyBindingEntry>();

			if (tableFolderPath == null) {
				tableFolderPath = string.Empty;
			}

			tableFolderPath = Environment.ExpandEnvironmentVariables(tableFolderPath.Trim());

			if (textureSize != TextureSizeHalf && textureSize != TextureSizeQuarter) {
				textureSize = TextureSizeFull;
			}

			antiAliasing = Mathf.Clamp(antiAliasing, 0, 3);
			displayMode = Mathf.Clamp(displayMode, 0, 2);
			vSync = vSync != 0 ? 1 : 0;
			if (frameRateLimit < 0) {
				frameRateLimit = 0;
			}
			if (string.IsNullOrEmpty(graphicsPreset)) {
				graphicsPreset = PresetCustom;
			}
		}

		/// <summary>
		/// Pushes the performance settings into the texture cook. Call at startup and whenever a
		/// setting changes; the cook's cache key includes them, so stale caches re-cook on load.
		/// </summary>
		public void ApplyCookSettings()
		{
			VpeTextureCookSettings.ResolutionDivisor = textureSize switch {
				TextureSizeHalf => 2,
				TextureSizeQuarter => 4,
				_ => 1,
			};
			VpeTextureCookSettings.CompressTextures = compressTextures;
			// Storage-only; not part of the cook cache key (TryLoad reads either form).
			VpeTextureCache.CompressPayloadOnWrite = compressCache;
		}

		/// <summary>
		/// Applies the render settings: display mode/resolution/vsync/frame-cap and the quality level
		/// (engine-level), then the SRP effects + anti-aliasing via the registered pipeline applier.
		/// </summary>
		public void ApplyGraphics()
		{
			ApplyDisplay();
			ApplyQualityLevel();
			ApplyEffects();
		}

		/// <summary>Display mode / resolution / vsync / frame cap (only re-sets resolution if it changed).</summary>
		public void ApplyDisplay()
		{
			var mode = displayMode switch {
				1 => FullScreenMode.FullScreenWindow, // borderless
				2 => FullScreenMode.Windowed,
				_ => FullScreenMode.ExclusiveFullScreen,
			};
			var w = resWidth > 0 ? resWidth : Screen.currentResolution.width;
			var h = resHeight > 0 ? resHeight : Screen.currentResolution.height;
			if (Screen.width != w || Screen.height != h || Screen.fullScreenMode != mode) {
				Screen.SetResolution(w, h, mode);
			}
			QualitySettings.vSyncCount = vSync > 0 ? 1 : 0;
			Application.targetFrameRate = frameRateLimit > 0 ? frameRateLimit : -1;
		}

		/// <summary>Swaps the HDRP pipeline asset via the quality level (only if it changed).</summary>
		public void ApplyQualityLevel()
		{
			if (qualityLevel >= 0 && qualityLevel < QualitySettings.names.Length && QualitySettings.GetQualityLevel() != qualityLevel) {
				QualitySettings.SetQualityLevel(qualityLevel, true);
			}
		}

		/// <summary>SRP effects + anti-aliasing, applied live via the registered pipeline applier.</summary>
		public void ApplyEffects()
		{
			VpeGraphics.Apply(new VpeGraphicsSettings {
				AntiAliasing = antiAliasing,
				ScreenSpaceReflections = ssr,
				AmbientOcclusion = ssao,
				ScreenSpaceGlobalIllumination = ssgi,
				Bloom = bloom,
				RayTracedGlobalIllumination = rtGlobalIllumination,
				RayTracedReflections = rtReflections,
			});
		}

		/// <summary>Populates the render settings from a preset (low/medium/high/ultra).</summary>
		public void ApplyGraphicsPreset(string preset)
		{
			graphicsPreset = preset;
			switch (preset) {
				case PresetLow:
					qualityLevel = QualityLevelByName("Performant");
					antiAliasing = (int)VpeAntiAliasing.Fxaa;
					ssr = false; ssao = true; ssgi = false; bloom = true;
					rtGlobalIllumination = false; rtReflections = false;
					textureSize = TextureSizeHalf;
					break;
				case PresetMedium:
					qualityLevel = QualityLevelByName("Balanced");
					antiAliasing = (int)VpeAntiAliasing.Smaa;
					ssr = true; ssao = true; ssgi = true; bloom = true;
					rtGlobalIllumination = false; rtReflections = false;
					textureSize = TextureSizeFull;
					break;
				case PresetHigh:
					qualityLevel = QualityLevelByName("High Fidelity");
					antiAliasing = (int)VpeAntiAliasing.Taa;
					ssr = true; ssao = true; ssgi = true; bloom = true;
					rtGlobalIllumination = false; rtReflections = false;
					textureSize = TextureSizeFull;
					break;
				case PresetUltra:
					qualityLevel = QualityLevelByName("Ray Tracing");
					antiAliasing = (int)VpeAntiAliasing.Taa;
					ssr = true; ssao = true; ssgi = true; bloom = true;
					rtGlobalIllumination = true; rtReflections = true;
					textureSize = TextureSizeFull;
					break;
			}
		}

		/// <summary>Copies the graphics + texture fields from another config (used to revert unapplied edits).</summary>
		public void CopyGraphicsFrom(PlayerUserConfig o)
		{
			if (o == null) {
				return;
			}
			graphicsPreset = o.graphicsPreset;
			qualityLevel = o.qualityLevel;
			displayMode = o.displayMode;
			resWidth = o.resWidth;
			resHeight = o.resHeight;
			vSync = o.vSync;
			frameRateLimit = o.frameRateLimit;
			antiAliasing = o.antiAliasing;
			ssr = o.ssr;
			ssao = o.ssao;
			ssgi = o.ssgi;
			bloom = o.bloom;
			rtGlobalIllumination = o.rtGlobalIllumination;
			rtReflections = o.rtReflections;
			textureSize = o.textureSize;
			compressTextures = o.compressTextures;
			compressCache = o.compressCache;
		}

		/// <summary>QualitySettings level index whose name matches (or contains) <paramref name="name"/>; -1 if none.</summary>
		public static int QualityLevelByName(string name)
		{
			var names = QualitySettings.names;
			for (var i = 0; i < names.Length; i++) {
				if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) {
					return i;
				}
			}
			for (var i = 0; i < names.Length; i++) {
				if (names[i] != null && names[i].IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) {
					return i;
				}
			}
			return -1;
		}
	}

	/// <summary>
	/// One user-customized input binding for a single gameplay action (a <c>NativeInputApi.InputAction</c>
	/// stored as <see cref="action"/>). Only actions the user has changed get an entry; absent actions use
	/// the native defaults. <see cref="keyboardAssigned"/> = false on a present entry means "explicitly
	/// cleared" (no key). The gamepad fields are reserved for a future controller column (unused in v1).
	/// </summary>
	[Serializable]
	public sealed class KeyBindingEntry
	{
		public int action;             // (int)NativeInputApi.InputAction
		public bool keyboardAssigned;
		public int keyboardVk;         // Windows virtual-key code (NativeInputApi.InputBinding.KeyCode)
		public string keyboardLabel;   // display string, e.g. "Left Shift"

		public bool gamepadAssigned;   // reserved (v1 keyboard only)
		public int gamepadButton;
		public string gamepadButtonName;
		public string gamepadLabel;
	}
}