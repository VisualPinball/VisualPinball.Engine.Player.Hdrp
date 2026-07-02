using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using VisualPinball.Unity;

namespace VisualPinball.Engine.Player.Hdrp.Editor
{
	/// <summary>
	/// Runtime A/B test environment for cross-pipeline calibration (URP player has the same tool).
	/// Reads &lt;project root&gt;/env-test.json and applies it to the LIVE play-mode session via the
	/// runtime volume-profile instances — nothing is persisted: HDRI sky cubemap/exposure/rotation,
	/// optionally a fixed exposure (for deterministic comparison against URP, which has no
	/// auto-exposure), and optionally disables every light that is not part of the loaded table.
	/// Edit the json and re-run the menu; no recompile needed.
	/// </summary>
	public static class TestEnvironmentTool
	{
		[System.Serializable]
		private class TestEnvConfig
		{
			public string hdri = "wooden_studio_17_1k";
			public float skyExposureEv = 4f;
			public float rotation = 0f;
			public float fixedExposureEv = -1f;
			public bool disableNonTableLights = true;
			// Also disable the table's own lamps (GI/inserts) — during attract they dominate the
			// frame and drown out individual environment lights in solo comparisons.
			public bool disableTableLights = false;
			// When set (and disableNonTableLights is on), re-enables only the named scene light
			// after the sweep — for one-by-one light isolation against the URP player.
			public string soloEnvLight = "";
			// Optional identical camera pose for A/B captures (the player's own camera flow
			// repositions the camera, so scene-saved poses don't survive a launch).
			public float[] cameraPosition;
			public float[] cameraEuler;
		}

		private static void ApplyCameraPose(TestEnvConfig config)
		{
			if (config.cameraPosition == null || config.cameraPosition.Length != 3
				|| config.cameraEuler == null || config.cameraEuler.Length != 3) {
				return;
			}
			var cam = Camera.main;
			if (!cam) {
				return;
			}
			// Orbit/animation scripts on the camera would fight the pose; disable them.
			foreach (var behaviour in cam.GetComponents<MonoBehaviour>()) {
				var typeName = behaviour.GetType().Name;
				if (typeName.Contains("Orbit") || typeName.Contains("Translate")) {
					behaviour.enabled = false;
				}
			}
			cam.transform.SetPositionAndRotation(
				new Vector3(config.cameraPosition[0], config.cameraPosition[1], config.cameraPosition[2]),
				Quaternion.Euler(config.cameraEuler[0], config.cameraEuler[1], config.cameraEuler[2]));
		}

		[MenuItem("VPE/Setup/Apply Test Environment (runtime)")]
		public static void Apply()
		{
			if (!Application.isPlaying) {
				// In edit mode volume.profile returns the shared ASSET — mutating it would
				// permanently change VPESky/VPEPostProcess. Play mode only.
				Debug.LogError("TestEnv: only usable in play mode (would mutate shared profile assets in edit mode).");
				return;
			}
			var configPath = Path.Combine(Directory.GetParent(Application.dataPath)!.FullName, "env-test.json");
			if (!File.Exists(configPath)) {
				Debug.LogError($"TestEnv: no config at {configPath}.");
				return;
			}
			var config = JsonUtility.FromJson<TestEnvConfig>(File.ReadAllText(configPath));

			var skyApplied = false;
			var exposureApplied = false;
			foreach (var volume in Object.FindObjectsByType<Volume>(FindObjectsSortMode.None)) {
				if (!volume.isGlobal || !volume.profile) {
					continue;
				}
				// volume.profile returns the runtime-instantiated copy in play mode.
				if (volume.profile.TryGet<HDRISky>(out var sky)) {
					var cubemap = FindCubemap(config.hdri);
					if (!cubemap) {
						Debug.LogError($"TestEnv: no cubemap named '{config.hdri}' found.");
						return;
					}
					sky.hdriSky.overrideState = true;
					sky.hdriSky.value = cubemap;
					sky.skyIntensityMode.overrideState = true;
					sky.skyIntensityMode.value = SkyIntensityMode.Exposure;
					sky.exposure.overrideState = true;
					sky.exposure.value = config.skyExposureEv;
					sky.rotation.overrideState = true;
					sky.rotation.value = config.rotation;
					skyApplied = true;
				}
				if (config.fixedExposureEv >= 0f && volume.profile.TryGet<Exposure>(out var exposure)) {
					exposure.mode.overrideState = true;
					exposure.mode.value = ExposureMode.Fixed;
					exposure.fixedExposure.overrideState = true;
					exposure.fixedExposure.value = config.fixedExposureEv;
					exposureApplied = true;
				}
			}

			var disabled = 0;
			var soloed = 0;
			var tableDisabled = 0;
			if (config.disableTableLights) {
				foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) {
					if (light.enabled && light.GetComponentInParent<TableComponent>()) {
						light.enabled = false;
						tableDisabled++;
					}
				}
			}
			if (config.disableNonTableLights) {
				foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) {
					if (light.enabled && !light.GetComponentInParent<TableComponent>()) {
						light.enabled = false;
						disabled++;
					}
				}
				if (!string.IsNullOrEmpty(config.soloEnvLight)) {
					foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
						// Match by GameObject name, or by ancestor name for prefab lights whose
						// Light sits on a child (e.g. Tripod_Work_Light_ON).
						var t = light.transform;
						var matches = false;
						while (t) {
							if (t.name == config.soloEnvLight) { matches = true; break; }
							t = t.parent;
						}
						if (matches) {
							light.gameObject.SetActive(true);
							light.enabled = true;
							soloed++;
						}
					}
				}
			}

			ApplyCameraPose(config);

			Debug.Log($"TestEnv(HDRP): hdri={config.hdri} skyExposure={config.skyExposureEv}EV rotation={config.rotation} " +
				$"fixedExposure={(config.fixedExposureEv >= 0 ? config.fixedExposureEv + "EV" : "auto")} " +
				$"skyApplied={skyApplied} exposureApplied={exposureApplied} nonTableLightsDisabled={disabled} " +
				$"tableLightsDisabled={tableDisabled} solo='{config.soloEnvLight}'({soloed})");
		}

		private static Cubemap FindCubemap(string assetName)
		{
			return AssetDatabase.FindAssets($"{assetName} t:Cubemap")
				.Select(AssetDatabase.GUIDToAssetPath)
				.Select(AssetDatabase.LoadAssetAtPath<Cubemap>)
				.FirstOrDefault(c => c);
		}
	}
}
