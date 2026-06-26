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
using VisualPinball.Unity.Simulation;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// The player's main screen. The selected table is shown full-height on the left; its backglass
	/// and title sit top-right; the remaining tables form a smaller, bottom-aligned row to the right.
	/// Navigating (Left/Right Shift) slides the row and animates the cards' size; the halftone
	/// background slides (old out one side, new in the other). Every image keeps its source aspect.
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
		[Tooltip("Open the Settings section immediately on start (editor/testing aid).")]
		[SerializeField] private bool openSettingsOnStart;

		[Header("Layout")]
		[Tooltip("Margin for screen edges (incl. top/bottom) and the gaps between active playfield, backglass and title.")]
		[SerializeField] private float marginMain = 48f;
		[Tooltip("Gap between the inactive table cards.")]
		[SerializeField] private float marginInactive = 20f;
		[SerializeField] private float borderWidth = 2f;
		[SerializeField] private float borderRadius = 10f;
		[SerializeField, Range(0.15f, 0.85f)] private float backglassHeightFraction = 0.42f;
		[SerializeField] private float scrollLerpSpeed = 10f;
		[Tooltip("How fast the active table fades from hdri to lights-on.")]
		[SerializeField] private float lightUpSpeed = 6f;
		[Tooltip("Delay (seconds) from the start of a navigation before the lights-on blend begins.")]
		[SerializeField] private float blendDelay = 0.3f;

		[Header("Halftone background")]
		[SerializeField] private Shader halftoneShader;
		[SerializeField] private float bgDotSize = 30f;
		[SerializeField] private float bgZoom = 4f;
		[SerializeField] private float bgAngle = 45f;
		[SerializeField] private float bgEdgeAA = 1.5f;
		[SerializeField] private Color bgPaperColor = new(0.91f, 0.875f, 0.83f, 1f);
		[SerializeField] private Color bgInkColor = new(0.10f, 0.06f, 0.09f, 1f);

		[Header("Menu UI Style (live-tweakable in Play mode)")]
		[SerializeField] private Color cardPaperColor = new(0.93f, 0.90f, 0.83f);
		[SerializeField] private Color accentColor = new(1f, 0.40f, 0f);
		[SerializeField] private Color buttonTextColor = new(0.98f, 0.97f, 0.94f);
		[SerializeField] private Color arrowColor = new(0.92f, 0.90f, 0.84f);
		[SerializeField] private float buttonRoughness = 1.2f;
		[SerializeField] private float buttonWave = 18f;
		[SerializeField] private float buttonRadius = 6f;
		[SerializeField] private float panelRoughness = 2f;
		[SerializeField] private float panelWave = 40f;
		[SerializeField] private float panelBorder = 2.5f;
		[SerializeField] private float panelRadius = 6f;
		[SerializeField] private float separatorThickness = 2.5f;
		[SerializeField] private float separatorRoughness = 1.2f;
		[SerializeField] private float arrowRoughness = 2f;
		[SerializeField] private float tabAnimSeconds = 0.28f;

		private readonly MenuInkStyle _inkStyle = new();
		private readonly Dictionary<Label, bool> _navSelected = new();
		private readonly List<Label> _navInkButtons = new();
		private Label _backArrow;
		private VisualElement _topNav;
		// directional navigation (driven by the bound flipper/start/exit keys)
		private readonly Label[] _topNavItems = new Label[4]; // Games, Settings, About, Quit
		private int _topNavIndex;
		private MenuNavInput _navInput;
		private bool _navEngaged; // becomes true once the user drives the menu with the bound keys
		private readonly HashSet<MenuNavInput.Nav> _navPressed = new();
		private VisualElement _aboutScreen;
		private Label _aboutText;
		private VisualElement _topRing;   // frames the active top-nav item
		private VisualElement _focusRing; // frames the focused settings tab/option

		// in-game pause menu
		private bool _inGame;  // a table is running (this screen stays enabled to catch the exit-table key)
		private bool _paused;  // the pause dialog is open
		private VisualPinball.Unity.Simulation.SimulationThreadComponent _pauseSim;
		// Root GameObject returned by ImportIntoScene for the running table — the handle we destroy on
		// exit. (tableParent is unassigned, so the table sits at the scene root; sweeping tableParent's
		// children destroys nothing, which leaked every launched table.)
		private GameObject _loadedTable;
		private VisualElement _pauseScreen;
		private VisualElement _pauseBg;
		private VisualElement _pauseDialog;
		private VisualElement _pauseButtonsHost;
		private Label _pauseTitle;
		private readonly Label[] _pauseButtons = new Label[4]; // Exit Table, Continue, Table Settings, Settings
		private int _pauseOption = 1;
		private bool _pauseSettingsOpen; // the full Settings screen is open over the paused game
		private RenderTexture _gameShotRt;
		private RenderTexture _pauseRt;
		private int _styleHash = int.MinValue;

		private UIDocument _document;
		private PlayerUserConfig _config;
		private VisualElement _screen;
		private VisualElement _bgA;
		private VisualElement _bgB;
		private VisualElement _stage;
		private InfoGroup _infoA;
		private InfoGroup _infoB;
		private bool _infoCurIsA = true;
		private Label _statusLabel;
		private Label _navGames;
		private Label _navSettings;
		private SettingsScreen _settingsScreen;
		private bool _settingsOpen;
		private VisualElement _loadingOverlay;
		private VisualElement _loadingCard;
		private Label _loadingTitle;
		private VisualElement _loadingBarFill;
		private Label _loadingMessage;
		private Label _loadingPercent;
		private VisualElement _emptyState;
		private Label _emptyTitle;
		private Label _emptyMessage;
		private TextField _emptyPathField;
		private Button _emptyChooseButton;
		private Button _emptyReloadButton;
		private Label _emptyNote;

		private readonly List<TableEntry> _tables = new();
		private readonly List<Card> _cards = new();
		private readonly Dictionary<string, TableShots> _shotsCache = new();
		// Bumped on every table-list rebuild (and teardown); async thumbnail loads carry the generation
		// they started in and discard themselves if it no longer matches.
		private int _shotsGeneration;
		private bool _destroyed;

		// reused per-frame layout scratch (sized to the card count)
		private float[] _cumX = Array.Empty<float>();
		private float[] _cardH = Array.Empty<float>();
		private float[] _cardW = Array.Empty<float>();
		private float[] _cardLight = Array.Empty<float>();

		private int _selectedIndex;
		private float _scrollOffset;
		private bool _launching;
		private int _displayedActiveIndex = -1;
		private float _timeSinceNav;

		private Material _bgMaterial;
		private RenderTexture _rtA;
		private RenderTexture _rtB;
		private bool _curIsA = true;
		private float _slideDir;

		private void Awake()
		{
			Application.runInBackground = true;
			_document = GetComponent<UIDocument>();
			EnsurePanelSettings();
			_config = PlayerUserConfigStore.Load();
			_config.ApplyCookSettings();
			_config.ApplyGraphics();
			ApplyInputBindings();
			// Resolve the thumbnail cache dir on the main thread (Application.* isn't safe off-thread).
			TableThumbnailCache.Initialize();
		}

		// Pushes the user's custom key bindings to the native input thread. Picked up the next time a
		// table starts polling (StartPolling reads ConfiguredBindings); running tables are unaffected.
		private void ApplyInputBindings()
		{
			NativeInputManager.ConfiguredBindings = InputBindingCatalog.BuildBindingList(_config);
			_navInput ??= new MenuNavInput();
			_navInput.Configure(_config); // menu navigation uses the same bound keys
		}

		private void Start()
		{
			BindDocument();
			RefreshTables();
			if (openSettingsOnStart) {
				ShowSection(settings: true);
			}
		}

		// Opens the Settings section (public so it can be driven from a menu button, event or test).
		public void OpenSettings()
		{
			ShowSection(settings: true);
		}

		// Reloads the table list from the configured folder and rebuilds the carousel. Safe to call
		// again after the table folder changes (empty-state / settings).
		private void RefreshTables()
		{
			// Invalidate any in-flight async thumbnail loads from the previous list.
			_shotsGeneration++;
			foreach (var shots in _shotsCache.Values) {
				shots?.Dispose();
			}
			_shotsCache.Clear();
			_displayedActiveIndex = -1;

			LoadTables();
			BuildCards();
			_selectedIndex = _tables.Count > 0 ? Mathf.Clamp(startIndex, 0, _tables.Count - 1) : 0;
			_scrollOffset = _selectedIndex;
			UpdateEmptyState();
			if (_tables.Count > 0) {
				Layout();
				UpdateBackground();
				PositionBgLayers();
			}
		}

		private void OnDestroy()
		{
			_destroyed = true;
			_shotsGeneration++;
			foreach (var shots in _shotsCache.Values) {
				shots?.Dispose();
			}
			_shotsCache.Clear();
			ReleaseRT(ref _rtA);
			ReleaseRT(ref _rtB);
			if (_bgMaterial != null) {
				UnityEngine.Object.Destroy(_bgMaterial);
				_bgMaterial = null;
			}
		}

		private void Update()
		{
			// pick up any live edits to the menu UI style fields (cheap; guarded by a hash)
			ApplyInkStyle(initial: false);

			// Gate native (gameplay) input on window focus so background key presses don't reach the game.
			NativeInputManager.AppFocused = Application.isFocused;

			if (_inGame) {
				// A table is running: only watch for the exit-table key (and drive the pause dialog).
				UpdateInGame();
				UpdateNavRing();
				return;
			}

			PollNavigation();
			UpdateNavRing();

			if (_settingsOpen) {
				// keep the halftone backdrop alive behind the settings panel
				UpdateBackground();
				PositionBgLayers();
				return;
			}
			if (_topNavIndex >= 2) {
				// About / Quit placeholder: just keep the backdrop alive
				UpdateBackground();
				PositionBgLayers();
				return;
			}
			// Games (carousel). While a table is importing, freeze the carousel: per-frame layout and the
			// halftone blit would otherwise compete with the import for main-thread and GPU time.
			if (_tables.Count == 0 || _launching) {
				return;
			}
			_timeSinceNav += Time.deltaTime;
			_scrollOffset = Mathf.Lerp(_scrollOffset, _selectedIndex, 1f - Mathf.Exp(-scrollLerpSpeed * Time.deltaTime));
			if (Mathf.Abs(_scrollOffset - _selectedIndex) < 0.0005f) {
				_scrollOffset = _selectedIndex;
			}
			Layout();
			UpdateBackground();
			PositionBgLayers();
		}

		// Polls the bound nav keys and drives the menu: upper flippers cycle the top section; Left/Right +
		// Start + Exit drive the active section (carousel / settings tabs+options / quit confirm).
		private void PollNavigation()
		{
			if (_navInput == null || _launching) {
				return;
			}
			// While the Keys screen is listening for a rebind, swallow nav so the pressed key only rebinds.
			if (_settingsScreen != null && _settingsScreen.IsCapturingKey) {
				_navInput.Poll(_navPressed);
				return;
			}
			_navInput.Poll(_navPressed);
			if (_navPressed.Count == 0) {
				return;
			}
			_navEngaged = true;
			if (_settingsOpen && _settingsScreen != null && !_settingsScreen.IsNavActive) {
				_settingsScreen.BeginNav(); // user engaged nav while Settings was open (e.g. opened by mouse)
			}

			// upper flippers always cycle the top section (Games / Settings / About / Quit)
			if (_navPressed.Contains(MenuNavInput.Nav.UpperLeft)) {
				SetTopSection(_topNavIndex - 1);
			}
			if (_navPressed.Contains(MenuNavInput.Nav.UpperRight)) {
				SetTopSection(_topNavIndex + 1);
			}

			if (_settingsOpen) {
				if (_navPressed.Contains(MenuNavInput.Nav.Left)) _settingsScreen.NavLeft();
				if (_navPressed.Contains(MenuNavInput.Nav.Right)) _settingsScreen.NavRight();
				if (_navPressed.Contains(MenuNavInput.Nav.Select)) _settingsScreen.NavSelect();
				if (_navPressed.Contains(MenuNavInput.Nav.Back) && _settingsScreen.NavBack()) {
					SetTopSection(0); // backed out of the tabs -> return to Games
				}
			} else if (_topNavIndex == 3) { // Quit
				if (_navPressed.Contains(MenuNavInput.Nav.Select)) Quit();
				else if (_navPressed.Contains(MenuNavInput.Nav.Back)) SetTopSection(0);
			} else if (_topNavIndex == 2) { // About
				if (_navPressed.Contains(MenuNavInput.Nav.Back) || _navPressed.Contains(MenuNavInput.Nav.Select)) SetTopSection(0);
			} else if (_tables.Count > 0) { // Games (carousel)
				if (_navPressed.Contains(MenuNavInput.Nav.Right)) _selectedIndex = Mathf.Min(_tables.Count - 1, _selectedIndex + 1);
				if (_navPressed.Contains(MenuNavInput.Nav.Left)) _selectedIndex = Mathf.Max(0, _selectedIndex - 1);
				if (_navPressed.Contains(MenuNavInput.Nav.Select)) LaunchSelected();
			}

			_topNav?.MarkDirtyRepaint();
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
				// Messaging is handled by the empty-state panel (UpdateEmptyState).
				return;
			}

			_tables.AddRange(real);
			// Test harness: duplicate (cycling) until we have at least testMinTableCount cards.
			for (var i = 0; _tables.Count < testMinTableCount; i++) {
				_tables.Add(real[i % real.Count]);
			}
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
			return new TableEntry {
				Path = file.FullName, Title = title, Sub = sub, Abbreviation = abbr,
				Aspect = meta?.ScreenshotAspectRatio ?? 0f,
			};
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

			_bgA = root.Q<VisualElement>("bg-layer-a");
			_bgB = root.Q<VisualElement>("bg-layer-b");
			_stage = root.Q<VisualElement>("stage");
			_infoA = BindInfoGroup(root, "info-a", "backglass-a", "title-a", "title-a-text", "title-a-sub");
			_infoB = BindInfoGroup(root, "info-b", "backglass-b", "title-b", "title-b-text", "title-b-sub");
			_statusLabel = root.Q<Label>("status-label");

			// no solid top bar anymore — the nav items are ink buttons sitting on the halftone
			ApplyInkStyle(initial: true);
			var topNav = root.Q<VisualElement>("top-nav");
			if (topNav != null) {
				topNav.style.backgroundColor = Color.clear;
			}
			_navGames = root.Q<Label>("nav-games");
			_navSettings = root.Q<Label>("nav-settings");
			var navAbout = root.Q<Label>("nav-about");
			var navQuit = root.Q<Label>("nav-quit");
			StyleNavButton(_navGames, active: true);
			StyleNavButton(_navSettings, active: false);
			StyleNavButton(navAbout, active: false);
			StyleNavButton(navQuit, active: false);
			_topNavItems[0] = _navGames;
			_topNavItems[1] = _navSettings;
			_topNavItems[2] = navAbout;
			_topNavItems[3] = navQuit;
			RegisterNavContainer(topNav);

			_navGames?.RegisterCallback<ClickEvent>(_ => SetTopSection(0));
			_navSettings?.RegisterCallback<ClickEvent>(_ => SetTopSection(1));
			navAbout?.RegisterCallback<ClickEvent>(_ => SetTopSection(2));
			navQuit?.RegisterCallback<ClickEvent>(_ => Quit());

			_aboutScreen = root.Q<VisualElement>("about-screen");
			_aboutText = root.Q<Label>("about-text");
			BuildNavRings(root);
			BuildPauseMenu(root);
			CreatePerfOverlay();

			_settingsScreen = new SettingsScreen(root.Q<VisualElement>("settings-screen"), _config, _inkStyle, RefreshTables, ApplyInputBindings);
			// up-arrow returns from settings to the carousel — or, when opened from the pause menu, to the
			// pause dialog
			var backArrow = root.Q<Label>("settings-back-arrow");
			backArrow?.RegisterCallback<ClickEvent>(_ => {
				if (_pauseSettingsOpen) {
					ClosePauseSettings();
				} else {
					ShowSection(settings: false);
				}
			});
			RegisterArrow(backArrow);

			BindLoadingOverlay(root);
			BindEmptyState(root);

			if (_stage == null) {
				Debug.LogError("MainMenuScreen UXML is missing the 'stage' element.");
				enabled = false;
			}
		}

		// Switches between the table carousel and the settings section. The halftone background
		// keeps animating behind both.
		private void ShowSection(bool settings) => SetTopSection(settings ? 1 : 0);

		// Master top-section switch (Games / Settings / About / Quit), used by both mouse clicks and the
		// upper-flipper cycle. Wraps the index, toggles the right screen, and moves the nav highlight.
		private void SetTopSection(int index)
		{
			if (_launching) {
				return;
			}
			index = (index % 4 + 4) % 4;
			_topNavIndex = index;
			bool games = index == 0, settings = index == 1, about = index == 2, quit = index == 3;
			bool placeholder = about || quit; // About + Quit share the centered placeholder card

			_settingsOpen = settings;
			if (settings) {
				_settingsScreen?.Show();
			} else {
				_settingsScreen?.Hide();
			}
			if (_stage != null) {
				_stage.style.display = games ? DisplayStyle.Flex : DisplayStyle.None;
			}
			if (_aboutScreen != null) {
				_aboutScreen.style.display = placeholder ? DisplayStyle.Flex : DisplayStyle.None;
			}
			if (placeholder && _aboutText != null) {
				_aboutText.text = about
					? "Visual Pinball Engine\nPlayer\n\nAbout — coming soon."
					: "Quit the player?\n\nPress Start to confirm.";
			}
			if (games) {
				UpdateEmptyState();
			} else if (_emptyState != null) {
				_emptyState.style.display = DisplayStyle.None;
			}

			for (var i = 0; i < _topNavItems.Length; i++) {
				SetNavActive(_topNavItems[i], i == index);
			}

			if (settings && _navEngaged) {
				_settingsScreen?.BeginNav();
			} else {
				_settingsScreen?.EndNav();
			}
		}

		// ---------- empty state ----------

		private void BindEmptyState(VisualElement root)
		{
			_emptyState = root.Q<VisualElement>("empty-state");
			_emptyTitle = root.Q<Label>("empty-title");
			_emptyMessage = root.Q<Label>("empty-message");
			_emptyPathField = root.Q<TextField>("empty-path-field");
			_emptyChooseButton = root.Q<Button>("empty-choose-button");
			_emptyReloadButton = root.Q<Button>("empty-reload-button");
			_emptyNote = root.Q<Label>("empty-note");
			if (_emptyState == null) {
				return;
			}

			var fg = ForegroundColor();
			var card = _emptyState.Q<VisualElement>("empty-card");
			if (card != null) {
				card.style.backgroundColor = bgPaperColor;
				SetBorderColor(card, bgInkColor);
			}
			if (_emptyTitle != null) {
				_emptyTitle.style.color = fg;
			}
			if (_emptyMessage != null) {
				_emptyMessage.style.color = new Color(fg.r, fg.g, fg.b, 0.78f);
			}
			if (_emptyNote != null) {
				_emptyNote.style.color = new Color(fg.r, fg.g, fg.b, 0.6f);
			}
			StyleActionButton(_emptyChooseButton, fg, primary: true);
			StyleActionButton(_emptyReloadButton, fg, primary: false);
			StyleTextField(_emptyPathField, fg);

			if (_emptyPathField != null) {
				_emptyPathField.RegisterCallback<KeyDownEvent>(evt => {
					if (evt.keyCode is KeyCode.Return or KeyCode.KeypadEnter) {
						ApplyChosenFolder(_emptyPathField.value);
					}
				});
			}
			if (_emptyChooseButton != null) {
				_emptyChooseButton.clicked += ChooseTableFolder;
				_emptyChooseButton.style.display = FolderPicker.IsSupported ? DisplayStyle.Flex : DisplayStyle.None;
			}
			if (_emptyReloadButton != null) {
				_emptyReloadButton.clicked += () => ApplyChosenFolder(
					_emptyPathField != null ? _emptyPathField.value : _config?.tableFolderPath);
			}
		}

		// Shows the empty-state panel with a folder-aware message when no tables are present,
		// hides it otherwise.
		private void UpdateEmptyState()
		{
			if (_emptyState == null) {
				return;
			}
			if (_tables.Count > 0) {
				_emptyState.style.display = DisplayStyle.None;
				return;
			}
			if (_settingsOpen) {
				_emptyState.style.display = DisplayStyle.None;
				return;
			}

			var folder = _config?.tableFolderPath;
			string title;
			string message;
			if (string.IsNullOrWhiteSpace(folder)) {
				title = "No table folder set";
				message = "Choose the folder where your .vpe tables live to get started.";
			} else if (!Directory.Exists(folder)) {
				title = "Table folder not found";
				message = $"This folder doesn't exist:\n{folder}";
			} else {
				title = "No tables here yet";
				message = $"No .vpe tables in:\n{folder}";
			}
			if (_emptyTitle != null) {
				_emptyTitle.text = title;
			}
			if (_emptyMessage != null) {
				_emptyMessage.text = message;
			}
			if (_emptyPathField != null) {
				_emptyPathField.SetValueWithoutNotify(folder ?? string.Empty);
			}
			SetStatus(string.Empty);
			_emptyState.style.display = DisplayStyle.Flex;
		}

		private void ChooseTableFolder()
		{
			if (FolderPicker.TryPick("Choose your VPE table folder", _config?.tableFolderPath, out var chosen)) {
				ApplyChosenFolder(chosen);
			}
		}

		private void ApplyChosenFolder(string folder)
		{
			if (_config == null) {
				return;
			}
			_config.tableFolderPath = folder ?? string.Empty;
			PlayerUserConfigStore.Save(_config);
			RefreshTables();
		}

		private Color ForegroundColor()
		{
			// contrast against the paper card, whatever the theme: ink on light paper, white on dark
			var paperLuminance = 0.2126f * bgPaperColor.r + 0.7152f * bgPaperColor.g + 0.0722f * bgPaperColor.b;
			return paperLuminance > 0.5f ? bgInkColor : Color.white;
		}

		private void StyleActionButton(Button button, Color fg, bool primary)
		{
			if (button == null) {
				return;
			}
			if (primary) {
				button.style.backgroundColor = fg;
				button.style.color = bgPaperColor;
				SetBorderColor(button, fg);
			} else {
				button.style.backgroundColor = Color.clear;
				button.style.color = new Color(fg.r, fg.g, fg.b, 0.85f);
				SetBorderColor(button, new Color(fg.r, fg.g, fg.b, 0.4f));
			}
		}

		private static void StyleTextField(TextField field, Color fg)
		{
			if (field == null) {
				return;
			}
			// The runtime TextField wraps an inner input element; theme that so the field reads on
			// the paper card instead of the default dark runtime theme.
			var input = field.Q(className: "unity-base-text-field__input");
			if (input != null) {
				input.style.color = fg;
				input.style.backgroundColor = new Color(fg.r, fg.g, fg.b, 0.08f);
				input.style.borderTopColor = new Color(fg.r, fg.g, fg.b, 0.35f);
				input.style.borderBottomColor = new Color(fg.r, fg.g, fg.b, 0.35f);
				input.style.borderLeftColor = new Color(fg.r, fg.g, fg.b, 0.35f);
				input.style.borderRightColor = new Color(fg.r, fg.g, fg.b, 0.35f);
			}
		}

		private static void SetBorderColor(VisualElement element, Color color)
		{
			element.style.borderTopColor = color;
			element.style.borderBottomColor = color;
			element.style.borderLeftColor = color;
			element.style.borderRightColor = color;
		}

		private void BindLoadingOverlay(VisualElement root)
		{
			_loadingOverlay = root.Q<VisualElement>("loading-overlay");
			_loadingCard = root.Q<VisualElement>("loading-card");
			_loadingTitle = root.Q<Label>("loading-title");
			_loadingBarFill = root.Q<VisualElement>("loading-bar-fill");
			_loadingMessage = root.Q<Label>("loading-message");
			_loadingPercent = root.Q<Label>("loading-percent");
			if (_loadingOverlay == null || _loadingCard == null) {
				return;
			}

			// theme: dimmed ink backdrop, paper card with ink border. Text/bar use a foreground
			// that contrasts with the paper, whatever the theme (ink on light paper, white on dark).
			var paperLuminance = 0.2126f * bgPaperColor.r + 0.7152f * bgPaperColor.g + 0.0722f * bgPaperColor.b;
			var fg = paperLuminance > 0.5f ? bgInkColor : Color.white;

			_loadingOverlay.style.backgroundColor = new Color(bgInkColor.r, bgInkColor.g, bgInkColor.b, 0.55f);
			_loadingCard.style.backgroundColor = bgPaperColor;
			_loadingCard.style.borderTopColor = bgInkColor;
			_loadingCard.style.borderBottomColor = bgInkColor;
			_loadingCard.style.borderLeftColor = bgInkColor;
			_loadingCard.style.borderRightColor = bgInkColor;
			if (_loadingTitle != null) {
				_loadingTitle.style.color = fg;
			}
			var track = _loadingCard.Q<VisualElement>(className: "loading-bar-track");
			if (track != null) {
				track.style.backgroundColor = new Color(fg.r, fg.g, fg.b, 0.14f);
			}
			if (_loadingBarFill != null) {
				_loadingBarFill.style.backgroundColor = fg;
			}
			if (_loadingMessage != null) {
				_loadingMessage.style.color = new Color(fg.r, fg.g, fg.b, 0.7f);
			}
			if (_loadingPercent != null) {
				_loadingPercent.style.color = fg;
			}
		}

		private void ShowLoadingOverlay(string title)
		{
			if (_loadingOverlay == null) {
				return;
			}
			if (_loadingTitle != null) {
				_loadingTitle.text = title;
			}
			UpdateLoadingOverlay(new RuntimePackageLoadProgress(RuntimePackageLoadStage.OpeningPackage, 0f, "Opening package…"));
			_loadingOverlay.style.display = DisplayStyle.Flex;
			// add the entrance class a frame later so the USS transition plays
			_loadingCard?.schedule.Execute(() => _loadingCard.AddToClassList("loading-card--in")).ExecuteLater(16);
		}

		private void UpdateLoadingOverlay(RuntimePackageLoadProgress progress)
		{
			if (_loadingBarFill != null) {
				_loadingBarFill.style.width = Length.Percent(Mathf.Clamp01(progress.Value01) * 100f);
			}
			if (_loadingMessage != null && !string.IsNullOrEmpty(progress.Message)) {
				_loadingMessage.text = progress.Message;
			}
			if (_loadingPercent != null) {
				_loadingPercent.text = $"{progress.Percent}%";
			}
		}

		private void HideLoadingOverlay()
		{
			if (_loadingOverlay == null) {
				return;
			}
			_loadingCard?.RemoveFromClassList("loading-card--in");
			_loadingOverlay.style.display = DisplayStyle.None;
		}

		// ---------- top nav ink buttons (Painter2D, same style as the settings tabs) ----------

		// Turns a nav label into an ink button: transparent bg, white text, and a wavy ink fill drawn
		// behind the text via generateVisualContent. Active -> accent fill, otherwise the halftone ink.
		private void StyleNavButton(Label label, bool active)
		{
			if (label == null) {
				return;
			}
			label.style.backgroundColor = Color.clear;
			label.style.color = _inkStyle.ButtonText;
			label.style.borderTopWidth = 0f;
			label.style.borderBottomWidth = 0f;
			label.style.borderLeftWidth = 0f;
			label.style.borderRightWidth = 0f;
			label.AddToClassList("ink-btn");
			_navSelected[label] = active;
			_navInkButtons.Add(label);
		}

		// Draws each nav ink-button's wavy fill behind its text (the bar's content renders under children).
		private void RegisterNavContainer(VisualElement topNav)
		{
			if (topNav == null) {
				return;
			}
			_topNav = topNav;
			topNav.generateVisualContent += mgc => {
				foreach (var child in topNav.Children()) {
					if (child is not Label label || !label.ClassListContains("ink-btn")) {
						continue;
					}
					var r = label.layout;
					if (r.width < 2f || r.height < 2f) {
						continue;
					}
					var fill = _navSelected.TryGetValue(label, out var sel) && sel ? _inkStyle.Accent : _inkStyle.Ink;
					var seed = label.text != null ? label.text.GetHashCode() : 1;
					InkPainter.Button(mgc, r, fill, _inkStyle.ButtonRough, _inkStyle.ButtonWave, _inkStyle.ButtonRadius, seed);
				}
			};
		}

		private void SetNavActive(Label label, bool active)
		{
			if (label != null && _navSelected.ContainsKey(label)) {
				_navSelected[label] = active;
				_topNav?.MarkDirtyRepaint();
			}
		}

		private Label CurrentTopNavItem =>
			_topNavIndex >= 0 && _topNavIndex < _topNavItems.Length ? _topNavItems[_topNavIndex] : null;

		// Two hand-drawn focus rings (accent outlines): one always frames the active top-nav item, the other
		// frames the focused settings tab/option. Added last so they draw on top, outlining (not covering)
		// the elements they mark.
		// The toggleable (F1) performance overlay, in its own UIDocument sharing the menu's PanelSettings so
		// it renders above the menu and stays visible during gameplay (when the menu's root is hidden).
		private void CreatePerfOverlay()
		{
			if (_document == null) {
				return;
			}
			var go = new GameObject("Perf Overlay");
			var doc = go.AddComponent<UIDocument>();
			doc.panelSettings = _document.panelSettings;
			doc.sortingOrder = 1000f;
			go.AddComponent<PerfOverlay>();
		}

		private void BuildNavRings(VisualElement root)
		{
			_topRing = CreateNavRing("nav-ring-top");
			_focusRing = CreateNavRing("nav-ring-focus");
			root.Add(_topRing);
			root.Add(_focusRing);
		}

		private VisualElement CreateNavRing(string elementName)
		{
			var ring = new VisualElement { name = elementName, pickingMode = PickingMode.Ignore };
			ring.style.position = Position.Absolute;
			ring.style.display = DisplayStyle.None;
			ring.generateVisualContent += mgc => {
				var r = new Rect(0f, 0f, ring.layout.width, ring.layout.height);
				if (r.width < 6f || r.height < 6f) {
					return;
				}
				InkPainter.Outline(mgc, r, _inkStyle.Accent, 3f, _inkStyle.ButtonRough, _inkStyle.ButtonWave, _inkStyle.ButtonRadius + 3f, 8123);
			};
			return ring;
		}

		// Each frame, parks the rings: the top ring over the active top-nav item, and the focus ring over the
		// focused settings tab/option (so it follows tab slides and list scrolling). Hidden until the user
		// engages the bound nav keys.
		private void UpdateNavRing()
		{
			var engaged = _navEngaged && !_launching;
			PositionNavRing(_topRing, engaged && !_inGame ? CurrentTopNavItem : null);
			PositionNavRing(_focusRing, NavFocusTarget());
		}

		private VisualElement NavFocusTarget()
		{
			if (_inGame) {
				if (_paused && _pauseSettingsOpen) {
					return _settingsScreen != null && _settingsScreen.IsFocusVisible ? _settingsScreen.CurrentFocusElement : null;
				}
				return _paused && _pauseOption >= 0 && _pauseOption < _pauseButtons.Length ? _pauseButtons[_pauseOption] : null;
			}
			if (_navEngaged && !_launching && _settingsOpen) {
				return _settingsScreen != null && _settingsScreen.IsFocusVisible ? _settingsScreen.CurrentFocusElement : null;
			}
			return null;
		}

		private static void PositionNavRing(VisualElement ring, VisualElement target)
		{
			if (ring == null) {
				return;
			}
			var wb = target?.worldBound ?? default;
			if (target == null || float.IsNaN(wb.x) || wb.width < 2f || wb.height < 2f) {
				ring.style.display = DisplayStyle.None;
				return;
			}
			const float pad = 7f;
			ring.style.display = DisplayStyle.Flex;
			ring.style.left = wb.xMin - pad;
			ring.style.top = wb.yMin - pad;
			ring.style.width = wb.width + pad * 2f;
			ring.style.height = wb.height + pad * 2f;
			ring.MarkDirtyRepaint();
		}

		// Draws the back up-arrow as a chunky hand-drawn ink shape (light, so it reads on the dark backdrop).
		private void RegisterArrow(Label arrow)
		{
			if (arrow == null) {
				return;
			}
			_backArrow = arrow;
			arrow.text = string.Empty;
			arrow.style.backgroundColor = Color.clear;
			arrow.generateVisualContent += mgc => {
				var r = new Rect(0f, 0f, arrow.layout.width, arrow.layout.height);
				if (r.width < 8f || r.height < 8f) {
					return;
				}
				InkPainter.Arrow(mgc, r, _inkStyle.ArrowColor, _inkStyle.ArrowRough, 4242);
			};
		}

		// Rebuilds the ink style from the serialized fields; when not the initial build, repaints
		// everything if anything changed so the Inspector knobs retune the UI live in Play mode.
		private void ApplyInkStyle(bool initial)
		{
			var hash = ComputeStyleHash();
			if (!initial && hash == _styleHash) {
				return;
			}
			_styleHash = hash;
			_inkStyle.Paper = cardPaperColor;
			_inkStyle.Ink = bgInkColor;
			_inkStyle.Accent = accentColor;
			_inkStyle.ButtonText = buttonTextColor;
			_inkStyle.ArrowColor = arrowColor;
			_inkStyle.ButtonRough = buttonRoughness;
			_inkStyle.ButtonWave = buttonWave;
			_inkStyle.ButtonRadius = buttonRadius;
			_inkStyle.PanelRough = panelRoughness;
			_inkStyle.PanelWave = panelWave;
			_inkStyle.PanelBorder = panelBorder;
			_inkStyle.PanelRadius = panelRadius;
			_inkStyle.SeparatorThickness = separatorThickness;
			_inkStyle.SeparatorRough = separatorRoughness;
			_inkStyle.ArrowRough = arrowRoughness;
			_inkStyle.TabAnimSeconds = tabAnimSeconds;
			if (initial) {
				return;
			}
			foreach (var label in _navInkButtons) {
				label.style.color = buttonTextColor;
			}
			_topNav?.MarkDirtyRepaint();
			_backArrow?.MarkDirtyRepaint();
			_settingsScreen?.Repaint();
		}

		private int ComputeStyleHash()
		{
			var h = new HashCode();
			h.Add(cardPaperColor);
			h.Add(bgInkColor);
			h.Add(accentColor);
			h.Add(buttonTextColor);
			h.Add(arrowColor);
			h.Add(buttonRoughness);
			h.Add(buttonWave);
			h.Add(buttonRadius);
			h.Add(panelRoughness);
			h.Add(panelWave);
			h.Add(panelBorder);
			h.Add(panelRadius);
			h.Add(separatorThickness);
			h.Add(separatorRoughness);
			h.Add(arrowRoughness);
			h.Add(tabAnimSeconds);
			return h.ToHashCode();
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
			_cumX = new float[_cards.Count];
			_cardH = new float[_cards.Count];
			_cardW = new float[_cards.Count];
			_cardLight = new float[_cards.Count];
		}

		private static Card MakeCard()
		{
			var root = new VisualElement();
			root.AddToClassList("frame");

			var hdri = NewLayer();
			var on = NewLayer();
			root.Add(hdri);
			root.Add(on);

			var abbr = new Label();
			abbr.AddToClassList("card-abbr");
			root.Add(abbr);

			// border drawn as an overlay on top, so changing its width never resizes the image
			var border = new VisualElement();
			border.AddToClassList("frame-border");
			root.Add(border);

			return new Card { Root = root, Hdri = hdri, On = on, Abbr = abbr, Border = border };
		}

		private static VisualElement NewLayer()
		{
			var layer = new VisualElement();
			layer.AddToClassList("frame-layer");
			return layer;
		}

		// ---------- layout ----------

		private void Layout()
		{
			if (_stage == null || _cards.Count == 0) {
				return;
			}
			var sh = _stage.resolvedStyle.height;
			var sw = _stage.resolvedStyle.width;
			if (sh < 1f || sw < 1f) {
				return; // not laid out yet
			}

			EnsureShots(_selectedIndex);
			UpdateActiveInfo();

			var gMain = marginMain;
			var gIn = marginInactive;

			// content area inset by gMain on all sides (incl. top/bottom)
			var contentTop = gMain;
			var contentH = Mathf.Max(1f, sh - 2f * gMain);
			var contentBottom = contentTop + contentH;

			// backglass + title groups, anchored right of the active playfield. On a selection change
			// the current group drops in from the top while the previous exits back out the top.
			var activeW = contentH * AspectOf(_selectedIndex);
			var rowLeft = gMain + activeW + gMain;
			var bgH = contentH * backglassHeightFraction;
			var infoSlideT = 1f - Mathf.Clamp01(Mathf.Abs(_scrollOffset - _selectedIndex));
			var infoDist = contentTop + bgH + 40f; // travel that clears the stage top
			var infoCur = _infoCurIsA ? _infoA : _infoB;
			var infoPrev = _infoCurIsA ? _infoB : _infoA;
			LayoutInfoGroup(infoCur, rowLeft, contentTop, bgH, gMain, sw, -(1f - infoSlideT) * infoDist, true);
			LayoutInfoGroup(infoPrev, rowLeft, contentTop, bgH, gMain, sw, -infoSlideT * infoDist, infoSlideT < 0.999f);

			var inactiveH = Mathf.Max(1f, contentH - bgH - gMain);
			var s = _scrollOffset;

			// pass A: per-card size + gap, accumulate left edges (for the active + inactive row)
			var accum = 0f;
			for (var i = 0; i < _cards.Count; i++) {
				var near = Mathf.Clamp01(1f - Mathf.Abs(i - s));
				var ch = Mathf.Lerp(inactiveH, contentH, near);
				_cardH[i] = ch;
				_cardW[i] = ch * AspectOf(i);
				_cumX[i] = accum;
				accum += _cardW[i] + Mathf.Lerp(gIn, gMain, near); // gap after this card
			}

			// anchor the active card (continuous index s) at the left margin
			var k = Mathf.Clamp(Mathf.FloorToInt(s), 0, _cards.Count - 1);
			var f = Mathf.Clamp01(s - k);
			var gapAfterK = Mathf.Lerp(gIn, gMain, Mathf.Clamp01(1f - f));
			var activeCumX = _cumX[k] + f * (_cardW[k] + gapAfterK);
			var shift = gMain - activeCumX;

			// the blend delay applies only when navigating in from the right (where we saw the unlit
			// card slide in); coming from the left it's already lit, so no delay.
			var canLight = _slideDir <= 0f || _timeSinceNav >= blendDelay;
			var lightK = 1f - Mathf.Exp(-Mathf.Max(0.01f, lightUpSpeed) * Time.deltaTime);

			// pass B: place + style cards
			for (var i = 0; i < _cards.Count; i++) {
				var card = _cards[i];
				var p = i - s;
				var cw = _cardW[i];
				var ch = _cardH[i];

				// cards left of the active slide fully off-screen (no leak into the left margin);
				// cards from the active rightward use the cumulative flow.
				var x = p < 0f
					? gMain + p * (gMain + cw + 40f)
					: _cumX[i] + shift;

				var visible = x + cw > -8f && x < sw + 8f;
				card.Root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
				if (!visible) {
					continue;
				}

				EnsureShots(i);
				ApplyShots(card, i);
				SetRect(card.Root, x, contentBottom - ch, cw, ch);
				StyleCardFrame(card);

				// lights-on fades in on the active card after the blend delay; everything else hdri
				var lightTarget = i == _selectedIndex && canLight ? 1f : 0f;
				_cardLight[i] = Mathf.Lerp(_cardLight[i], lightTarget, lightK);
				card.On.style.opacity = _cardLight[i];
				card.Abbr.style.opacity = 1f - Mathf.Clamp01(1f - Mathf.Abs(p)); // hidden on the active card
			}
		}

		private void UpdateActiveInfo()
		{
			if (_tables.Count == 0 || _displayedActiveIndex == _selectedIndex) {
				return;
			}
			// On a selection change, swap both the halftone layers (slide left/right) and the info
			// groups (backglass + title drop in from the top while the previous rises out the top).
			if (_displayedActiveIndex >= 0) {
				_slideDir = Mathf.Sign(_selectedIndex - _displayedActiveIndex);
				_curIsA = !_curIsA;
				_infoCurIsA = !_infoCurIsA;
			}
			_timeSinceNav = 0f;
			_displayedActiveIndex = _selectedIndex;
			// coming from the left, the active was never on screen as an unlit card, so light it now
			if (_slideDir < 0f && _selectedIndex < _cardLight.Length) {
				_cardLight[_selectedIndex] = 1f;
			}

			var table = _tables[_selectedIndex];
			var cur = _infoCurIsA ? _infoA : _infoB;
			if (cur != null) {
				cur.DisplayedIndex = _selectedIndex;
				if (cur.Title != null) {
					cur.Title.text = table.Title;
				}
				if (cur.Sub != null) {
					cur.Sub.text = table.Sub;
				}
				if (cur.Backglass != null) {
					_shotsCache.TryGetValue(table.Path, out var shots);
					cur.Backglass.style.backgroundImage = shots != null && shots.Backglass != null
						? new StyleBackground(shots.Backglass)
						: (StyleBackground)StyleKeyword.None;
				}
				cur.Root?.BringToFront();
			}
		}

		private static InfoGroup BindInfoGroup(VisualElement root, string group, string backglass, string titleBlock, string title, string sub)
		{
			return new InfoGroup {
				Root = root.Q<VisualElement>(group),
				Backglass = root.Q<VisualElement>(backglass),
				TitleBlock = root.Q<VisualElement>(titleBlock),
				Title = root.Q<Label>(title),
				Sub = root.Q<Label>(sub),
			};
		}

		// Positions a backglass+title group for its table and applies the vertical slide offset.
		private void LayoutInfoGroup(InfoGroup g, float rowLeft, float contentTop, float bgH, float gMain, float stageW, float translateY, bool show)
		{
			if (g?.Root == null) {
				return;
			}
			if (!show || g.DisplayedIndex < 0) {
				g.Root.style.display = DisplayStyle.None;
				return;
			}
			g.Root.style.display = DisplayStyle.Flex;
			g.Root.style.translate = new Translate(0f, translateY, 0f);

			if (g.Backglass != null && HasBackglass(g.DisplayedIndex)) {
				var bgW = bgH * BackglassAspectOf(g.DisplayedIndex);
				g.Backglass.style.display = DisplayStyle.Flex;
				SetRect(g.Backglass, rowLeft, contentTop, bgW, bgH);
				StyleBorderOnElement(g.Backglass);
				PositionTitle(g.TitleBlock, rowLeft + bgW + gMain, contentTop, stageW, gMain);
			} else {
				if (g.Backglass != null) {
					g.Backglass.style.display = DisplayStyle.None;
				}
				PositionTitle(g.TitleBlock, rowLeft, contentTop, stageW, gMain);
			}
		}

		private static void PositionTitle(VisualElement titleBlock, float left, float top, float stageW, float gMain)
		{
			if (titleBlock == null) {
				return;
			}
			titleBlock.style.left = left;
			titleBlock.style.top = top;
			titleBlock.style.width = Mathf.Max(0f, stageW - left - gMain);
		}

		// Per-card source aspect (width / height), taken from the package metadata read at load time —
		// so laying out the whole carousel never decodes a screenshot. Falls back to a portrait default
		// for tables with no screenshot bounds.
		private float AspectOf(int index)
		{
			var aspect = _tables[index].Aspect;
			return aspect > 0f ? aspect : 0.5f;
		}

		private bool HasBackglass(int index)
		{
			EnsureShots(index);
			return _shotsCache.TryGetValue(_tables[index].Path, out var shots) && shots != null && shots.Backglass != null;
		}

		private float BackglassAspectOf(int index)
		{
			if (_shotsCache.TryGetValue(_tables[index].Path, out var shots) && shots != null
				&& shots.Backglass != null && shots.Backglass.height > 0) {
				return (float)shots.Backglass.width / shots.Backglass.height;
			}
			return 1.4f;
		}

		private void EnsureShots(int tableIndex)
		{
			var table = _tables[tableIndex];
			if (table.ShotsRequested || _shotsCache.ContainsKey(table.Path)) {
				return;
			}
			table.ShotsRequested = true;
			LoadShotsAsync(_shotsGeneration, table.Path);
		}

		// Loads a table's thumbnails off the main thread (cache hit = tiny read; miss = open .vpe +
		// decode + crop on a worker), then builds the textures back on the main thread. The per-frame
		// ApplyShots in Layout picks them up once they land, so nothing here has to poke the carousel.
		private async void LoadShotsAsync(int generation, string path)
		{
			ThumbSet set;
			try {
				set = await TableThumbnailLoader.LoadOrBuildAsync(path, screenshotWidth);
			} catch (Exception e) {
				Debug.LogWarning($"Failed loading thumbnails for '{path}': {e.Message}");
				return;
			}

			// Back on the main thread. Drop the result if the menu was torn down or the table list was
			// rebuilt (RefreshTables) while we were loading — its textures would leak or target stale cards.
			if (_destroyed || generation != _shotsGeneration) {
				return;
			}
			if (!_shotsCache.ContainsKey(path)) {
				_shotsCache[path] = set != null ? BuildShots(set) : null;
			}
		}

		private static TableShots BuildShots(ThumbSet set)
		{
			var shots = new TableShots();
			foreach (var s in set.Shots) {
				var tex = MakeTexture(s);
				switch (s.Kind) {
					case ThumbKind.Hdri: shots.Hdri = tex; break;
					case ThumbKind.LightsOn: shots.LightsOn = tex; break;
					case ThumbKind.LightsOff: shots.LightsOff = tex; break;
					case ThumbKind.Backglass: shots.Backglass = tex; break;
				}
			}
			return shots;
		}

		// Uploads pre-cropped, bottom-up RGBA pixels into a Texture2D — a cheap upload, no decode and no
		// GPU readback on the UI thread (unlike the old Blit + ReadPixels path).
		private static Texture2D MakeTexture(ThumbPixels p)
		{
			var tex = new Texture2D(p.Width, p.Height, TextureFormat.RGBA32, false, false) {
				name = p.Kind.ToString(),
				wrapMode = TextureWrapMode.Clamp,
			};
			tex.LoadRawTextureData(p.Rgba);
			tex.Apply(false, true);
			return tex;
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

		// Playfield card: the image layers and the abbr round themselves, so nothing relies on the
		// card's overflow clip (which was nicking the border overlay's corners). The border is a
		// separate overlay on top, so growing its width paints over the image instead of resizing it.
		private void StyleCardFrame(Card card)
		{
			SetRadius(card.Root, borderRadius);
			SetRadius(card.Hdri, borderRadius);
			SetRadius(card.On, borderRadius);
			if (card.Abbr != null) {
				card.Abbr.style.borderBottomLeftRadius = borderRadius;
				card.Abbr.style.borderBottomRightRadius = borderRadius;
			}
			if (card.Border != null) {
				card.Border.style.borderTopWidth = borderWidth;
				card.Border.style.borderBottomWidth = borderWidth;
				card.Border.style.borderLeftWidth = borderWidth;
				card.Border.style.borderRightWidth = borderWidth;
				card.Border.style.borderTopColor = bgInkColor;
				card.Border.style.borderBottomColor = bgInkColor;
				card.Border.style.borderLeftColor = bgInkColor;
				card.Border.style.borderRightColor = bgInkColor;
				SetRadius(card.Border, borderRadius);
			}
		}

		private static void SetRadius(VisualElement element, float radius)
		{
			element.style.borderTopLeftRadius = radius;
			element.style.borderTopRightRadius = radius;
			element.style.borderBottomLeftRadius = radius;
			element.style.borderBottomRightRadius = radius;
		}

		// Standard border drawn on the element itself: its content (the backglass image) shrinks as
		// the border width grows, and the image clips cleanly to the border's inner rounded edge.
		private void StyleBorderOnElement(VisualElement element)
		{
			if (element == null) {
				return;
			}
			element.style.borderTopWidth = borderWidth;
			element.style.borderBottomWidth = borderWidth;
			element.style.borderLeftWidth = borderWidth;
			element.style.borderRightWidth = borderWidth;
			element.style.borderTopColor = bgInkColor;
			element.style.borderBottomColor = bgInkColor;
			element.style.borderLeftColor = bgInkColor;
			element.style.borderRightColor = bgInkColor;
			SetRadius(element, borderRadius);
		}

		// ---------- halftone background (two sliding layers) ----------

		// Position/slide the two background layers: the current one rests at 0 (or slides in from the
		// navigation side), the previous one slides out the opposite side. Synced to the card scroll.
		private void PositionBgLayers()
		{
			if (_bgA == null || _bgB == null) {
				return;
			}
			var w = _screen != null && _screen.resolvedStyle.width > 1f ? _screen.resolvedStyle.width : Screen.width;
			var slideT = 1f - Mathf.Clamp01(Mathf.Abs(_scrollOffset - _selectedIndex));
			var cur = _curIsA ? _bgA : _bgB;
			var prev = _curIsA ? _bgB : _bgA;

			cur.style.translate = new Translate((1f - slideT) * _slideDir * w, 0f, 0f);
			cur.style.display = DisplayStyle.Flex;
			prev.style.translate = new Translate(-slideT * _slideDir * w, 0f, 0f);
			prev.style.display = slideT < 0.999f ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private void UpdateBackground()
		{
			if (_tables.Count == 0 || !EnsureBgResources()) {
				return;
			}
			if (!_shotsCache.TryGetValue(_tables[_selectedIndex].Path, out var shots) || shots == null) {
				return;
			}
			var source = shots.LightsOff != null ? shots.LightsOff : (shots.Hdri != null ? shots.Hdri : shots.LightsOn);
			if (source == null) {
				return;
			}

			var rt = _curIsA ? _rtA : _rtB;
			_bgMaterial.SetFloat("_DotSize", Mathf.Max(2f, bgDotSize));
			_bgMaterial.SetFloat("_Angle", bgAngle);
			_bgMaterial.SetFloat("_Zoom", Mathf.Max(0.01f, bgZoom));
			_bgMaterial.SetFloat("_EdgeAA", Mathf.Max(0.01f, bgEdgeAA));
			_bgMaterial.SetColor("_PaperColor", bgPaperColor);
			_bgMaterial.SetColor("_InkColor", bgInkColor);
			_bgMaterial.SetFloat("_TexAspect", source.height > 0 ? (float)source.width / source.height : 1f);
			_bgMaterial.SetVector("_Resolution", new Vector4(rt.width, rt.height, 0f, 0f));
			Graphics.Blit(source, rt, _bgMaterial);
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
			if (_rtA == null || _rtA.width != w || _rtA.height != h) {
				ReleaseRT(ref _rtA);
				ReleaseRT(ref _rtB);
				_rtA = MakeRenderTexture(w, h);
				_rtB = MakeRenderTexture(w, h);
				if (_bgA != null) {
					_bgA.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_rtA));
				}
				if (_bgB != null) {
					_bgB.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_rtB));
				}
			}
			return true;
		}

		private static RenderTexture MakeRenderTexture(int w, int h)
		{
			var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) {
				name = "HalftoneBG",
				wrapMode = TextureWrapMode.Clamp,
			};
			rt.Create();
			return rt;
		}

		private static void ReleaseRT(ref RenderTexture rt)
		{
			if (rt != null) {
				rt.Release();
				UnityEngine.Object.Destroy(rt);
				rt = null;
			}
		}

		// ---------- in-game pause menu ----------

		// Builds the paused-game dialog: a paper card with the three action buttons, drawn with InkPainter.
		private void BuildPauseMenu(VisualElement root)
		{
			_pauseScreen = root.Q<VisualElement>("pause-screen");
			_pauseBg = root.Q<VisualElement>("pause-bg");
			_pauseDialog = root.Q<VisualElement>("pause-dialog");
			_pauseButtonsHost = root.Q<VisualElement>("pause-buttons");
			_pauseTitle = root.Q<Label>("pause-title");
			if (_pauseScreen == null || _pauseButtonsHost == null) {
				return;
			}

			if (_pauseTitle != null) {
				_pauseTitle.style.color = PaperTextColor();
			}

			if (_pauseDialog != null) {
				_pauseDialog.style.backgroundColor = Color.clear;
				_pauseDialog.generateVisualContent += mgc => {
					var r = new Rect(0f, 0f, _pauseDialog.layout.width, _pauseDialog.layout.height);
					if (r.width < 8f || r.height < 8f) {
						return;
					}
					InkPainter.Panel(mgc, r, _inkStyle.Paper, _inkStyle.Ink, _inkStyle.PanelRough, _inkStyle.PanelWave, _inkStyle.PanelBorder, _inkStyle.PanelRadius, 5309);
				};
			}

			var labels = new[] { "Exit Table", "Continue", "Table Settings", "Settings" };
			for (var i = 0; i < _pauseButtons.Length; i++) {
				var b = new Label(labels[i]);
				b.AddToClassList("pause-btn");
				b.AddToClassList("ink-btn");
				b.style.backgroundColor = Color.clear;
				b.style.color = _inkStyle.ButtonText;
				_pauseButtonsHost.Add(b);
				_pauseButtons[i] = b;
				var idx = i;
				b.RegisterCallback<ClickEvent>(_ => PauseActivate(idx));
			}

			// draw each button's wavy ink fill behind its text (accent for the focused one)
			_pauseButtonsHost.generateVisualContent += mgc => {
				foreach (var child in _pauseButtonsHost.Children()) {
					if (child is not Label label || !label.ClassListContains("ink-btn")) {
						continue;
					}
					var r = label.layout;
					if (r.width < 2f || r.height < 2f) {
						continue;
					}
					var focused = _paused && _pauseOption >= 0 && _pauseOption < _pauseButtons.Length && label == _pauseButtons[_pauseOption];
					var fill = focused ? _inkStyle.Accent : _inkStyle.Ink;
					var seed = label.text != null ? label.text.GetHashCode() : 1;
					InkPainter.Button(mgc, r, fill, _inkStyle.ButtonRough, _inkStyle.ButtonWave, _inkStyle.ButtonRadius, seed);
				}
			};
		}

		// dark-on-paper text colour for the dialog (matches the settings panel logic)
		private Color PaperTextColor()
		{
			var p = _inkStyle.Paper;
			var lum = 0.2126f * p.r + 0.7152f * p.g + 0.0722f * p.b;
			return lum > 0.5f ? _inkStyle.Ink : Color.white;
		}

		// While a table runs, this screen stays enabled but hidden; here we only watch the bound keys: the
		// exit-table key opens the pause dialog, and once open the flippers/start/exit drive it.
		private void UpdateInGame()
		{
			if (_navInput == null) {
				return;
			}
			_navInput.Poll(_navPressed);
			if (!_paused) {
				if (_navPressed.Contains(MenuNavInput.Nav.Back)) {
					EnterPause();
				}
				return;
			}

			if (_pauseSettingsOpen) {
				// Drive the full Settings screen (same model as the main-menu settings nav). While the Keys
				// tab is listening for a rebind, swallow nav so the pressed key only rebinds.
				if (_settingsScreen == null || _settingsScreen.IsCapturingKey) {
					return;
				}
				if (_navPressed.Contains(MenuNavInput.Nav.Left)) _settingsScreen.NavLeft();
				if (_navPressed.Contains(MenuNavInput.Nav.Right)) _settingsScreen.NavRight();
				if (_navPressed.Contains(MenuNavInput.Nav.Select)) _settingsScreen.NavSelect();
				if (_navPressed.Contains(MenuNavInput.Nav.Back) && _settingsScreen.NavBack()) ClosePauseSettings();
				return;
			}

			if (_navPressed.Contains(MenuNavInput.Nav.Left)) PauseNavMove(-1);
			if (_navPressed.Contains(MenuNavInput.Nav.Right)) PauseNavMove(+1);
			if (_navPressed.Contains(MenuNavInput.Nav.Select)) PauseActivate(_pauseOption);
			if (_navPressed.Contains(MenuNavInput.Nav.Back)) ResumePause();
		}

		// Pauses the running table (physics + PinMAME via the sim thread, plus Unity timing + audio), then
		// captures the frame and shows the dialog over a halftone version of it.
		private void EnterPause()
		{
			if (_paused) {
				return;
			}
			_paused = true;
			_pauseOption = 1; // default focus on "Continue" so a stray Select doesn't quit the table
			// Capture the live frame BEFORE freezing time so HDRP exposure is at its converged value.
			CaptureGameToPauseBg();
			_pauseSim = FindFirstObjectByType<VisualPinball.Unity.Simulation.SimulationThreadComponent>();
			_pauseSim?.PauseSimulation();
			Time.timeScale = 0f;
			AudioListener.pause = true;
			if (_document != null) {
				_document.rootVisualElement.style.display = DisplayStyle.Flex;
			}
			if (_pauseScreen != null) {
				_pauseScreen.style.display = DisplayStyle.Flex;
			}
			_pauseDialog?.MarkDirtyRepaint();
			RepaintPauseButtons();
		}

		// Renders the (now frozen) game camera into a RenderTexture and runs it through the halftone shader
		// for the pause background. Uses the SRP render-request API — HDRP-correct, since
		// ScreenCapture.CaptureScreenshotIntoRenderTexture grabs black under HDRP.
		private void CaptureGameToPauseBg()
		{
			if (!EnsureBgResources()) {
				return;
			}
			var w = Mathf.Clamp(Screen.width, 16, 2560);
			var h = Mathf.Clamp(Screen.height, 16, 1440);
			if (_gameShotRt == null || _gameShotRt.width != w || _gameShotRt.height != h) {
				ReleaseRT(ref _gameShotRt);
				ReleaseRT(ref _pauseRt);
				_gameShotRt = MakeRenderTexture(w, h);
				_pauseRt = MakeRenderTexture(w, h);
			}

			var cam = ResolveGameCamera();
			if (cam != null) {
				// fully-qualified: VisualPinball.Unity also defines a RenderPipeline type
				var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = _gameShotRt };
				if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(cam, request)) {
					// HDRP needs several frames for exposure/temporal effects to converge, else the capture
					// comes out dark — mirror the package screenshot generator's warm-up loop.
					for (var i = 0; i < 16; i++) {
						cam.SubmitRenderRequest(request);
					}
				} else {
					var prev = cam.targetTexture;
					cam.targetTexture = _gameShotRt;
					cam.Render();
					cam.targetTexture = prev;
				}
			}

			_bgMaterial.SetFloat("_DotSize", Mathf.Max(2f, bgDotSize));
			_bgMaterial.SetFloat("_Angle", 0f);            // pause: no rotation (the capture is already upright)
			_bgMaterial.SetFloat("_Zoom", 1f);             // pause: no zoom — show the full screenshot 1:1
			_bgMaterial.SetFloat("_EdgeAA", Mathf.Max(0.01f, bgEdgeAA));
			_bgMaterial.SetColor("_PaperColor", bgPaperColor);
			_bgMaterial.SetColor("_InkColor", bgInkColor);
			_bgMaterial.SetFloat("_TexAspect", h > 0 ? (float)w / h : 1f);
			_bgMaterial.SetVector("_Resolution", new Vector4(_pauseRt.width, _pauseRt.height, 0f, 0f));
			Graphics.Blit(_gameShotRt, _pauseRt, _bgMaterial);
			if (_pauseBg != null) {
				_pauseBg.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_pauseRt));
			}
		}

		// The camera rendering the game to the screen (the one to snapshot for the pause background).
		private static Camera ResolveGameCamera()
		{
			var cam = Camera.main;
			if (cam != null && cam.isActiveAndEnabled) {
				return cam;
			}
			foreach (var c in Camera.allCameras) {
				if (c != null && c.isActiveAndEnabled && c.targetTexture == null) {
					return c;
				}
			}
			return cam;
		}

		// Continue: close the dialog and resume the table.
		private void ResumePause()
		{
			if (!_paused) {
				return;
			}
			_paused = false;
			HidePauseSettings();
			if (_pauseScreen != null) {
				_pauseScreen.style.display = DisplayStyle.None;
			}
			if (_document != null) {
				_document.rootVisualElement.style.display = DisplayStyle.None; // transparent again; game shows
			}
			Time.timeScale = 1f;
			AudioListener.pause = false;
			_pauseSim?.ResumeSimulation();
		}

		// Exit Table: tear the running table down and return to the main menu.
		private void ExitTable()
		{
			Time.timeScale = 1f;
			AudioListener.pause = false;
			_paused = false;
			_inGame = false;
			HidePauseSettings();
			if (_pauseScreen != null) {
				_pauseScreen.style.display = DisplayStyle.None;
			}

			_pauseSim?.StopSimulation();
			_pauseSim = null;

			// Destroy exactly the table we loaded (the root ImportIntoScene returned). This is the real
			// fix for the leak: tableParent is null, so the table lives at the scene root and the old
			// tableParent-child sweep below never touched it.
			if (_loadedTable != null) {
				Destroy(_loadedTable);
				_loadedTable = null;
			}
			// Defensive: also clear anything parented under tableParent, if it ever gets wired up.
			if (tableParent != null) {
				for (var i = tableParent.childCount - 1; i >= 0; i--) {
					Destroy(tableParent.GetChild(i).gameObject);
				}
			}

			if (_document != null) {
				_document.rootVisualElement.style.display = DisplayStyle.Flex;
			}
			RefreshTables();
			SetTopSection(0);
		}

		private void PauseNavMove(int dir)
		{
			var n = _pauseButtons.Length;
			_pauseOption = ((_pauseOption + dir) % n + n) % n;
			RepaintPauseButtons();
		}

		private void PauseActivate(int index)
		{
			switch (index) {
				case 0: ExitTable(); break;          // Exit Table
				case 1: ResumePause(); break;        // Continue
				// case 2: Table Settings — not implemented yet
				case 3: OpenPauseSettings(); break;  // Settings (global player settings)
			}
		}

		// Opens the full Settings screen over the paused game: hides the pause dialog (keeping the halftone
		// backdrop), hides the stage so the panel fills the column, shows the settings panel on top, and routes
		// nav into it. The panel renders above the pause backdrop because pause-screen sits before
		// settings-screen in the UXML.
		private void OpenPauseSettings()
		{
			if (_pauseSettingsOpen || _settingsScreen == null) {
				return;
			}
			_pauseSettingsOpen = true;
			if (_stage != null) {
				_stage.style.display = DisplayStyle.None; // both are flex-grow:1 — hide stage so settings fills
			}
			if (_pauseDialog != null) {
				_pauseDialog.style.display = DisplayStyle.None;
			}
			_settingsScreen.Show();
			_settingsScreen.BeginNav();
		}

		// Backs out of the in-game Settings screen to the pause dialog. Discards any unapplied graphics edits
		// (mirrors the main-menu back behaviour); applied changes were already committed via the Apply button.
		private void ClosePauseSettings()
		{
			if (!_pauseSettingsOpen) {
				return;
			}
			HidePauseSettings();
			_pauseOption = 3; // return focus to the "Settings" button they came from
			_pauseDialog?.MarkDirtyRepaint();
			RepaintPauseButtons();
		}

		// Tears down the in-game Settings overlay and restores the pause dialog. Shared by the back action and
		// by resume/exit (so the settings panel can't linger visible the next time the dialog opens).
		private void HidePauseSettings()
		{
			if (!_pauseSettingsOpen) {
				return;
			}
			_pauseSettingsOpen = false;
			_settingsScreen?.EndNav();
			_settingsScreen?.Hide();
			if (_pauseDialog != null) {
				_pauseDialog.style.display = DisplayStyle.Flex;
			}
		}

		private void RepaintPauseButtons() => _pauseButtonsHost?.MarkDirtyRepaint();

		// ---------- launch ----------

		private void LaunchSelected()
		{
			if (_launching || _tables.Count == 0) {
				return;
			}
			var table = _tables[_selectedIndex];
			_ = LaunchAsync(table.Path, table.Title);
		}

		private async Task LaunchAsync(string path, string title)
		{
			if (!File.Exists(path)) {
				SetStatus("Table no longer exists.");
				return;
			}

			_launching = true;
			ShowLoadingOverlay(title);
			try {
				// Defensive: never stack two tables (Exit should already have cleared the previous one).
				if (_loadedTable != null) {
					Destroy(_loadedTable);
					_loadedTable = null;
				}
				tableSelected?.Invoke(path);
				var reader = new RuntimePackageReader(path);
				// drive the loading dialog; the first load of a table also cooks its textures
				// ("Optimizing textures…"), which takes noticeably longer than cached loads
				var progress = new Progress<RuntimePackageLoadProgress>(UpdateLoadingOverlay);
				// Keep the returned root so ExitTable can tear exactly this table down.
				_loadedTable = await reader.ImportIntoScene(tableParent, progress);
				_config?.ApplyEffects(); // push the graphics effects onto the freshly-loaded table's Volume
				HideLoadingOverlay();
				// Hide the menu UI so the panel is transparent and the game shows. Keep this component
				// ENABLED so Update() can watch for the exit-table key and open the in-game pause menu.
				_document.rootVisualElement.style.display = DisplayStyle.None;
				_inGame = true;
				_launching = false;
			} catch (Exception exception) {
				Debug.LogError($"Failed to load table {path}: {exception}");
				HideLoadingOverlay();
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
			// Carousel aspect (width / height), read from the package metadata up front so layout never
			// has to decode a screenshot. 0 when unknown (falls back to a default).
			public float Aspect;
			public bool ShotsRequested;
		}

		private sealed class Card
		{
			public VisualElement Root;
			public VisualElement Hdri;
			public VisualElement On;
			public Label Abbr;
			public VisualElement Border;
			public int TableIndex = -1;
			public bool ShotsApplied;
		}

		private sealed class InfoGroup
		{
			public VisualElement Root;
			public VisualElement Backglass;
			public VisualElement TitleBlock;
			public Label Title;
			public Label Sub;
			public int DisplayedIndex = -1;
		}
	}
}
