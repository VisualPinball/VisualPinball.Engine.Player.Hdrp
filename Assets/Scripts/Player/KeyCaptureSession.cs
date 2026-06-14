using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// Listens (via the Unity Input System) for the next keyboard key press and reports its Windows VK
	/// code + display label, so the player can rebind it. One listen at a time; Escape or an
	/// unmapped/non-keyboard press cancels (reported as a null result).
	/// </summary>
	public sealed class KeyCaptureSession
	{
		public readonly struct Result
		{
			public readonly int Vk;
			public readonly string Label;
			public Result(int vk, string label) { Vk = vk; Label = label; }
		}

		private IDisposable _subscription;

		public bool IsListening => _subscription != null;

		/// <summary>Begin listening. <paramref name="onResult"/> gets the captured key, or null if cancelled.</summary>
		public void BeginKeyboard(Action<Result?> onResult)
		{
			Cancel();
			_subscription = InputSystem.onAnyButtonPress.CallOnce(ctrl => {
				_subscription = null;
				if (ctrl is not KeyControl key || key.device is not Keyboard) {
					onResult(null); // ignore mouse/gamepad while binding a keyboard key
					return;
				}
				var code = key.keyCode;
				if (code == Key.Escape) {
					onResult(null); // cancel
					return;
				}
				// Resolve to the logical VK the game matches against (layout-aware for character keys).
				if (!KeyCodeMap.TryResolveCapturedVk(code, ctrl.displayName, out var vk)) {
					Debug.LogWarning($"[Keys] Unmapped key, ignored: {code}");
					onResult(null);
					return;
				}
				onResult(new Result(vk, KeyCodeMap.LabelForVk(vk)));
			});
		}

		public void Cancel()
		{
			_subscription?.Dispose();
			_subscription = null;
		}
	}
}
