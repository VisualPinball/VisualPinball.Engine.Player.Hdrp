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
		private readonly List<(string Value, Label Button)> _sizeOptions = new();
		private readonly List<(bool Value, Label Button)> _compressionOptions = new();
		private readonly List<(bool Value, Label Button)> _cacheCompressionOptions = new();
		private readonly List<(Label Tab, VisualElement Content)> _tabs = new();
		private readonly Dictionary<VisualElement, bool> _selected = new();
		private readonly List<VisualElement> _inkElements = new();
		private int _activeTab = -1;
		private TextField _folderField;
		private Button _browseButton;
		private Label _listeningButton;
		private NativeInputApi.InputAction _listeningAction;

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
			BuildOptions();
			BuildKeys();
			BuildSeparators();
			RefreshSelection();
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
			RegisterTab(_root.Q<Label>("tab-performance"), _root.Q<VisualElement>("tab-content-performance"));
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
				_browseButton.clicked += () => {
					if (FolderPicker.TryPick("Choose your VPE table folder", _config?.tableFolderPath, out var chosen)) {
						ApplyFolder(chosen);
					} else if (!FolderPicker.IsSupported && _folderField != null) {
						ApplyFolder(_folderField.value);
					}
				};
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

		private void BuildOptions()
		{
			var sizeHost = _root.Q<VisualElement>("texture-size-options");
			if (sizeHost != null) {
				AddSizeOption(sizeHost, "Full", PlayerUserConfig.TextureSizeFull);
				AddSizeOption(sizeHost, "Half", PlayerUserConfig.TextureSizeHalf);
				AddSizeOption(sizeHost, "Quarter", PlayerUserConfig.TextureSizeQuarter);
				RegisterInkContainer(sizeHost);
			}

			var compressionHost = _root.Q<VisualElement>("texture-compression-options");
			if (compressionHost != null) {
				AddCompressionOption(compressionHost, "On", true);
				AddCompressionOption(compressionHost, "Off", false);
				RegisterInkContainer(compressionHost);
			}

			var cacheCompressionHost = _root.Q<VisualElement>("cache-compression-options");
			if (cacheCompressionHost != null) {
				AddCacheCompressionOption(cacheCompressionHost, "On", true);
				AddCacheCompressionOption(cacheCompressionHost, "Off", false);
				RegisterInkContainer(cacheCompressionHost);
			}
		}

		private void AddSizeOption(VisualElement host, string label, string value)
		{
			var button = MakeOption(host, label);
			button.RegisterCallback<ClickEvent>(_ => {
				_config.textureSize = value;
				SaveAndApply();
			});
			_sizeOptions.Add((value, button));
		}

		private void AddCompressionOption(VisualElement host, string label, bool value)
		{
			var button = MakeOption(host, label);
			button.RegisterCallback<ClickEvent>(_ => {
				_config.compressTextures = value;
				SaveAndApply();
			});
			_compressionOptions.Add((value, button));
		}

		private void AddCacheCompressionOption(VisualElement host, string label, bool value)
		{
			var button = MakeOption(host, label);
			button.RegisterCallback<ClickEvent>(_ => {
				_config.compressCache = value;
				SaveAndApply();
			});
			_cacheCompressionOptions.Add((value, button));
		}

		private Label MakeOption(VisualElement host, string text)
		{
			var button = new Label(text);
			button.AddToClassList("settings-option");
			host.Add(button);
			MarkInkButton(button);
			return button;
		}

		private void SaveAndApply()
		{
			PlayerUserConfigStore.Save(_config);
			_config.ApplyCookSettings();
			RefreshSelection();
		}

		private void RefreshSelection()
		{
			foreach (var (value, button) in _sizeOptions) {
				SetButtonSelected(button, _config.textureSize == value);
			}
			foreach (var (value, button) in _compressionOptions) {
				SetButtonSelected(button, _config.compressTextures == value);
			}
			foreach (var (value, button) in _cacheCompressionOptions) {
				SetButtonSelected(button, _config.compressCache == value);
			}
		}

		// ---------- separators ----------

		private void BuildSeparators()
		{
			foreach (var name in new[] { "tab-content-folders", "tab-content-performance" }) {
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
