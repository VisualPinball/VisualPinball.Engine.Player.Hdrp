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

using System.Linq;
using UnityEngine;
using VisualPinball.Unity;

namespace VisualPinball.Engine.Player
{
	// Debug-only. Finds every LightComponent in the scene and asks it to go to max brightness.
	// Press a key at runtime to toggle, or rely on the polling interval to keep retrying while a
	// table is still loading. Useful to verify the insert/bulb rendering pipeline independently of
	// whether PinMAME is actually firing the lamps.
	public sealed class DebugForceLampsOn : MonoBehaviour
	{
		[Tooltip("Key to toggle force-on. Hold if Persistent=false.")]
		public KeyCode toggleKey = KeyCode.L;

		[Tooltip("When true, a single press keeps lamps on. When false, only while the key is held.")]
		public bool persistent = true;

		[Tooltip("Target intensity 0..1. Most lamps treat >= 1 as fully on.")]
		[Range(0f, 2f)]
		public float intensity = 1f;

		[Tooltip("How often to re-apply while active, to catch lamps that load in late.")]
		public float repeatInterval = 0.5f;

		private bool _on;
		private float _nextApplyTime;

		private void Update()
		{
			if (persistent) {
				if (Input.GetKeyDown(toggleKey)) {
					_on = !_on;
					Apply(_on ? intensity : 0f);
					Debug.Log($"DebugForceLampsOn: toggled {(_on ? "ON" : "OFF")}");
				} else if (_on && Time.time >= _nextApplyTime) {
					_nextApplyTime = Time.time + repeatInterval;
					Apply(intensity);
				}
			} else {
				var held = Input.GetKey(toggleKey);
				if (held && Time.time >= _nextApplyTime) {
					_nextApplyTime = Time.time + repeatInterval;
					Apply(intensity);
				} else if (Input.GetKeyUp(toggleKey)) {
					Apply(0f);
				}
			}
		}

		private static void Apply(float value)
		{
			var lamps = FindObjectsByType<LightComponent>(FindObjectsInactive.Include, FindObjectsSortMode.None);
			var applied = 0;
			foreach (var lamp in lamps) {
				try {
					lamp.FadeTo(value);
					applied++;
				} catch {
					// ignore failures, other lamps still work
				}
			}
			Debug.Log($"DebugForceLampsOn: FadeTo({value}) on {applied}/{lamps.Length} LightComponents.");
		}
	}
}
