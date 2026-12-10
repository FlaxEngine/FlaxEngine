// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEngine;

namespace FlaxEditor.GUI.Tabs
{
    /// <summary>
    /// Implementation of <see cref="Tab"/> with an icon.
    /// </summary>
    public class IconTab : Tab
    {
        /// <inheritdoc />
        public class IconTabHeader : Tabs.TabHeader
        {
            /// <inheritdoc />
            public IconTabHeader(Tabs tabs, Tab tab)
            : base(tabs, tab)
            {
            }

            /// <inheritdoc />
            public override bool OnMouseUp(Float2 location, MouseButton button)
            {
                if (EnabledInHierarchy && Tab.Enabled)
                    ((IconTab)Tab)._action();
                return true;
            }

            /// <inheritdoc />
            public override void Draw()
            {
                base.Draw();

                var tab = (IconTab)Tab;
                var enabled = EnabledInHierarchy && tab.EnabledInHierarchy;
                var style = FlaxEngine.GUI.Style.Current;
                var size = Size;
                var textHeight = 30.0f;
                // Make icons smaller when tabs get thinner
                var iconSize = size.Y - textHeight;
                var iconRect = new Rectangle((Width - iconSize) / 2, 0, iconSize, iconSize);
                if (tab._mirrorIcon)
                {
                    iconRect.Location.X += iconRect.Size.X;
                    iconRect.Size.X *= -1;
                }
                var color = style.Foreground;
                if (!enabled)
                    color *= 0.6f;
                var textRect = new Rectangle(0, size.Y - textHeight, size.X, textHeight);
                Render2D.PushClip(new Rectangle(Float2.Zero, Size));
                Render2D.DrawSprite(tab._customIcon, iconRect, color);
                Render2D.DrawText(style.FontMedium, tab._customText, textRect, color, TextAlignment.Center, TextAlignment.Center, TextWrapping.WrapWords, 0.65f);
                Render2D.PopClip();
            }
        }

        private readonly Action _action;
        private readonly string _customText;
        private readonly SpriteHandle _customIcon;
        private readonly bool _mirrorIcon;

        /// <inheritdoc />
        public IconTab(Action action, string text, SpriteHandle icon, bool mirrorIcon = false)
        : base(string.Empty, SpriteHandle.Invalid)
        {
            _action = action;
            _customText = text;
            _customIcon = icon;
            _mirrorIcon = mirrorIcon;
        }

        /// <inheritdoc />
        public override Tabs.TabHeader CreateHeader()
        {
            return new IconTabHeader((Tabs)Parent, this);
        }
    }
}
