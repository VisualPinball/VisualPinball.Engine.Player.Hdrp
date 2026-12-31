// Visual Pinball Engine - HDRP Player
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace VisualPinball.Engine.Player.Hdrp.Tests
{
	/// <summary>A build has the shader variants that some quality level draws with, and no others.</summary>
	public sealed class HdrpShaderVariantFilterTests
	{
		// the filter is in the project's predefined editor assembly, which a test assembly can't reference
		private static readonly Type Filter = Type.GetType("VisualPinball.Engine.Player.Hdrp.Editor.HdrpShaderVariantFilter, Assembly-CSharp-Editor", true);

		private const string Vr = "PUNCTUAL_SHADOW_MEDIUM DIRECTIONAL_SHADOW_MEDIUM SCREEN_SPACE_SHADOWS_OFF";
		private const string Room = "_DOUBLESIDED_ON _MASKMAP _NORMALMAP _NORMALMAP_TANGENT_SPACE";

		private static bool Keeps(string shader, string keywords, bool runsVr = true)
		{
			var names = keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			var filter = Activator.CreateInstance(Filter);
			return (bool)Filter.GetMethod("Keeps").Invoke(filter, new object[] { Shader.Find(shader), "Forward", (Func<ShaderKeyword, bool>)(k => names.Contains(k.name)), runsVr });
		}

		[TestCase("", ExpectedResult = true)]
		[TestCase("_NORMALMAP _MASKMAP _MATERIAL_FEATURE_CLEAR_COAT", ExpectedResult = true, TestName = "a table's material")]
		[TestCase("STEREO_INSTANCING_ON _MATERIAL_FEATURE_CLEAR_COAT " + Vr, ExpectedResult = true, TestName = "a table's material in VR")]
		[TestCase("LIGHTMAP_ON _MATERIAL_FEATURE_CLEAR_COAT " + Vr, ExpectedResult = false, TestName = "only rooms have lightmaps")]
		[TestCase("STEREO_INSTANCING_ON LIGHTMAP_ON DIRLIGHTMAP_COMBINED " + Room + " " + Vr, ExpectedResult = true, TestName = "a room in VR")]
		[TestCase("LIGHTMAP_ON " + Room + " " + Vr, ExpectedResult = true, TestName = "a room on a monitor, for the room check")]
		[TestCase("STEREO_INSTANCING_ON PUNCTUAL_SHADOW_LOW", ExpectedResult = false, TestName = "another level's shadows in VR")]
		[TestCase("STEREO_INSTANCING_ON SCREEN_SPACE_SHADOWS_ON", ExpectedResult = false, TestName = "screen space shadows in VR")]
		[TestCase("DEBUG_DISPLAY", ExpectedResult = false)]
		[TestCase("LOD_FADE_CROSSFADE", ExpectedResult = false)]
		[TestCase("DOTS_INSTANCING_ON", ExpectedResult = false)]
		[TestCase("INSTANCING_ON", ExpectedResult = true)]
		public bool KeepsWhatAQualityLevelDraws(string keywords) => Keeps("HDRP/Lit", keywords);

		[TestCase(Vr, ExpectedResult = true)]
		[TestCase("STEREO_INSTANCING_ON " + Vr, ExpectedResult = false)]
		[TestCase("LIGHTMAP_ON " + Room + " " + Vr, ExpectedResult = false)]
		public bool KeepsWhatAMonitorDrawsWhereVrDoesNotRun(string keywords) => Keeps("HDRP/Lit", keywords, false);

		[Test]
		public void OtherShadersHaveNoLightmaps()
		{
			Assert.That(Keeps("HDRP/LayeredLit", "LIGHTMAP_ON " + Vr), Is.False);
			Assert.That(Keeps("HDRP/LayeredLit", "STEREO_INSTANCING_ON " + Vr), Is.True);
		}

		[Test]
		public void EveryQualityLevelKeepsItsShadows()
		{
			foreach (var level in Enumerable.Range(0, QualitySettings.names.Length)) {
				var asset = QualitySettings.GetRenderPipelineAssetAt(level) as HDRenderPipelineAsset;
				if (!asset) {
					continue;
				}
				var shadows = asset.currentPlatformRenderPipelineSettings.hdShadowInitParams;
				var keywords = $"PUNCTUAL_SHADOW_{shadows.punctualShadowFilteringQuality} DIRECTIONAL_SHADOW_{shadows.directionalShadowFilteringQuality} SCREEN_SPACE_SHADOWS_{(shadows.supportScreenSpaceShadows ? "ON" : "OFF")}";
				Assert.That(Keeps("HDRP/Lit", keywords.ToUpperInvariant()), Is.True, QualitySettings.names[level]);
			}
		}
	}
}
