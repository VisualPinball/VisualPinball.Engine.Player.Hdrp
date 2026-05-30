using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using VisualPinball.Unity;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// The player's main screen. The selected table is shown full-height on the left; its backglass
	/// and title sit top-right; the remaining tables form a smaller, bottom-aligned row to the right.
	/// Navigating (Left/Right Shift) slides the row and animates the cards' size as they move toward
	/// the active (full-height) slot.
	/// </summary>
	[DisallowMultipleComponent]
	[RequireComponent(typeof(UIDocument))]
	public sealed class MainMenuScreen : MonoBehaviour
	{
		[SerializeField] private UnityEvent<string> tableSelected;
		[SerializeField] private Transform tableParent;
		[SerializeField] private int testMinTableCount = 10;
		[SerializeField] private int screenshotWidth = 512;
		[SerializeField] private int startIndex;

		[Header("Layout")]
		[Tooltip("Margin used for screen edges and the gaps between active playfield, backglass and title.")]
		[SerializeField] private float marginMain = 48f;
		[Tooltip("Gap between the inactive table cards.")]
		[SerializeField] private float marginInactive = 20f;
		[Tooltip("How far the bordered image is inset inside each playfield/backglass slot.")]
		[SerializeField] private float tableBorderInset = 20f;
		[SerializeField] private float borderRadius = 10f;
		[SerializeField] private float borderWidth = 2f;
		[SerializeField, Range(0.15f, 0.85f)] private float backglassHeightFraction = 0.42f;
		[SerializeField] private float defaultPlayfieldAspect = 0.55f;
		[SerializeField] private float defaultBackglassAspect = 1.4f;
		[SerializeField] private float scrollLerpSpeed = 10f;

		[Header("Halftone background")]
		[SerializeField] private Shader halftoneShader;
		[SerializeField] private float bgDotSize = 30f;
		[SerializeField] private float bgZoom = 4f;
		[SerializeField] private float bgAngle = 45f;
		[SerializeField] private float bgEdgeAA = 1.5f;
		[SerializeField] private Color bgPaperColor = new(0.91f, 0.875f, 0.83f, 1f);
		[SerializeField] private Color bgInkColor = new(0.10f, 0.06f, 0.09f, 1f);

		private UIDocument _document;
		private PlayerUserConfig _config;
		private VisualElement _screen;
		private VisualElement _stage;
		private VisualElement _backglass;
		private VisualElement _backglassImage;
		private VisualElement _titleBlock;
		private Label _title;
		private Label _titleSub;
		private Label _statusLabel;
		private VisualElement _topSeparator;

		private readonly List<TableEntry> _tables = new();
		private readonly List<Card> _cards = new();
		private readonly Dictionary<string, TableShots> _shotsCache = new();

		private int _selectedIndex;
		private float _scrollOffset;
		private bool _launching;
		private int _displayedActiveIndex = -1;

		private Material _bgMaterial;
		private RenderTexture _bgRT;

		private void Awake()
		{
			Application.runInBackground = true;
			_document = GetComponent<UIDocument>();
			EnsurePanelSettings();
			_config = PlayerUserConfigStore.Load();
		}

		private void Start()
		{
			BindDocument();
			LoadTables();
			BuildCards();
			_selectedIndex = _tables.Count > 0 ? Mathf.Clamp(startIndex, 0, _tables.Count - 1) : 0;
			_scrollOffset = _selectedIndex;
			Layout();
			UpdateBackground();
		}

		private void OnDestroy()
		{
			foreach (var shots in _shotsCache.Values) {
				shots?.Dispose();
			}
			_shotsCache.Clear();

			if (_bgRT != null) {
				_bgRT.Release();
				UnityEngine.Object.Destroy(_bgRT);
				_bgRT = null;
			}
			if (_bgMaterial != null) {
				UnityEngine.Object.Destroy(_bgMaterial);
				_bgMaterial = null;
			}
		}

		private void Update()
		{
			if (_tables.Count == 0) {
				return;
			}
			HandleInput();
			_scrollOffset = Mathf.Lerp(_scrollOffset, _selectedIndex, 1f - Mathf.Exp(-scrollLerpSpeed * Time.deltaTime));
			if (Mathf.Abs(_scrollOffset - _selectedIndex) < 0.0005f) {
				_scrollOffset = _selectedIndex;
			}
			Layout();
			UpdateBackground();
		}

		private void HandleInput()
		{
			if (_launching) {
				return;
			}
			// The player project uses the Input System package (legacy UnityEngine.Input is disabled).
			var keyboard = Keyboard.current;
			if (keyboard == null) {
				return;
			}
			if (keyboard.rightShiftKey.wasPressedThisFrame) {
				_selectedIndex = Mathf.Min(_tables.Count - 1, _selectedIndex + 1);
			} else if (keyboard.leftShiftKey.wasPressedThisFrame) {
				_selectedIndex = Mathf.Max(0, _selectedIndex - 1);
			} else if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame) {
				LaunchSelected();
			}
		}

		// ---------- data ----------

		private void LoadTables()
		{
			_tables.Clear();
			var folder = _config?.tableFolderPath;
			var real = new List<TableEntry>();

			if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)) {
				string[] paths;
				try {
					paths = Directory.EnumerateFiles(folder, "*.vpe", SearchOption.TopDirectoryOnly).ToArray();
				} catch {
					paths = Array.Empty<string>();
				}

				var files = paths.Select(p => new FileInfo(p)).Where(f => f.Exists).ToArray();
				var metadata = VpeTableMetadataReader.ReadMany(files);
				foreach (var file in files) {
					metadata.TryGetValue(file.FullName, out var meta);
					real.Add(BuildEntry(file, meta));
				}
				real.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Title, b.Title));
			}

			if (real.Count == 0) {
				SetStatus(string.IsNullOrWhiteSpace(folder)
					? "No table folder configured."
					: $"No .vpe tables found in {folder}.");
				return;
			}

			_tables.AddRange(real);
			// Test harness: duplicate (cycling) until we have at least testMinTableCount cards.
			for (var i = 0; _tables.Count < testMinTableCount; i++) {
				_tables.Add(real[i % real.Count]);
			}
			SetStatus(string.Empty);
		}

		private static TableEntry BuildEntry(FileInfo file, VpeTableMetadataSummary meta)
		{
			var title = string.IsNullOrWhiteSpace(meta?.Title) ? Path.GetFileNameWithoutExtension(file.Name) : meta.Title;
			var manufacturer = string.IsNullOrWhiteSpace(meta?.Manufacturer) ? string.Empty : meta.Manufacturer;
			var year = meta?.OriginalReleaseYear?.ToString() ?? string.Empty;
			var sub = $"{manufacturer} {year}".Trim();
			var abbr = !string.IsNullOrWhiteSpace(meta?.Abbreviation)
				? meta.Abbreviation.Trim()
				: FallbackAbbreviation(title);
			return new TableEntry { Path = file.FullName, Title = title, Sub = sub, Abbreviation = abbr };
		}

		private static string FallbackAbbreviation(string title)
		{
			if (string.IsNullOrWhiteSpace(title)) {
				return "?";
			}
			var trimmed = title.Trim();
			return (trimmed.Length <= 6 ? trimmed : trimmed.Substring(0, 6)).ToUpperInvariant();
		}

		// ---------- UI ----------

		private void EnsurePanelSettings()
		{
			if (_document.panelSettings != null) {
				return;
			}
			var panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
			panelSettings.name = "Runtime Player Panel Settings";
			panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
			panelSettings.referenceResolution = new Vector2Int(1920, 1080);
			panelSettings.match = 0.5f;
			_document.panelSettings = panelSettings;
		}

		private void BindDocument()
		{
			var root = _document.rootVisualElement;
			_screen = root.Q<VisualElement>("main-menu-screen") ?? root;
			_screen.style.backgroundColor = bgPaperColor;

			_stage = root.Q<VisualElement>("stage");
			_backglass = root.Q<VisualElement>("backglass");
			_backglassImage = root.Q<VisualElement>("backglass-image");
			_titleBlock = root.Q<VisualElement>("title-block");
			_title = root.Q<Label>("title");
			_titleSub = root.Q<Label>("title-sub");
			_statusLabel = root.Q<Label>("status-label");
			_topSeparator = root.Q<VisualElement>("top-separator");

			// bg ink color drives the top bar and all borders
			if (_topSeparator != null) {
				_topSeparator.style.backgroundColor = bgInkColor;
			}
			ApplyNavColor(root.Q<Label>("nav-games"), true);
			ApplyNavColor(root.Q<Label>("nav-settings"), false);
			ApplyNavColor(root.Q<Label>("nav-about"), false);
			ApplyNavColor(root.Q<Label>("nav-quit"), false);
			StyleFrameInner(_backglassImage);

			root.Q<Label>("nav-quit")?.RegisterCallback<ClickEvent>(_ => Quit());
			root.Q<Label>("nav-settings")?.RegisterCallback<ClickEvent>(_ => SetStatus("Settings — coming soon."));
			root.Q<Label>("nav-about")?.RegisterCallback<ClickEvent>(_ => SetStatus("About — coming soon."));

			if (_stage == null) {
				Debug.LogError("MainMenuScreen UXML is missing the 'stage' element.");
				enabled = false;
			}
		}

		private void ApplyNavColor(Label label, bool active)
		{
			if (label != null) {
				label.style.color = active ? Color.white : bgInkColor;
			}
		}

		private void BuildCards()
		{
			foreach (var card in _cards) {
				card.Root.RemoveFromHierarchy();
			}
			_cards.Clear();
			if (_stage == null) {
				return;
			}
			for (var i = 0; i < _tables.Count; i++) {
				var card = MakeCard();
				card.TableIndex = i;
				card.Abbr.text = _tables[i].Abbreviation;
				_stage.Add(card.Root);
				_cards.Add(card);
			}
		}

		private Card MakeCard()
		{
			var root = new VisualElement();
			root.AddToClassList("frame");

			var inner = new VisualElement();
			inner.AddToClassList("frame-inner");
			StyleFrameInner(inner);
			root.Add(inner);

			var hdri = NewLayer();
			var off = NewLayer();
			var on = NewLayer();
			inner.Add(hdri);
			inner.Add(off);
			inner.Add(on);

			var abbr = new Label();
			abbr.AddToClassList("card-abbr");
			inner.Add(abbr);

			return new Card { Root = root, Inner = inner, Hdri = hdri, Off = off, On = on, Abbr = abbr };
		}

		private static VisualElement NewLayer()
		{
			var layer = new VisualElement();
			layer.AddToClassList("frame-layer");
			return layer;
		}

		// Inset the bordered image inside its slot, and style the border (bg ink color) + radius.
		private void StyleFrameInner(VisualElement inner)
		{
			if (inner == null) {
				return;
			}
			inner.style.left = tableBorderInset;
			inner.style.top = tableBorderInset;
			inner.style.right = tableBorderInset;
			inner.style.bottom = tableBorderInset;
			SetBorder(inner, borderWidth, bgInkColor);
			SetRadius(inner, borderRadius);
		}

		// ---------- layout ----------

		private void Layout()
		{
			if (_stage == null) {
				return;
			}
			var h = _stage.resolvedStyle.height;
			var w = _stage.resolvedStyle.width;
			if (h < 1f || w < 1f) {
				return; // not laid out yet
			}

			EnsureShots(_selectedIndex);
			UpdateActiveInfo();

			var inset = tableBorderInset;
			var gap = marginMain;
			var aspect = PlayfieldAspect();

			// active slot is full content height; its width follows the playfield aspect (+ inset).
			var activeSlotW = Mathf.Max(1f, h - 2f * inset) * aspect + 2f * inset;
			var rowLeft = gap + activeSlotW + gap;

			// backglass: fixed height, width from the image aspect; top-left of the right column.
			var bgSlotH = h * backglassHeightFraction;
			var bgSlotW = Mathf.Max(1f, bgSlotH - 2f * inset) * BackglassAspect() + 2f * inset;
			SetRect(_backglass, rowLeft, 0f, bgSlotW, bgSlotH);

			// title block: right of the backglass, top-aligned with the backglass image.
			if (_titleBlock != null) {
				var titleLeft = rowLeft + bgSlotW + gap;
				_titleBlock.style.left = titleLeft;
				_titleBlock.style.top = inset;
				_titleBlock.style.width = Mathf.Max(0f, w - titleLeft - gap);
			}

			// inactive cards fill the space below the backglass, bottom-aligned with the active card.
			var inactiveSlotH = Mathf.Max(2f * inset + 1f, h - bgSlotH - gap);
			var inactiveSlotW = Mathf.Max(1f, inactiveSlotH - 2f * inset) * aspect + 2f * inset;
			var inactiveStep = inactiveSlotW + marginInactive;

			for (var i = 0; i < _cards.Count; i++) {
				var card = _cards[i];
				var p = i - _scrollOffset;
				var near = Mathf.Clamp01(1f - Mathf.Abs(p)); // 1 at the active slot, 0 once inactive

				var slotH = Mathf.Lerp(inactiveSlotH, h, near);
				var slotW = Mathf.Max(1f, slotH - 2f * inset) * aspect + 2f * inset;
				var x = p <= 1f
					? gap + p * (activeSlotW + gap)
					: rowLeft + (p - 1f) * inactiveStep;
				var top = h - slotH; // bottom-aligned

				var visible = x + slotW > -8f && x < w + 8f;
				card.Root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
				if (!visible) {
					continue;
				}

				EnsureShots(i);
				ApplyShots(card, i);
				SetRect(card.Root, x, top, slotW, slotH);

				// cross-fade hdri (bottom) -> lights-off -> lights-on (top) toward the active slot.
				card.Off.style.opacity = Mathf.Clamp01(2f - p);
				card.On.style.opacity = Mathf.Clamp01(1f - p);

				// abbreviation only shows on inactive cards.
				card.Abbr.style.opacity = 1f - near;
			}
		}

		private void UpdateActiveInfo()
		{
			if (_tables.Count == 0 || _displayedActiveIndex == _selectedIndex) {
				return;
			}
			_displayedActiveIndex = _selectedIndex;
			var table = _tables[_selectedIndex];
			if (_title != null) {
				_title.text = table.Title;
			}
			if (_titleSub != null) {
				_titleSub.text = table.Sub;
			}
			if (_backglassImage != null) {
				_shotsCache.TryGetValue(table.Path, out var shots);
				if (shots != null && shots.Backglass != null) {
					_backglassImage.style.backgroundImage = new StyleBackground(shots.Backglass);
				} else {
					_backglassImage.style.backgroundImage = StyleKeyword.None;
				}
			}
		}

		private float PlayfieldAspect()
		{
			if (_tables.Count > 0 && _shotsCache.TryGetValue(_tables[_selectedIndex].Path, out var shots) && shots != null) {
				var tex = shots.LightsOn != null ? shots.LightsOn : (shots.LightsOff != null ? shots.LightsOff : shots.Hdri);
				if (tex != null && tex.height > 0) {
					return (float)tex.width / tex.height;
				}
			}
			return defaultPlayfieldAspect;
		}

		private float BackglassAspect()
		{
			if (_tables.Count > 0 && _shotsCache.TryGetValue(_tables[_selectedIndex].Path, out var shots)
				&& shots != null && shots.Backglass != null && shots.Backglass.height > 0) {
				return (float)shots.Backglass.width / shots.Backglass.height;
			}
			return defaultBackglassAspect;
		}

		private void EnsureShots(int tableIndex)
		{
			var table = _tables[tableIndex];
			if (table.ShotsRequested) {
				return;
			}
			table.ShotsRequested = true;
			if (!_shotsCache.ContainsKey(table.Path)) {
				_shotsCache[table.Path] = TableScreenshotLoader.Load(table.Path, screenshotWidth);
			}
		}

		private void ApplyShots(Card card, int tableIndex)
		{
			if (card.ShotsApplied) {
				return;
			}
			if (!_shotsCache.TryGetValue(_tables[tableIndex].Path, out var shots) || shots == null) {
				return;
			}
			SetLayer(card.Hdri, shots.Hdri);
			SetLayer(card.Off, shots.LightsOff != null ? shots.LightsOff : shots.Hdri);
			SetLayer(card.On, shots.LightsOn != null ? shots.LightsOn : (shots.LightsOff != null ? shots.LightsOff : shots.Hdri));
			card.ShotsApplied = true;
		}

		private static void SetLayer(VisualElement layer, Texture2D tex)
		{
			if (tex != null) {
				layer.style.backgroundImage = new StyleBackground(tex);
			}
		}

		private static void SetRect(VisualElement element, float left, float top, float width, float height)
		{
			if (element == null) {
				return;
			}
			element.style.left = left;
			element.style.top = top;
			element.style.width = width;
			element.style.height = height;
		}

		private static void SetBorder(VisualElement element, float width, Color color)
		{
			element.style.borderTopWidth = width;
			element.style.borderBottomWidth = width;
			element.style.borderLeftWidth = width;
			element.style.borderRightWidth = width;
			element.style.borderTopColor = color;
			element.style.borderBottomColor = color;
			element.style.borderLeftColor = color;
			element.style.borderRightColor = color;
		}

		private static void SetRadius(VisualElement element, float radius)
		{
			element.style.borderTopLeftRadius = radius;
			element.style.borderTopRightRadius = radius;
			element.style.borderBottomLeftRadius = radius;
			element.style.borderBottomRightRadius = radius;
		}

		// ---------- halftone background ----------

		private void UpdateBackground()
		{
			if (_screen == null || _tables.Count == 0 || !EnsureBgResources()) {
				return;
			}
			if (!_shotsCache.TryGetValue(_tables[_selectedIndex].Path, out var shots) || shots == null) {
				return;
			}
			var source = shots.LightsOff != null ? shots.LightsOff : (shots.Hdri != null ? shots.Hdri : shots.LightsOn);
			if (source == null) {
				return;
			}

			_bgMaterial.SetFloat("_DotSize", Mathf.Max(2f, bgDotSize));
			_bgMaterial.SetFloat("_Angle", bgAngle);
			_bgMaterial.SetFloat("_Zoom", Mathf.Max(0.01f, bgZoom));
			_bgMaterial.SetFloat("_EdgeAA", Mathf.Max(0.01f, bgEdgeAA));
			_bgMaterial.SetColor("_PaperColor", bgPaperColor);
			_bgMaterial.SetColor("_InkColor", bgInkColor);
			_bgMaterial.SetFloat("_TexAspect", source.height > 0 ? (float)source.width / source.height : 1f);
			_bgMaterial.SetVector("_Resolution", new Vector4(_bgRT.width, _bgRT.height, 0f, 0f));
			Graphics.Blit(source, _bgRT, _bgMaterial);
		}

		private bool EnsureBgResources()
		{
			if (_bgMaterial == null) {
				var shader = halftoneShader != null ? halftoneShader : Shader.Find("VPE/ColorHalftone");
				if (shader == null) {
					return false;
				}
				_bgMaterial = new Material(shader) { name = "HalftoneBG (runtime)" };
			}

			var w = Mathf.Clamp(Screen.width, 16, 2560);
			var h = Mathf.Clamp(Screen.height, 16, 1440);
			if (_bgRT == null || _bgRT.width != w || _bgRT.height != h) {
				if (_bgRT != null) {
					_bgRT.Release();
					UnityEngine.Object.Destroy(_bgRT);
				}
				_bgRT = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) {
					name = "HalftoneBG",
					wrapMode = TextureWrapMode.Clamp,
				};
				_bgRT.Create();
				_screen.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_bgRT));
			}
			return true;
		}

		// ---------- launch ----------

		private void LaunchSelected()
		{
			if (_launching || _tables.Count == 0) {
				return;
			}
			_ = LaunchAsync(_tables[_selectedIndex].Path);
		}

		private async Task LaunchAsync(string path)
		{
			if (!File.Exists(path)) {
				SetStatus("Table no longer exists.");
				return;
			}

			_launching = true;
			SetStatus("Loading table…");
			try {
				tableSelected?.Invoke(path);
				var reader = new RuntimePackageReader(path);
				await reader.ImportIntoScene(tableParent, null);
				_document.rootVisualElement.style.display = DisplayStyle.None;
				enabled = false;
			} catch (Exception exception) {
				Debug.LogError($"Failed to load table {path}: {exception}");
				SetStatus($"Failed to load table: {exception.Message}");
				_launching = false;
			}
		}

		private void Quit()
		{
#if UNITY_EDITOR
			UnityEditor.EditorApplication.isPlaying = false;
#else
			Application.Quit();
#endif
		}

		private void SetStatus(string status)
		{
			if (_statusLabel != null) {
				_statusLabel.text = status;
			}
		}

		private sealed class TableEntry
		{
			public string Path;
			public string Title;
			public string Sub;
			public string Abbreviation;
			public bool ShotsRequested;
		}

		private sealed class Card
		{
			public VisualElement Root;
			public VisualElement Inner;
			public VisualElement Hdri;
			public VisualElement Off;
			public VisualElement On;
			public Label Abbr;
			public int TableIndex = -1;
			public bool ShotsApplied;
		}
	}
}
