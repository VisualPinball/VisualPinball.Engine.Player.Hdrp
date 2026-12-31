// Visual Pinball Engine - HDRP Player
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using VisualPinball.Engine.Player.Editor;
using VisualPinball.Engine.Unity.Hdrp.Editor;

namespace VisualPinball.Engine.Player.Hdrp.Editor
{
	/// <summary>
	/// The variants the HDRP player draws with: each quality level's shadow filtering and screen space shadows go
	/// together, and the VR level's are the only ones for both eyes and for rooms.
	/// </summary>
	public sealed class HdrpShaderVariantFilter : ShaderVariantFilter
	{
		private const string VrQualityLevel = "VR";

		private static readonly Dictionary<HDShadowFilteringQuality, ShaderKeyword> Punctual = new() {
			[HDShadowFilteringQuality.Low] = new ShaderKeyword("PUNCTUAL_SHADOW_LOW"),
			[HDShadowFilteringQuality.Medium] = new ShaderKeyword("PUNCTUAL_SHADOW_MEDIUM"),
			[HDShadowFilteringQuality.High] = new ShaderKeyword("PUNCTUAL_SHADOW_HIGH"),
		};
		private static readonly Dictionary<HDShadowFilteringQuality, ShaderKeyword> Directional = new() {
			[HDShadowFilteringQuality.Low] = new ShaderKeyword("DIRECTIONAL_SHADOW_LOW"),
			[HDShadowFilteringQuality.Medium] = new ShaderKeyword("DIRECTIONAL_SHADOW_MEDIUM"),
			[HDShadowFilteringQuality.High] = new ShaderKeyword("DIRECTIONAL_SHADOW_HIGH"),
		};
		private static readonly ShaderKeyword ScreenSpaceShadowsOn = new("SCREEN_SPACE_SHADOWS_ON");
		private static readonly ShaderKeyword ScreenSpaceShadowsOff = new("SCREEN_SPACE_SHADOWS_OFF");

		private readonly HDShadowInitParameters[] _levels;
		private readonly HDShadowInitParameters[] _vrLevel;

		public HdrpShaderVariantFilter()
		{
			var levels = Enumerable.Range(0, QualitySettings.names.Length)
				.Select(i => (Name: QualitySettings.names[i], Asset: (QualitySettings.GetRenderPipelineAssetAt(i) ?? GraphicsSettings.defaultRenderPipeline) as HDRenderPipelineAsset))
				.Append((Name: null, Asset: GraphicsSettings.defaultRenderPipeline as HDRenderPipelineAsset))
				.Where(l => l.Asset)
				.ToArray();
			HDShadowInitParameters Shadows(HDRenderPipelineAsset asset) => asset.currentPlatformRenderPipelineSettings.hdShadowInitParams;
			_levels = levels.Select(l => l.Asset).Distinct().Select(Shadows).ToArray();
			_vrLevel = levels.Where(l => l.Name == VrQualityLevel).Select(l => Shadows(l.Asset)).ToArray();
		}

		protected override bool Applies => _levels.Length > 0 && _vrLevel.Length > 0;

		protected override bool IsRoomMaterial(Shader shader, Func<ShaderKeyword, bool> isOn) => HdrpShaderVariants.IsRoomMaterial(shader, isOn);

		protected override bool CanDraw(string pass, Func<ShaderKeyword, bool> isOn, bool vrOnly)
		{
			foreach (var level in vrOnly ? _vrLevel : _levels) {
				if (Matches(isOn, Punctual, level.punctualShadowFilteringQuality)
					&& Matches(isOn, Directional, level.directionalShadowFilteringQuality)
					&& !isOn(level.supportScreenSpaceShadows ? ScreenSpaceShadowsOff : ScreenSpaceShadowsOn)) {
					return true;
				}
			}
			return false;
		}

		// a pass that draws no shadows has none of the keywords
		private static bool Matches(Func<ShaderKeyword, bool> isOn, Dictionary<HDShadowFilteringQuality, ShaderKeyword> qualities, HDShadowFilteringQuality quality)
		{
			foreach (var (key, keyword) in qualities) {
				if (key != quality && isOn(keyword)) {
					return false;
				}
			}
			return true;
		}
	}
}
