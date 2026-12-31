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
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using VisualPinball.Engine.Player;

namespace VisualPinball.Unity
{
	/// <summary>
	/// Lets you A/B test HDRIs at runtime, like the Lite player's <c>UrpEnvironmentSetup</c>: the player's
	/// Next Environment Map key (<see cref="InputBindingCatalog.CycleEnvironmentMap"/>) switches the sky to
	/// the next cubemap of the list.
	/// </summary>
	///
	/// <remarks>
	/// The sky is left as the scene's and the table's volumes set it until the key is pressed. From then on a
	/// volume of its own overrides the HDRI sky's cubemap, and nothing else, so its rotation and intensity
	/// still come from the scene, and the player's sky intensity (<c>HdrpEnvironmentApplier</c>, a volume
	/// above this one) still applies.
	///
	/// The maps are VR's environment rooms too (<see cref="EnvironmentMaps.RegisterMaps"/>), with the exposure and the
	/// rotation the scene's and the table's volumes give the sky.
	/// </remarks>
	[DisallowMultipleComponent]
	public sealed class HdrpEnvironmentSetup : MonoBehaviour
	{
		// above the scene's and a table's own volumes, below the player's sky intensity, which reads the sky set here
		private const float VolumePriority = 900f;

		[Tooltip("HDRI cubemaps to A/B test (must be imported with Texture Shape = Cube).")]
		[SerializeField] private Cubemap[] hdris;

		[Tooltip("Active HDRI: index into the Hdris list above. Set it to the one the scene's sky starts with; the sky isn't touched until it changes.")]
		[SerializeField] private int index;

		// the desktop's sky when it can't be read from the volumes: the scene's (VPESky), as its HDRI sky has it
		private const float FallbackExposureEv = 6.04f;
		private const float FallbackHdriRotation = 92f;

		private int _lastApplied;
		// the index of the one last shown: an empty slot leaves it
		private int _shown;
		private Volume _volume;
		private VolumeProfile _profile;
		private HDRISky _sky;
		private VolumeStack _stack; // to read the sky as the scene and the table set it

		private void Awake() => _lastApplied = _shown = index;

		private void OnEnable()
		{
			if (hdris != null && hdris.Length > 1) {
				EnvironmentMaps.Register(Next);
			}
			if (hdris != null && hdris.Length > 0) {
				EnvironmentMaps.RegisterMaps(Maps, CurrentMap);
			}
		}

		private void OnDisable()
		{
			EnvironmentMaps.Unregister(Next);
			EnvironmentMaps.UnregisterMaps(Maps);
		}

		// the maps as the desktop's sky shows them: they all share the scene's exposure and rotation
		private IReadOnlyList<EnvironmentMap> Maps()
		{
			var (exposureEv, rotation) = SceneSky();
			var maps = new List<EnvironmentMap>(hdris.Length);
			foreach (var hdri in hdris) {
				if (hdri != null) {
					maps.Add(new EnvironmentMap(hdri.name, hdri, exposureEv, rotation));
				}
			}
			return maps;
		}

		// where the shown map is among those Maps lists, -1 when it's none
		private int CurrentMap()
		{
			if (hdris == null || _shown < 0 || _shown >= hdris.Length || hdris[_shown] == null) {
				return -1;
			}
			var position = 0;
			for (var i = 0; i < _shown; i++) {
				if (hdris[i] != null) {
					position++;
				}
			}
			return position;
		}

