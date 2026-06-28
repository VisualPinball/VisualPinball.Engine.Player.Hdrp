// Visual Pinball Engine - Player
//
// Keeps the HDRP runtime-material shader variants alive in standalone builds.
//
// Why this exists:
//   HdrpMaterialResolver builds HDRP/Lit materials at runtime from .vpe data and flips
//   shader_feature keywords (refraction, transmission, SSR-transparent, thickness, ...) into
//   combinations that no material asset carries at build time. Those are shader_feature (not
//   multi_compile) variants, so Unity only puts them in a build when a build-time material OR a
//   preloaded ShaderVariantCollection references them. The editor looks correct only because it
//   JIT-compiles variants on demand; a player build has no shader compiler and substitutes a
//   wrong "scored" variant -> dead transparency, broken refraction/reflections.
//
//   Fix = capture the variants the resolver actually draws into a ShaderVariantCollection and
//   reference it in Graphics > Preloaded Shaders.
//
// Capture workflow (the one manual step Unity has no scripting API for):
//   1. VPE > Shaders > Open Shader Tracking Settings  (Project Settings > Graphics).
//      Under "Shader Loading" / "Currently tracked", click Clear.
//   2. Enter Play mode and load a table (VPE > Load Test > Launch). Pan the camera so every
//      insert / plastic / ramp / post renders. Load more tables without clearing to broaden
//      coverage (the tracked set accumulates across the session).
//   3. Click "Save to asset..." and save to VpeShaderVariants.CollectionPath.
//   4. VPE > Shaders > Wire Variant Collection Into Preloaded Shaders.
//   5. Rebuild.
//
// VpeShaderVariantBuildGuard then fails any standalone build whose collection is missing,
// unwired, or empty, so this can't silently regress after a settings reset or fresh checkout.

using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace VisualPinball.Engine.Player.Editor
{
	public static class VpeShaderVariants
	{
		// Save the captured collection here so the wiring and the build guard can find it.
		public const string CollectionPath = "Assets/Settings/VpeResolverVariants.shadervariants";

		[MenuItem("VPE/Shaders/Wire Variant Collection Into Preloaded Shaders")]
		public static void WireIntoPreloadedShaders()
		{
			var svc = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(CollectionPath);
			if (!svc) {
				EditorUtility.DisplayDialog(
					"VPE Shader Variants",
					$"No ShaderVariantCollection found at:\n{CollectionPath}\n\n" +
					"Capture it first:\n" +
					"1. Project Settings > Graphics > Shader Loading > Clear\n" +
					"2. Play and load a table, pan the camera over the inserts/plastics\n" +
					$"3. 'Save to asset...' to {CollectionPath}",
					"OK");
				return;
			}

			if (AddToPreloadedShaders(svc)) {
				Debug.Log($"VpeShaderVariants: added '{svc.name}' ({svc.variantCount} variants) to Preloaded Shaders.");
			} else {
				Debug.Log($"VpeShaderVariants: '{svc.name}' already preloaded ({svc.variantCount} variants).");
			}
		}

		[MenuItem("VPE/Shaders/Open Shader Tracking Settings")]
		public static void OpenShaderTrackingSettings()
		{
			SettingsService.OpenProjectSettings("Project/Graphics");
		}

		// Returns true if it added the collection, false if it was already present.
		public static bool AddToPreloadedShaders(ShaderVariantCollection svc)
		{
			var so = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
			var preloaded = so.FindProperty("m_PreloadedShaders");
			if (IsInPreloaded(preloaded, svc)) {
				return false;
			}

			var idx = preloaded.arraySize;
			preloaded.InsertArrayElementAtIndex(idx);
			preloaded.GetArrayElementAtIndex(idx).objectReferenceValue = svc;
			so.ApplyModifiedProperties();
			AssetDatabase.SaveAssets();
			return true;
		}

		public static bool IsPreloaded(ShaderVariantCollection svc)
		{
			var so = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
			return IsInPreloaded(so.FindProperty("m_PreloadedShaders"), svc);
		}

		private static bool IsInPreloaded(SerializedProperty preloaded, ShaderVariantCollection svc)
		{
			for (var i = 0; i < preloaded.arraySize; i++) {
				if (preloaded.GetArrayElementAtIndex(i).objectReferenceValue == svc) {
					return true;
				}
			}
			return false;
		}
	}

	// Gate standalone player builds: a missing/unwired/empty collection means runtime-built HDRP
	// materials (transparent inserts/plastics) will render broken, so fail loudly instead.
	public class VpeShaderVariantBuildGuard : IPreprocessBuildWithReport
	{
		public int callbackOrder => 0;

		public void OnPreprocessBuild(BuildReport report)
		{
			if (report.summary.platformGroup != BuildTargetGroup.Standalone) {
				return;
			}

			var svc = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(VpeShaderVariants.CollectionPath);
			if (!svc) {
				throw new BuildFailedException(
					$"VPE: no ShaderVariantCollection at '{VpeShaderVariants.CollectionPath}'. " +
					"Runtime-built HDRP materials (transparent inserts/plastics) will render broken in the build. " +
					"Capture variants (Project Settings > Graphics > Shader Loading > Clear, Play + load a table, " +
					"Save to asset) then run 'VPE > Shaders > Wire Variant Collection Into Preloaded Shaders'.");
			}

			if (svc.variantCount == 0) {
				throw new BuildFailedException(
					$"VPE: '{svc.name}' is empty (0 variants). Re-capture with a table loaded in Play mode.");
			}

			if (!VpeShaderVariants.IsPreloaded(svc)) {
				throw new BuildFailedException(
					$"VPE: '{svc.name}' exists but is not in Graphics > Preloaded Shaders. " +
					"Run 'VPE > Shaders > Wire Variant Collection Into Preloaded Shaders' before building.");
			}

			Debug.Log($"VpeShaderVariantBuildGuard: OK - '{svc.name}' preloaded with {svc.variantCount} variants.");
		}
	}
}
