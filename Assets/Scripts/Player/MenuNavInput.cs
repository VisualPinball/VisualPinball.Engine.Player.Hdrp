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
		private readonly HashSet<int> _downLast = new();
		private readonly HashSet<int> _nowDown = new();

		public void Configure(PlayerUserConfig config)
		{
			_vks.Clear();
			Map(config, Nav.Left, NativeInputApi.InputAction.LeftFlipper);
			Map(config, Nav.Right, NativeInputApi.InputAction.RightFlipper);
			Map(config, Nav.UpperLeft, NativeInputApi.InputAction.UpperLeftFlipper);
			Map(config, Nav.UpperRight, NativeInputApi.InputAction.UpperRightFlipper);
			Map(config, Nav.Select, NativeInputApi.InputAction.Start, NativeInputApi.InputAction.Plunge);
			Map(config, Nav.Back, NativeInputApi.InputAction.ExitGame);
			_downLast.Clear();
		}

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
			_nowDown.Clear();
			foreach (var kv in _vks) {
				foreach (var vk in kv.Value) {
					if ((GetAsyncKeyState(vk) & 0x8000) != 0) {
						_nowDown.Add(vk);
					}
				}
			}
			// Only report presses while the window is focused; still track key state below so a press made
			// while unfocused doesn't fire a stale edge the moment focus returns.
			var focused = Application.isFocused;
			foreach (var kv in _vks) {
				foreach (var vk in kv.Value) {
					if (_nowDown.Contains(vk) && !_downLast.Contains(vk)) {
						if (focused) {
							pressed.Add(kv.Key);
						}
						break; // one edge per nav action per frame
					}
				}
			}
			_downLast.Clear();
			_downLast.UnionWith(_nowDown);
#endif
		}

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
		[DllImport("user32.dll")]
		private static extern short GetAsyncKeyState(int vKey);
#endif
	}
}
