using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// Maps Unity Input System <see cref="Key"/>s to Windows virtual-key codes (the integer the native
	/// input thread expects in <c>NativeInputApi.InputBinding.KeyCode</c>), plus human-readable labels.
	/// OEM/punctuation VKs are US-layout nominal — consistent with the engine's built-in defaults, and
	/// the native side keys off the VK regardless of layout.
	/// </summary>
	public static class KeyCodeMap
	{
		private static readonly Dictionary<Key, int> ToVkMap = new();
		private static readonly Dictionary<int, string> VkLabels = new();

		static KeyCodeMap()
		{
			// letters A–Z -> VK 0x41–0x5A (contiguous in both enums)
			for (var i = 0; i < 26; i++) {
				var key = (Key)((int)Key.A + i);
				var vk = 0x41 + i;
				ToVkMap[key] = vk;
				VkLabels[vk] = ((char)('A' + i)).ToString();
			}
			// top-row digits
			AddDigit(Key.Digit0, 0x30, "0");
			AddDigit(Key.Digit1, 0x31, "1");
			AddDigit(Key.Digit2, 0x32, "2");
			AddDigit(Key.Digit3, 0x33, "3");
			AddDigit(Key.Digit4, 0x34, "4");
			AddDigit(Key.Digit5, 0x35, "5");
			AddDigit(Key.Digit6, 0x36, "6");
			AddDigit(Key.Digit7, 0x37, "7");
			AddDigit(Key.Digit8, 0x38, "8");
			AddDigit(Key.Digit9, 0x39, "9");
			// function keys F1–F12 -> 0x70–0x7B
			for (var i = 0; i < 12; i++) {
				var key = (Key)((int)Key.F1 + i);
				var vk = 0x70 + i;
				ToVkMap[key] = vk;
				VkLabels[vk] = "F" + (i + 1);
			}
			// numpad 0–9 -> 0x60–0x69
			for (var i = 0; i < 10; i++) {
				var key = (Key)((int)Key.Numpad0 + i);
				var vk = 0x60 + i;
				ToVkMap[key] = vk;
				VkLabels[vk] = "Num " + i;
			}

			Add(Key.LeftShift, 0xA0, "Left Shift");
			Add(Key.RightShift, 0xA1, "Right Shift");
			Add(Key.LeftCtrl, 0xA2, "Left Ctrl");
			Add(Key.RightCtrl, 0xA3, "Right Ctrl");
			Add(Key.LeftAlt, 0xA4, "Left Alt");
			Add(Key.RightAlt, 0xA5, "Right Alt");
			Add(Key.LeftMeta, 0x5B, "Left Win");
			Add(Key.RightMeta, 0x5C, "Right Win");

			Add(Key.Escape, 0x1B, "Esc");
			Add(Key.Space, 0x20, "Space");
			Add(Key.Enter, 0x0D, "Enter");
			Add(Key.Tab, 0x09, "Tab");
			Add(Key.Backspace, 0x08, "Backspace");
			Add(Key.PageUp, 0x21, "Page Up");
			Add(Key.PageDown, 0x22, "Page Down");
			Add(Key.End, 0x23, "End");
			Add(Key.Home, 0x24, "Home");
			Add(Key.Insert, 0x2D, "Insert");
			Add(Key.Delete, 0x2E, "Delete");
			Add(Key.LeftArrow, 0x25, "Left");
			Add(Key.UpArrow, 0x26, "Up");
			Add(Key.RightArrow, 0x27, "Right");
			Add(Key.DownArrow, 0x28, "Down");
			Add(Key.CapsLock, 0x14, "Caps Lock");
			Add(Key.NumLock, 0x90, "Num Lock");
			Add(Key.ScrollLock, 0x91, "Scroll Lock");
			Add(Key.PrintScreen, 0x2C, "Print Screen");
			Add(Key.Pause, 0x13, "Pause");
			Add(Key.ContextMenu, 0x5D, "Menu");

			Add(Key.Backquote, 0xC0, "`");
			Add(Key.Minus, 0xBD, "-");
			Add(Key.Equals, 0xBB, "=");
			Add(Key.LeftBracket, 0xDB, "[");
			Add(Key.RightBracket, 0xDD, "]");
			Add(Key.Backslash, 0xDC, "\\");
			Add(Key.Semicolon, 0xBA, ";");
			Add(Key.Quote, 0xDE, "'");
			Add(Key.Comma, 0xBC, ",");
			Add(Key.Period, 0xBE, ".");
			Add(Key.Slash, 0xBF, "/");

			Add(Key.NumpadDivide, 0x6F, "Num /");
			Add(Key.NumpadMultiply, 0x6A, "Num *");
			Add(Key.NumpadMinus, 0x6D, "Num -");
			Add(Key.NumpadPlus, 0x6B, "Num +");
			Add(Key.NumpadPeriod, 0x6E, "Num .");
			ToVkMap[Key.NumpadEnter] = 0x0D; // shares VK_RETURN
		}

		private static void Add(Key key, int vk, string label)
		{
			ToVkMap[key] = vk;
			VkLabels[vk] = label;
		}

		private static void AddDigit(Key key, int vk, string label) => Add(key, vk, label);

		/// <summary>True if the key maps to a Windows VK code.</summary>
		public static bool TryToVk(Key key, out int vk) => ToVkMap.TryGetValue(key, out vk);

		/// <summary>Friendly label for a Unity key (fallback when the control's displayName is empty).</summary>
		public static string Label(Key key) =>
			ToVkMap.TryGetValue(key, out var vk) && VkLabels.TryGetValue(vk, out var s) ? s : key.ToString();

		/// <summary>Friendly label for a Windows VK code (used to show the built-in default bindings).</summary>
		public static string LabelForVk(int vk) => VkLabels.TryGetValue(vk, out var s) ? s : $"0x{vk:X2}";
	}
}
