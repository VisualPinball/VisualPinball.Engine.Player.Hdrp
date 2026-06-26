using System.Diagnostics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using VisualPinball.Unity.Simulation;

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// A cheap, toggleable (F1) on-screen performance overlay: FPS, CPU/GPU frame time (and which is the
	/// bottleneck), physics real-time factor + per-tick cost, input→coil latency, and a small frame-time
	/// graph. Renders in its own UI panel (shared PanelSettings, high sort order) so it stays visible during
	/// gameplay, when the menu's root is hidden. Sim metrics come from the per-table
	/// <see cref="SimulationThreadComponent"/>; CPU/GPU come from <see cref="FrameTimingManager"/>.
	/// </summary>
	public sealed class PerfOverlay : MonoBehaviour
	{
		private const int Samples = 140;
		private static readonly Color TextColor = new(0.93f, 0.93f, 0.93f);
		private static readonly Color WarnColor = new(1f, 0.45f, 0.30f);
		private static readonly Color DimColor = new(0.6f, 0.6f, 0.6f);
		private static readonly Color GraphColor = new(1f, 0.4f, 0f);

		private UIDocument _doc;
		private VisualElement _panel;
		private Label _fpsLabel, _cpuLabel, _gpuLabel, _physLabel, _latLabel;
		private VisualElement _graph;
		private bool _visible; // off by default; toggled with F1

		private readonly float[] _frameMs = new float[Samples];
		private int _frameHead;

		private SimulationThreadComponent _sim;
		private float _simSearchTimer;

		private readonly FrameTiming[] _ft = new FrameTiming[1];
		private bool _frameTimingOk;

		private float _fps, _cpuMs, _gpuMs;
		private float _inputLatencyMs;
		private float _textTimer;

		private void Update()
		{
			var kb = Keyboard.current;
			if (kb != null && kb.f1Key.wasPressedThisFrame) {
				SetVisible(!_visible);
			}
			if (_panel == null) {
				TryBuild();
				if (_panel == null) {
					return;
				}
			}
			if (!_visible) {
				return;
			}

			Sample();
			_textTimer += Time.unscaledDeltaTime;
			if (_textTimer >= 0.2f) {
				_textTimer = 0f;
				UpdateText();
			}
			_graph.MarkDirtyRepaint();
		}

		private void SetVisible(bool visible)
		{
			_visible = visible;
			if (_panel != null) {
				_panel.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
			}
		}

		private void Sample()
		{
			var totalMs = Time.unscaledDeltaTime * 1000f;
			_frameMs[_frameHead] = totalMs;
			_frameHead = (_frameHead + 1) % Samples;

			FrameTimingManager.CaptureFrameTimings();
			_frameTimingOk = FrameTimingManager.GetLatestTimings(1, _ft) > 0;
			var cpu = _frameTimingOk ? (float)_ft[0].cpuFrameTime : totalMs;
			var gpu = _frameTimingOk ? (float)_ft[0].gpuFrameTime : 0f;

			var fps = totalMs > 0.0001f ? 1000f / totalMs : 0f;
			_fps = Mathf.Lerp(_fps, fps, 0.1f);
			_cpuMs = Mathf.Lerp(_cpuMs, cpu, 0.1f);
			_gpuMs = Mathf.Lerp(_gpuMs, gpu, 0.1f);
		}

		private void UpdateText()
		{
			_fpsLabel.text = $"{Mathf.RoundToInt(_fps)} FPS";
			_cpuLabel.text = $"CPU   {_cpuMs:0.0} ms";
			if (_frameTimingOk) {
				_gpuLabel.style.display = DisplayStyle.Flex;
				_gpuLabel.text = _gpuMs >= _cpuMs ? $"GPU   {_gpuMs:0.0} ms  · GPU-bound" : $"GPU   {_gpuMs:0.0} ms  · CPU-bound";
			} else {
				_gpuLabel.style.display = DisplayStyle.None;
			}

			EnsureSim();
			if (_sim != null) {
				var snap = _sim.GetCurrentSnapshot();
				var speed = _sim.SimulationThreadSpeedX;
				_physLabel.style.display = DisplayStyle.Flex;
				_physLabel.text = $"Phys  {snap.SimulationTickDurationUsec / 1000f:0.00} ms  · {speed:0.00}x";
				_physLabel.style.color = speed > 0.01f && speed < 0.95f ? WarnColor : TextColor;

				var inLat = _sim.SampleInputLatencyMs();
				if (inLat > 0.01f) {
					_inputLatencyMs = inLat;
				}
				var nowUsec = Stopwatch.GetTimestamp() * 1_000_000L / Stopwatch.Frequency;
				var age = snap.PublishRealTimeUsec > 0 ? (nowUsec - snap.PublishRealTimeUsec) / 1000f : -1f;
				var ageStr = age >= 0f ? $"  · age {age:0.0} ms" : "";
				_latLabel.style.display = DisplayStyle.Flex;
				_latLabel.text = _inputLatencyMs > 0f
					? $"Input {_inputLatencyMs:0.0} ms{ageStr}"
					: $"Input  — (flip){ageStr}";
			} else {
				_physLabel.style.display = DisplayStyle.None;
				_latLabel.style.display = DisplayStyle.None;
				_inputLatencyMs = 0f;
			}
		}

		private void EnsureSim()
		{
			if (_sim != null) {
				return;
			}
			_simSearchTimer -= Time.unscaledDeltaTime;
			if (_simSearchTimer > 0f) {
				return;
			}
			_simSearchTimer = 0.5f;
			_sim = FindFirstObjectByType<SimulationThreadComponent>();
		}

		private void TryBuild()
		{
			_doc ??= GetComponent<UIDocument>();
			var root = _doc != null ? _doc.rootVisualElement : null;
			if (root == null) {
				return;
			}
			root.pickingMode = PickingMode.Ignore;

			_panel = new VisualElement { name = "perf-overlay" };
			_panel.pickingMode = PickingMode.Ignore;
			var s = _panel.style;
			s.position = Position.Absolute;
			s.left = 16;
			s.top = 16;
			s.paddingLeft = 14;
			s.paddingRight = 14;
			s.paddingTop = 10;
			s.paddingBottom = 10;
			s.backgroundColor = new Color(0.05f, 0.05f, 0.06f, 0.82f);
			s.borderTopLeftRadius = 6;
			s.borderTopRightRadius = 6;
			s.borderBottomLeftRadius = 6;
			s.borderBottomRightRadius = 6;
			s.display = _visible ? DisplayStyle.Flex : DisplayStyle.None;
			root.Add(_panel);

			_fpsLabel = AddLabel(20, true);
			_graph = new VisualElement();
			_graph.style.height = 46;
			_graph.style.marginTop = 4;
			_graph.style.marginBottom = 6;
			_graph.pickingMode = PickingMode.Ignore;
			_graph.generateVisualContent += DrawGraph;
			_panel.Add(_graph);
			_cpuLabel = AddLabel(13, false);
			_gpuLabel = AddLabel(13, false);
			_physLabel = AddLabel(13, false);
			_latLabel = AddLabel(13, false);
		}

		private Label AddLabel(int fontSize, bool bold)
		{
			var l = new Label { pickingMode = PickingMode.Ignore };
			l.style.color = TextColor;
			l.style.fontSize = fontSize;
			l.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
			l.style.marginTop = 1;
			_panel.Add(l);
			return l;
		}

		// A small frame-time line graph: orange line of the last N frame times, with a 60 fps (16.7 ms)
		// reference line. Auto-scales to a 33 ms (30 fps) floor or the recent peak.
		private void DrawGraph(MeshGenerationContext mgc)
		{
			var w = _graph.layout.width;
			var h = _graph.layout.height;
			if (w < 8f || h < 8f) {
				return;
			}
			var max = 33.3f;
			for (var i = 0; i < Samples; i++) {
				if (_frameMs[i] > max) {
					max = _frameMs[i];
				}
			}
			var p = mgc.painter2D;

			// 60 fps reference
			var refY = h - 16.7f / max * h;
			p.strokeColor = new Color(1f, 1f, 1f, 0.18f);
			p.lineWidth = 1f;
			p.BeginPath();
			p.MoveTo(new Vector2(0f, refY));
			p.LineTo(new Vector2(w, refY));
			p.Stroke();

			// frame-time line (oldest -> newest left to right)
			p.strokeColor = GraphColor;
			p.lineWidth = 1.5f;
			p.lineJoin = LineJoin.Round;
			p.BeginPath();
			for (var i = 0; i < Samples; i++) {
				var idx = (_frameHead + i) % Samples;
				var x = i / (float)(Samples - 1) * w;
				var y = h - Mathf.Clamp01(_frameMs[idx] / max) * h;
				if (i == 0) {
					p.MoveTo(new Vector2(x, y));
				} else {
					p.LineTo(new Vector2(x, y));
				}
			}
			p.Stroke();
		}
	}
}
