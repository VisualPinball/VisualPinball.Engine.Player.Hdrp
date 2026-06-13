using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// The settings section of the main menu. Currently a single "Performance" group exposing the
	/// texture cook options (size, compression) in plain language. Settings persist into the
	/// player config and apply on the next table load — the texture cache re-cooks itself when
	/// they change.
	/// </summary>
	public sealed class SettingsScreen
	{
		private readonly VisualElement _root;
		private readonly PlayerUserConfig _config;
		private readonly Color _paper;
		private readonly Color _ink;
		private readonly Color _fg;
		private readonly Action _onTableFolderChanged;
		private readonly List<(string Value, Label Button)> _sizeOptions = new();
		private readonly List<(bool Value, Label Button)> _compressionOptions = new();
		private TextField _folderField;
		private Button _browseButton;

		public SettingsScreen(VisualElement root, PlayerUserConfig config, Color paper, Color ink, Action onTableFolderChanged = null)
		{
			_root = root;
			_config = config;
			_paper = paper;
			_ink = ink;
			_onTableFolderChanged = onTableFolderChanged;
			// text and accents must contrast against the paper card, whatever the theme: dark ink
			// on light paper, white on a dark paper
			var paperLuminance = 0.2126f * paper.r + 0.7152f * paper.g + 0.0722f * paper.b;
			_fg = paperLuminance > 0.5f ? ink : Color.white;

			if (_root == null) {
				return;
			}

			StylePanel();
			BuildTableFolder();
			BuildOptions();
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
			var panel = _root.Q<VisualElement>("settings-panel");
			if (panel != null) {
				panel.style.backgroundColor = _paper;
				SetBorderColor(panel, _ink);
				panel.style.borderTopWidth = 2f;
				panel.style.borderBottomWidth = 2f;
				panel.style.borderLeftWidth = 2f;
				panel.style.borderRightWidth = 2f;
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
			var hairline = new Color(_fg.r, _fg.g, _fg.b, 0.18f);
			foreach (var row in _root.Query<VisualElement>(className: "settings-row").ToList()) {
				row.style.borderTopColor = hairline;
			}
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
					input.style.backgroundColor = new Color(_fg.r, _fg.g, _fg.b, 0.08f);
					SetBorderColor(input, new Color(_fg.r, _fg.g, _fg.b, 0.3f));
				}
				_folderField.RegisterCallback<KeyDownEvent>(evt => {
					if (evt.keyCode is KeyCode.Return or KeyCode.KeypadEnter) {
						ApplyFolder(_folderField.value);
					}
				});
			}

			if (_browseButton != null) {
				_browseButton.style.backgroundColor = Color.clear;
				_browseButton.style.color = new Color(_fg.r, _fg.g, _fg.b, 0.85f);
				SetBorderColor(_browseButton, new Color(_fg.r, _fg.g, _fg.b, 0.4f));
				_browseButton.style.borderTopWidth = 1f;
				_browseButton.style.borderBottomWidth = 1f;
				_browseButton.style.borderLeftWidth = 1f;
				_browseButton.style.borderRightWidth = 1f;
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

		private static Label MakeOption(VisualElement host, string text)
		{
			var button = new Label(text);
			button.AddToClassList("settings-option");
			host.Add(button);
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
				StyleOption(button, _config.textureSize == value);
			}
			foreach (var (value, button) in _compressionOptions) {
				StyleOption(button, _config.compressTextures == value);
			}
		}

		private void StyleOption(Label button, bool selected)
		{
			if (selected) {
				button.style.backgroundColor = _fg;
				button.style.color = _paper;
				SetBorderColor(button, _fg);
			} else {
				button.style.backgroundColor = Color.clear;
				button.style.color = new Color(_fg.r, _fg.g, _fg.b, 0.8f);
				SetBorderColor(button, new Color(_fg.r, _fg.g, _fg.b, 0.35f));
			}
		}

		private static void SetBorderColor(VisualElement element, Color color)
		{
			element.style.borderTopColor = color;
			element.style.borderBottomColor = color;
			element.style.borderLeftColor = color;
			element.style.borderRightColor = color;
		}
	}
}
