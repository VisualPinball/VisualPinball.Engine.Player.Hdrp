// Visual Pinball Engine - HDRP Player
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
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
			if (!CheckBuildProfileQuality() && !QualitySettings.IsPlatformIncluded(nameof(BuildTargetGroup.Standalone), vr)) {
				Fail($"The quality level '{VrQualityLevel}' is excluded from Standalone builds: the player selects it when it starts in VR.");
			}

			// OpenXR ships its loader for Windows x64 only (the Xr assembly too): other Standalone builds go without it,
			// or the package's build steps look for a loader library that isn't there
			if (report.summary.platform != BuildTarget.StandaloneWindows64 || !WindowsX64()) {
				if (StripLoader(manager)) {
					// a build that fails never reaches the postprocess step
					EditorApplication.delayCall += RestoreWhenIdle;
					Debug.Log($"VPE: no XR loader in this {report.summary.platform} build (OpenXR is Windows x64 only).");
					// a batch build that failed quits the editor before the delayed call: the build script's end puts it back
					VisualPinball.Engine.Player.Editor.PlayerBuild.Finished -= RestoreLoader;
					VisualPinball.Engine.Player.Editor.PlayerBuild.Finished += RestoreLoader;
				}
			}
		}

		// takes the manager's one loader out until RestoreLoader
		internal static bool StripLoader(XRManagerSettings manager)
		{
			var loader = manager.activeLoaders[0];
			if (!manager.TryRemoveLoader(loader)) {
				return false;
			}
			_strippedFrom = manager;
			_stripped = loader;
			return true;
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
			if (manager == null || loader == null) {
				_strippedFrom = null;
				_stripped = null;
				return;
			}
			// what's pending stays until the loader is back and saved: the next build or the build script's end tries again
			if (!manager.activeLoaders.Contains(loader) && !manager.TryAddLoader(loader)) {
				Debug.LogError($"VPE: couldn't put the XR loader {loader.name} back into {AssetDatabase.GetAssetPath(manager)}. Add OpenXRLoaderNoPreInit to the Standalone loaders again.");
				return;
			}
			// written back to disk, in case anything saved the list while the loader was out
			EditorUtility.SetDirty(manager);
			AssetDatabase.SaveAssetIfDirty(manager);
			if (EditorUtility.IsDirty(manager)) {
				Debug.LogError($"VPE: couldn't save {AssetDatabase.GetAssetPath(manager)} with the XR loader back in it. Save the project before quitting.");
				return;
			}
			_strippedFrom = null;
			_stripped = null;
			VisualPinball.Engine.Player.Editor.PlayerBuild.Finished -= RestoreLoader;
		}

		// OpenXR's loader is x64 only: a Windows ARM64 build goes without it too. Read by name: the Windows build support's
		// assembly isn't there in an editor without it (macOS, Linux), which can't build for Windows either.
		private static bool WindowsX64()
		{
			var settings = System.Type.GetType("UnityEditor.WindowsStandalone.UserBuildSettings, UnityEditor.WindowsStandalone.Extensions");
			var architecture = settings?.GetProperty("architecture", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
			return architecture == null || architecture.GetValue(null)?.ToString() == nameof(OSArchitecture.x64);
		}

		/// <summary>
		/// A build profile can override the quality levels a build has and its default (Unity 6.5's build profiles): the
		/// active one must keep the VR level and not start on it either.
		/// </summary>
		/// <returns>Whether the profile decides which levels a build has, instead of the project's settings.</returns>
		private static bool CheckBuildProfileQuality()
		{
			var profile = BuildProfile.GetActiveBuildProfile();
			if (profile == null) {
				return false;
			}
			// the overrides are a sub-asset of the profile (BuildProfileQualitySettings); none: the project's, checked above
			var name = AssetDatabase.GetAssetPath(profile);
			var quality = string.IsNullOrEmpty(name) ? null : AssetDatabase.LoadAllAssetsAtPath(name)
				.FirstOrDefault(asset => asset != null && asset.GetType().Name == "BuildProfileQualitySettings");
			if (quality == null) {
				var reference = new SerializedObject(profile).FindProperty("m_QualitySettings");
				quality = reference is { propertyType: SerializedPropertyType.ObjectReference } ? reference.objectReferenceValue : null;
			}
			if (quality == null) {
				return false;
			}
			var serialized = new SerializedObject(quality);
			var levels = serialized.FindProperty("m_QualityLevels");
			var fallback = serialized.FindProperty("m_DefaultQualityLevel");
			if (levels == null && fallback == null) {
				Debug.LogWarning($"VPE: the quality overrides of the build profile {name} can't be read; only the project's quality settings were checked.");
				return false;
			}
			var overridden = false;
			if (levels is { isArray: true } && levels.arraySize > 0) {
				var names = new List<string>();
				for (var i = 0; i < levels.arraySize; i++) {
					var level = levels.GetArrayElementAtIndex(i);
					if (level.propertyType == SerializedPropertyType.String) {
						names.Add(level.stringValue);
					}
				}
				overridden = names.Count > 0;
				if (overridden && !names.Contains(VrQualityLevel)) {
					Fail($"The build profile {name} leaves out the quality level '{VrQualityLevel}': the player selects it when it starts in VR.");
				}
			}
			if (fallback is { propertyType: SerializedPropertyType.String } && fallback.stringValue == VrQualityLevel) {
				Fail($"The build profile {name} starts on the quality level '{VrQualityLevel}': a monitor session must not start with the VR pipeline asset.");
			}
			return overridden;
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
