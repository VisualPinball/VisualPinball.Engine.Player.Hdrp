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