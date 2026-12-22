// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.GUI
{
    /// <summary>
    /// Editor control that allows user to select a platform icon.
    /// </summary>
    public class PlatformSelector : TilesPanel
    {
        class Tab : Image
        {
            public bool IsSelected = false;

            public override void DrawSelf()
            {
                var style = Style.Current;

                base.DrawSelf();

                if (IsSelected)
                    Render2D.FillRectangle(new Rectangle(0, 0, Width, 3), style.BackgroundSelected * (EnabledInHierarchy ? 1.0f : 0.6f));
            }
        }

        private struct PlatformData
        {
            public PlatformType PlatformType;
            public SpriteHandle Icon;
            public string PlatformName;

            public PlatformData(PlatformType type, SpriteHandle icon, string name)
            {
                PlatformType = type;
                Icon = icon;
                PlatformName = name;
            }
        }

        private Color _mouseOverColor;
        private Color _selectedColor;
        private Color _defaultColor;
        private PlatformType _selected;

        /// <summary>
        /// Gets or sets the selected platform.
        /// </summary>
        public PlatformType Selected
        {
            get => _selected;
            set
            {
                if (_selected != value)
                {
                    bool isValid = false;
                    for (int i = 0; i < _children.Count; i++)
                    {
                        if (_children[i] is Tab img)
                        {
                            img.IsSelected = (PlatformType)img.Tag == value;
                            if (img.IsSelected)
                            {
                                isValid = true;
                                img.Color = _selectedColor;
                                img.MouseOverColor = _selectedColor;
                            }
                            else
                            {
                                img.Color = _defaultColor;
                                img.MouseOverColor = _mouseOverColor;
                            }
                        }
                    }

                    if (isValid)
                    {
                        _selected = value;
                        SelectedChanged?.Invoke(_selected);
                    }
                }
            }
        }

        /// <summary>
        /// Occurs when selected platform gets changed.
        /// </summary>
        public event Action<PlatformType> SelectedChanged;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlatformSelector"/> class.
        /// </summary>
        public PlatformSelector()
        {
            var icons = Editor.Instance.Icons;
            var platforms = new[]
            {
#if PLATFORM_WINDOWS
                new PlatformData(PlatformType.Windows, icons.Platform_Win, "Windows"),
#endif
#if PLATFORM_LINUX
                new PlatformData(PlatformType.Linux, icons.Platform_Linux, "Linux"),
#endif
#if PLATFORM_MAC
                new PlatformData(PlatformType.Mac, icons.Platform_Mac, "macOS"),
                new PlatformData(PlatformType.iOS, icons.Platform_AppleIos, "iOS"),
#endif
                new PlatformData(PlatformType.Android, icons.Platform_Android, "Android"),
                new PlatformData(PlatformType.Web, icons.Platform_Web, "Web"),
#if PLATFORM_WINDOWS
                new PlatformData(PlatformType.XboxScarlett, icons.Platform_XboxX, "Xbox Scarlett"),
                new PlatformData(PlatformType.XboxOne, icons.Platform_XboxOne, "Xbox One"),
                new PlatformData(PlatformType.PS5, icons.Platform_PS5, "PlayStation 5"),
                new PlatformData(PlatformType.PS4, icons.Platform_PS4, "PlayStation 4"),
                new PlatformData(PlatformType.Switch, icons.Platform_Switch, "Switch"),
                new PlatformData(PlatformType.Switch2, icons.Platform_Switch, "Switch 2"),
#endif
            };

            const float IconSize = 64.0f;
            TileSize = new Float2(IconSize);
            AutoSize = true;
            Offsets = new Margin(0, 0, 0, IconSize);

            // Ignoring style on purpose (style would make sense if the icons were white, but they are colored)
            _mouseOverColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            _selectedColor = Color.White;
            _defaultColor = new Color(0.7f, 0.7f, 0.7f, 0.5f);

            for (int i = 0; i < platforms.Length; i++)
            {
                var tile = new Tab
                {
                    Brush = new SpriteBrush(platforms[i].Icon),
                    MouseOverColor = _mouseOverColor,
                    Color = _defaultColor,
                    Tag = platforms[i].PlatformType,
                    TooltipText = platforms[i].PlatformName,
                    Parent = this,
                };
                tile.Clicked += OnTileClicked;
            }

            // Select the first platform
            _selected = platforms[0].PlatformType;
            var img = (Tab)Children[0];
            img.Color = _selectedColor;
            img.MouseOverColor = _selectedColor;
        }

        private void OnTileClicked(Image image, MouseButton mouseButton)
        {
            if (mouseButton == MouseButton.Left)
            {
                Selected = (PlatformType)image.Tag;
            }
        }
    }
}
