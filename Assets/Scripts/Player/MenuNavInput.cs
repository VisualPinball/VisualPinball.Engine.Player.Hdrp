using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using VisualPinball.Unity.Simulation;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// Polls the player's bound navigation keys on the main thread and reports per-frame rising edges, so
	/// the menu is driven by the same key bindings the game uses. Uses Win32 <c>GetAsyncKeyState</c> — the
	/// same logical-VK API the native input layer matches against — so menu navigation honours custom
	/// bindings and is keyboard-layout correct. Windows only; elsewhere it reports nothing (mouse still works).
	/// </summary>
	public sealed class MenuNavInput
	{
		public enum Nav { Left, Right, UpperLeft, UpperRight, Select, Back }

		// one or more VKs per nav action (Select = Start or Plunge)
		private readonly Dictionary<Nav, List<int>> _vks = new();
		private readonly Dictionary<Nav, bool> _wasDown = new();     // physical down last frame (for edge detection)
		private readonly Dictionary<Nav, float> _nextRepeat = new(); // unscaled time of the next auto-repeat while held

		private const float RepeatInitialDelay = 0.4f; // hold this long before auto-repeat starts
		private const float RepeatInterval = 0.1f;      // then repeat at this cadence

		public void Configure(PlayerUserConfig config)
		{
			_vks.Clear();
			Map(config, Nav.Left, NativeInputApi.InputAction.LeftFlipper);
			Map(config, Nav.Right, NativeInputApi.InputAction.RightFlipper);
			Map(config, Nav.UpperLeft, NativeInputApi.InputAction.UpperLeftFlipper);
			Map(config, Nav.UpperRight, NativeInputApi.InputAction.UpperRightFlipper);
			Map(config, Nav.Select, NativeInputApi.InputAction.Start, NativeInputApi.InputAction.Plunge);
			Map(config, Nav.Back, NativeInputApi.InputAction.ExitGame);
			_wasDown.Clear();
			_nextRepeat.Clear();
		}

		// Directional nav auto-repeats while held; Select/Back are one-shot (holding Start/Exit must not repeat).
		private static bool IsRepeatable(Nav nav) =>
			nav is Nav.Left or Nav.Right or Nav.UpperLeft or Nav.UpperRight;

		private void Map(PlayerUserConfig config, Nav nav, params NativeInputApi.InputAction[] actions)
		{
			var list = new List<int>();
			foreach (var a in actions) {
				if (InputBindingCatalog.TryEffectiveKeyboardVk(config, a, out var vk) && vk != 0 && !list.Contains(vk)) {
					list.Add(vk);
				}
			}
			_vks[nav] = list;
		}

		/// <summary>Fills <paramref name="pressed"/> with the nav actions whose key went down since the last poll.</summary>
		public void Poll(HashSet<Nav> pressed)
		{
			pressed.Clear();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
			var now = Time.unscaledTime;
			var focused = Application.isFocused;
			foreach (var kv in _vks) {
				var nav = kv.Key;
				var down = false;
				foreach (var vk in kv.Value) {
					if ((GetAsyncKeyState(vk) & 0x8000) != 0) {
						down = true;
						break;
					}
				}
				var wasDown = _wasDown.TryGetValue(nav, out var w) && w;

				if (down && focused) {
					if (!wasDown) {
						pressed.Add(nav); // initial press
						_nextRepeat[nav] = now + RepeatInitialDelay;
					} else if (IsRepeatable(nav) && (!_nextRepeat.TryGetValue(nav, out var nr) || now >= nr)) {
						pressed.Add(nav); // auto-repeat while held
						_nextRepeat[nav] = now + RepeatInterval;
					}
				} else {
					// up or unfocused: keep the timer fresh so a key held across an unfocus doesn't immediately
					// repeat on re-focus. We still track physical state (below) so no stale edge fires either.
					_nextRepeat[nav] = now + RepeatInitialDelay;
				}
				_wasDown[nav] = down;
			}
#endif
		}

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
		[DllImport("user32.dll")]
		private static extern short GetAsyncKeyState(int vKey);
#endif
	}
}
