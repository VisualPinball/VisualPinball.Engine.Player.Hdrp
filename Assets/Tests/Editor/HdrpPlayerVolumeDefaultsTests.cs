// Visual Pinball Engine
// Copyright (C) 2026 freezy and VPE Team
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using VisualPinball.Engine.Unity.Hdrp;
using VisualPinball.Unity;

namespace VisualPinball.Engine.Player.Hdrp.Tests
{
	public sealed class HdrpPlayerVolumeAssetTests
	{
		private const string VpePostProcessPath = "Assets/Settings/Volumes/VPEPostProcess.asset";
		private const string DefaultSettingsProfilePath = "Assets/HDRPDefaultResources/DefaultSettingsVolumeProfile.asset";
		private const string EditorPostProcessPrefabPath = "Assets/EditorResources/Prefabs/EditorPostProcess.prefab";

		[Test]
		public void VpePostProcessAsset_RaisesSsrMinSmoothnessAndFadeStart()
		{
			var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VpePostProcessPath);
			Assert.That(profile, Is.Not.Null, $"Expected {VpePostProcessPath}");

			Assert.That(profile.TryGet<ScreenSpaceReflection>(out var ssr), Is.True);
			Assert.That(ssr.active, Is.True);
			Assert.That(ssr.quality.value, Is.EqualTo((int)ScalableSettingLevelParameter.Level.High));
			Assert.That(ssr.quality.levelAndOverride.useOverride, Is.False);
			Assert.That(ssr.minSmoothness, Is.EqualTo(0.35f).Within(0.001f));
			Assert.That(ssr.smoothnessFadeStart, Is.EqualTo(0.55f).Within(0.001f));
			Assert.That(ssr.smoothnessFadeStart, Is.GreaterThan(ssr.minSmoothness));

			Assert.That(profile.TryGet<GlobalIllumination>(out var gi), Is.True);
			Assert.That(gi.fullResolutionSS.overrideState, Is.True);
			Assert.That(gi.fullResolutionSS.value, Is.False);
		}

		[Test]
		public void EditorPostProcessPrefab_ReferencesUpdatedVpePostProcessProfile()
		{
			var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(EditorPostProcessPrefabPath);
			var expectedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VpePostProcessPath);
			Assert.That(prefab, Is.Not.Null, $"Expected {EditorPostProcessPrefabPath}");
			Assert.That(expectedProfile, Is.Not.Null, $"Expected {VpePostProcessPath}");

