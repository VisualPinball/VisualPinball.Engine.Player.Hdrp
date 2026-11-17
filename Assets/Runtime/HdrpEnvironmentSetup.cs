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

		private int _lastApplied;
		private Volume _volume;
		private VolumeProfile _profile;
		private HDRISky _sky;

		private void Awake() => _lastApplied = index;

		private void OnEnable()
		{
			if (hdris != null && hdris.Length > 1) {
				EnvironmentMaps.Register(Next);
			}
		}

		private void OnDisable() => EnvironmentMaps.Unregister(Next);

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
			if (_sky != null) {
				Destroy(_sky);
			}
			if (_profile != null) {
				Destroy(_profile);
			}
		}
	}
}