		// The sky's exposure (stops, as a room's sky takes it) and rotation (a room's turns the other way round), as
		// the scene's and a table's volumes blend them for the game camera. The player's own volumes (this one's, the
		// sky intensity's and a room's, all at or above VolumePriority) are left out, so neither a room nor the
		// desktop's environment intensity is read back.
		private (float ExposureEv, float Rotation) SceneSky()
		{
			var manager = VolumeManager.instance;
			if (manager == null || !manager.isInitialized) {
				return (FallbackExposureEv, RoomRotation(FallbackHdriRotation));
			}
			// a change of the quality level replaces the pipeline, which disposes the stacks made before
			if (_stack == null || !_stack.isValid) {
				_stack = manager.CreateStack();
			}
			var camera = VpeGraphics.TargetCamera;
			var data = camera != null ? camera.GetComponent<HDAdditionalCameraData>() : null;
			var anchor = data != null && data.volumeAnchorOverride != null ? data.volumeAnchorOverride : camera != null ? camera.transform : null;
			var mask = data != null ? (int)data.volumeLayerMask : ~0;
			var ours = new List<Volume>();
			foreach (var volume in FindObjectsByType<Volume>(FindObjectsInactive.Exclude)) {
				if (volume.enabled && volume.priority >= VolumePriority) {
					ours.Add(volume);
				}
			}
			try {
				foreach (var volume in ours) {
					volume.enabled = false;
				}
				manager.Update(_stack, anchor, (LayerMask)mask);
			} finally {
				foreach (var volume in ours) {
					if (volume != null) {
						volume.enabled = true;
					}
				}
			}
			var environment = _stack.GetComponent<VisualEnvironment>();
			var sky = environment != null && (SkyType)environment.skyType.value == SkyType.HDRI ? _stack.GetComponent<HDRISky>() : null;
			if (sky == null) {
				return (FallbackExposureEv, RoomRotation(FallbackHdriRotation));
			}
			var exposureEv = sky.skyIntensityMode.value switch {
				SkyIntensityMode.Multiplier => Mathf.Log(Mathf.Max(sky.multiplier.value, 1e-6f), 2f),
				SkyIntensityMode.Lux => Mathf.Log(Mathf.Max(sky.desiredLuxValue.value / Mathf.Max(sky.upperHemisphereLuxValue.value, 1e-6f), 1e-6f), 2f),
				_ => sky.exposure.value,
			};
			return (exposureEv, RoomRotation(sky.rotation.value));
		}

		// HDRP turns its sky the other way round than a room's sky turns
		private static float RoomRotation(float hdriRotation) => Mathf.Repeat(-hdriRotation, 360f);

		private void Update()
		{
			// index changed from the Inspector during play
			if (hdris != null && hdris.Length > 0 && index != _lastApplied) {
				Apply();
			}
		}

		private string Next()
		{
			index = (index + 1) % hdris.Length;
			Apply();
			return hdris[index] != null ? hdris[index].name : null;
		}

		private void Apply()
		{
			index = Mathf.Clamp(index, 0, hdris.Length - 1);
			_lastApplied = index;
			var chosen = hdris[index];
			if (chosen == null) {
				return;
			}
			EnsureVolume();
			_sky.hdriSky.Override(chosen);
			_shown = index;
			Debug.Log($"HdrpEnvironmentSetup: HDRI [{index}] = {chosen.name}");
		}

		private void EnsureVolume()
		{
			if (_volume == null) {
				var go = new GameObject("HDRI Override");
				go.transform.SetParent(transform, false);
				_volume = go.AddComponent<Volume>();
				_volume.isGlobal = true;
				_volume.priority = VolumePriority;
				_profile = ScriptableObject.CreateInstance<VolumeProfile>();
				// as the volume's own profile, so that reading Volume.profile never clones it
				_volume.profile = _profile;
				_sky = _profile.Add<HDRISky>();
			}
			// where the game camera looks for volumes: the lowest of its layers
			var camera = Camera.main;
			var data = camera != null ? camera.GetComponent<HDAdditionalCameraData>() : null;
			var mask = data != null ? (int)data.volumeLayerMask : ~0;
			var layer = 0;
			while (layer < 31 && (mask & (1 << layer)) == 0) {
				layer++;
			}
			_volume.gameObject.layer = layer;
		}

		private void OnDestroy()
		{
			if (_stack != null && _stack.isValid && VolumeManager.instance != null && VolumeManager.instance.isInitialized) {
				VolumeManager.instance.DestroyStack(_stack);
			}
			_stack = null;
			if (_sky != null) {
				Destroy(_sky);
			}
			if (_profile != null) {
				Destroy(_profile);
			}
		}
	}
}
