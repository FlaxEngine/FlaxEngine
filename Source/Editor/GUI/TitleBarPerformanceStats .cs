// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEditor.Options;
using FlaxEngine;
using FlaxEngine.GUI;
using System;

namespace FlaxEditor.GUI
{
    internal sealed class TitleBarPerformanceStats : Control
    {
        private const float OuterPadding = 4.0f;
        private const float MetricGap = 4.0f;
        private const float FpsWidth = 52.0f;
        private const float RamWidth = 84.0f;
        private const float VramWidth = 94.0f;
        private const float CpuWidth = 84.0f;
        private const float GpuWidth = 84.0f;

        private float _refreshTimer, _focusTimer;
        private int _fps;
        private string _ram, _vram, _cpu, _gpu;
        private InterfaceOptions.EditorPerformanceStats _requestedValues, _visibleValues;
        private bool _enabledByOptions, _isDraggingWindow;
        private Float2 _dragStartMouse;
        private Float2 _dragStartWindowPosition;

        private bool showTitleBarPerformanceStats => Editor.Instance.Options.Options.Interface.TitleBarPerformanceStats != InterfaceOptions.EditorPerformanceStats.None;

        /// <summary>
        /// Optional callback used to start the owning title bar drag action.
        /// </summary>
        public Action StartTitleBarDrag { get; set; }

        public TitleBarPerformanceStats()
        : base(0, 0, 0, 28)
        {
            AutoFocus = false;
            TooltipText = "Live editor performance. Right-click to configure.";
        }

        public override void Update(float deltaTime)
        {
            base.Update(deltaTime);

            if (Engine.HasFocus)
                _focusTimer += deltaTime;
            else
                _focusTimer = 0;

            _refreshTimer -= deltaTime;
            if (_refreshTimer > 0.0f)
                return;
            _refreshTimer = 0.4f;

            var options = Editor.Instance.Options.Options.Interface;
            _enabledByOptions = showTitleBarPerformanceStats && options.TitleBarPerformanceStats != InterfaceOptions.EditorPerformanceStats.None;
            Visible = _enabledByOptions;
            if (!_enabledByOptions)
                return;

            _requestedValues = options.TitleBarPerformanceStats;
            var stats = ProfilingTools.Stats;
            _fps = stats.FPS;
            _ram = FormatBytes(stats.ProcessMemory.UsedPhysicalMemory);
            _vram = FormatBytes(stats.MemoryGPU.Used);
            _cpu = $"{stats.UpdateTimeMs + stats.PhysicsTimeMs + stats.DrawCPUTimeMs:0.0} ms";
            _gpu = $"{stats.DrawGPUTimeMs:0.0} ms";
            Parent?.PerformLayout();
        }

        public void FitToWidth(float availableWidth)
        {
            if (!_enabledByOptions)
            {
                Visible = false;
                return;
            }

            _visibleValues = InterfaceOptions.EditorPerformanceStats.None;
            float width = OuterPadding * 2.0f;
            TryInclude(InterfaceOptions.EditorPerformanceStats.FPS, FpsWidth, availableWidth, ref width);
            TryInclude(InterfaceOptions.EditorPerformanceStats.RAM, RamWidth, availableWidth, ref width);
            TryInclude(InterfaceOptions.EditorPerformanceStats.VRAM, VramWidth, availableWidth, ref width);
            TryInclude(InterfaceOptions.EditorPerformanceStats.CPU, CpuWidth, availableWidth, ref width);
            TryInclude(InterfaceOptions.EditorPerformanceStats.GPU, GpuWidth, availableWidth, ref width);
            Visible = _visibleValues != InterfaceOptions.EditorPerformanceStats.None;
            Width = Visible ? width : 0.0f;
        }

        private void TryInclude(InterfaceOptions.EditorPerformanceStats flag, float fieldWidth, float availableWidth, ref float width)
        {
            if ((_requestedValues & flag) == 0)
                return;
            var candidate = width + (_visibleValues == InterfaceOptions.EditorPerformanceStats.None ? 0.0f : MetricGap) + fieldWidth;
            if (candidate > availableWidth)
                return;
            width = candidate;
            _visibleValues |= flag;
        }

        private static string FormatBytes(ulong value)
        {
            const double mb = 1024.0 * 1024.0;
            const double gb = mb * 1024.0;
            return value >= gb ? $"{value / gb:0.0} GB" : $"{value / mb:0} MB";
        }

        public override void Draw()
        {
            var style = Style.Current;
            var x = OuterPadding;
            var fpsColor = _fps >= 50 ? style.ProgressNormal : (_fps >= 30 ? style.ProgressWarning : style.ProgressError);
            if (_focusTimer < 2.0f) // Don't color when unfocused (due to FPS cap)
                fpsColor = style.Foreground;

            DrawMetric(style, InterfaceOptions.EditorPerformanceStats.FPS, "FPS:", _fps.ToString(), FpsWidth, fpsColor, ref x);
            DrawMetric(style, InterfaceOptions.EditorPerformanceStats.RAM, "RAM:", _ram, RamWidth, style.Foreground, ref x);
            DrawMetric(style, InterfaceOptions.EditorPerformanceStats.VRAM, "VRAM:", _vram, VramWidth, style.Foreground, ref x);
            DrawMetric(style, InterfaceOptions.EditorPerformanceStats.CPU, "CPU:", _cpu, CpuWidth, style.Foreground, ref x);
            DrawMetric(style, InterfaceOptions.EditorPerformanceStats.GPU, "GPU:", _gpu, GpuWidth, style.Foreground, ref x);
        }

