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
	/// Doesn't draw the scene while the menu covers the screen. Under the menu, the empty scene's sky, fog and
	/// post-processing took 3.7 ms of GPU time and 3.4 ms of the main thread's per frame at 4K on an RTX 4090, as much as
	/// a table's frame, for a picture nobody saw. The cameras pass straight through to the menu instead, and draw the
	/// scene again as soon as a table starts loading.
	/// </summary>
	internal static class HdrpMenuRendering
	{
		private static readonly List<HDAdditionalCameraData> PassedThrough = new();

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Install()
		{
			Restore();
			RenderPipelineManager.beginContextRendering -= BeforeRendering;
			RenderPipelineManager.beginContextRendering += BeforeRendering;
		}

		private static void BeforeRendering(ScriptableRenderContext context, List<Camera> cameras)
		{
			// the editor's Game view after play mode, which keeps the hook without a domain reload, and HDR output, where the
			// menu is composited onto a camera's picture: a camera passing through skips that and the screen stays black
			if (!PlayerMenu.CoversScreen || !Application.isPlaying || HdrOutput()) {
				Restore();
				return;
			}
			foreach (var camera in cameras) {
				if (!camera.TryGetComponent<HDAdditionalCameraData>(out var data)) continue;
				// only what goes to the screen: a camera rendering into a texture is drawn for something else, even the one
				// passing through for the screen otherwise
				if (camera.cameraType != CameraType.Game || camera.targetTexture != null) {
					if (PassedThrough.Remove(data)) data.fullscreenPassthrough = false;
					continue;
				}
				if (data.fullscreenPassthrough) continue;
				data.fullscreenPassthrough = true;
				PassedThrough.Add(data);
			}
		}

		private static bool HdrOutput()
		{
			try { return HDROutputSettings.displays.Length > 0 && HDROutputSettings.main.active; }
			catch { return false; }
		}

		private static void Restore()
		{
			if (PassedThrough.Count == 0) return;
			foreach (var data in PassedThrough) {
				if (data != null) data.fullscreenPassthrough = false;
			}
			PassedThrough.Clear();
		}
	}
}
