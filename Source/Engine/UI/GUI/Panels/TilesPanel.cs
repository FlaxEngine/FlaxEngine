// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace FlaxEngine.GUI
{
    /// <summary>
    /// Panel that arranges child controls like tiles.
    /// </summary>
    /// <seealso cref="FlaxEngine.GUI.ContainerControl" />
    [ActorToolbox("UI")]
    public class TilesPanel : ContainerControl
    {
        /// <summary>
        /// Modes for children expansion to fill the remanin space in the row.
        /// </summary>
        public enum ExpandChildMode
        {
            /// <summary>
            /// Don't change children size.
            /// </summary>
            None,

            /// <summary>
            /// Acts as uniform grid for all children in a row (each child has the same size).
            /// </summary>
            UniformGridScale,

            /// <summary>
            /// Takes remaining size and divide it evenly across all children in a row.
            /// </summary>
            EvenScale,
        }

        private Margin _tileMargin;
        private Float2 _tileSize = new Float2(64);
        private bool _autoSize = false, _useTileSize = true;
        private ExpandChildMode _expandChild = ExpandChildMode.None;
        private Dictionary<Control, Float2> _controlBounds;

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
        [EditorOrder(20), DefaultValue(false)]
        public bool AutoSize
        {
            get => _autoSize;
            set
            {
                if (_autoSize != value)
                {
                    _autoSize = value;
                    PerformLayout();
                }
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether perform automatic resize after tiles arrange.
        /// [Deprecated in v1.14]
        /// </summary>
        [HideInEditor, Obsolete("Use AutoSize instead."), Serialize, NoUndo]
        public bool AutoResize
        {
            get => AutoSize;
            set => AutoSize = value;
        }

        /// <summary>
        /// Controls how panel will expand its children to fill the empty space during layout.
        /// </summary>
        [EditorOrder(30), DefaultValue(ExpandChildMode.None)]
        public ExpandChildMode ExpandChild
        {
            get => _expandChild;
            set
            {
                if (_expandChild != value)
                {
                    _expandChild = value;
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

            // When resizing children cache their initial bounds to proepryl resize back when can
            if (_expandChild != ExpandChildMode.None)
            {
                if (_controlBounds == null)
                    _controlBounds = new Dictionary<Control, Float2>();
                foreach (var c in _children)
                    _controlBounds.TryAdd(c, c.Size);
            }

            // Arrange controls
            float width = Width;
            Float2 tileSize = _tileSize;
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
                {
                    // Use fixed tile size
                    c.Bounds = new Rectangle(pos, tileSize);
                }
                else if (_expandChild != ExpandChildMode.None)
                {
                    // Use reference (initial) control bounds for layout
                    c.Bounds = new Rectangle(pos, _controlBounds[c]);
                }
                else
                {
                    // Maintain control size
                    c.Location = pos;
                }
                x = c.X + c.Width + tileMargin.Right;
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
            {
                y = maxBottom + tileMargin.Bottom;

                if (_expandChild != ExpandChildMode.None && _children.Count > 0)
                {
                    // Scale controls up to fill the entire area
                    int rowStart = 0;
                    for (int i = 1; i <= _children.Count; i++)
                    {
                        if (i != _children.Count)
                        {
                            var c = _children[i];
                            if (!c.Visible)
                                continue;
                            var rowY = _children[rowStart].Y;
                            if (c.Y == rowY)
                                continue; // Go to next control in a row
                        }

                        // Row ended
                        var rowCount = i - rowStart;
                        var fillWidth = width - rowCount * tileMargin.Width;
                        if (_expandChild == ExpandChildMode.UniformGridScale)
                        {
                            // Uniform Grid
                            var childSize = fillWidth / rowCount;
                            var jX = tileMargin.Left;
                            for (int j = rowStart; j < i; j++)
                            {
                                var jC = _children[j];
                                var bounds = jC.Bounds;
                                bounds.X = jX;
                                bounds.Width = childSize;
                                _children[j].Bounds = bounds;
                                jX = bounds.Right + tileMargin.Width;
                            }
                        }
                        else if (_expandChild == ExpandChildMode.EvenScale)
                        {
                            // Even Scale
                            var rowSize = _children[i - 1].Right + tileMargin.Right;
                            var rowSlack = (fillWidth - rowSize) / rowCount;
                            if (rowSlack > 0)
                            {
                                var jX = tileMargin.Left;
                                for (int j = rowStart; j < i; j++)
                                {
                                    var jC = _children[j];
                                    var bounds = jC.Bounds;
                                    bounds.X = jX;
                                    bounds.Width += rowSlack;
                                    _children[j].Bounds = bounds;
                                    jX = bounds.Right + tileMargin.Width;
                                }
                            }
                        }
                        rowStart = i;
                    }
                }
            }

            if (_autoSize)
            {
                Height = y;
            }
        }
    }
}
