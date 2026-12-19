// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEditor.GUI.ContextMenu;
using FlaxEditor.Options;
using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.GUI.Docking
{
    /// <summary>
    /// Proxy control used for docking <see cref="DockWindow"/> inside <see cref="DockPanel"/>.
    /// </summary>
    /// <seealso cref="FlaxEngine.GUI.ContainerControl" />
    public class DockPanelProxy : ContainerControl
    {
        private DockPanel _panel;
        private InterfaceOptions.TabCloseButtonVisibility _closeButtonVisibility;
        private double _dragEnterTime = -1;
        private float _tabHeight, _minimumTabWidth, _scrollOffset;
        private Float2 _mouseDragOffset;
        private bool _useMinimumTabWidth, _isMovingWindow;
        private readonly bool _hideTabForSingleTab = Utilities.EditorUtils.HideSingleTabWindowTabBars();
        private const float _headerTopMargin = 6;
        private const bool FillSingleTab = false;
        internal static float DefaultHeight => Editor.Instance.Options.Options.Interface.TabHeight + 4 + _headerTopMargin;

        /// <summary>
        /// The is mouse down flag (left button).
        /// </summary>
        public bool IsMouseLeftButtonDown;

        /// <summary>
        /// The is mouse down flag (right button).
        /// </summary>
        public bool IsMouseRightButtonDown;

        /// <summary>
        /// The is mouse down flag (middle button).
        /// </summary>
        public bool IsMouseMiddleButtonDown;

        /// <summary>
        /// The is mouse down over cross button flag.
        /// </summary>
        public bool IsMouseDownOverCross;

        /// <summary>
        /// The mouse cursor over window.
        /// </summary>
        public DockWindow MouseOverWindow;

        /// <summary>
        /// The mouse down window.
        /// </summary>
        public DockWindow MouseDownWindow;

        /// <summary>
        /// The mouse position.
        /// </summary>
        public Float2 MousePosition = Float2.Minimum;

        /// <summary>
        /// The mouse position.
        /// </summary>
        public Float2 MouseStartPosition = Float2.Minimum;

        /// <summary>
        /// The start drag asynchronous window.
        /// </summary>
        public DockWindow StartDragAsyncWindow;

        internal bool IsUsingDockPanel => MouseOverWindow != null || StartDragAsyncWindow != null || (_panel is FloatWindowDockPanel floatPanel && floatPanel.IsDragging);
        private bool CanScrollTabs => _panel.TabsCount > 1;
        private float TabsScroll { get => _scrollOffset; set => _scrollOffset = Mathf.Clamp(value, Mathf.Min(Width - GetTotalTabsWidth(), 0), 0); }
        private Rectangle HeaderRectangle => new Rectangle(0, 0, Width, _tabHeight + _headerTopMargin);
        internal bool IsSingleFloatingWindow => _hideTabForSingleTab && _panel.TabsCount == 1 && _panel.IsFloating && _panel.ChildPanelsCount == 0;

        /// <summary>
        /// Initializes a new instance of the <see cref="DockPanelProxy"/> class.
        /// </summary>
        /// <param name="panel">The panel.</param>
        internal DockPanelProxy(DockPanel panel)
        : base(0, 0, 64, 64)
        {
            _panel = panel;
            AnchorPreset = AnchorPresets.StretchAll;
            Offsets = Margin.Zero;

            var options = Editor.Instance.Options;
            var interfaceOptions = options.Options.Interface;
            _tabHeight = interfaceOptions.TabHeight + 4;
            _useMinimumTabWidth = interfaceOptions.UseMinimumTabWidth;
            _minimumTabWidth = interfaceOptions.MinimumTabWidth;

            options.OptionsChanged += OnEditorOptionsChanged;
            OnEditorOptionsChanged(options.Options);
        }

        private void OnEditorOptionsChanged(EditorOptions options)
        {
            _closeButtonVisibility = options.Interface.ShowTabCloseButton;
        }

        private float GetTotalTabsWidth()
        {
            float x = 0;
            for (int i = 0; i < _panel.TabsCount; i++)
                x += CalculateTabWidth(_panel.GetTab(i), _closeButtonVisibility);
            return x;
        }

        private DockWindow GetTabAtPos(Float2 position, out bool closeButton, out Rectangle tabRect)
        {
            DockWindow result = null;
            closeButton = false;
            tabRect = new Rectangle();

            var tabsCount = _panel.TabsCount;
            if (tabsCount == 1 && FillSingleTab)
            {
                var crossRect = new Rectangle(Width - DockPanel.DefaultButtonsSize - DockPanel.DefaultButtonsMargin, (HeaderRectangle.Height - DockPanel.DefaultButtonsSize) / 2, DockPanel.DefaultButtonsSize, DockPanel.DefaultButtonsSize);
                tabRect = HeaderRectangle;
                if (tabRect.Contains(ref position))
                {
                    result = _panel.GetTab(0);
                    closeButton = crossRect.Contains(ref position) && IsCloseButtonVisible(result, _closeButtonVisibility);
                }
            }
            else
            {
                float x = _scrollOffset;
                for (int i = 0; i < tabsCount; i++)
                {
                    var tab = _panel.GetTab(i);
                    float width = CalculateTabWidth(tab, _closeButtonVisibility);
                    tabRect = new Rectangle(x, _headerTopMargin, width, _tabHeight);
                    if (tabRect.Contains(ref position))
                    {
                        var crossRect = new Rectangle(x + width - DockPanel.DefaultButtonsSize - DockPanel.DefaultButtonsMargin, tabRect.Y + (tabRect.Height - DockPanel.DefaultButtonsSize) / 2, DockPanel.DefaultButtonsSize, DockPanel.DefaultButtonsSize);
                        closeButton = crossRect.Contains(ref position) && IsCloseButtonVisible(tab, _closeButtonVisibility);
                        result = tab;
                        break;
                    }
                    x += width;
                }
            }

            return result;
        }

        private bool IsCloseButtonVisible(DockWindow win, InterfaceOptions.TabCloseButtonVisibility visibilityMode)
        {
            switch (visibilityMode)
            {
                case InterfaceOptions.TabCloseButtonVisibility.Never:
                    return false;
                case InterfaceOptions.TabCloseButtonVisibility.SelectedTab:
                    return _panel.SelectedTab == win || MouseOverWindow == win;
                case InterfaceOptions.TabCloseButtonVisibility.Always:
                default:
                    return true;
            }
        }

        private float CalculateTabWidth(DockWindow win, InterfaceOptions.TabCloseButtonVisibility visibilityMode)
        {
            var iconWidth = win.Icon.IsValid ? DockPanel.DefaultButtonsSize + DockPanel.DefaultLeftTextMargin : 0;
            var width = win.TitleSize.X + DockPanel.DefaultLeftTextMargin + DockPanel.DefaultRightTextMargin + iconWidth;

            //if (IsCloseButtonVisible(win, visibilityMode))
                width += 2 * DockPanel.DefaultButtonsMargin + DockPanel.DefaultButtonsSize;

            if (_useMinimumTabWidth && width < _minimumTabWidth)
                width = _minimumTabWidth;

            return width;
        }

        private void GetTabRect(DockWindow win, out Rectangle bounds)
        {
            FlaxEngine.Assertions.Assert.IsTrue(_panel.ContainsTab(win));

            var tabsCount = _panel.TabsCount;
            if (tabsCount == 1 && FillSingleTab)
            {
                bounds = HeaderRectangle;
                return;
            }
            else
            {
                float x = _scrollOffset;
                for (int i = 0; i < tabsCount; i++)
                {
                    var tab = _panel.GetTab(i);
                    var titleSize = tab.TitleSize;
                    float width = CalculateTabWidth(tab, _closeButtonVisibility);
                    if (tab == win)
                    {
                        bounds = new Rectangle(x, _headerTopMargin, width, _tabHeight);
                        return;
                    }
                    x += width;
                }
            }

            bounds = Rectangle.Empty;
        }

        private void StartDrag(DockWindow win)
        {
            if (_isMovingWindow)
            {
                _isMovingWindow = false;
                Cursor = CursorType.Default;
            }

            // Clear cache
            MouseOverWindow = null;
            MouseDownWindow = null;
            StartDragAsyncWindow = win;

            // Register for late update in an async manner (to prevent from crash due to changing UI structure on window undock)
            FlaxEngine.Scripting.LateUpdate += StartDragAsync;
        }

        private void StartDragAsync()
        {
            FlaxEngine.Scripting.LateUpdate -= StartDragAsync;

            if (StartDragAsyncWindow != null)
            {
                var win = StartDragAsyncWindow;
                StartDragAsyncWindow = null;

                // Check if has only one window docked and is floating
                if (_panel.ChildPanelsCount == 0 && _panel.TabsCount == 1 && _panel.IsFloating)
                {
                    // Create docking hint window but in an async manner
                    WindowDragHelper.StartDragging(_panel as FloatWindowDockPanel, win.RootWindow.Window);
                }
                else
                {
                    // Select another tab
                    int index = _panel.GetTabIndex(win);
                    if (index == 0)
                        index = _panel.TabsCount;
                    _panel.SelectTab(index - 1);

                    // Create docking hint window
                    WindowDragHelper.StartDragging(win, _panel.RootWindow.Window);
                }
            }
        }

        internal void ScrollTabsTo(DockWindow tab)
        {
            if (tab != null && _panel.ContainsTab(tab))
            {
                GetTabRect(tab, out var bounds);
                bounds.Location.X -= _scrollOffset; // Exclude existing scroll value
                float tabLeft = bounds.Left;
                float tabRight = bounds.Right;
                float viewLeft = -TabsScroll;
                float viewRight = Width - TabsScroll;
                if (tabLeft < viewLeft)
                    TabsScroll = -tabLeft;
                else if (tabRight > viewRight)
                    TabsScroll = Width - tabRight;
            }
        }

        /// <inheritdoc />
        public override void Draw()
        {
            base.Draw();

            var style = Style.Current;
            var window = Root;
            bool containsFocus = ContainsFocus && ((WindowRootControl)window).Window.IsFocused;
            var headerRect = HeaderRectangle;
            var tabsCount = _panel.TabsCount;
            if (!CanScrollTabs)
                _scrollOffset = 0;

            // Return and don't draw tab if only 1 window and it is floating
            if (IsSingleFloatingWindow)
                return;

            // Check if has only one window docked
            if (tabsCount == 1 && FillSingleTab)
            {
                var tab = _panel.GetTab(0);

                // Draw header
                bool isMouseOver = headerRect.Contains(ref MousePosition);
                Render2D.FillRectangle(headerRect, containsFocus ? style.BackgroundSelected : isMouseOver ? style.BackgroundHighlighted : style.LightBackground);

                float iconWidth = tab.Icon.IsValid ? DockPanel.DefaultButtonsSize + DockPanel.DefaultLeftTextMargin : 0;

                if (tab.Icon.IsValid)
                {
                    Render2D.DrawSprite(
                        tab.Icon,
                        new Rectangle(DockPanel.DefaultLeftTextMargin, (headerRect.Height - DockPanel.DefaultButtonsSize) / 2, DockPanel.DefaultButtonsSize, DockPanel.DefaultButtonsSize),
                        style.Foreground);

                }

                // Draw text
                Render2D.DrawText(
                    style.FontMedium,
                    tab.Title,
                    new Rectangle(DockPanel.DefaultLeftTextMargin + iconWidth, 0, Width - DockPanel.DefaultLeftTextMargin - DockPanel.DefaultButtonsSize - 2 * DockPanel.DefaultButtonsMargin, headerRect.Height),
                    style.Foreground,
                    TextAlignment.Near,
                    TextAlignment.Center);

                if (IsCloseButtonVisible(tab, _closeButtonVisibility))
                {
                    // Draw cross
                    var crossRect = new Rectangle(Width - DockPanel.DefaultButtonsSize - DockPanel.DefaultButtonsMargin, (headerRect.Height - DockPanel.DefaultButtonsSize) / 2, DockPanel.DefaultButtonsSize, DockPanel.DefaultButtonsSize);
                    bool isMouseOverCross = isMouseOver && crossRect.Contains(ref MousePosition);
                    if (isMouseOverCross)
                        Render2D.FillRectangle(crossRect, (containsFocus ? style.BackgroundSelected : style.LightBackground) * 1.3f);
                    Render2D.DrawSprite(style.Cross, crossRect, isMouseOverCross ? style.Foreground : style.ForegroundGrey);
                }
            }
            else
            {
                // Draw background
                Render2D.FillRectangle(headerRect, style.DarkBackground);

                // Render all tabs
                float x = 0, selectedX = 0, selectedWidth = 0;
                for (int i = 0; i < tabsCount; i++)
                {
                    var tab = _panel.GetTab(i);
                    float width = CalculateTabWidth(tab, _closeButtonVisibility);

                    // Draw dragged window on top
                    if (_isMovingWindow && _panel.SelectedTab == tab)
                    {
                        selectedX = x;
                        selectedWidth = width;
                    }
                    else
                    {
                        DrawTab(tab, x, width, containsFocus);
                    }

                    // Set the start position for the next tab
                    x += width;
                }
                if (_isMovingWindow && _panel.SelectedTab != null)
                {
                    DrawTab(_panel.SelectedTab, MousePosition.X - _mouseDragOffset.X - _scrollOffset, selectedWidth, containsFocus, 40.0f);
                }

                // Draw edge shadow to indicate more tabs on right or left
                var edgeShadowRect = new Rectangle(0, 2, 16, headerRect.Height - 4);
                var shadowColor = new Color(0, 0, 0, 0.5f);
                if (_scrollOffset < 0)
                {
                    Render2D.FillRectangle(edgeShadowRect, shadowColor, Color.Transparent, Color.Transparent, shadowColor);
                }
                if (GetTotalTabsWidth() - Width + _scrollOffset > 0)
                {
                    edgeShadowRect.Location.X = Width - edgeShadowRect.Width;
                    Render2D.FillRectangle(edgeShadowRect, Color.Transparent, shadowColor, shadowColor, Color.Transparent);
                }
            }
        }

        private void DrawTab(DockWindow tab, float x, float width, bool containsFocus, float animateSpeed = 5.0f)
        {
            var style = Style.Current;
            var tabColor = Color.Black;
            var iconWidth = tab.Icon.IsValid ? DockPanel.DefaultButtonsSize + DockPanel.DefaultLeftTextMargin : 0;
            var isSelected = _panel.SelectedTab == tab;

            // Animate tab position (smoothing)
            if (tab._animatedTabPosition >= 0)
                tab._animatedTabPosition = x = Mathf.Lerp(tab._animatedTabPosition, x, Mathf.Clamp(Time.UnscaledDeltaTime * animateSpeed, 0.1f, 0.5f));
            else
                tab._animatedTabPosition = x;
            x += _scrollOffset; // Exclude scroll from tab position animation

            // Draw decorations
            var tabRect = new Rectangle(x, _headerTopMargin, width, _tabHeight);
            var isMouseOver = tabRect.Contains(ref MousePosition) && !_isMovingWindow;
            if (isSelected)
            {
                Render2D.FillRectangle(tabRect, style.Background);
                if (containsFocus)
                    Render2D.FillRectangle(new Rectangle(tabRect.Location, tabRect.Width, 3), style.BackgroundSelected);
            }
            else if (isMouseOver)
            {
                Render2D.FillRectangle(tabRect, style.BackgroundHighlighted);
            }

            // Draw icon
            if (tab.Icon.IsValid)
            {
                Render2D.DrawSprite(
                    tab.Icon,
                    new Rectangle(x + DockPanel.DefaultLeftTextMargin, tabRect.Y + (tabRect.Height - DockPanel.DefaultButtonsSize) / 2, DockPanel.DefaultButtonsSize, DockPanel.DefaultButtonsSize),
                    style.Foreground);
            }

            // Draw text
            Render2D.DrawText(
                style.FontMedium,
                tab.Title,
                new Rectangle(x + DockPanel.DefaultLeftTextMargin + iconWidth, tabRect.Y, 10000, tabRect.Height),
                style.Foreground,
                TextAlignment.Near,
                TextAlignment.Center);

            // Draw cross
            if (IsCloseButtonVisible(tab, _closeButtonVisibility))
            {
                var crossRect = new Rectangle(x + width - DockPanel.DefaultButtonsSize - DockPanel.DefaultButtonsMargin, tabRect.Y + (tabRect.Height - DockPanel.DefaultButtonsSize) / 2, DockPanel.DefaultButtonsSize, DockPanel.DefaultButtonsSize);
                var isMouseOverCross = isMouseOver && crossRect.Contains(ref MousePosition);
                var isMouseMovingTabs = IsMouseLeftButtonDown && Float2.Distance(ref MouseStartPosition, ref MousePosition) > DockPanel.DefaultButtonsSize;
                var highlightCross = isMouseOverCross && !isMouseMovingTabs;
                if (highlightCross)
                    Render2D.FillRectangle(crossRect, tabColor * 1.3f);
                Render2D.DrawSprite(style.Cross, crossRect, highlightCross ? style.Foreground : style.ForegroundGrey);
            }

        }

        /// <inheritdoc />
        public override void OnLostFocus()
        {
            IsMouseLeftButtonDown = false;
            IsMouseRightButtonDown = false;
            IsMouseMiddleButtonDown = false;
            MouseDownWindow = null;
            MouseOverWindow = null;
            MousePosition = Float2.Minimum;
            if (_isMovingWindow)
            {
                _isMovingWindow = false;
                Cursor = CursorType.Default;
            }

            base.OnLostFocus();
        }

        /// <inheritdoc />
        public override void OnMouseEnter(Float2 location)
        {
            MousePosition = location;

            base.OnMouseEnter(location);
        }

        /// <inheritdoc />
        public override bool OnMouseDoubleClick(Float2 location, MouseButton button)
        {
            if (IsSingleFloatingWindow)
                return base.OnMouseDoubleClick(location, button);

            // Maximize/restore on double click
            var tab = GetTabAtPos(location, out _, out _);
            var rootWindow = tab?.RootWindow;
            if (rootWindow != null && button == MouseButton.Left)
            {
                if (rootWindow.IsMaximized)
                    rootWindow.Restore();
                else
                    rootWindow.Maximize();
                return true;
            }

            return base.OnMouseDoubleClick(location, button);
        }

        /// <inheritdoc />
        public override bool OnMouseDown(Float2 location, MouseButton button)
        {
            if (IsSingleFloatingWindow)
                return base.OnMouseDown(location, button);
            MouseOverWindow = GetTabAtPos(location, out IsMouseDownOverCross, out var tabRect);
            MouseDownWindow = MouseOverWindow;
            MouseStartPosition = location;

            // Check buttons
            if (button == MouseButton.Left)
            {
                // Cache data
                IsMouseLeftButtonDown = true;
                if (!IsMouseDownOverCross && MouseDownWindow != null)
                {
                    _panel.SelectTab(MouseDownWindow);
                    _mouseDragOffset = location - tabRect.Location;
                }
            }
            else if (button == MouseButton.Right)
            {
                // Cache data
                IsMouseRightButtonDown = true;
                if (MouseDownWindow != null)
                    _panel.SelectTab(MouseDownWindow, false);
            }
            else if (button == MouseButton.Middle)
            {
                // Cache data
                IsMouseMiddleButtonDown = true;
            }

            return base.OnMouseDown(location, button);
        }

        /// <inheritdoc />
        public override bool OnMouseUp(Float2 location, MouseButton button)
        {
            if (IsSingleFloatingWindow)
                return base.OnMouseUp(location, button);

            if (_isMovingWindow)
            {
                _isMovingWindow = false;
                Cursor = CursorType.Default;
            }

            // Check tabs under mouse position at the beginning and at the end
            MouseOverWindow = GetTabAtPos(location, out var overCross, out _);

            // Check buttons
            if (button == MouseButton.Left && IsMouseLeftButtonDown)
            {
                // Clear flag
                IsMouseLeftButtonDown = false;

                // Check if tabs are the same and cross was pressed
                if (MouseOverWindow != null && MouseOverWindow == MouseDownWindow && IsMouseDownOverCross && overCross)
                    MouseOverWindow.Close(ClosingReason.User);
                MouseDownWindow = null;
            }
            else if (button == MouseButton.Right && IsMouseRightButtonDown)
            {
                // Clear flag
                IsMouseRightButtonDown = false;

                if (MouseOverWindow != null)
                    ShowContextMenu(MouseOverWindow, ref location);
            }
            else if (button == MouseButton.Middle && IsMouseMiddleButtonDown)
            {
                // Clear flag
                IsMouseMiddleButtonDown = false;

                if (MouseOverWindow != null)
                    MouseOverWindow.Close(ClosingReason.User);
            }

            return base.OnMouseUp(location, button);
        }

        /// <inheritdoc />
        public override void OnMouseMove(Float2 location)
        {
            MousePosition = location;
            MouseOverWindow = GetTabAtPos(location, out _, out _);
            if (IsMouseLeftButtonDown && !IsSingleFloatingWindow)
            {
                // Check if mouse is outside the header
                if (!HeaderRectangle.Contains(ref location))
                {
                    // Clear flag
                    IsMouseLeftButtonDown = false;

                    // Check tab under the mouse
                    if (!IsMouseDownOverCross && MouseDownWindow != null)
                        StartDrag(MouseDownWindow);
                    MouseDownWindow = null;
                }
                // Check if single tab is tried to be moved
                else if (MouseDownWindow != null && _panel.TabsCount <= 1)
                {
                    if ((MousePosition - MouseStartPosition).Length > 3)
                    {
                        // Clear flag
                        IsMouseLeftButtonDown = false;

                        // Check tab under the mouse
                        if (!IsMouseDownOverCross && MouseDownWindow != null)
                            StartDrag(MouseDownWindow);
                        MouseDownWindow = null;
                    }
                }
                // Check if has more than one tab to change order
                else if (MouseDownWindow != null && _panel.TabsCount > 1)
                {
                    if ((MousePosition - MouseStartPosition).Length > 3)
                    {
                        // Start tab moving over the header
                        _isMovingWindow = true;
                        Cursor = CursorType.SizeAll;
                    }

                    // Check if mouse left current tab rect
                    GetTabRect(MouseDownWindow, out Rectangle currWinRect);
                    currWinRect.Expand(-2); // Add margin to stabilize reordering near tab borders
                    if (!currWinRect.Contains(ref location))
                    {
                        int index = _panel.GetTabIndex(MouseDownWindow);

                        // Check if move right or left
                        if (location.X < currWinRect.X)
                        {
                            // Move left
                            _panel.MoveTabLeft(index);
                        }
                        else if (_panel.LastTab != MouseDownWindow)
                        {
                            // Move right
                            _panel.MoveTabRight(index);
                        }

                        // Update
                        _panel.PerformLayout();
                    }
                }
            }

            base.OnMouseMove(location);
        }

        /// <inheritdoc />
        public override void OnMouseLeave()
        {
            if (_isMovingWindow)
            {
                _isMovingWindow = false;
                Cursor = CursorType.Default;
            }
            if (IsMouseLeftButtonDown)
            {
                IsMouseLeftButtonDown = false;

                // Check tabs under mouse position
                if (!IsMouseDownOverCross && MouseDownWindow != null)
                    StartDrag(MouseDownWindow);
            }
            MouseDownWindow = null;
            MouseOverWindow = null;
            IsMouseRightButtonDown = false;
            IsMouseMiddleButtonDown = false;
            MousePosition = Float2.Minimum;

            base.OnMouseLeave();
        }

        /// <inheritdoc />
        public override bool OnMouseWheel(Float2 location, float delta)
        {
            if (base.OnMouseWheel(location, delta))
                return true;

            // Scroll tabs
            if (CanScrollTabs && HeaderRectangle.Contains(ref location))
            {
                TabsScroll += delta * 20;
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        protected override void OnSizeChanged()
        {
            base.OnSizeChanged();

            if (GetTotalTabsWidth() <= Width)
            {
                // Reset scroll when all tabs fit the header
                _scrollOffset = 0;
            }
            else
            {
                // Auto-scroll to selected tab after resize
                ScrollTabsTo(_panel.SelectedTab);
            }
        }

        /// <inheritdoc />
        public override DragDropEffect OnDragEnter(ref Float2 location, DragData data)
        {
            var result = base.OnDragEnter(ref location, data);
            if (result != DragDropEffect.None)
                return result;
            return TrySelectTabUnderLocation(ref location);
        }

        /// <inheritdoc />
        public override DragDropEffect OnDragMove(ref Float2 location, DragData data)
        {
            var result = base.OnDragMove(ref location, data);
            if (result != DragDropEffect.None)
                return result;
            return TrySelectTabUnderLocation(ref location);
        }

        /// <inheritdoc />
        public override void OnDragLeave()
        {
            _dragEnterTime = -1;

            base.OnDragLeave();
        }

        /// <inheritdoc />
        public override void GetDesireClientArea(out Rectangle rect)
        {
            if (IsSingleFloatingWindow)
                rect = new Rectangle(0, 0, Width, Height);
            else
                rect = new Rectangle(0, HeaderRectangle.Height, Width, Height - HeaderRectangle.Height);
        }

        private DragDropEffect TrySelectTabUnderLocation(ref Float2 location)
        {
            var tab = GetTabAtPos(location, out _, out _);
            if (tab != null)
            {
                // Auto-select tab only if drag takes some time
                var time = Platform.TimeSeconds;
                if (_dragEnterTime < 0)
                    _dragEnterTime = time;
                if (time - _dragEnterTime < 0.3f)
                    return DragDropEffect.Link;
                _dragEnterTime = -1;

                _panel.SelectTab(tab);
                Update(0); // Fake update
                return DragDropEffect.Move;
            }
            _dragEnterTime = -1;
            return DragDropEffect.None;
        }

        private void ShowContextMenu(DockWindow tab, ref Float2 location)
        {
            var menu = new ContextMenu.ContextMenu
            {
                Tag = tab
            };
            tab.OnShowContextMenu(menu);
            menu.AddButton("Close", OnTabMenuCloseClicked);
            menu.AddButton("Close All", OnTabMenuCloseAllClicked);
            menu.AddButton("Close All But This", OnTabMenuCloseAllButThisClicked);
            if (_panel.Tabs.IndexOf(tab) + 1 < _panel.TabsCount)
            {
                menu.AddButton("Close All To The Right", OnTabMenuCloseAllToTheRightClicked);
            }
            if (!_panel.IsFloating)
            {
                menu.AddSeparator();
                menu.AddButton("Undock", OnTabMenuUndockClicked);
            }
            else if (!tab.RootWindow?.IsMaximized ?? false)
            {
                menu.AddSeparator();
                menu.AddButton("Maximize", OnTabMenuMaximizeClicked);
            }
            else if (tab.RootWindow?.IsMaximized ?? false)
            {
                menu.AddSeparator();
                menu.AddButton("Restore", OnTabMenuRestoreClicked);
            }
            menu.Show(this, location);
        }

        private void OnTabMenuCloseClicked(ContextMenuButton button)
        {
            var tab = (DockWindow)button.ParentContextMenu.Tag;
            tab.Close(ClosingReason.User);
            if (tab == MouseDownWindow)
                MouseDownWindow = null;
        }

        private void OnTabMenuCloseAllClicked(ContextMenuButton button)
        {
            _panel.CloseAll();
        }

        private void OnTabMenuCloseAllButThisClicked(ContextMenuButton button)
        {
            var tab = (DockWindow)button.ParentContextMenu.Tag;
            var windows = _panel.Tabs.ToArray();
            for (int i = 0; i < windows.Length; i++)
            {
                if (windows[i] != tab)
                    windows[i].Close();
            }
        }

        private void OnTabMenuCloseAllToTheRightClicked(ContextMenuButton button)
        {
            var tab = (DockWindow)button.ParentContextMenu.Tag;
            var windows = _panel.Tabs.ToArray();
            for (int i = _panel.Tabs.IndexOf(tab) + 1; i < windows.Length; i++)
            {
                windows[i].Close();
            }
        }

        private void OnTabMenuUndockClicked(ContextMenuButton button)
        {
            var tab = (DockWindow)button.ParentContextMenu.Tag;
            tab.ShowFloating();
        }

        private void OnTabMenuMaximizeClicked(ContextMenuButton button)
        {
            var tab = (DockWindow)button.ParentContextMenu.Tag;
            tab.RootWindow.Maximize();
        }

        private void OnTabMenuRestoreClicked(ContextMenuButton button)
        {
            var tab = (DockWindow)button.ParentContextMenu.Tag;
            tab.RootWindow.Restore();
        }
    }
}