        private void DrawMetric(Style style, InterfaceOptions.EditorPerformanceStats flag, string label, string value, float fieldWidth, Color valueColor, ref float x)
        {
            if ((_visibleValues & flag) == 0)
                return;
            if (x > OuterPadding)
                x += MetricGap;

            var labelWidth = style.FontSmall.MeasureText(label).X + 4.0f;
            var labelRect = new Rectangle(x, 0.0f, labelWidth, Height);
            var valueRect = new Rectangle(labelRect.Right, 0.0f, fieldWidth - labelWidth, Height);
            Render2D.DrawText(style.FontSmall, label, labelRect, style.ForegroundGrey, TextAlignment.Near, TextAlignment.Center, TextWrapping.NoWrap);
            Render2D.DrawText(style.FontSmall, value, valueRect, valueColor, TextAlignment.Near, TextAlignment.Center, TextWrapping.NoWrap);
            x += fieldWidth;
        }

        public override bool OnMouseDoubleClick(Float2 location, MouseButton button)
        {
            if (button == MouseButton.Left)
            {
                var window = RootWindow.Window;
                if (window.IsMaximized)
                    window.Restore();
                else
                    window.Maximize();
                return true;
            }

            return base.OnMouseDoubleClick(location, button);
        }

        public override bool OnMouseDown(Float2 location, MouseButton button)
        {
            if (button != MouseButton.Left)
                return base.OnMouseDown(location, button);

            if (StartTitleBarDrag != null)
            {
                StartTitleBarDrag();
                return true;
            }

            var window = RootWindow?.Window;
            if (window == null || window.IsFullscreen || window.IsMinimized)
                return base.OnMouseDown(location, button);

            _isDraggingWindow = true;
            _dragStartMouse = Platform.MousePosition;
            _dragStartWindowPosition = window.Position;
            StartMouseCapture();
            return true;
        }

        public override void OnMouseMove(Float2 location)
        {
            if (!_isDraggingWindow)
            {
                base.OnMouseMove(location);
                return;
            }

            var root = Root;
            var window = RootWindow?.Window;
            if (root == null || window == null || !root.GetMouseButton(MouseButton.Left))
            {
                EndWindowDrag();
                return;
            }

            var mouse = Platform.MousePosition;
            if (window.IsMaximized)
            {
                var windowMousePos = mouse - window.Position;
                var previousSize = window.Size;
                window.Restore();
                window.Position = mouse - windowMousePos * window.Size / previousSize;
                _dragStartMouse = mouse;
                _dragStartWindowPosition = window.Position;
            }
            else
            {
                window.Position = _dragStartWindowPosition + mouse - _dragStartMouse;
            }
        }

        public override bool OnMouseUp(Float2 location, MouseButton button)
        {
            if (button == MouseButton.Left && _isDraggingWindow)
            {
                EndWindowDrag();
                return true;
            }

            if (button == MouseButton.Right)
            {
                var menu = new ContextMenu.ContextMenu();
                AddStatToggle(menu, "FPS counter", InterfaceOptions.EditorPerformanceStats.FPS);
                AddStatToggle(menu, "RAM usage", InterfaceOptions.EditorPerformanceStats.RAM);
                AddStatToggle(menu, "VRAM usage", InterfaceOptions.EditorPerformanceStats.VRAM);
                AddStatToggle(menu, "CPU time", InterfaceOptions.EditorPerformanceStats.CPU);
                AddStatToggle(menu, "GPU time", InterfaceOptions.EditorPerformanceStats.GPU);
                menu.AddSeparator();
                menu.AddButton("Hide performance stats", () =>
                {
                    var options = Editor.Instance.Options;
                    options.Options.Interface.TitleBarPerformanceStats = InterfaceOptions.EditorPerformanceStats.None;
                    Editor.Log("You can re-enable the performance stats in the Interface Editor Options.");
                    options.Apply(options.Options);
                });
                menu.Show(this, location);
                return true;
            }

            return base.OnMouseUp(location, button);
        }

        private static void AddStatToggle(ContextMenu.ContextMenu menu, string label, InterfaceOptions.EditorPerformanceStats flag)
        {
            var options = Editor.Instance.Options;
            var button = menu.AddButton(label, () =>
            {
                options.Options.Interface.TitleBarPerformanceStats ^= flag;
                options.Apply(options.Options);
            });
            button.Checked = (options.Options.Interface.TitleBarPerformanceStats & flag) != 0;
        }

        public override void OnEndMouseCapture()
        {
            _isDraggingWindow = false;
            base.OnEndMouseCapture();
        }

        private void EndWindowDrag()
        {
            if (!_isDraggingWindow)
                return;
            _isDraggingWindow = false;
            EndMouseCapture();
        }
    }
}
