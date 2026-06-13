using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// The settings section of the main menu. Currently a single "Performance" group exposing the
	/// texture cook options (size, compression) in plain language. Settings persist into the
	/// player config and apply on the next table load — the texture cache re-cooks itself when
	/// they change.
	///
	/// The look is hand-drawn ink on paper: the panel is a rough paper card and every button is a
	/// procedurally generated ink shape (see <see cref="HandDrawnInk"/>) regenerated to each
	/// element's exact size, so it sits over the menu's halftone backdrop like a sketched note.
	/// </summary>
	public sealed class SettingsScreen
	{
		// The settings card is a warm, hand-made paper note that sits on the dark halftone backdrop,
		// regardless of the (dark) menu theme. Dark "ink" on light paper is what makes the drawn look
		// read — drawing dark ink on a dark card would just collapse into dark-on-dark.
		private static readonly Color CardPaper = new(0.93f, 0.90f, 0.83f);
		// the dialog "blacks" (buttons, text, separators) use the menu's halftone ink colour, passed in
		// active / selected items are highlighted by colour, not size — #ff6600
		private static readonly Color Accent = new(1f, 0.40f, 0f);
		// button labels stay white on every fill (incl. the orange primary)
		private static readonly Color ButtonText = new(0.98f, 0.97f, 0.94f);

		private readonly VisualElement _root;
		private readonly PlayerUserConfig _config;
		private readonly Color _paper;
		private readonly Color _ink;
		private readonly Color _fg;
		private readonly Action _onTableFolderChanged;
		private readonly List<(string Value, Label Button)> _sizeOptions = new();
		private readonly List<(bool Value, Label Button)> _compressionOptions = new();
		private readonly List<(bool Value, Label Button)> _cacheCompressionOptions = new();
		private readonly List<(Label Tab, VisualElement Content)> _tabs = new();
		private readonly Dictionary<Label, ChipTex> _chips = new();
		private int _activeTab = -1;
		private TextField _folderField;
		private Button _browseButton;

		private VisualElement _panel;
		private Texture2D _panelTex;
		private int _panelW, _panelH;
		private readonly SynchronizationContext _ctx; // main thread, for async texture baking

		// paper/ink args carry the menu theme; the card intentionally uses its own light-paper palette.
		public SettingsScreen(VisualElement root, PlayerUserConfig config, Color paper, Color ink, Action onTableFolderChanged = null)
		{
			_root = root;
			_config = config;
			_paper = CardPaper;
			_ink = ink; // the menu's halftone ink colour drives all the dialog "blacks"
			_ctx = SynchronizationContext.Current;
			_onTableFolderChanged = onTableFolderChanged;
			// text and accents contrast against the paper card: dark ink on the light paper
			var paperLuminance = 0.2126f * _paper.r + 0.7152f * _paper.g + 0.0722f * _paper.b;
			_fg = paperLuminance > 0.5f ? _ink : Color.white;

			if (_root == null) {
				return;
			}

			StylePanel();
			BuildTabs();
			BuildTableFolder();
			BuildOptions();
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
			if (_root != null) {
				_root.style.display = DisplayStyle.None;
			}
		}

		private void StylePanel()
		{
			_panel = _root.Q<VisualElement>("settings-panel");
			if (_panel != null) {
				// the paper card is a generated texture (rough edge + soft shadow), so the element
				// itself is transparent and borderless; it regenerates whenever the panel resizes
				_panel.style.backgroundColor = Color.clear;
				ZeroBorder(_panel);
				// rounded fallback corners for the flat paper fill shown while the card bakes
				_panel.style.borderTopLeftRadius = 6f;
				_panel.style.borderTopRightRadius = 6f;
				_panel.style.borderBottomLeftRadius = 6f;
				_panel.style.borderBottomRightRadius = 6f;
				_panel.RegisterCallback<GeometryChangedEvent>(evt => {
					var w = Mathf.RoundToInt(evt.newRect.width);
					var h = Mathf.RoundToInt(evt.newRect.height);
					if (w < 8 || h < 8 || (w == _panelW && h == _panelH)) {
						return;
					}
					_panelW = w;
					_panelH = h;
					BakePanelAsync(w, h, evt.newRect.width, evt.newRect.height);
				});
			}

			foreach (var title in _root.Query<Label>(className: "settings-section-title").ToList()) {
				title.style.color = _fg;
			}
			foreach (var rowTitle in _root.Query<Label>(className: "settings-row-title").ToList()) {
				rowTitle.style.color = _fg;
			}
			var dimFg = new Color(_fg.r, _fg.g, _fg.b, 0.65f);
			foreach (var desc in _root.Query<Label>(className: "settings-row-desc").ToList()) {
				desc.style.color = dimFg;
			}
			foreach (var note in _root.Query<Label>(className: "settings-note").ToList()) {
				note.style.color = dimFg;
			}
		}

		// Bakes the paper-card texture off the main thread (heavy per-pixel noise) and applies it on the
		// main thread, so opening or resizing the dialog stays responsive. A flat paper fill shows in the
		// meantime to avoid a transparent flash.
		private void BakePanelAsync(int reqW, int reqH, float wPt, float hPt)
		{
			if (_panelTex == null) {
				_panel.style.backgroundColor = _paper;
			}
			var paper = _paper;
			var ink = _ink;
			if (_ctx == null) {
				// no main-thread context: fall back to synchronous generation
				DestroyTex(ref _panelTex);
				_panelTex = HandDrawnInk.Panel(wPt, hPt, paper, ink, 1731);
				_panel.style.backgroundColor = Color.clear;
				_panel.style.backgroundImage = new StyleBackground(_panelTex);
				return;
			}
			Task.Run(() => {
				var baked = HandDrawnInk.BakePanel(wPt, hPt, paper, ink, 1731);
				_ctx.Post(_ => {
					if (_panelW != reqW || _panelH != reqH) {
						return; // a newer size was requested; this bake is stale
					}
					DestroyTex(ref _panelTex);
					_panelTex = HandDrawnInk.BuildTexture(baked.w, baked.h, baked.px);
					_panel.style.backgroundColor = Color.clear;
					_panel.style.backgroundImage = new StyleBackground(_panelTex);
				}, null);
			});
		}

		// Builds the "Folders" / "Performance" tab row. Each tab is an ink chip; clicking one shows its
		// content panel and fills its chip, the others revert to a rough outline.
		private void BuildTabs()
		{
			RegisterTab(_root.Q<Label>("tab-folders"), _root.Q<VisualElement>("tab-content-folders"));
			RegisterTab(_root.Q<Label>("tab-performance"), _root.Q<VisualElement>("tab-content-performance"));
			ActivateTab(0);
		}

		private void RegisterTab(Label tab, VisualElement content)
		{
			if (tab == null) {
				return;
			}
			RegisterChip(tab);
			var index = _tabs.Count;
			_tabs.Add((tab, content));
			tab.RegisterCallback<ClickEvent>(_ => ActivateTab(index));
		}

		// Switches tabs with a full vertical slide and no fade. Both panels stay laid out; the inactive
		// one rests just off-screen (clipped by the content's overflow) on the side it will slide back
		// in from. Going to a lower tab slides everything down; to a higher tab, up.
		private void ActivateTab(int index)
		{
			_activeTab = index;
			for (var i = 0; i < _tabs.Count; i++) {
				var (tab, content) = _tabs[i];
				SetChipSelected(tab, i == index);
				if (content == null) {
					continue;
				}
				content.style.display = DisplayStyle.Flex;
				// active sits at 0; a tab above the active rests below (+100%), one below rests above (-100%)
				var pct = i == index ? 0f : Mathf.Sign(index - i) * 100f;
				content.style.translate = new Translate(Length.Percent(0f), Length.Percent(pct));
			}
		}

		// Inserts a hand-drawn separator line between each pair of rows in the content column.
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
			var holder = new ChipTex();
			sep.RegisterCallback<GeometryChangedEvent>(evt => {
				var w = Mathf.RoundToInt(evt.newRect.width);
				var h = Mathf.RoundToInt(evt.newRect.height);
				if (w < 8 || h < 3 || (w == holder.W && h == holder.H && holder.A != null)) {
					return;
				}
				holder.W = w;
				holder.H = h;
				DestroyTex(ref holder.A);
				var tw = Mathf.Min(2000, w * 2);
				var th = Mathf.Max(6, h * 2);
				var ppp = tw / (float)Mathf.Max(1, w);
				var col = new Color(_ink.r, _ink.g, _ink.b, 0.5f);
				holder.A = HandDrawnInk.Line(tw, th, ppp, col, 2.6f, 991);
				sep.style.backgroundImage = new StyleBackground(holder.A);
			});
			return sep;
		}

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
					// drawn ink box behind the input, regenerated to its size
					var fieldTex = new ChipTex();
					input.RegisterCallback<GeometryChangedEvent>(evt => {
						var w = Mathf.RoundToInt(evt.newRect.width);
						var h = Mathf.RoundToInt(evt.newRect.height);
						if (w < 8 || h < 8 || (w == fieldTex.W && h == fieldTex.H && fieldTex.A != null)) {
							return;
						}
						fieldTex.W = w;
						fieldTex.H = h;
						DestroyTex(ref fieldTex.A);
						fieldTex.A = HandDrawnInk.Field(w, h, _fg, 4207);
						input.style.backgroundImage = new StyleBackground(fieldTex.A);
					});
				}
				_folderField.RegisterCallback<KeyDownEvent>(evt => {
					if (evt.keyCode is KeyCode.Return or KeyCode.KeypadEnter) {
						ApplyFolder(_folderField.value);
					}
				});
			}

			if (_browseButton != null) {
				_browseButton.style.backgroundColor = Color.clear;
				_browseButton.style.color = ButtonText; // white text on the deep-ink button
				ZeroBorder(_browseButton);
				RegisterActionButton(_browseButton);
				_browseButton.clicked += () => {
					if (FolderPicker.TryPick("Choose your VPE table folder", _config?.tableFolderPath, out var chosen)) {
						ApplyFolder(chosen);
					} else if (!FolderPicker.IsSupported && _folderField != null) {
						// no native dialog on this platform: commit whatever's typed
						ApplyFolder(_folderField.value);
					}
				};
			}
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

		private void BuildOptions()
		{
			var sizeHost = _root.Q<VisualElement>("texture-size-options");
			if (sizeHost != null) {
				AddSizeOption(sizeHost, "Full", PlayerUserConfig.TextureSizeFull);
				AddSizeOption(sizeHost, "Half", PlayerUserConfig.TextureSizeHalf);
				AddSizeOption(sizeHost, "Quarter", PlayerUserConfig.TextureSizeQuarter);
			}

			var compressionHost = _root.Q<VisualElement>("texture-compression-options");
			if (compressionHost != null) {
				AddCompressionOption(compressionHost, "On", true);
				AddCompressionOption(compressionHost, "Off", false);
			}

			var cacheCompressionHost = _root.Q<VisualElement>("cache-compression-options");
			if (cacheCompressionHost != null) {
				AddCacheCompressionOption(cacheCompressionHost, "On", true);
				AddCacheCompressionOption(cacheCompressionHost, "Off", false);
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
			RegisterChip(button);
			return button;
		}

		// Wires an option chip to (re)generate its selected/unselected ink textures on layout and
		// stash them; selection just swaps which one is shown (no per-click texture work).
		private void RegisterChip(Label button)
		{
			button.style.backgroundColor = Color.clear;
			ZeroBorder(button);
			var holder = new ChipTex();
			_chips[button] = holder;
			button.RegisterCallback<GeometryChangedEvent>(evt => {
				var w = Mathf.RoundToInt(evt.newRect.width);
				var h = Mathf.RoundToInt(evt.newRect.height);
				if (w < 4 || h < 4 || (w == holder.W && h == holder.H && holder.A != null)) {
					return;
				}
				holder.W = w;
				holder.H = h;
				var seed = button.text != null ? button.text.GetHashCode() : 0;
				DestroyTex(ref holder.A);
				DestroyTex(ref holder.B);
				// border == fill, so the button is a single uniform colour (no contrasting rim)
				holder.A = HandDrawnInk.Button(w, h, Accent, Accent, seed);        // active
				holder.B = HandDrawnInk.Button(w, h, _ink, _ink, seed ^ 0x5f3a);   // inactive
				ApplyChip(button, holder);
			});
		}

		private void RegisterActionButton(VisualElement button)
		{
			var holder = new ChipTex();
			button.RegisterCallback<GeometryChangedEvent>(evt => {
				var w = Mathf.RoundToInt(evt.newRect.width);
				var h = Mathf.RoundToInt(evt.newRect.height);
				if (w < 4 || h < 4 || (w == holder.W && h == holder.H && holder.A != null)) {
					return;
				}
				holder.W = w;
				holder.H = h;
				DestroyTex(ref holder.A);
				holder.A = HandDrawnInk.Button(w, h, _ink, _ink, 9013);
				button.style.backgroundImage = new StyleBackground(holder.A);
			});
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
				SetChipSelected(button, _config.textureSize == value);
			}
			foreach (var (value, button) in _compressionOptions) {
				SetChipSelected(button, _config.compressTextures == value);
			}
			foreach (var (value, button) in _cacheCompressionOptions) {
				SetChipSelected(button, _config.compressCache == value);
			}
		}

		private void SetChipSelected(Label button, bool selected)
		{
			if (_chips.TryGetValue(button, out var holder) && holder != null) {
				holder.Selected = selected;
				ApplyChip(button, holder);
			}
		}

		// Shows the right texture for the button's state and colours the label to read on it: dark ink
		// on the bright accent (active), cream on the deep ink (inactive). Textures may not exist yet
		// (before first layout) — colours still apply; the image follows on geometry.
		private void ApplyChip(Label button, ChipTex holder)
		{
			var tex = holder.Selected ? holder.A : holder.B;
			if (tex != null) {
				button.style.backgroundImage = new StyleBackground(tex);
			}
			button.style.color = ButtonText;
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

		private static void DestroyTex(ref Texture2D tex)
		{
			if (tex != null) {
				UnityEngine.Object.Destroy(tex);
				tex = null;
			}
		}

		// Per-element texture cache: A is the primary (selected / only) texture, B the unselected one.
		private sealed class ChipTex
		{
			public Texture2D A;
			public Texture2D B;
			public int W, H;
			public bool Selected;
		}
	}
}
