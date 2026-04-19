using System;
using System.IO;
using UnityEngine;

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
		public string tableFolderPath;

		public static PlayerUserConfig CreateDefault()
		{
			return new PlayerUserConfig {
				tableFolderPath = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
					"Visual Pinball Tables")
			};
		}

		public void Normalize()
		{
			if (tableFolderPath == null) {
				tableFolderPath = string.Empty;
			}

			tableFolderPath = Environment.ExpandEnvironmentVariables(tableFolderPath.Trim());
		}
	}
}
