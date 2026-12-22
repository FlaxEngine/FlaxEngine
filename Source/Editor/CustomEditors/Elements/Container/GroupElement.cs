// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEditor.GUI.ContextMenu;
using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.CustomEditors.Elements
{
    /// <summary>
    /// The layout group element.
    /// </summary>
    /// <seealso cref="FlaxEditor.CustomEditors.LayoutElement" />
    public class GroupElement : LayoutElementsContainer
    {
        /// <summary>
        /// The drop panel.
        /// </summary>
        public readonly DropPanel Panel = new DropPanel
        {
            Pivot = Float2.Zero,
            ArrowImageClosed = new SpriteBrush(Style.Current.ArrowRight),
            ArrowImageOpened = new SpriteBrush(Style.Current.ArrowDown),
            EnableDropDownIcon = true,
            ItemsMargin = new Margin(Utilities.Constants.UIMargin),
            ItemsSpacing = Utilities.Constants.UIMargin,
            HeaderHeight = 18.0f,
            EnableContainmentLines = true,
        };

        /// <summary>
        /// Event is fired if the group can setup a context menu and the context menu is being setup.
        /// </summary>
        public Action<ContextMenu, DropPanel> SetupContextMenu;

        /// <inheritdoc />
        public override ContainerControl ContainerControl => Panel;

        /// <summary>
        /// Add utility settings button to the group header.
        /// </summary>
        /// <returns>The created control.</returns>
        public Image AddSettingsButton()
        {
            return AddHeaderButton("Settings", 0, Style.Current.Settings);
        }

        /// <summary>
        /// Adds a button to the group header.
        /// </summary>
        /// <returns>The created control.</returns>
        public Image AddHeaderButton(string tooltipText, float xOffset, SpriteHandle sprite)
        {
            var style = Style.Current;
            const float margin = 2.0f;
            var size = Panel.HeaderHeight;
            Panel.HeaderTextMargin = Panel.HeaderTextMargin with { Right = size + Utilities.Constants.UIMargin };
            return new Image
            {
                TooltipText = tooltipText,
                AutoFocus = true,
                AnchorPreset = AnchorPresets.TopRight,
                Parent = Panel,
                Bounds = new Rectangle(Panel.Width - size - xOffset, margin, size - margin * 2, size - margin * 2),
                IsScrollable = false,
                Color = style.ForegroundGrey,
                Margin = new Margin(1),
                Brush = new SpriteBrush(sprite),
            };
        }

        /// <summary>
        /// Adds a checkbox to the group header (on the left).
        /// </summary>
        /// <returns>The created control.</returns>
        public CheckBox AddHeaderCheckBox()
        {
            var style = Style.Current;
            const float margin = 1.0f;
            var size = Panel.HeaderHeight - margin * 2;
            return new CheckBox
            {
                IsScrollable = false,
                Parent = Panel,
                BoxSize = size,
                Bounds = new Rectangle(ShrinkTextLeft(size), margin, size, size),
            };
        }

        /// <summary>
        /// Moves the text to the right for additional UI control placement (eg. icon).
        /// </summary>
        /// <param name="width">The width of the element.</param>
        /// <returns>The X position for UI control placement on a header.</returns>
        private float ShrinkTextLeft(float width)
        {
            float result = 0;
            if (Panel.EnableDropDownIcon)
                result += DropPanel.DropDownIconSize;
            if (Panel.Icon != null)
                result += DropPanel.DropDownIconSize;
            var m = Panel.HeaderTextMargin;
            result += m.Left;
            m.Left += width + Utilities.Constants.UIMargin;
            Panel.HeaderTextMargin = m;
            return result;
        }
    }
}
