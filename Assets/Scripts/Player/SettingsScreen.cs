using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VisualPinball.Unity.Simulation;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// The settings section of the main menu: a hand-drawn paper card on the halftone backdrop, with a
	/// left rail of section tabs ("Folders" / "Performance") and the active tab's content on the right.
	/// Every ink shape — the card, the buttons, the separators — is drawn with <see cref="InkPainter"/>
	/// straight into each element's <c>generateVisualContent</c> (GPU vector, crisp at any DPI, no
	/// baked textures). Settings persist into the player config and apply on the next table load.
	/// </summary>
	public sealed class SettingsScreen
	{
		private readonly VisualElement _root;
		private readonly PlayerUserConfig _config;
		private readonly MenuInkStyle _style;
		private readonly Color _fg;
		private readonly Action _onTableFolderChanged;
		private readonly Action _onBindingsChanged;
		private readonly KeyCaptureSession _capture = new();
		private readonly List<ChoiceRow> _graphicsRows = new();
		private ScrollView _graphicsScroll;
		private List<Vector2Int> _resolutions;
		private Label _applyButton;
		private bool _graphicsPending; // unapplied graphics edits (Apply commits, leaving Settings discards)
		private readonly List<(Label Tab, VisualElement Content)> _tabs = new();
		private readonly Dictionary<VisualElement, bool> _selected = new();
		private readonly List<VisualElement> _inkElements = new();
		private int _activeTab = -1;
		private TextField _folderField;
		private Button _browseButton;
		private Label _listeningButton;
		private NativeInputApi.InputAction _listeningAction;

		// --- directional navigation (driven from MainMenuScreen via the bound flipper/start/exit keys) ---
		private enum NavZone { Tabs, Options }
		private readonly List<List<NavOption>> _tabOptions = new();
		private readonly List<(NativeInputApi.InputAction Action, Label Button)> _keyBindButtons = new();
		private ScrollView _keysScroll;
		private bool _navActive;
		private NavZone _navZone = NavZone.Tabs;
		private int _navOption;

		// One focusable option within a tab: the element to ring, the action to run on Select, and the
		// ScrollView to scroll it into view (for the long Keys list).
		private readonly struct NavOption
		{
			public readonly VisualElement Focus;
			public readonly Action Activate;
			public readonly ScrollView Scroll;
			public NavOption(VisualElement focus, Action activate, ScrollView scroll = null)
			{
				Focus = focus;
				Activate = activate;
				Scroll = scroll;
			}
		}

		// One segmented choice row on the Graphics tab: its option buttons, a getter for the selected index
		// (for the accent), and a setter run when an option is clicked or cycled.
		private sealed class ChoiceRow
		{
			public readonly VisualElement Host;
			public readonly List<Label> Buttons;
			public readonly Func<int> Current;
			public readonly Action<int> Select;
			public readonly int Count;                       // number of options to cycle through
			public readonly Func<int, string> StepperLabel;  // non-null = single-button stepper (updates its text)
			public ChoiceRow(VisualElement host, List<Label> buttons, Func<int> current, Action<int> select, int count, Func<int, string> stepperLabel = null)
			{
				Host = host;
				Buttons = buttons;
				Current = current;
				Select = select;
				Count = count;
				StepperLabel = stepperLabel;
			}
		}

		public SettingsScreen(VisualElement root, PlayerUserConfig config, MenuInkStyle style,
			Action onTableFolderChanged = null, Action onBindingsChanged = null)
		{
			_root = root;
			_config = config;
			_style = style;
			_onTableFolderChanged = onTableFolderChanged;
			_onBindingsChanged = onBindingsChanged;
			// text contrasts against the light paper card: dark ink on paper
			var lum = 0.2126f * _style.Paper.r + 0.7152f * _style.Paper.g + 0.0722f * _style.Paper.b;
			_fg = lum > 0.5f ? _style.Ink : Color.white;

			if (_root == null) {
				return;
			}

			StylePanel();
			BuildTabs();
			BuildTableFolder();
			BuildGraphics();
			BuildKeys();
			BuildSeparators();
			RefreshGraphics();
			BuildNavOptions();
		}

		public void Show()
		{
			if (_root != null) {
				_root.style.display = DisplayStyle.Flex;
			}
		}

		public void Hide()
		{
			StopListening();
			RevertPendingGraphics();
			if (_root != null) {
				_root.style.display = DisplayStyle.None;
			}
		}

		/// Re-draws every ink shape — called when the style changes in the Inspector (live tweaking).
		public void Repaint()
		{
			foreach (var el in _inkElements) {
				el.MarkDirtyRepaint();
			}
		}

		// ---------- panel + text ----------

		private void StylePanel()
		{
			var panel = _root.Q<VisualElement>("settings-panel");
			if (panel != null) {
				panel.style.backgroundColor = Color.clear;
				RegisterInk(panel, mgc => {
					var r = LocalRect(panel);
					if (r.width < 8f || r.height < 8f) {
						return;
					}
					InkPainter.Panel(mgc, r, _style.Paper, _style.Ink, _style.PanelRough, _style.PanelWave,
						_style.PanelBorder, _style.PanelRadius, 1731);
				});
			}

			foreach (var title in _root.Query<Label>(className: "settings-section-title").ToList()) {
				title.style.color = _fg;
			}
			foreach (var rowTitle in _root.Query<Label>(className: "settings-row-title").ToList()) {
				rowTitle.style.color = _fg;
			}
			var dim = new Color(_fg.r, _fg.g, _fg.b, 0.65f);
			foreach (var desc in _root.Query<Label>(className: "settings-row-desc").ToList()) {
				desc.style.color = dim;
			}
			foreach (var note in _root.Query<Label>(className: "settings-note").ToList()) {
				note.style.color = dim;
			}
		}

		// ---------- tabs ----------

		private void BuildTabs()
		{
			RegisterTab(_root.Q<Label>("tab-folders"), _root.Q<VisualElement>("tab-content-folders"));
			RegisterTab(_root.Q<Label>("tab-graphics"), _root.Q<VisualElement>("tab-content-graphics"));
			RegisterTab(_root.Q<Label>("tab-keys"), _root.Q<VisualElement>("tab-content-keys"));
			RegisterInkContainer(_root.Q<VisualElement>("settings-nav"));
			ActivateTab(0);
		}

		private void RegisterTab(Label tab, VisualElement content)
		{
			if (tab == null) {
				return;
			}
			MarkInkButton(tab);
			if (content != null) {
				content.style.transitionDuration = new List<TimeValue> { new(_style.TabAnimSeconds, TimeUnit.Second) };
			}
			var index = _tabs.Count;
			_tabs.Add((tab, content));
			tab.RegisterCallback<ClickEvent>(_ => ActivateTab(index));
		}

		// Switches tabs with a full vertical slide and no fade. Both panels stay laid out; the inactive
		// one rests just off-screen (clipped) on the side it will slide back in from. Going to a lower
		// tab slides everything down; to a higher tab, up.
		private void ActivateTab(int index)
		{
			StopListening();
			_activeTab = index;
			for (var i = 0; i < _tabs.Count; i++) {
				var (tab, content) = _tabs[i];
				SetButtonSelected(tab, i == index);
				if (content == null) {
					continue;
				}
				content.style.display = DisplayStyle.Flex;
				var pct = i == index ? 0f : Mathf.Sign(index - i) * 100f;
				content.style.translate = new Translate(Length.Percent(0f), Length.Percent(pct));
			}
		}

		// ---------- table folder ----------

		private void BuildTableFolder()
		{
			_folderField = _root.Q<TextField>("tables-folder-field");
			_browseButton = _root.Q<Button>("tables-browse-button");

			if (_folderField != null) {
				_folderField.SetValueWithoutNotify(_config?.tableFolderPath ?? string.Empty);
				var input = _folderField.Q(className: "unity-base-text-field__input");
				if (input != null) {
					input.style.color = _fg;
					input.style.backgroundColor = Color.clear;
					ZeroBorder(input);
				}
				_folderField.style.backgroundColor = Color.clear;
				// the box is drawn on the field (parent of the input) so it sits behind the input text
				RegisterInk(_folderField, mgc => {
					var r = LocalRect(_folderField);
					if (r.width < 8f || r.height < 8f) {
						return;
					}
					InkPainter.Field(mgc, r, _fg, _style.ButtonRough * 0.6f, 6f, 4207);
				});
				_folderField.RegisterCallback<KeyDownEvent>(evt => {
					if (evt.keyCode is KeyCode.Return or KeyCode.KeypadEnter) {
						ApplyFolder(_folderField.value);
					}
				});
			}

			if (_browseButton != null) {
				MarkInkButton(_browseButton); // not selectable -> always ink fill
				_browseButton.clicked += OpenFolderPicker;
			}
			RegisterInkContainer(_root.Q<VisualElement>(className: "settings-folder"));
		}

		private void ApplyFolder(string folder)
		{
			if (_config == null) {
				return;
			}
			_config.tableFolderPath = folder ?? string.Empty;
			PlayerUserConfigStore.Save(_config);
			if (_folderField != null) {
				_folderField.SetValueWithoutNotify(_config.tableFolderPath);
			}
			_onTableFolderChanged?.Invoke();
		}

		// ---------- options ----------

		// The Graphics tab: a scrolling list of preset buttons + segmented option rows (display, quality,
		// detail effects, textures). Each row is a ChoiceRow; clicking/cycling applies + persists it.
		private void BuildGraphics()
		{
			var host = _root.Q<VisualElement>("tab-content-graphics");
			if (host == null) {
				return;
			}

			var scroll = new ScrollView(ScrollViewMode.Vertical) {
				verticalScrollerVisibility = ScrollerVisibility.Auto,
				horizontalScrollerVisibility = ScrollerVisibility.Hidden
			};
			scroll.AddToClassList("keys-scroll");
			host.Add(scroll);
			_graphicsScroll = scroll;
			var content = scroll.contentContainer;
			var rayTracing = SystemInfo.supportsRayTracing;

			// presets (Ultra only when the GPU supports ray tracing)
			AddSectionTitle(content, "PRESETS");
			var presetKeys = rayTracing
				? new[] { PlayerUserConfig.PresetLow, PlayerUserConfig.PresetMedium, PlayerUserConfig.PresetHigh, PlayerUserConfig.PresetUltra }
				: new[] { PlayerUserConfig.PresetLow, PlayerUserConfig.PresetMedium, PlayerUserConfig.PresetHigh };
			var presetLabels = rayTracing
				? new[] { "Low", "Medium", "High", "Ultra" }
				: new[] { "Low", "Medium", "High" };
			AddChoiceRow(content, "Quality Preset",
				"A balanced starting point for your hardware; tweak anything below to taste.",
				presetLabels,
				() => Array.IndexOf(presetKeys, _config.graphicsPreset),
				i => ApplyPreset(presetKeys[i]));

			// display
			AddSectionTitle(content, "DISPLAY");
			AddChoiceRow(content, "Display Mode", "Fullscreen is fastest; Borderless is best for alt-tabbing.",
				new[] { "Fullscreen", "Borderless", "Windowed" },
				() => Mathf.Clamp(_config.displayMode, 0, 2),
				i => SetGraphics(() => _config.displayMode = i));
			EnsureResolutions();
			AddStepperRow(content, "Resolution", "The output resolution. Lower it to boost performance.",
				_resolutions.Count,
				i => $"{_resolutions[i].x} × {_resolutions[i].y}",
				ResolutionIndex,
				i => SetGraphics(() => { _config.resWidth = _resolutions[i].x; _config.resHeight = _resolutions[i].y; }));
			AddChoiceRow(content, "V-Sync", "Syncs to your display to remove tearing (caps the frame rate).",
				new[] { "Off", "On" },
				() => _config.vSync > 0 ? 1 : 0,
				i => SetGraphics(() => _config.vSync = i == 1 ? 1 : 0));
			AddChoiceRow(content, "Frame Rate Limit", "Cap the frame rate to save power and reduce heat.",
				new[] { "Off", "60", "120", "144", "240" },
				FrameRateIndex,
				i => SetGraphics(() => _config.frameRateLimit = FrameRateValues[i]));

			// quality (the pipeline-asset level; Ray Tracing level hidden without RT support)
			AddSectionTitle(content, "QUALITY");
			var levelLabels = new List<string>();
			var levelIndices = new List<int>();
			var names = QualitySettings.names;
			for (var i = 0; i < names.Length; i++) {
				if (!rayTracing && names[i] != null && names[i].IndexOf("Ray", StringComparison.OrdinalIgnoreCase) >= 0) {
					continue;
				}
				levelLabels.Add(names[i]);
				levelIndices.Add(i);
			}
			AddChoiceRow(content, "Quality Level",
				"The render pipeline preset — drives upscaling (DLSS), MSAA and which effects are available.",
				levelLabels.ToArray(),
				() => {
					var cur = _config.qualityLevel < 0 ? QualitySettings.GetQualityLevel() : _config.qualityLevel;
					var idx = levelIndices.IndexOf(cur);
					return idx < 0 ? 0 : idx;
				},
				i => SetGraphics(() => _config.qualityLevel = levelIndices[i]));
			AddChoiceRow(content, "Anti-aliasing", "Smooths jagged edges. TAA is the highest quality.",
				new[] { "Off", "FXAA", "SMAA", "TAA" },
				() => Mathf.Clamp(_config.antiAliasing, 0, 3),
				i => SetGraphics(() => _config.antiAliasing = i));

			// detail effects (live Volume toggles)
			AddSectionTitle(content, "DETAIL");
			AddToggleRow(content, "Screen-Space Reflections", "Reflections on shiny surfaces.",
				() => _config.ssr, v => _config.ssr = v);
			AddToggleRow(content, "Ambient Occlusion", "Soft contact shadows in crevices.",
				() => _config.ssao, v => _config.ssao = v);
			AddToggleRow(content, "Screen-Space GI", "Bounced indirect lighting.",
				() => _config.ssgi, v => _config.ssgi = v);
			AddToggleRow(content, "Bloom", "Glow around bright lights.",
				() => _config.bloom, v => _config.bloom = v);
			if (rayTracing) {
				AddToggleRow(content, "Ray-Traced GI", "Hardware ray-traced global illumination (Ray Tracing level).",
					() => _config.rtGlobalIllumination, v => _config.rtGlobalIllumination = v);
				AddToggleRow(content, "Ray-Traced Reflections", "Hardware ray-traced reflections (Ray Tracing level).",
					() => _config.rtReflections, v => _config.rtReflections = v);
			}

			// textures (moved from the old Performance tab)
			AddSectionTitle(content, "TEXTURES");
			AddChoiceRow(content, "Texture Size", "Smaller textures load faster and use less video memory.",
				new[] { "Full", "Half", "Quarter" },
				TextureSizeIndex,
				i => SetGraphics(() => _config.textureSize = TextureSizeValues[i]));
			AddToggleRow(content, "Texture Compression", "A quarter of the video memory, virtually identical.",
				() => _config.compressTextures, v => _config.compressTextures = v);
			AddToggleRow(content, "Compress Disk Cache", "Stores prepared textures compressed (~60% smaller).",
				() => _config.compressCache, v => _config.compressCache = v);

			var note = new Label("Changes are previewed here; press Apply to apply and save them. Texture and quality-level changes take effect the next time a table is loaded.");
			note.AddToClassList("settings-note");
			note.style.color = new Color(_fg.r, _fg.g, _fg.b, 0.65f);
			content.Add(note);

			// Apply footer — graphics edits stay pending (previewed in the UI) until Apply commits them.
			var footer = new VisualElement();
			footer.AddToClassList("graphics-footer");
			_applyButton = new Label("Apply");
			_applyButton.AddToClassList("graphics-apply");
			footer.Add(_applyButton);
			MarkInkButton(_applyButton);
			_applyButton.RegisterCallback<ClickEvent>(_ => ApplyChanges());
			host.Add(footer);
			RegisterInkContainer(footer);
			MarkGraphicsPending(false);
		}

		private static readonly int[] FrameRateValues = { 0, 60, 120, 144, 240 };
		private static readonly string[] TextureSizeValues = {
			PlayerUserConfig.TextureSizeFull, PlayerUserConfig.TextureSizeHalf, PlayerUserConfig.TextureSizeQuarter
		};

		private int FrameRateIndex()
		{
			for (var i = 0; i < FrameRateValues.Length; i++) {
				if (FrameRateValues[i] == _config.frameRateLimit) {
					return i;
				}
			}
			return 0;
		}

		private void EnsureResolutions()
		{
			if (_resolutions != null) {
				return;
			}
			_resolutions = new List<Vector2Int>();
			foreach (var r in Screen.resolutions) {
				var v = new Vector2Int(r.width, r.height);
				if (!_resolutions.Contains(v)) {
					_resolutions.Add(v);
				}
			}
			if (_resolutions.Count == 0) {
				_resolutions.Add(new Vector2Int(Screen.width, Screen.height));
			}
		}

		private int ResolutionIndex()
		{
			EnsureResolutions();
			var w = _config.resWidth > 0 ? _config.resWidth : Screen.width;
			var h = _config.resHeight > 0 ? _config.resHeight : Screen.height;
			var idx = _resolutions.FindIndex(r => r.x == w && r.y == h);
			return idx < 0 ? _resolutions.Count - 1 : idx;
		}

		private int TextureSizeIndex() => _config.textureSize switch {
			PlayerUserConfig.TextureSizeHalf => 1,
			PlayerUserConfig.TextureSizeQuarter => 2,
			_ => 0,
		};

		private void ApplyPreset(string preset)
		{
			_config.ApplyGraphicsPreset(preset);
			RefreshGraphics();
			MarkGraphicsPending(true);
		}

		// A section header (uppercase) + a separator, matching the Keys tab.
		private void AddSectionTitle(VisualElement content, string text)
		{
			var t = new Label(text);
			t.AddToClassList("keys-section-title");
			t.style.color = _fg;
			content.Add(t);
			content.Add(MakeSeparator());
		}

		// A labeled row with N segmented option buttons; current() drives the accent, onSelect(i) runs on
		// click/cycle. Registered as a graphics row for refresh + controller nav.
		private void AddChoiceRow(VisualElement content, string title, string desc, string[] labels, Func<int> current, Action<int> onSelect)
		{
			var row = new VisualElement();
			row.AddToClassList("settings-row");

			var textCol = new VisualElement();
			textCol.AddToClassList("settings-row-text");
			var t = new Label(title);
			t.AddToClassList("settings-row-title");
			t.style.color = _fg;
			textCol.Add(t);
			if (!string.IsNullOrEmpty(desc)) {
				var d = new Label(desc);
				d.AddToClassList("settings-row-desc");
				d.style.color = new Color(_fg.r, _fg.g, _fg.b, 0.65f);
				textCol.Add(d);
			}
			row.Add(textCol);

			var host = new VisualElement();
			host.AddToClassList("settings-options");
			var buttons = new List<Label>();
			for (var i = 0; i < labels.Length; i++) {
				var button = MakeOption(host, labels[i]);
				var idx = i;
				button.RegisterCallback<ClickEvent>(_ => onSelect(idx));
				buttons.Add(button);
			}
			row.Add(host);
			RegisterInkContainer(host);
			content.Add(row);

			_graphicsRows.Add(new ChoiceRow(host, buttons, current, onSelect, labels.Length));
		}

		// A row with a single button whose text is the current value; clicking/cycling steps through `count`
		// options (used for the long resolution list).
		private void AddStepperRow(VisualElement content, string title, string desc, int count, Func<int, string> label, Func<int> current, Action<int> onSelect)
		{
			var row = new VisualElement();
			row.AddToClassList("settings-row");

			var textCol = new VisualElement();
			textCol.AddToClassList("settings-row-text");
			var t = new Label(title);
			t.AddToClassList("settings-row-title");
			t.style.color = _fg;
			textCol.Add(t);
			if (!string.IsNullOrEmpty(desc)) {
				var d = new Label(desc);
				d.AddToClassList("settings-row-desc");
				d.style.color = new Color(_fg.r, _fg.g, _fg.b, 0.65f);
				textCol.Add(d);
			}
			row.Add(textCol);

			var host = new VisualElement();
			host.AddToClassList("settings-options");
			var button = MakeOption(host, count > 0 ? label(Mathf.Clamp(current(), 0, count - 1)) : "—");
			button.RegisterCallback<ClickEvent>(_ => {
				if (count > 0) {
					onSelect((current() + 1) % count);
				}
			});
			row.Add(host);
			RegisterInkContainer(host);
			content.Add(row);

			_graphicsRows.Add(new ChoiceRow(host, new List<Label> { button }, current, onSelect, count, label));
		}

		private void AddToggleRow(VisualElement content, string title, string desc, Func<bool> get, Action<bool> set)
		{
			AddChoiceRow(content, title, desc, new[] { "Off", "On" },
				() => get() ? 1 : 0,
				i => SetGraphics(() => set(i == 1)));
		}

		// Records a single graphics edit: update the value + UI and mark it pending. Nothing is applied or
		// saved until Apply is pressed (or discarded when Settings is left).
		private void SetGraphics(Action change)
		{
			change();
			_config.graphicsPreset = PlayerUserConfig.PresetCustom;
			RefreshGraphics();
			MarkGraphicsPending(true);
		}

		// Apply: commit the pending graphics edits (persist + apply to the running session).
		private void ApplyChanges()
		{
			PlayerUserConfigStore.Save(_config);
			_config.ApplyCookSettings();
			_config.ApplyGraphics();
			MarkGraphicsPending(false);
		}

		private void MarkGraphicsPending(bool pending)
		{
			_graphicsPending = pending;
			SetButtonSelected(_applyButton, pending); // accent the Apply button while there are changes
		}

		// Discards unapplied graphics edits, reverting the config to the last saved/applied state.
		private void RevertPendingGraphics()
		{
			if (!_graphicsPending) {
				return;
			}
			_config.CopyGraphicsFrom(PlayerUserConfigStore.Load());
			RefreshGraphics();
			MarkGraphicsPending(false);
		}

		private void RefreshGraphics()
		{
			foreach (var row in _graphicsRows) {
				if (row.StepperLabel != null) {
					if (row.Buttons.Count > 0 && row.Count > 0) {
						row.Buttons[0].text = row.StepperLabel(Mathf.Clamp(row.Current(), 0, row.Count - 1));
					}
					continue;
				}
				var cur = row.Current();
				for (var i = 0; i < row.Buttons.Count; i++) {
					SetButtonSelected(row.Buttons[i], i == cur);
				}
			}
		}

		private Label MakeOption(VisualElement host, string text)
		{
			var button = new Label(text);
			button.AddToClassList("settings-option");
			host.Add(button);
			MarkInkButton(button);
			return button;
		}

		// ---------- separators ----------

		private void BuildSeparators()
		{
			foreach (var name in new[] { "tab-content-folders" }) {
				var content = _root.Q<VisualElement>(name);
				if (content == null) {
					continue;
				}
				var rows = content.Query<VisualElement>(className: "settings-row").ToList();
				for (var i = 0; i < rows.Count; i++) {
					rows[i].style.borderTopWidth = 0f;
					if (i > 0) {
						content.Insert(content.IndexOf(rows[i]), MakeSeparator());
					}
				}
			}
		}

		private VisualElement MakeSeparator()
		{
			var sep = new VisualElement();
			sep.AddToClassList("settings-sep");
			RegisterInk(sep, mgc => {
				var r = LocalRect(sep);
				if (r.width < 8f) {
					return;
				}
				var col = new Color(_style.Ink.r, _style.Ink.g, _style.Ink.b, 0.5f);
				InkPainter.Separator(mgc, r, col, _style.SeparatorThickness, _style.SeparatorRough, 991);
			});
			return sep;
		}

		// ---------- keys (rebinding) ----------

		// Lists every gameplay action in sections, each with its current keyboard key as an ink button.
		// Clicking a button listens for the next key press and reassigns it; "✕" clears it.
		private void BuildKeys()
		{
			var host = _root.Q<VisualElement>("tab-content-keys");
			if (host == null) {
				return;
			}

			var scroll = new ScrollView(ScrollViewMode.Vertical) {
				verticalScrollerVisibility = ScrollerVisibility.Auto,
				horizontalScrollerVisibility = ScrollerVisibility.Hidden
			};
			scroll.AddToClassList("keys-scroll");
			host.Add(scroll);
			_keysScroll = scroll;
			var content = scroll.contentContainer;

			foreach (var section in InputBindingCatalog.Sections) {
				var title = new Label(section.Title.ToUpperInvariant());
				title.AddToClassList("keys-section-title");
				title.style.color = _fg;
				content.Add(title);
				content.Add(MakeSeparator());

				foreach (var action in section.Actions) {
					content.Add(BuildKeyRow(action));
				}
			}

			var note = new Label("Key changes apply the next time a table is launched.");
			note.AddToClassList("settings-note");
			note.style.color = new Color(_fg.r, _fg.g, _fg.b, 0.65f);
			content.Add(note);
		}

		private VisualElement BuildKeyRow(InputBindingCatalog.ActionInfo info)
		{
			var row = new VisualElement();
			row.AddToClassList("keys-row");

			var name = new Label(info.DisplayName);
			name.AddToClassList("settings-row-title");
			name.style.color = _fg;
			row.Add(name);

			var cols = new VisualElement();
			cols.AddToClassList("keys-binding-cols");

			var bind = new Label(LabelOrDash(InputBindingCatalog.EffectiveKeyboardLabel(_config, info.Action)));
			bind.AddToClassList("settings-option");
			bind.AddToClassList("keys-bind-btn");
			cols.Add(bind);
			MarkInkButton(bind);
			_keyBindButtons.Add((info.Action, bind));

			var clear = new Label("✕");
			clear.AddToClassList("keys-clear-btn");
			clear.style.color = new Color(_fg.r, _fg.g, _fg.b, 0.55f);
			cols.Add(clear);

			var action = info.Action;
			bind.RegisterCallback<ClickEvent>(_ => BeginCapture(action, bind));
			clear.RegisterCallback<ClickEvent>(_ => ClearBinding(action, bind));

			row.Add(cols);
			RegisterInkContainer(cols);
			return row;
		}

		private void BeginCapture(NativeInputApi.InputAction action, Label button)
		{
			StopListening(); // cancel any previous listen, restoring its label
			_listeningButton = button;
			_listeningAction = action;
			button.text = "Press a key…";
			SetButtonSelected(button, true);

			// Arm on the next frame so the mouse click that started this listen isn't itself captured.
			button.schedule.Execute(() => {
				if (_listeningButton != button) {
					return; // cancelled before it armed
				}
				_capture.BeginKeyboard(result => {
					if (_listeningButton != button) {
						return; // superseded by another listen
					}
					_listeningButton = null;
					SetButtonSelected(button, false);
					if (result is { } r) {
						AssignKeyboard(action, r.Vk, r.Label);
						button.text = r.Label;
					} else {
						button.text = LabelOrDash(InputBindingCatalog.EffectiveKeyboardLabel(_config, action));
					}
					button.parent?.MarkDirtyRepaint();
				});
			}).StartingIn(0);
		}

		// Cancels the in-progress listen (if any) and restores the button to its saved label.
		private void StopListening()
		{
			_capture.Cancel();
			if (_listeningButton == null) {
				return;
			}
			var button = _listeningButton;
			var action = _listeningAction;
			_listeningButton = null;
			SetButtonSelected(button, false);
			button.text = LabelOrDash(InputBindingCatalog.EffectiveKeyboardLabel(_config, action));
			button.parent?.MarkDirtyRepaint();
		}

		private void AssignKeyboard(NativeInputApi.InputAction action, int vk, string label)
		{
			if (_config == null) {
				return;
			}
			var entry = GetOrAddEntry((int)action);
			entry.keyboardAssigned = true;
			entry.keyboardVk = vk;
			entry.keyboardLabel = label;
			PlayerUserConfigStore.Save(_config);
			_onBindingsChanged?.Invoke();
		}

		private void ClearBinding(NativeInputApi.InputAction action, Label button)
		{
			StopListening();
			if (_config == null) {
				return;
			}
			var entry = GetOrAddEntry((int)action);
			entry.keyboardAssigned = false;
			entry.keyboardVk = 0;
			entry.keyboardLabel = string.Empty;
			PlayerUserConfigStore.Save(_config);
			_onBindingsChanged?.Invoke();
			button.text = "—";
			button.parent?.MarkDirtyRepaint();
		}

		private KeyBindingEntry GetOrAddEntry(int action)
		{
			var entry = _config.keyBindings.Find(e => e.action == action);
			if (entry == null) {
				entry = new KeyBindingEntry { action = action };
				_config.keyBindings.Add(entry);
			}
			return entry;
		}

		private static string LabelOrDash(string s) => string.IsNullOrEmpty(s) ? "—" : s;

		// ---------- directional navigation ----------

		public bool IsCapturingKey => _listeningButton != null;
		public bool IsNavActive => _navActive;

		// The element the focus ring should frame (read by MainMenuScreen): the focused tab or option.
		public VisualElement CurrentFocusElement
		{
			get
			{
				if (!_navActive) {
					return null;
				}
				if (_navZone == NavZone.Tabs) {
					return _activeTab >= 0 && _activeTab < _tabs.Count ? _tabs[_activeTab].Tab : null;
				}
				var opts = CurrentTabOptions();
				return opts != null && _navOption >= 0 && _navOption < opts.Count ? opts[_navOption].Focus : null;
			}
		}

		// True when the focused element is within the visible settings content — so the focus ring isn't
		// drawn for an option that the user has mouse-scrolled out of the ScrollView (and out of the dialog).
		public bool IsFocusVisible
		{
			get
			{
				var el = CurrentFocusElement;
				if (el == null) {
					return false;
				}
				var content = _root.Q<VisualElement>("settings-content");
				if (content == null) {
					return true;
				}
				var cb = content.worldBound;
				var eb = el.worldBound;
				// fully within the content viewport (so the ring's padding stays inside the panel, not just
				// partially overlapping — a half-scrolled option would otherwise ring outside the dialog)
				return eb.yMin >= cb.yMin - 1f && eb.yMax <= cb.yMax + 1f;
			}
		}

		// Begins (or restarts) controller nav on this screen: focus the tab rail at the current tab.
		public void BeginNav()
		{
			_navActive = true;
			_navZone = NavZone.Tabs;
			_navOption = 0;
			if (_activeTab < 0) {
				ActivateTab(0);
			}
		}

		public void EndNav()
		{
			_navActive = false;
			StopListening();
		}

		public void NavLeft() => NavMove(-1);
		public void NavRight() => NavMove(+1);

		private void NavMove(int dir)
		{
			if (!_navActive) {
				return;
			}
			if (_navZone == NavZone.Tabs) {
				var n = _tabs.Count;
				if (n > 0) {
					ActivateTab(((_activeTab + dir) % n + n) % n); // wrap through Folders / Performance / Keys
				}
			} else {
				var opts = CurrentTabOptions();
				if (opts != null && opts.Count > 0) {
					_navOption = Mathf.Clamp(_navOption + dir, 0, opts.Count - 1);
					ScrollFocusedIntoView();
				}
			}
		}

		// Start/Plunge: from the tabs, drop focus into the options column; on an option, activate it
		// (cycle the value / open the picker / start a key rebind).
		public void NavSelect()
		{
			if (!_navActive) {
				return;
			}
			var opts = CurrentTabOptions();
			if (opts == null || opts.Count == 0) {
				return;
			}
			if (_navZone == NavZone.Tabs) {
				_navZone = NavZone.Options;
				_navOption = 0;
				ScrollFocusedIntoView();
			} else if (_navOption >= 0 && _navOption < opts.Count) {
				opts[_navOption].Activate?.Invoke();
			}
		}

		// Exit/Back: from options -> back to the tabs (consumed); from the tabs -> tell the caller to leave Settings.
		public bool NavBack()
		{
			if (_navActive && _navZone == NavZone.Options) {
				StopListening();
				_navZone = NavZone.Tabs;
				return false;
			}
			return true;
		}

		private List<NavOption> CurrentTabOptions() =>
			_activeTab >= 0 && _activeTab < _tabOptions.Count ? _tabOptions[_activeTab] : null;

		private void ScrollFocusedIntoView()
		{
			var opts = CurrentTabOptions();
			if (opts != null && _navOption >= 0 && _navOption < opts.Count) {
				opts[_navOption].Scroll?.ScrollTo(opts[_navOption].Focus);
			}
		}

		// Builds the per-tab list of focusable options (mirrors the tab order registered in BuildTabs).
		private void BuildNavOptions()
		{
			_tabOptions.Clear();

			// Folders
			var folders = new List<NavOption>();
			if (_browseButton != null) {
				folders.Add(new NavOption(_browseButton, OpenFolderPicker));
			}
			_tabOptions.Add(folders);

			// Graphics (each row; Select cycles to the next value) + the Apply button
			var graphics = new List<NavOption>();
			foreach (var row in _graphicsRows) {
				var r = row;
				graphics.Add(new NavOption(r.Host, () => {
					if (r.Count > 0) {
						r.Select((r.Current() + 1) % r.Count);
					}
				}, _graphicsScroll));
			}
			if (_applyButton != null) {
				graphics.Add(new NavOption(_applyButton, ApplyChanges));
			}
			_tabOptions.Add(graphics);

			// Keys (each binding row; Select starts a rebind)
			var keys = new List<NavOption>();
			foreach (var (action, button) in _keyBindButtons) {
				var a = action;
				var b = button;
				keys.Add(new NavOption(b, () => BeginCapture(a, b), _keysScroll));
			}
			_tabOptions.Add(keys);
		}

		private void OpenFolderPicker()
		{
			if (FolderPicker.TryPick("Choose your VPE table folder", _config?.tableFolderPath, out var chosen)) {
				ApplyFolder(chosen);
			} else if (!FolderPicker.IsSupported && _folderField != null) {
				ApplyFolder(_folderField.value);
			}
		}

		// ---------- ink button plumbing ----------

		// Marks a label as an ink button: transparent bg, white text. Its wavy ink fill is drawn by the
		// PARENT (RegisterInkContainer) so it sits *behind* the label's text — generateVisualContent on a
		// TextElement draws over its own text, which would hide it.
		private void MarkInkButton(TextElement el)
		{
			el.style.backgroundColor = Color.clear;
			el.style.color = _style.ButtonText;
			ZeroBorder(el);
			el.AddToClassList("ink-btn");
			_selected[el] = false;
		}

		// Draws the wavy ink fill of every "ink-btn" child, behind that child's text.
		private void RegisterInkContainer(VisualElement parent)
		{
			if (parent == null) {
				return;
			}
			RegisterInk(parent, mgc => {
				foreach (var child in parent.Children()) {
					if (!child.ClassListContains("ink-btn")) {
						continue;
					}
					var r = child.layout;
					if (r.width < 2f || r.height < 2f) {
						continue;
					}
					var fill = _selected.TryGetValue(child, out var sel) && sel ? _style.Accent : _style.Ink;
					var seed = (child as TextElement)?.text?.GetHashCode() ?? 1;
					InkPainter.Button(mgc, r, fill, _style.ButtonRough, _style.ButtonWave, _style.ButtonRadius, seed);
				}
			});
		}

		private void SetButtonSelected(VisualElement el, bool selected)
		{
			if (el == null) {
				return;
			}
			_selected[el] = selected;
			el.parent?.MarkDirtyRepaint();
		}

		private void RegisterInk(VisualElement el, Action<MeshGenerationContext> draw)
		{
			el.generateVisualContent += draw;
			_inkElements.Add(el);
		}

		private static Rect LocalRect(VisualElement el)
		{
			return new Rect(0f, 0f, el.layout.width, el.layout.height);
		}

		private static void ZeroBorder(VisualElement element)
		{
			element.style.borderTopWidth = 0f;
			element.style.borderBottomWidth = 0f;
			element.style.borderLeftWidth = 0f;
			element.style.borderRightWidth = 0f;
			element.style.borderTopLeftRadius = 0f;
			element.style.borderTopRightRadius = 0f;
			element.style.borderBottomLeftRadius = 0f;
			element.style.borderBottomRightRadius = 0f;
		}
	}
}
