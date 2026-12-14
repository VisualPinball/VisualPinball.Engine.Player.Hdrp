// Visual Pinball Engine - HDRP Player
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace VisualPinball.Engine.Player.Hdrp.Editor
{
	/// <summary>
	/// Keeps the player's XR setup safe to ship (VR plan, DECISIONS #2 and #8): XR never starts on its own, so a monitor
	/// session never loads the OpenXR runtime; the editor-only Mock Runtime isn't in a build; the session-events feature
	/// the VR presenter listens to is on; the only loader is OpenXRLoaderNoPreInit, left out of builds other than Windows x64; the VR quality level exists and isn't anyone's default.
	/// </summary>
	public sealed class VpeXrBuildGuard : IPreprocessBuildWithReport
	{
		private const string MockRuntimeType = "UnityEngine.XR.OpenXR.Features.Mock.MockRuntime";
		private const string SessionEventsType = "VisualPinball.Engine.Player.Xr.VpeSessionEventsFeature";
		private const string VrQualityLevel = "VR";

		// before XR Management's and the OpenXR package's own build steps (order 0), which read the loader list
		public int callbackOrder => -1000;

		// the loader taken out of the list for a build that isn't Windows x64, put back when the build ends
		private static XRManagerSettings _strippedFrom;
		private static XRLoader _stripped;

		public void OnPreprocessBuild(BuildReport report)
		{
			RestoreLoader();
			if (report.summary.platformGroup != BuildTargetGroup.Standalone) { return; }

			var general = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
			if (general == null || general.AssignedSettings == null) {
				Fail("XR Plug-in Management has no Standalone settings (Assets/XR): the VR presenter needs the OpenXR loader.");
			}
			if (general.InitManagerOnStart) {
				Fail("XR Plug-in Management's 'Initialize XR on Startup' must be off for Standalone: the player starts OpenXR itself, only in VR.");
			}
			// OpenXRLoaderNoPreInit: the regular OpenXRLoader makes every launch load OpenXR before the graphics device
			// exists (boot.config's xrsdk-pre-init-library), monitor sessions too, and fails Linux builds in validation
			var manager = general.AssignedSettings;
			var loaders = manager.activeLoaders;
			if (loaders.Count != 1 || loaders[0] == null || loaders[0].GetType() != typeof(OpenXRLoaderNoPreInit)) {
				Fail("The Standalone XR loader must be exactly one OpenXRLoaderNoPreInit (Assets/XR/Loaders), found: "
					+ string.Join(", ", loaders.Select(loader => loader != null ? loader.GetType().Name : "none")) + ".");
			}

			var openXr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
			if (openXr == null) {
				Fail("The OpenXR package has no Standalone settings (Assets/XR/Settings).");
			}
			var features = openXr.GetFeatures();
			if (features.Any(feature => feature != null && feature.enabled && feature.GetType().FullName == MockRuntimeType)) {
				Fail("The OpenXR Mock Runtime is enabled for Standalone. It is for editor tests only; switch it off before building.");
			}
			if (!features.Any(feature => feature != null && feature.enabled && feature.GetType().FullName == SessionEventsType)) {
				Fail("The OpenXR feature 'VPE Session Events' must be enabled for Standalone: VR focus and recovery depend on it.");
			}

			var levels = QualitySettings.names;
			var vr = System.Array.IndexOf(levels, VrQualityLevel);
			if (vr < 0) {
				Fail($"The quality level '{VrQualityLevel}' is missing: the player selects it when it starts in VR.");
			}
			if (DefaultQualityLevels().Contains(vr)) {
				Fail($"The quality level '{VrQualityLevel}' is a platform's default: a monitor session must not start with the VR pipeline asset.");
			}

			// OpenXR ships its loader for Windows x64 only (the Xr assembly too): other Standalone builds go without it,
			// or the package's build steps look for a loader library that isn't there
			if (report.summary.platform != BuildTarget.StandaloneWindows64) {
				var loader = manager.activeLoaders[0];
				if (manager.TryRemoveLoader(loader)) {
					_strippedFrom = manager;
					_stripped = loader;
					// a build that fails never reaches the postprocess step
					EditorApplication.delayCall += RestoreWhenIdle;
					Debug.Log($"VPE: no XR loader in this {report.summary.platform} build (OpenXR is Windows x64 only).");
				}
			}
		}

		private static void RestoreWhenIdle()
		{
			if (BuildPipeline.isBuildingPlayer) {
				EditorApplication.delayCall += RestoreWhenIdle;
				return;
			}
			RestoreLoader();
		}

		internal static void RestoreLoader()
		{
			var manager = _strippedFrom;
			var loader = _stripped;
			_strippedFrom = null;
			_stripped = null;
			if (manager == null || loader == null) {
				return;
			}
			if (!manager.activeLoaders.Contains(loader) && !manager.TryAddLoader(loader)) {
				Debug.LogError($"VPE: couldn't put the XR loader {loader.name} back into {AssetDatabase.GetAssetPath(manager)}. Add OpenXRLoaderNoPreInit to the Standalone loaders again.");
				return;
			}
			// written back to disk, in case anything saved the list while the loader was out
			EditorUtility.SetDirty(manager);
			AssetDatabase.SaveAssetIfDirty(manager);
		}

		// the per-platform default quality levels, from the project settings
		private static int[] DefaultQualityLevels()
		{
			var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
			if (assets == null || assets.Length == 0) { return new int[0]; }
			var defaults = new SerializedObject(assets[0]).FindProperty("m_PerPlatformDefaultQuality");
			if (defaults == null || !defaults.isArray) { return new int[0]; }
			var levels = new int[defaults.arraySize];
			for (var i = 0; i < defaults.arraySize; i++) {
				var entry = defaults.GetArrayElementAtIndex(i).FindPropertyRelative("second");
				levels[i] = entry != null ? entry.intValue : -1;
			}
			return levels;
		}

		private static void Fail(string message) => throw new BuildFailedException("VPE: " + message);
	}

	/// <summary>Puts the loader <see cref="VpeXrBuildGuard"/> left out back after every other build step.</summary>
	public sealed class VpeXrBuildGuardRestore : IPostprocessBuildWithReport
	{
		public int callbackOrder => int.MaxValue;

		public void OnPostprocessBuild(BuildReport report) => VpeXrBuildGuard.RestoreLoader();
	}
}
