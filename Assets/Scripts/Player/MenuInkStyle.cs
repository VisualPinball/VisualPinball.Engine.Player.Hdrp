using UnityEngine;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// The tweakable look of the hand-drawn menu UI. <see cref="MainMenuScreen"/> owns one, fills it
	/// from its serialized Inspector fields, and passes it to the drawers; because the
	/// <c>generateVisualContent</c> callbacks read it live, changing the Inspector values in Play mode
	/// updates the UI immediately (MainMenuScreen repaints on change).
	/// </summary>
	public sealed class MenuInkStyle
	{
		public Color Paper = new(0.93f, 0.90f, 0.83f);
		public Color Ink = new(0.10f, 0.06f, 0.09f);   // the halftone shader's ink colour
		public Color Accent = new(1f, 0.40f, 0f);      // #ff6600, the active/selected highlight
		public Color ButtonText = new(0.98f, 0.97f, 0.94f);
		public Color ArrowColor = new(0.92f, 0.90f, 0.84f);

		public float ButtonRough = 1.2f;
		public float ButtonWave = 18f;
		public float ButtonRadius = 6f;

		public float PanelRough = 2f;
		public float PanelWave = 40f;
		public float PanelBorder = 2.5f;
		public float PanelRadius = 6f;

		public float SeparatorThickness = 2.5f;
		public float SeparatorRough = 1.2f;

		public float ArrowRough = 2f;
		public float TabAnimSeconds = 0.28f;
	}
}
