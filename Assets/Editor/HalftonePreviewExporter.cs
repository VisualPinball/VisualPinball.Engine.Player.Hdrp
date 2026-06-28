using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VisualPinball.Engine.Player;

/// <summary>
/// Editor utility: renders the first table's lights-off shot through the VPE/ColorHalftone
/// shader using the MainMenuScreen's current background settings, and writes just the effect
/// (no menu UI) to a PNG in the Assets folder. Menu: VPE > Export Halftone Preview.
/// </summary>
public static class HalftonePreviewExporter
{
	[MenuItem("VPE/Export Halftone Preview")]
	public static void Export()
	{
		const int width = 1920;
		const int height = 1080;
		const string outputPath = "Assets/halftone_effect.png";

		// --- current background settings from the MainMenuScreen in the scene (with fallbacks) ---
		float dotSize = 30f, zoom = 2.5f, angle = 45f, edgeAA = 1.5f;
		Color paper = new Color(0.91f, 0.875f, 0.83f, 1f);
		Color ink = new Color(0.10f, 0.06f, 0.09f, 1f);

		var menu = Object.FindFirstObjectByType<MainMenuScreen>(FindObjectsInactive.Include);
		if (menu != null) {
			var so = new SerializedObject(menu);
			dotSize = GetFloat(so, "bgDotSize", dotSize);
			zoom = GetFloat(so, "bgZoom", zoom);
			angle = GetFloat(so, "bgAngle", angle);
			edgeAA = GetFloat(so, "bgEdgeAA", edgeAA);
			var pp = so.FindProperty("bgPaperColor"); if (pp != null) paper = pp.colorValue;
			var ip = so.FindProperty("bgInkColor"); if (ip != null) ink = ip.colorValue;
		}

		// --- source: first table's lights-off shot ---
		var cfg = PlayerUserConfigStore.Load();
		var folder = cfg != null ? cfg.tableFolderPath : null;
		if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) {
			Debug.LogError("HalftonePreviewExporter: table folder not found.");
			return;
		}
		var vpe = Directory.EnumerateFiles(folder, "*.vpe", SearchOption.TopDirectoryOnly).FirstOrDefault();
		if (vpe == null) {
			Debug.LogError("HalftonePreviewExporter: no .vpe in table folder.");
			return;
		}
		var shots = TableScreenshotLoader.Load(vpe, 1024);
		var src = shots != null ? (shots.LightsOff != null ? shots.LightsOff : shots.Hdri) : null;
		if (src == null) {
			Debug.LogError("HalftonePreviewExporter: no lights-off screenshot in " + vpe);
			shots?.Dispose();
			return;
		}

		// --- render the halftone (same material setup as MainMenuScreen) ---
		var mat = new Material(Shader.Find("VPE/ColorHalftone"));
		mat.SetFloat("_DotSize", dotSize);
		mat.SetFloat("_Angle", angle);
		mat.SetFloat("_Zoom", zoom);
		mat.SetFloat("_EdgeAA", edgeAA);
		mat.SetColor("_PaperColor", paper);
		mat.SetColor("_InkColor", ink);
		mat.SetFloat("_TexAspect", (float)src.width / src.height);
		mat.SetVector("_Resolution", new Vector4(width, height, 0f, 0f));

		var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
		var prev = RenderTexture.active;
		Graphics.Blit(src, rt, mat);
		RenderTexture.active = rt;
		var outTex = new Texture2D(width, height, TextureFormat.RGBA32, false);
		outTex.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
		outTex.Apply();
		RenderTexture.active = prev;

		File.WriteAllBytes(outputPath, outTex.EncodeToPNG());

		Object.DestroyImmediate(outTex);
		rt.Release();
		Object.DestroyImmediate(rt);
		Object.DestroyImmediate(mat);
		shots.Dispose();

		AssetDatabase.Refresh();
		Debug.Log($"HalftonePreviewExporter: wrote {outputPath} ({width}x{height}) dot={dotSize} zoom={zoom}.");
	}

	private static float GetFloat(SerializedObject so, string name, float fallback)
	{
		var p = so.FindProperty(name);
		return p != null ? p.floatValue : fallback;
	}
}
