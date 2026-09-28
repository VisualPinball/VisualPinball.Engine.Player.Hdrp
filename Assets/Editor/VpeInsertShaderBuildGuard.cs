// Visual Pinball Engine - HDRP Player
// SPDX-License-Identifier: GPL-3.0-or-later

using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace VisualPinball.Engine.Player.Hdrp.Editor
{
	/// <summary>
	/// The insert resolver clones these Resources materials when it reads a table package.
	/// Keeping them as build assets also retains their Shader Graph variants.
	/// </summary>
	public sealed class VpeInsertShaderBuildGuard : IPreprocessBuildWithReport
	{
		private const string MaterialFolder = "Assets/Runtime/Resources/Materials/";

		public int callbackOrder => 0;

		public void OnPreprocessBuild(BuildReport report)
		{
			if (report.summary.platformGroup != BuildTargetGroup.Standalone) { return; }
			RequireTemplate("VpeInsertHybridTemplate", "Visual Pinball/Insert Hybrid");
			RequireTemplate("VpeInsertCoverTemplate", "Visual Pinball/Insert Cover");
		}

		private static void RequireTemplate(string assetName, string shaderName)
		{
			var path = MaterialFolder + assetName + ".mat";
			var material = AssetDatabase.LoadAssetAtPath<Material>(path);
			if (!material || !material.shader || material.shader.name != shaderName) {
				throw new BuildFailedException($"VPE: '{path}' must use the '{shaderName}' shader so packaged inserts render in the HDRP player.");
			}
		}
	}
}
