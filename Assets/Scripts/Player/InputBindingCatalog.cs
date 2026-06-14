using System.Collections.Generic;
using System.Linq;
using VisualPinball.Unity.Simulation;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// The gameplay input actions the Keys screen exposes, grouped into sections, plus the translation
	/// between the saved <see cref="PlayerUserConfig"/> bindings and the native binding list the input
	/// thread consumes. Actions are <c>NativeInputApi.InputAction</c> values (the set the native polling
	/// thread actually uses in-game), shown with friendly names.
	/// </summary>
	public static class InputBindingCatalog
	{
		public readonly struct ActionInfo
		{
			public readonly NativeInputApi.InputAction Action;
			public readonly string DisplayName;
			public ActionInfo(NativeInputApi.InputAction action, string displayName)
			{
				Action = action;
				DisplayName = displayName;
			}
		}

		public readonly struct Section
		{
			public readonly string Title;
			public readonly ActionInfo[] Actions;
			public Section(string title, ActionInfo[] actions)
			{
				Title = title;
				Actions = actions;
			}
		}

		public static readonly Section[] Sections = {
			new("Flippers", new[] {
				new ActionInfo(NativeInputApi.InputAction.LeftFlipper, "Left Flipper"),
				new ActionInfo(NativeInputApi.InputAction.RightFlipper, "Right Flipper"),
				new ActionInfo(NativeInputApi.InputAction.UpperLeftFlipper, "Upper Left Flipper"),
				new ActionInfo(NativeInputApi.InputAction.UpperRightFlipper, "Upper Right Flipper"),
				new ActionInfo(NativeInputApi.InputAction.LeftStagedFlipper, "Left Staged Flipper"),
				new ActionInfo(NativeInputApi.InputAction.RightStagedFlipper, "Right Staged Flipper"),
				new ActionInfo(NativeInputApi.InputAction.LeftMagnasave, "Left Magnasave"),
				new ActionInfo(NativeInputApi.InputAction.RightMagnasave, "Right Magnasave"),
			}),
			new("Nudge & Tilt", new[] {
				new ActionInfo(NativeInputApi.InputAction.LeftNudge, "Nudge Left"),
				new ActionInfo(NativeInputApi.InputAction.RightNudge, "Nudge Right"),
				new ActionInfo(NativeInputApi.InputAction.CenterNudge, "Nudge Forward"),
				new ActionInfo(NativeInputApi.InputAction.Tilt, "Tilt"),
				new ActionInfo(NativeInputApi.InputAction.SlamTilt, "Slam Tilt"),
			}),
			new("Coins & Start", new[] {
				new ActionInfo(NativeInputApi.InputAction.Start, "Start Game"),
				new ActionInfo(NativeInputApi.InputAction.Plunge, "Plunge / Launch Ball"),
				new ActionInfo(NativeInputApi.InputAction.CoinInsert1, "Insert Coin Slot 1"),
				new ActionInfo(NativeInputApi.InputAction.CoinInsert2, "Insert Coin Slot 2"),
				new ActionInfo(NativeInputApi.InputAction.CoinInsert3, "Insert Coin Slot 3"),
				new ActionInfo(NativeInputApi.InputAction.CoinInsert4, "Insert Coin Slot 4"),
				new ActionInfo(NativeInputApi.InputAction.ExtraBall, "Extra Ball / Buy-In"),
				new ActionInfo(NativeInputApi.InputAction.Lockbar, "Lockbar Button"),
			}),
			new("Service / Coin Door", new[] {
				new ActionInfo(NativeInputApi.InputAction.CoinDoor, "Coin Door Open/Close"),
				new ActionInfo(NativeInputApi.InputAction.Service1, "Service 1 (Back/Esc)"),
				new ActionInfo(NativeInputApi.InputAction.Service2, "Service 2 (Down/-)"),
				new ActionInfo(NativeInputApi.InputAction.Service3, "Service 3 (Up/+)"),
				new ActionInfo(NativeInputApi.InputAction.Service4, "Service 4 (Enter/Select)"),
				new ActionInfo(NativeInputApi.InputAction.Service6, "Service 6"),
				new ActionInfo(NativeInputApi.InputAction.Service7, "Service 7"),
			}),
			new("System", new[] {
				new ActionInfo(NativeInputApi.InputAction.PauseGame, "Pause"),
				new ActionInfo(NativeInputApi.InputAction.Reset, "Reset"),
				new ActionInfo(NativeInputApi.InputAction.ExitGame, "Exit Table"),
			}),
		};

		/// <summary>The effective native binding list = per-action config override, else the built-in default.</summary>
		public static List<NativeInputApi.InputBinding> BuildBindingList(PlayerUserConfig config)
		{
			var defaults = DefaultVkByAction();
			var byAction = new Dictionary<int, KeyBindingEntry>();
			if (config?.keyBindings != null) {
				foreach (var e in config.keyBindings) {
					byAction[e.action] = e;
				}
			}

			var result = new List<NativeInputApi.InputBinding>();
			foreach (var section in Sections) {
				foreach (var info in section.Actions) {
					var a = (int)info.Action;
					if (byAction.TryGetValue(a, out var entry)) {
						if (entry.keyboardAssigned) {
							result.Add(Kbd(a, entry.keyboardVk));
						}
						// else: user explicitly cleared this action -> send no binding
					} else if (defaults.TryGetValue(a, out var vk)) {
						result.Add(Kbd(a, vk));
					}
				}
			}
			return result;
		}

		/// <summary>The effective keyboard VK for an action (override or default); false if cleared/unbound.</summary>
		public static bool TryEffectiveKeyboardVk(PlayerUserConfig config, NativeInputApi.InputAction action, out int vk)
		{
			var a = (int)action;
			var entry = config?.keyBindings?.FirstOrDefault(e => e.action == a);
			if (entry != null) {
				if (entry.keyboardAssigned) {
					vk = entry.keyboardVk;
					return true;
				}
				vk = 0; // explicitly cleared
				return false;
			}
			return DefaultVkByAction().TryGetValue(a, out vk);
		}

		/// <summary>Label shown for an action's keyboard binding: override label, "" if cleared, else default.</summary>
		public static string EffectiveKeyboardLabel(PlayerUserConfig config, NativeInputApi.InputAction action)
		{
			var a = (int)action;
			var entry = config?.keyBindings?.FirstOrDefault(e => e.action == a);
			if (entry != null) {
				return entry.keyboardAssigned ? KeyCodeMap.LabelForVk(entry.keyboardVk) : string.Empty;
			}
			return DefaultVkByAction().TryGetValue(a, out var vk) ? KeyCodeMap.LabelForVk(vk) : string.Empty;
		}

		private static Dictionary<int, int> DefaultVkByAction()
		{
			var map = new Dictionary<int, int>();
			foreach (var b in NativeInputManager.BuildDefaultBindings()) {
				if (b.BindingType == (int)NativeInputApi.BindingType.Keyboard && !map.ContainsKey(b.Action)) {
					map[b.Action] = b.KeyCode;
				}
			}
			return map;
		}

		private static NativeInputApi.InputBinding Kbd(int action, int vk) => new() {
			Action = action,
			BindingType = (int)NativeInputApi.BindingType.Keyboard,
			KeyCode = vk
		};
	}
}
