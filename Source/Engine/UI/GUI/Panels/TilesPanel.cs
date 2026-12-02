// Copyright (c) Wojciech Figat. All rights reserved.

using System;

namespace FlaxEngine.GUI
{
    /// <summary>
    /// Panel that arranges child controls like tiles.
    /// </summary>
    /// <seealso cref="FlaxEngine.GUI.ContainerControl" />
    [ActorToolbox("UI")]
    public class TilesPanel : ContainerControl
    {
        private Margin _tileMargin;
        private Float2 _tileSize = new Float2(64);
        private bool _autoResize = false, _useTileSize = true;

        /// <summary>
        /// Gets or sets the margin applied to each tile.
        /// </summary>
        [EditorOrder(10)]
        public Margin TileMargin
        {
            get => _tileMargin;
            set
            {
                if (_tileMargin != value)
                {
                    _tileMargin = value;
                    PerformLayout();
                }
            }
        }

        /// <summary>
        /// Gets or sets the size of the tile.
        /// </summary>
        [EditorOrder(0), Limit(0.01f), EditIf(nameof(UseTileSize), Inline = true)]
        public Float2 TileSize
        {
            get => _tileSize;
            set
            {
                if (value.MinValue <= 0.0f)
                    throw new ArgumentException("Tiles cannot have negative size.");
                if (!Float2.Equals(ref _tileSize, ref value))
                {
                    _tileSize = value;
                    PerformLayout();
                }
            }
        }

        /// <summary>
        /// Enables using fixed tile size. Otherwise controls will be arranged by their own size.
        /// </summary>
        [HideInEditor]
        public bool UseTileSize
        {
            get => _useTileSize;
            set
            {
                if(_useTileSize != value)
                {
                    _useTileSize = value;
                    PerformLayout();
                }
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether perform automatic resize after tiles arrange.
        /// </summary>
        [EditorOrder(20)]
        public bool AutoResize
        {
            get => _autoResize;
            set
            {
                if (_autoResize != value)
                {
                    _autoResize = value;
                    PerformLayout();
                }
            }
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="TilesPanel"/> class.
        /// </summary>
        public TilesPanel()
        : this(0)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="TilesPanel"/> class.
        /// </summary>
        /// <param name="tileMargin">The tile margin.</param>
        public TilesPanel(float tileMargin)
        {
            TileMargin = new Margin(tileMargin);
            AutoFocus = false;
        }

        /// <inheritdoc />
        protected override void PerformLayoutBeforeChildren()
        {
            base.PerformLayoutBeforeChildren();

            // Calculate items size
            float width = Width;
            /*
            maybe use auto fit mode?
            float defaultItemsWidth = _tileSize.X;
            int itemsToFit = Mathf.FloorToInt(width / defaultItemsWidth);
            float itemsWidth = width / Mathf.Max(itemsToFit, 1);
            float itemsHeight = itemsWidth / defaultItemsWidth * _tileSize.Y;
            */
            Float2 tileSize = _tileSize;

            // Arrange controls
            float x = 0, y = 0, maxBottom = 0;
            var tileMargin = _tileMargin;
            for (int i = 0; i < _children.Count; i++)
            {
                var c = _children[i];
                if (!c.Visible)
                    continue;

                var pos = new Float2(x + tileMargin.Left, y + tileMargin.Top);
                var prevX = x;
                if (_useTileSize)
                    c.Bounds = new Rectangle(pos, tileSize);
                else
                    c.Location = pos;
                x = c.Right + tileMargin.Right;
                if (x > width && prevX > 0)
                {
                    // Overflow to the next line
                    x = 0;
                    y = maxBottom + tileMargin.Bottom;
                    i--;
                    continue;
                }
                maxBottom = Mathf.Max(maxBottom, c.Bottom);
            }
            if (x > 0)
                y = maxBottom + tileMargin.Bottom;

            if (_autoResize)
            {
                Height = y;
            }
        }
    }
}
