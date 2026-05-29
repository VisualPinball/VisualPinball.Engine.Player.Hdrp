using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;
using VisualPinball.Unity;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VisualPinball.Engine.Player
{
	[DisallowMultipleComponent]
	[RequireComponent(typeof(UIDocument))]
	public sealed class TableSelectScreen : MonoBehaviour
	{
		private const string TableSearchPattern = "*.vpe";
		private const int RowHeight = 74;

		[SerializeField] private UnityEvent<string> tableSelected;
		[SerializeField] private Transform tableParent;
		[SerializeField] private bool autoLoadFirstTableOnStartup;

		private readonly List<TableFileInfo> _tables = new();
		private UIDocument _document;
		private PlayerUserConfig _config;
		private TextField _folderField;
		private Label _statusLabel;
		private Label _countLabel;
		private Label _configPathLabel;
		private VisualElement _loadingPanel;
		private ProgressBar _loadingProgressBar;
		private Label _loadingProgressValueLabel;
		private Label _loadingProgressLabel;
		private ListView _tableListView;
		private Button _browseButton;
		private Button _saveButton;
		private Button _refreshButton;
		private Button _playButton;
		private CancellationTokenSource _refreshTokenSource;
		private int _refreshRequestId;
		private TableFileInfo _selectedTable;
		private bool _isLoadingTable;
		private bool _autoLoadAttempted;
		private GameObject _loadedTable;

		public string SelectedTablePath => _selectedTable?.Path;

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
			RequestRefresh();
		}

		private void OnDestroy()
		{
			if (_tableListView != null) {
				_tableListView.selectionChanged -= OnTableSelectionChanged;
				_tableListView.itemsChosen -= OnTablesChosen;
			}

			if (_browseButton != null) {
				_browseButton.clicked -= BrowseForFolder;
			}

			if (_saveButton != null) {
				_saveButton.clicked -= SaveFolderAndRefresh;
			}

			if (_refreshButton != null) {
				_refreshButton.clicked -= RequestRefresh;
			}

			if (_playButton != null) {
				_playButton.clicked -= PlaySelectedTable;
			}

			_refreshTokenSource?.Cancel();
			_refreshTokenSource?.Dispose();
			_refreshTokenSource = null;
		}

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
			_folderField = root.Q<TextField>("table-folder-field");
			_statusLabel = root.Q<Label>("status-label");
			_countLabel = root.Q<Label>("table-count-label");
			_configPathLabel = root.Q<Label>("config-path-label");
			_loadingPanel = root.Q<VisualElement>("loading-panel");
			_loadingProgressBar = root.Q<ProgressBar>("loading-progress-bar");
			_loadingProgressValueLabel = root.Q<Label>("loading-progress-value");
			_loadingProgressLabel = root.Q<Label>("loading-progress-label");
			_tableListView = root.Q<ListView>("table-list-view");
			_browseButton = root.Q<Button>("browse-button");
			_saveButton = root.Q<Button>("save-button");
			_refreshButton = root.Q<Button>("refresh-button");
			_playButton = root.Q<Button>("play-button");

			if (_folderField == null || _statusLabel == null || _countLabel == null || _configPathLabel == null ||
			    _loadingPanel == null || _loadingProgressBar == null || _loadingProgressValueLabel == null ||
			    _loadingProgressLabel == null || _tableListView == null || _browseButton == null ||
			    _saveButton == null || _refreshButton == null || _playButton == null) {
				Debug.LogError("Table Select Screen UXML is missing one or more required named elements.");
				enabled = false;
				return;
			}

			_folderField.value = _config.tableFolderPath;
			_folderField.RegisterValueChangedCallback(evt => _config.tableFolderPath = evt.newValue);

			_browseButton.clicked += BrowseForFolder;
			_saveButton.clicked += SaveFolderAndRefresh;
			_refreshButton.clicked += RequestRefresh;
			_playButton.clicked += PlaySelectedTable;
			_playButton.SetEnabled(false);
			SetLoadingVisible(false);
			UpdateLoadingProgress(new RuntimePackageLoadProgress(RuntimePackageLoadStage.OpeningPackage, 0f, string.Empty));

			_configPathLabel.text = $"Config: {PlayerUserConfigStore.ConfigPath}";

			_tableListView.itemsSource = _tables;
			_tableListView.fixedItemHeight = RowHeight;
			_tableListView.selectionType = SelectionType.Single;
			_tableListView.makeItem = MakeTableRow;
			_tableListView.bindItem = BindTableRow;
			_tableListView.selectionChanged += OnTableSelectionChanged;
			_tableListView.itemsChosen += OnTablesChosen;
		}

		private VisualElement MakeTableRow()
		{
			var row = new VisualElement();
			row.AddToClassList("table-row");

			var title = new Label { name = "table-name" };
			title.AddToClassList("table-row-title");
			row.Add(title);

			var metadata = new Label { name = "table-metadata" };
			metadata.AddToClassList("table-row-metadata");
			row.Add(metadata);

			return row;
		}

		private void BindTableRow(VisualElement element, int index)
		{
			var table = _tables[index];
			element.Q<Label>("table-name").text = table.DisplayName;
			element.Q<Label>("table-metadata").text = table.MetadataLine;
		}

		private void BrowseForFolder()
		{
#if UNITY_EDITOR
			var chosenFolder = EditorUtility.OpenFolderPanel("Choose VPE table folder", _config.tableFolderPath, string.Empty);
			if (!string.IsNullOrWhiteSpace(chosenFolder)) {
				_folderField.value = chosenFolder;
				SaveFolderAndRefresh();
			}
#else
			SetStatus("Paste a folder path into the table folder field, then save it.");
#endif
		}

		private void SaveFolderAndRefresh()
		{
			_config.tableFolderPath = _folderField.value;
			if (!PlayerUserConfigStore.Save(_config)) {
				SetStatus("Could not save the folder setting. Check file permissions for your local profile folder.");
				return;
			}

			RequestRefresh();
		}

		private void RequestRefresh()
		{
			_ = RefreshTablesAsync();
		}

		private async Task RefreshTablesAsync()
		{
			if (_folderField == null) {
				return;
			}

			_refreshTokenSource?.Cancel();
			_refreshTokenSource?.Dispose();
			_refreshTokenSource = new CancellationTokenSource();
			var cancellationToken = _refreshTokenSource.Token;
			var refreshId = ++_refreshRequestId;

			_selectedTable = null;
			_tables.Clear();
			RefreshListView();

			_config.tableFolderPath = _folderField.value;
			_config.Normalize();
			_folderField.SetValueWithoutNotify(_config.tableFolderPath);

			if (string.IsNullOrWhiteSpace(_config.tableFolderPath)) {
				SetStatus("Choose a folder that contains .vpe tables.");
				return;
			}

			if (!Directory.Exists(_config.tableFolderPath)) {
				SetStatus($"Folder not found: {_config.tableFolderPath}");
				return;
			}

			string[] vpePaths;
			try {
				vpePaths = Directory.EnumerateFiles(_config.tableFolderPath, TableSearchPattern, SearchOption.TopDirectoryOnly).ToArray();
			} catch (Exception exception) {
				SetStatus($"Could not read table folder: {exception.Message}");
				return;
			}

			if (vpePaths.Length == 0) {
				SetStatus($"No .vpe files found in {_config.tableFolderPath}.");
				return;
			}

			SetStatus($"Scanning {vpePaths.Length} .vpe file(s)...");

			List<TableFileInfo> loadedTables;
			try {
				loadedTables = await Task.Run(() => LoadTables(vpePaths, cancellationToken), cancellationToken);
			} catch (OperationCanceledException) {
				return;
			} catch (Exception exception) {
				SetStatus($"Failed to scan .vpe files: {exception.Message}");
				return;
			}

			if (cancellationToken.IsCancellationRequested || refreshId != _refreshRequestId) {
				return;
			}

			_tables.AddRange(loadedTables);
			RefreshListView();
			if (TryAutoLoadFirstTable()) {
				return;
			}

			SetStatus("Pick a table from the list. Double-click also selects it.");
		}

		private static List<TableFileInfo> LoadTables(IEnumerable<string> vpePaths, CancellationToken cancellationToken)
		{
			var paths = vpePaths as string[] ?? vpePaths.ToArray();
			var files = paths.Select(path => new FileInfo(path)).Where(file => file.Exists).ToArray();
			var metadataByPath = VpeTableMetadataReader.ReadMany(files);
			var tables = new List<TableFileInfo>(files.Length);

			foreach (var fileInfo in files) {
				cancellationToken.ThrowIfCancellationRequested();
				metadataByPath.TryGetValue(fileInfo.FullName, out var metadata);
				tables.Add(new TableFileInfo(fileInfo, metadata));
			}

			tables.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName));
			return tables;
		}

		private void RefreshListView()
		{
			_tableListView?.ClearSelection();
			_tableListView?.Rebuild();

			if (_countLabel != null) {
				_countLabel.text = _tables.Count == 1 ? "1 table" : $"{_tables.Count} tables";
			}

			_playButton?.SetEnabled(false);
		}

		private bool TryAutoLoadFirstTable()
		{
			if (!autoLoadFirstTableOnStartup || _autoLoadAttempted || _tables.Count == 0) {
				return false;
			}

			_autoLoadAttempted = true;
			_selectedTable = _tables[0];
			_tableListView?.SetSelection(0);
			SetStatus($"Auto-loading first table:\n{_selectedTable.DisplayName}\n{_selectedTable.MetadataLine}");
			PlaySelectedTable();
			return true;
		}

		private void OnTableSelectionChanged(IEnumerable<object> selectedItems)
		{
			_selectedTable = selectedItems.OfType<TableFileInfo>().FirstOrDefault();
			_playButton.SetEnabled(_selectedTable != null);

			if (_selectedTable != null) {
				SetStatus($"{_selectedTable.DisplayName}\n{_selectedTable.MetadataLine}\n{_selectedTable.Path}");
			}
		}

		private void OnTablesChosen(IEnumerable<object> chosenItems)
		{
			_selectedTable = chosenItems.OfType<TableFileInfo>().FirstOrDefault();
			PlaySelectedTable();
		}

		private void PlaySelectedTable()
		{
			_ = PlaySelectedTableAsync();
		}

		private async Task PlaySelectedTableAsync()
		{
			if (_isLoadingTable) {
				return;
			}

			if (_selectedTable == null) {
				SetStatus("Select a table first.");
				return;
			}

			if (!File.Exists(_selectedTable.Path)) {
				SetStatus($"Table no longer exists: {_selectedTable.Path}");
				RequestRefresh();
				return;
			}

			_isLoadingTable = true;
			SetUiEnabled(false);
			SetLoadingVisible(true);
			SetStatus($"Loading table:\n{_selectedTable.DisplayName}\n{_selectedTable.MetadataLine}");
			UpdateLoadingProgress(new RuntimePackageLoadProgress(RuntimePackageLoadStage.OpeningPackage, 0f, $"Preparing {_selectedTable.DisplayName}..."));

			try {
				tableSelected?.Invoke(_selectedTable.Path);
				var runtimeReader = new RuntimePackageReader(_selectedTable.Path);
				var loadProgress = new Progress<RuntimePackageLoadProgress>(UpdateLoadingProgress);
				var loadedTable = await runtimeReader.ImportIntoScene(tableParent, loadProgress);

				if (_loadedTable != null && _loadedTable != loadedTable) {
					Destroy(_loadedTable);
				}

				_loadedTable = loadedTable;
				SetStatus($"Loaded {_selectedTable.DisplayName}. Starting game...");
				_document.rootVisualElement.style.display = DisplayStyle.None;
				enabled = false;
			} catch (Exception exception) {
				Debug.LogError($"Failed to load table {_selectedTable.Path}: {exception}");
				SetStatus($"Failed to load table: {exception.Message}");
				SetLoadingVisible(false);
				SetUiEnabled(true);
			} finally {
				_isLoadingTable = false;
			}
		}

		private void SetUiEnabled(bool isEnabled)
		{
			_folderField?.SetEnabled(isEnabled);
			_browseButton?.SetEnabled(isEnabled);
			_saveButton?.SetEnabled(isEnabled);
			_refreshButton?.SetEnabled(isEnabled);
			_tableListView?.SetEnabled(isEnabled);
			if (_playButton != null) {
				_playButton.SetEnabled(isEnabled && _selectedTable != null);
			}
		}

		private void SetStatus(string status)
		{
			if (_statusLabel != null) {
				_statusLabel.text = status;
			}
		}

		private void SetLoadingVisible(bool isVisible)
		{
			if (_loadingPanel == null) {
				return;
			}

			_loadingPanel.style.display = isVisible ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private void UpdateLoadingProgress(RuntimePackageLoadProgress progress)
		{
			var percent = Mathf.Clamp(progress.Percent, 0, 100);

			if (_loadingProgressBar != null) {
				_loadingProgressBar.lowValue = 0f;
				_loadingProgressBar.highValue = 100f;
				_loadingProgressBar.value = percent;
				_loadingProgressBar.title = $"{percent}%";
			}

			if (_loadingProgressValueLabel != null) {
				_loadingProgressValueLabel.text = $"{percent}%";
			}

			if (_loadingProgressLabel != null) {
				_loadingProgressLabel.text = progress.Message;
			}
		}

		private sealed class TableFileInfo
		{
			public TableFileInfo(FileInfo fileInfo, VpeTableMetadataSummary metadata)
			{
				Path = fileInfo.FullName;
				DirectoryPath = fileInfo.DirectoryName ?? string.Empty;
				FileName = System.IO.Path.GetFileNameWithoutExtension(fileInfo.Name);
				DisplayName = string.IsNullOrWhiteSpace(metadata?.Title) ? FileName : metadata.Title;
				Manufacturer = string.IsNullOrWhiteSpace(metadata?.Manufacturer) ? "Unknown manufacturer" : metadata.Manufacturer;
				Year = metadata?.OriginalReleaseYear?.ToString() ?? "Unknown year";
				PrimaryAuthors = FormatAuthors(metadata?.PrimaryAuthors);
				ModifiedLabel = fileInfo.LastWriteTime.ToString("g");
				SizeLabel = FormatSize(fileInfo.Length);
				MetadataLine = $"{Manufacturer} | {Year} | {PrimaryAuthors}";
			}

			public string Path { get; }
			public string DirectoryPath { get; }
			public string FileName { get; }
			public string DisplayName { get; }
			public string Manufacturer { get; }
			public string Year { get; }
			public string PrimaryAuthors { get; }
			public string ModifiedLabel { get; }
			public string SizeLabel { get; }
			public string MetadataLine { get; }

			private static string FormatAuthors(IReadOnlyList<string> authors)
			{
				if (authors == null || authors.Count == 0) {
					return "Unknown primary authors";
				}

				return string.Join(", ", authors);
			}

			private static string FormatSize(long bytes)
			{
				if (bytes < 1024) {
					return $"{bytes} B";
				}

				var kilobytes = bytes / 1024d;
				if (kilobytes < 1024) {
					return $"{kilobytes:0.#} KB";
				}

				var megabytes = kilobytes / 1024d;
				return $"{megabytes:0.#} MB";
			}
		}
	}
}
