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

namespace VisualPinball.Engine.Player
{
	// Temporary diagnostic: the VPE EditorLighting prefab ships with its Directional Light disabled.
	// T2's authored scene doesn't use that prefab — it has its own Tripod Work Light — which is why
	// the T2 editor view looks correctly lit and the Player's runtime scene does not. This helper
	// walks the scene at Start and activates every named "Directional Light" GameObject it finds,
	// plus optionally enables the first disabled "Directional Light" component it can reach. Drop
	// it on the EditorScene root (or any GameObject that lives before the table imports).
	//
	// Proper fix is one of: (a) enable Directional Light in EditorLighting.prefab, (b) override it
	// active in PlayerScene.unity, or (c) replace the whole lighting rig with something like T2's
	// Tripod Work Light. Remove this script once one of those is in place.
	public sealed class DebugEnableDirectionalLight : MonoBehaviour
	{
		[Tooltip("Activate GameObjects named exactly \"Directional Light\" even if they're inactive.")]
		public bool activateByName = true;

		[Tooltip("Enable any Light component with LightType.Directional even if its GameObject is active but the Light component itself is disabled.")]
		public bool enableDirectionalComponents = true;

		[Tooltip("If >0, multiplies directional-light intensity at start. Useful if the ambient level comes up too low for HDRP exposure.")]
		public float intensityScale = 1f;

		private void Start()
		{
			var activated = 0;
			var enabled = 0;

			if (activateByName) {
				foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
					if (!string.Equals(t.gameObject.name, "Directional Light", System.StringComparison.Ordinal)) {
						continue;
					}
					if (!t.gameObject.activeSelf) {
						t.gameObject.SetActive(true);
						activated++;
					}
				}
			}

			if (enableDirectionalComponents) {
				var lights = FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
				foreach (var light in lights) {
					if (light.type != LightType.Directional) {
						continue;
					}
					if (!light.enabled) {
						light.enabled = true;
						enabled++;
					}
					if (intensityScale > 0f && !Mathf.Approximately(intensityScale, 1f)) {
						light.intensity *= intensityScale;
					}
				}
			}

			Debug.Log($"DebugEnableDirectionalLight: activated {activated} GameObject(s) named 'Directional Light', enabled {enabled} Light component(s).");
		}
	}
}
