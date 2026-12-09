// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.GUI
{
    internal class ButtonIcon : Button
    {
        public ButtonIcon(float x, float y, float size, SpriteHandle icon)
            : base(x, y, size, size)
        {
            HasBorder = false;
            BackgroundColor = Color.Transparent;
            BackgroundBrush = new ButtonIconBrush
            {
                Icon = icon,
            };
        }
    }

    internal sealed class ButtonIconBrush : IBrush
    {
        /// <summary>
        /// Icon.
        /// </summary>
        public SpriteHandle Icon;

        /// <summary>
        /// Icon tint color.
        /// </summary>
        public Color IconTint = Color.White;

        /// <inheritdoc />
        public Float2 Size => new Float2(32);

        /// <inheritdoc />
        public int CompareTo(object obj)
        {
            return 0; // Not implemented
        }

        /// <inheritdoc />
        public void Draw(Rectangle rect, Color color)
        {
            Render2D.FillRectangle(rect, color);
            Render2D.DrawSprite(Icon, rect.MakeExpanded(Utilities.Constants.UIMargin * -1), IconTint);
        }
    }

}
