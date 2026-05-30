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
	/// The player's main screen: a horizontal carousel of tables. Each table shows its packaged
	/// screenshot cropped to the table bounds; the selected card is lit (lights-on), the next is
	/// lights-off, and the rest are dark (hdri). Navigating (Left/Right Shift) slides the row and
	/// cross-fades each card's lighting as it advances toward the front.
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

		[Header("Carousel layout / animation")]
		[SerializeField] private float leftMarginPx = 64f;
		[SerializeField] private float cardStepPx = 320f;
		[SerializeField] private int visibleCount = 6;
		[SerializeField] private float scrollLerpSpeed = 10f;
		[SerializeField] private float borderThin = 2f;
		[SerializeField] private float borderThick = 7f;

		[Header("Halftone background")]
		[SerializeField] private Shader halftoneShader;
		[SerializeField] private float bgDotSize = 30f;
		[SerializeField] private float bgZoom = 4f;
		[SerializeField] private float bgAngle = 45f;
		[SerializeField] private float bgEdgeAA = 1.5f;
		[SerializeField, Range(0f, 4f)] private float bgContrast = 1f;
		[SerializeField] private Color bgPaperColor = new(0.91f, 0.875f, 0.83f, 1f);
		[SerializeField] private Color bgInkColor = new(0.10f, 0.06f, 0.09f, 1f);

		private UIDocument _document;
		private PlayerUserConfig _config;
		private VisualElement _screen;
		private VisualElement _carousel;
		private Label _statusLabel;

		private readonly List<TableEntry> _tables = new();
		private readonly List<Card> _cards = new();
		private readonly Dictionary<string, TableShots> _shotsCache = new();

		private int _selectedIndex;
		private float _scrollOffset;
		private bool _launching;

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
			LayoutCards();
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
			LayoutCards();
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
			var authors = meta?.PrimaryAuthors != null && meta.PrimaryAuthors.Count > 0
				? "by " + string.Join(", ", meta.PrimaryAuthors)
				: string.Empty;
			return new TableEntry { Path = file.FullName, Title = title, Sub = sub, Authors = authors };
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
			_carousel = root.Q<VisualElement>("carousel");
			_statusLabel = root.Q<Label>("status-label");

			root.Q<Label>("quit-button")?.RegisterCallback<ClickEvent>(_ => Quit());
			root.Q<Label>("nav-settings")?.RegisterCallback<ClickEvent>(_ => SetStatus("Settings — coming soon."));
			root.Q<Label>("nav-about")?.RegisterCallback<ClickEvent>(_ => SetStatus("About — coming soon."));

			if (_carousel == null) {
				Debug.LogError("MainMenuScreen UXML is missing the 'carousel' element.");
				enabled = false;
			}
		}

		private void BuildCards()
		{
			_carousel.Clear();
			_cards.Clear();
			for (var i = 0; i < _tables.Count; i++) {
				var card = MakeCard();
				card.TableIndex = i;
				var table = _tables[i];
				card.Title.text = table.Title;
				card.Sub.text = table.Sub;
				card.By.text = table.Authors;
				_carousel.Add(card.Root);
				_cards.Add(card);
			}
		}

		private static Card MakeCard()
		{
			var root = new VisualElement();
			root.AddToClassList("card");

			var image = new VisualElement();
			image.AddToClassList("card-image");
			root.Add(image);

			var hdri = NewLayer();
			var off = NewLayer();
			var on = NewLayer();
			image.Add(hdri);
			image.Add(off);
			image.Add(on);

			var labels = new VisualElement();
			labels.AddToClassList("card-labels");
			var title = new Label();
			title.AddToClassList("card-title");
			var sub = new Label();
			sub.AddToClassList("card-sub");
			var by = new Label();
			by.AddToClassList("card-by");
			labels.Add(title);
			labels.Add(sub);
			labels.Add(by);
			root.Add(labels);

			return new Card { Root = root, Image = image, Hdri = hdri, Off = off, On = on, Title = title, Sub = sub, By = by };
		}

		private static VisualElement NewLayer()
		{
			var layer = new VisualElement();
			layer.AddToClassList("card-layer");
			return layer;
		}

		private void LayoutCards()
		{
			for (var i = 0; i < _cards.Count; i++) {
				var card = _cards[i];
				var p = i - _scrollOffset;

				var visible = p > -1.3f && p < visibleCount + 0.6f;
				card.Root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
				if (!visible) {
					continue;
				}

				EnsureShots(i);
				ApplyShots(card, i);

				card.Root.style.translate = new Translate(leftMarginPx + p * cardStepPx, 0f, 0f);

				// Cross-fade hdri (bottom) -> lights-off -> lights-on (top) as the card nears the front.
				card.Off.style.opacity = Mathf.Clamp01(2f - p);
				card.On.style.opacity = Mathf.Clamp01(1f - p);

				// Thicker, whiter border the closer the card is to the front (p = 0).
				var nearness = Mathf.Clamp01(1f - Mathf.Abs(p));
				SetBorder(card.Image, Mathf.Lerp(borderThin, borderThick, nearness),
					Color.Lerp(new Color(1f, 1f, 1f, 0.25f), Color.white, nearness));
			}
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
			_bgMaterial.SetFloat("_Contrast", Mathf.Max(0f, bgContrast));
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
			public string Authors;
			public bool ShotsRequested;
		}

		private sealed class Card
		{
			public VisualElement Root;
			public VisualElement Image;
			public VisualElement Hdri;
			public VisualElement Off;
			public VisualElement On;
			public Label Title;
			public Label Sub;
			public Label By;
			public int TableIndex = -1;
			public bool ShotsApplied;
		}
	}
}
