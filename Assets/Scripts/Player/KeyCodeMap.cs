using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine.InputSystem;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// Translates between Unity Input System <see cref="Key"/>s and the Windows virtual-key codes the
	/// native input thread matches against with <c>GetAsyncKeyState</c> (a <b>logical</b>, layout-dependent
	/// API), plus produces display labels.
	///
	/// <para>The subtlety: Unity's <see cref="Key"/> is a <b>physical</b> position, but the game watches
	/// <b>logical</b> VKs. For layout-stable keys (modifiers, F-keys, navigation, space/enter, digits,
	/// numpad) physical == logical, so a static map is correct. For character keys (letters and OEM
	/// punctuation) the two differ on non-US layouts — e.g. on a German QWERTZ the physical US-Y position
	/// produces 'Z' — so we resolve those through the OS (<c>VkKeyScan</c> on the produced character) to get
	/// the VK the game will actually see.</para>
	///
	/// <para>Labels: special keys get canonical English names; character keys get the OS keycap character
	/// for the active layout (so they match the user's physical keyboard).</para>
	/// </summary>
	public static class KeyCodeMap
	{
		// physical Unity Key -> US virtual-key code (correct for layout-stable keys; a fallback otherwise)
		private static readonly Dictionary<Key, int> ToVkMap = new();
		// VK -> canonical English label (used for special keys, and as the non-Windows fallback for all keys)
		private static readonly Dictionary<int, string> StaticVkLabels = new();
		// VKs whose label is a fixed English name (and whose physical->logical mapping is layout-independent)
		private static readonly HashSet<int> SpecialVks = new();
		// Unity keys that produce a character and therefore need OS layout resolution to find their logical VK
		private static readonly HashSet<Key> CharacterKeys = new();

		static KeyCodeMap()
		{
			// letters A–Z -> VK 0x41–0x5A. Character keys: logical VK resolved per-layout at capture.
			for (var i = 0; i < 26; i++) {
				var key = (Key)((int)Key.A + i);
				var vk = 0x41 + i;
				ToVkMap[key] = vk;
				StaticVkLabels[vk] = ((char)('A' + i)).ToString();
				CharacterKeys.Add(key);
			}
			// top-row digits -> 0x30–0x39 (layout-stable position: treated as special)
			AddSpecial(Key.Digit0, 0x30, "0");
			AddSpecial(Key.Digit1, 0x31, "1");
			AddSpecial(Key.Digit2, 0x32, "2");
			AddSpecial(Key.Digit3, 0x33, "3");
			AddSpecial(Key.Digit4, 0x34, "4");
			AddSpecial(Key.Digit5, 0x35, "5");
			AddSpecial(Key.Digit6, 0x36, "6");
			AddSpecial(Key.Digit7, 0x37, "7");
			AddSpecial(Key.Digit8, 0x38, "8");
			AddSpecial(Key.Digit9, 0x39, "9");
			// function keys F1–F12 -> 0x70–0x7B
			for (var i = 0; i < 12; i++) {
				AddSpecial((Key)((int)Key.F1 + i), 0x70 + i, "F" + (i + 1));
			}
			// numpad 0–9 -> 0x60–0x69
			for (var i = 0; i < 10; i++) {
				AddSpecial((Key)((int)Key.Numpad0 + i), 0x60 + i, "Num " + i);
			}

			AddSpecial(Key.LeftShift, 0xA0, "Left Shift");
			AddSpecial(Key.RightShift, 0xA1, "Right Shift");
			AddSpecial(Key.LeftCtrl, 0xA2, "Left Ctrl");
			AddSpecial(Key.RightCtrl, 0xA3, "Right Ctrl");
			AddSpecial(Key.LeftAlt, 0xA4, "Left Alt");
			AddSpecial(Key.RightAlt, 0xA5, "Right Alt");
			AddSpecial(Key.LeftMeta, 0x5B, "Left Win");
			AddSpecial(Key.RightMeta, 0x5C, "Right Win");

			AddSpecial(Key.Escape, 0x1B, "Esc");
			AddSpecial(Key.Space, 0x20, "Space");
			AddSpecial(Key.Enter, 0x0D, "Enter");
			AddSpecial(Key.Tab, 0x09, "Tab");
			AddSpecial(Key.Backspace, 0x08, "Backspace");
			AddSpecial(Key.PageUp, 0x21, "Page Up");
			AddSpecial(Key.PageDown, 0x22, "Page Down");
			AddSpecial(Key.End, 0x23, "End");
			AddSpecial(Key.Home, 0x24, "Home");
			AddSpecial(Key.Insert, 0x2D, "Insert");
			AddSpecial(Key.Delete, 0x2E, "Delete");
			AddSpecial(Key.LeftArrow, 0x25, "Left");
			AddSpecial(Key.UpArrow, 0x26, "Up");
			AddSpecial(Key.RightArrow, 0x27, "Right");
			AddSpecial(Key.DownArrow, 0x28, "Down");
			AddSpecial(Key.CapsLock, 0x14, "Caps Lock");
			AddSpecial(Key.NumLock, 0x90, "Num Lock");
			AddSpecial(Key.ScrollLock, 0x91, "Scroll Lock");
			AddSpecial(Key.PrintScreen, 0x2C, "Print Screen");
			AddSpecial(Key.Pause, 0x13, "Pause");
			AddSpecial(Key.ContextMenu, 0x5D, "Menu");

			AddSpecial(Key.NumpadDivide, 0x6F, "Num /");
			AddSpecial(Key.NumpadMultiply, 0x6A, "Num *");
			AddSpecial(Key.NumpadMinus, 0x6D, "Num -");
			AddSpecial(Key.NumpadPlus, 0x6B, "Num +");
			AddSpecial(Key.NumpadPeriod, 0x6E, "Num .");
			ToVkMap[Key.NumpadEnter] = 0x0D; // shares VK_RETURN

			// OEM punctuation: layout-dependent characters -> resolved per-layout. US-nominal VKs as fallback.
			AddPunctuation(Key.Backquote, 0xC0, "`");
			AddPunctuation(Key.Minus, 0xBD, "-");
			AddPunctuation(Key.Equals, 0xBB, "=");
			AddPunctuation(Key.LeftBracket, 0xDB, "[");
			AddPunctuation(Key.RightBracket, 0xDD, "]");
			AddPunctuation(Key.Backslash, 0xDC, "\\");
			AddPunctuation(Key.Semicolon, 0xBA, ";");
			AddPunctuation(Key.Quote, 0xDE, "'");
			AddPunctuation(Key.Comma, 0xBC, ",");
			AddPunctuation(Key.Period, 0xBE, ".");
			AddPunctuation(Key.Slash, 0xBF, "/");
		}

		private static void AddSpecial(Key key, int vk, string label)
		{
			ToVkMap[key] = vk;
			StaticVkLabels[vk] = label;
			SpecialVks.Add(vk);
		}

		private static void AddPunctuation(Key key, int vk, string label)
		{
			ToVkMap[key] = vk;
			StaticVkLabels[vk] = label;
			CharacterKeys.Add(key);
		}

		/// <summary>Maps a physical Unity key to its US virtual-key code (layout-stable keys only).</summary>
		public static bool TryToVk(Key key, out int vk) => ToVkMap.TryGetValue(key, out vk);

		/// <summary>
		/// Resolves the captured key to the <b>logical</b> Windows VK the game will match against. Character
		/// keys go through the OS layout (so e.g. the German 'Z' keycap yields VK_Z, not VK_Y); everything
		/// else uses the layout-stable static map. <paramref name="displayName"/> is the control's produced
		/// character (layout-aware).
		/// </summary>
		public static bool TryResolveCapturedVk(Key key, string displayName, out int vk)
		{
			if (CharacterKeys.Contains(key)) {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
				if (!string.IsNullOrEmpty(displayName)) {
					var scan = VkKeyScanW(displayName[0]);
					if (scan != -1) {
						var resolved = scan & 0xFF;
						if (resolved != 0) {
							vk = resolved;
							return true;
						}
					}
				}
#endif
				// non-Windows, or the character didn't resolve: fall back to the US-nominal physical map
				return ToVkMap.TryGetValue(key, out vk);
			}
			return ToVkMap.TryGetValue(key, out vk);
		}

		/// <summary>
		/// Label for a Windows VK: a canonical English name for special keys, otherwise the keycap character
		/// for the active OS layout (so letters/punctuation match the user's physical keyboard).
		/// </summary>
		public static string LabelForVk(int vk)
		{
			if (SpecialVks.Contains(vk) && StaticVkLabels.TryGetValue(vk, out var special)) {
				return special;
			}
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
			var ch = MapVirtualKeyW((uint)vk, MapVkToChar) & 0x7FFF;
			if (ch != 0) {
				return ((char)ch).ToString();
			}
#endif
			return StaticVkLabels.TryGetValue(vk, out var s) ? s : $"0x{vk:X2}";
		}

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
		private const uint MapVkToChar = 2; // MAPVK_VK_TO_CHAR

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		private static extern short VkKeyScanW(char ch);

		[DllImport("user32.dll")]
		private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);
#endif
	}
}
