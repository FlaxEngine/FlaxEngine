// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.GUI
{
    /// <summary>
    /// The label that contains events for mouse interaction.
    /// </summary>
    /// <seealso cref="FlaxEngine.GUI.Label" />
    [HideInEditor]
    public class ClickableLabel : Label
    {
        private bool _leftClick, _isRightDown, _isMiddleDown;

        /// <summary>
        /// The double click event.
        /// </summary>
        public Action DoubleClick;

        /// <summary>
        /// The left mouse button click event.
        /// </summary>
        public Action LeftClick;

        /// <summary>
        /// The right mouse button click event.
        /// </summary>
        public Action RightClick;

        /// <summary>
        /// The middle mouse button click event.
        /// </summary>
        public Action MiddleClick;

        /// <inheritdoc />
        public override bool OnMouseDoubleClick(Float2 location, MouseButton button)
        {
            if (button == MouseButton.Left)
                DoubleClick?.Invoke();

            return base.OnMouseDoubleClick(location, button);
        }

        /// <inheritdoc />
        public override bool OnMouseDown(Float2 location, MouseButton button)
        {
            if (button == MouseButton.Left)
                _leftClick = true;
            else if (button == MouseButton.Right)
                _isRightDown = true;
            else if (button == MouseButton.Middle)
                _isMiddleDown = true;

            return base.OnMouseDown(location, button);
        }

        /// <inheritdoc />
        public override bool OnMouseUp(Float2 location, MouseButton button)
        {
            if (button == MouseButton.Left && _leftClick)
            {
                _leftClick = false;
                LeftClick?.Invoke();
            }
            else if (button == MouseButton.Right && _isRightDown)
            {
                _isRightDown = false;
                RightClick?.Invoke();
            }
            else if (button == MouseButton.Middle && _isMiddleDown)
            {
                _isMiddleDown = false;
                MiddleClick?.Invoke();
            }

            return base.OnMouseUp(location, button);
        }

        /// <inheritdoc />
        public override void OnMouseLeave()
        {
            _leftClick = false;
            _isRightDown = false;
            _isMiddleDown = false;

            base.OnMouseLeave();
        }

        /// <inheritdoc />
        public override void OnDestroy()
        {
            DoubleClick = null;
            LeftClick = null;
            RightClick = null;
            MiddleClick = null;

            base.OnDestroy();
        }
    }
}