			var volume = prefab.GetComponentInChildren<Volume>(true);
			Assert.That(volume, Is.Not.Null);
			Assert.That(volume.sharedProfile, Is.EqualTo(expectedProfile));
		}

		[Test]
		public void DefaultSettingsVolumeProfile_DisablesFullResolutionSsgi()
		{
			var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(DefaultSettingsProfilePath);
			Assert.That(profile, Is.Not.Null, $"Expected {DefaultSettingsProfilePath}");

			Assert.That(profile.TryGet<GlobalIllumination>(out var gi), Is.True);
			Assert.That(gi.fullResolutionSS.overrideState, Is.True);
			Assert.That(gi.fullResolutionSS.value, Is.False);
		}
	}

	public sealed class HdrpPlayerVolumeDefaultsTests
	{
		private const int TestVolumeLayer = 31;
		private const string VpePostProcessPath = "Assets/Settings/Volumes/VPEPostProcess.asset";
		private const string DefaultSettingsProfilePath = "Assets/HDRPDefaultResources/DefaultSettingsVolumeProfile.asset";

		private readonly List<Object> _created = new();
		private readonly List<Camera> _disabledCameras = new();
		private Camera _camera;
		private HDAdditionalCameraData _hdCamera;
		private int _originalQualityLevel;
		private bool _initializedVolumeManager;

		[SetUp]
		public void SetUp()
		{
			_originalQualityLevel = QualitySettings.GetQualityLevel();

			foreach (var existing in Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude)) {
				if (existing != null && existing.CompareTag("MainCamera") && existing.enabled) {
					existing.enabled = false;
					_disabledCameras.Add(existing);
				}
			}

			var camGo = new GameObject("HdrpPlayerVolumeTestCamera") { tag = "MainCamera" };
			_created.Add(camGo);
			_camera = camGo.AddComponent<Camera>();
			_hdCamera = camGo.AddComponent<HDAdditionalCameraData>();
			_hdCamera.volumeLayerMask = 1 << TestVolumeLayer;

			if (!VolumeManager.instance.isInitialized) {
				var defaults = AssetDatabase.LoadAssetAtPath<VolumeProfile>(DefaultSettingsProfilePath);
				var pipelineProfile = (GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset)?.volumeProfile;
				VolumeManager.instance.Initialize(defaults, pipelineProfile);
				_initializedVolumeManager = true;
			}
		}

		[TearDown]
		public void TearDown()
		{
			for (var i = _created.Count - 1; i >= 0; i--) {
				var obj = _created[i];
				if (obj == null) {
					continue;
				}
				if (obj is VolumeProfile profile) {
					foreach (var component in profile.components) {
						if (component != null) {
							Object.DestroyImmediate(component);
						}
					}
				}
				Object.DestroyImmediate(obj);
			}
			_created.Clear();

			// Clean up only orphaned fixture profiles/state without scanning unrelated scene volumes or lights
			HdrpGraphicsApplier.CleanupOrphanedState();

			foreach (var cam in _disabledCameras) {
				if (cam != null) {
					cam.enabled = true;
				}
			}
			_disabledCameras.Clear();

			if (QualitySettings.GetQualityLevel() != _originalQualityLevel && _originalQualityLevel >= 0 && _originalQualityLevel < QualitySettings.names.Length) {
				QualitySettings.SetQualityLevel(_originalQualityLevel, true);
			}

			if (_initializedVolumeManager && VolumeManager.instance.isInitialized) {
				VolumeManager.instance.Deinitialize();
				_initializedVolumeManager = false;
			}
		}

		[Test]
		public void ResolvedStackWithVpePostProcess_EnforcesSsrAndSsgiAcrossTiersAndTransitions()
		{
			var sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VpePostProcessPath);
			Assert.That(sharedProfile, Is.Not.Null, $"Expected {VpePostProcessPath}");

			var volumeGo = new GameObject("VpePostProcessTestVolume") { layer = TestVolumeLayer };
			_created.Add(volumeGo);
			var volume = volumeGo.AddComponent<Volume>();
			volume.isGlobal = true;
			volume.priority = 100f;
			volume.weight = 1f;
			volume.sharedProfile = sharedProfile;

			for (var level = 0; level < QualitySettings.names.Length; level++) {
				QualitySettings.SetQualityLevel(level, true);
				var tierName = QualitySettings.names[level];

				var settings = BaseSettings();
				settings.ScreenSpaceReflections = true;
				settings.ReflectionQuality = (int)VpeReflectionQuality.Low;
				settings.ScreenSpaceGlobalIllumination = false;
				HdrpGraphicsApplier.ApplyVolumeForTests(settings);
				AssertResolved(stack => {
					var ssr = stack.GetComponent<ScreenSpaceReflection>();
					var gi = stack.GetComponent<GlobalIllumination>();
					Assert.That(ssr.enabled.value, Is.True, tierName);
					Assert.That(ssr.enabledTransparent.value, Is.False, tierName);
					Assert.That(ssr.quality.value, Is.EqualTo((int)ScalableSettingLevelParameter.Level.Low), tierName);
					Assert.That(ssr.minSmoothness, Is.EqualTo(0.35f).Within(0.001f), tierName);
					Assert.That(ssr.smoothnessFadeStart, Is.EqualTo(0.55f).Within(0.001f), tierName);
					AssertExpectedRaySteps(ssr, 16, tierName);
					Assert.That(gi.enable.value, Is.False, tierName);
					Assert.That(gi.fullResolutionSS.value, Is.False, tierName);
				});

				// Low -> Off directly exercises releasing ssr.quality back to authored High
				settings.ScreenSpaceReflections = false;
				HdrpGraphicsApplier.ApplyVolumeForTests(settings);
				AssertResolved(stack => {
					var ssr = stack.GetComponent<ScreenSpaceReflection>();
					Assert.That(ssr.enabled.value, Is.False, tierName);
					Assert.That(ssr.enabledTransparent.value, Is.False, tierName);
					Assert.That(ssr.quality.value, Is.EqualTo((int)ScalableSettingLevelParameter.Level.High), tierName);
				});

				settings.ScreenSpaceReflections = true;
				settings.ReflectionQuality = (int)VpeReflectionQuality.Medium;
				settings.ScreenSpaceGlobalIllumination = true;
				HdrpGraphicsApplier.ApplyVolumeForTests(settings);

				// While runtime overrides differ from the asset, confirm the shared asset on disk is untouched
				Assert.That(volume.HasInstantiatedProfile(), Is.True, tierName);
				Assert.That(volume.profile, Is.Not.SameAs(sharedProfile), tierName);
				Assert.That(sharedProfile.TryGet<ScreenSpaceReflection>(out var activeAssetSsr), Is.True, tierName);
				Assert.That(activeAssetSsr.enabledTransparent.value, Is.True, tierName);
				Assert.That(activeAssetSsr.quality.value, Is.EqualTo((int)ScalableSettingLevelParameter.Level.High), tierName);
				Assert.That(sharedProfile.TryGet<GlobalIllumination>(out var activeAssetGi), Is.True, tierName);
				Assert.That(activeAssetGi.enable.value, Is.False, tierName);

				AssertResolved(stack => {
					var ssr = stack.GetComponent<ScreenSpaceReflection>();
					var gi = stack.GetComponent<GlobalIllumination>();
					Assert.That(ssr.enabled.value, Is.True, tierName);
					Assert.That(ssr.enabledTransparent.value, Is.False, tierName);
					Assert.That(ssr.quality.value, Is.EqualTo((int)ScalableSettingLevelParameter.Level.Medium), tierName);
					Assert.That(ssr.minSmoothness, Is.EqualTo(0.35f).Within(0.001f), tierName);
					Assert.That(ssr.smoothnessFadeStart, Is.EqualTo(0.55f).Within(0.001f), tierName);
					AssertExpectedRaySteps(ssr, 32, tierName);
					Assert.That(gi.enable.value, Is.True, tierName);
					Assert.That(gi.fullResolutionSS.value, Is.False, tierName);
				});

				settings.ReflectionQuality = (int)VpeReflectionQuality.High;
				settings.ScreenSpaceGlobalIllumination = false;
				HdrpGraphicsApplier.ApplyVolumeForTests(settings);
				AssertResolved(stack => {
					var ssr = stack.GetComponent<ScreenSpaceReflection>();
					var gi = stack.GetComponent<GlobalIllumination>();
					Assert.That(ssr.enabled.value, Is.True, tierName);
					Assert.That(ssr.enabledTransparent.value, Is.True, tierName);
					Assert.That(ssr.quality.value, Is.EqualTo((int)ScalableSettingLevelParameter.Level.High), tierName);
					Assert.That(ssr.minSmoothness, Is.EqualTo(0.35f).Within(0.001f), tierName);
					Assert.That(ssr.smoothnessFadeStart, Is.EqualTo(0.55f).Within(0.001f), tierName);
					AssertExpectedRaySteps(ssr, 64, tierName);
					Assert.That(gi.enable.value, Is.False, tierName);
					Assert.That(gi.fullResolutionSS.value, Is.False, tierName);
				});
			}

			// Verify shared asset on disk was never mutated by runtime cloning/overrides
			Assert.That(sharedProfile.TryGet<ScreenSpaceReflection>(out var assetSsr), Is.True);
			Assert.That(assetSsr.enabled.value, Is.True);
			Assert.That(assetSsr.enabledTransparent.value, Is.True);
			Assert.That(assetSsr.quality.value, Is.EqualTo((int)ScalableSettingLevelParameter.Level.High));
			Assert.That(sharedProfile.TryGet<GlobalIllumination>(out var assetGi), Is.True);
			Assert.That(assetGi.enable.value, Is.False);
			Assert.That(assetGi.fullResolutionSS.value, Is.False);
		}

		private void AssertResolved(System.Action<VolumeStack> assert)
		{
			if (!VolumeManager.instance.isInitialized) {
				var defaults = AssetDatabase.LoadAssetAtPath<VolumeProfile>(DefaultSettingsProfilePath);
				var pipelineProfile = (GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset)?.volumeProfile;
				VolumeManager.instance.Initialize(defaults, pipelineProfile);
				_initializedVolumeManager = true;
			}
			var stack = VolumeManager.instance.CreateStack();
			try {
				VolumeManager.instance.Update(stack, _camera.transform, _hdCamera.volumeLayerMask);
				assert(stack);
			} finally {
				VolumeManager.instance.DestroyStack(stack);
			}
		}

		private static void AssertExpectedRaySteps(ScreenSpaceReflection ssr, int expectedSteps, string tierName)
		{
			Assert.That(ssr.quality.levelAndOverride.useOverride, Is.False, tierName);
			var activeAsset = GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset;
			Assert.That(activeAsset, Is.Not.Null, tierName);
			var steps = activeAsset.currentPlatformRenderPipelineSettings.lightingQualitySettings.SSRMaxRaySteps;
			Assert.That(ssr.quality.value, Is.InRange(0, steps.Length - 1), tierName);
			Assert.That(steps[ssr.quality.value], Is.EqualTo(expectedSteps), tierName);
			if (RenderPipelineManager.currentPipeline is HDRenderPipeline && RenderPipelineManager.pipelineSwitchCompleted) {
				Assert.That(ssr.rayMaxIterations, Is.EqualTo(expectedSteps), tierName);
			}
		}

		private static VpeGraphicsSettings BaseSettings() => new() {
			AntiAliasing = (int)VpeAntiAliasing.None,
			ScreenSpaceReflections = false,
			AmbientOcclusion = false,
			ScreenSpaceGlobalIllumination = false,
			Bloom = false,
			RayTracedGlobalIllumination = false,
			RayTracedReflections = false,
			RayTracedRecursiveRendering = false,
			Upscaler = (int)VpeUpscaler.Off,
			UpscalerQuality = (int)VpeUpscalerQuality.Quality,
			BallReflections = false,
			MotionBlur = (int)VpeMotionBlur.Off,
			Shadows = (int)VpeShadows.Off,
			RayTracedShadows = false,
			ReflectionQuality = (int)VpeReflectionQuality.Low,
		};
	}
}
