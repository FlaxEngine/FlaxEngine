// Copyright (c) Wojciech Figat. All rights reserved.

using System;

namespace FlaxEngine.GUI
{
    /// <summary>
    /// Implementation of <see cref="IBrush"/> for <see cref="FlaxEngine.Sprite"/>.
    /// </summary>
    /// <seealso cref="IBrush" />
    public sealed class SpriteBrush : IBrush, IEquatable<SpriteBrush>
    {
        /// <summary>
        /// The sprite.
        /// </summary>
        [ExpandGroups, EditorOrder(0)]
        public SpriteHandle Sprite;

        /// <summary>
        /// The texture sampling filter mode.
        /// </summary>
        [EditorOrder(1)]
        public BrushFilter Filter = BrushFilter.Linear;

        /// <summary>
        /// Sprite tint color (multiplies/scales colors).
        /// </summary>
        [EditorOrder(5)]
        public Color Tint = Color.White;

        /// <summary>
        /// Initializes a new instance of the <see cref="SpriteBrush"/> class.
        /// </summary>
        public SpriteBrush()
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="SpriteBrush"/> struct.
        /// </summary>
        /// <param name="sprite">The sprite.</param>
        public SpriteBrush(SpriteHandle sprite)
        {
            Sprite = sprite;
        }

        /// <inheritdoc />
        public Float2 Size => Sprite.IsValid ? Sprite.Size : Float2.Zero;

        /// <inheritdoc />
        public void Draw(Rectangle rect, Color color)
        {
            color *= Tint;
            if (Filter == BrushFilter.Point)
                Render2D.DrawSpritePoint(Sprite, rect, color);
            else
                Render2D.DrawSprite(Sprite, rect, color);
        }

        /// <inheritdoc />
        public bool Equals(SpriteBrush other)
        {
            return other != null && Sprite == other.Sprite && Filter == other.Filter;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is SpriteBrush other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(Sprite, (int)Filter);
        }

        /// <inheritdoc />
        public int CompareTo(object obj)
        {
            return Equals(obj) ? 1 : 0;
        }
    }

    /// <summary>
    /// Implementation of <see cref="IBrush"/> for <see cref="FlaxEngine.Sprite"/> using 9-slicing.
    /// </summary>
    /// <seealso cref="IBrush" />
    public sealed class Sprite9SlicingBrush : IBrush
    {
        /// <summary>
        /// The sprite.
        /// </summary>
        [ExpandGroups, EditorOrder(0)]
        public SpriteHandle Sprite;

        /// <summary>
        /// The texture sampling filter mode.
        /// </summary>
        [EditorOrder(1)]
        public BrushFilter Filter = BrushFilter.Linear;

        /// <summary>
        /// Sprite tint color (multiplies/scales colors).
        /// </summary>
        [EditorOrder(5)]
        public Color Tint = Color.White;

        /// <summary>
        /// The border size.
        /// </summary>
        [EditorOrder(10), Limit(0)]
        public float BorderSize = 10.0f;

        /// <summary>
        /// The sprite borders (in texture space, range 0-1).
        /// </summary>
        [EditorOrder(20), Limit(0, 1)]
        public Margin Border = new Margin(0.1f);

#if FLAX_EDITOR
        /// <summary>
        /// Displays borders (editor only).
        /// </summary>
        [NoSerialize, EditorOrder(30)]
        public bool ShowBorders;
#endif

        /// <summary>
        /// Initializes a new instance of the <see cref="Sprite9SlicingBrush"/> class.
        /// </summary>
        public Sprite9SlicingBrush()
        {
        }

        /// <inheritdoc />
        public Float2 Size => Sprite.IsValid ? Sprite.Size : Float2.Zero;

        /// <inheritdoc />
        public unsafe void Draw(Rectangle rect, Color color)
        {
            if (!Sprite.IsValid)
                return;
            color *= Tint;
            var border = Border;
            var borderUV = *(Float4*)&border;
            var borderSize = new Float4(BorderSize, BorderSize, BorderSize, BorderSize);
            if (Filter == BrushFilter.Point)
                Render2D.Draw9SlicingSpritePoint(Sprite, rect, borderSize, borderUV, color);
            else
                Render2D.Draw9SlicingSprite(Sprite, rect, borderSize, borderUV, color);
#if FLAX_EDITOR
            if (ShowBorders)
            {
                var bordersRect = rect;
                bordersRect.Location.X += borderSize.X;
                bordersRect.Location.Y += borderSize.Z;
                bordersRect.Size.X -= borderSize.X + borderSize.Y;
                bordersRect.Size.Y -= borderSize.Z + borderSize.W;
                Render2D.DrawRectangle(bordersRect, Color.YellowGreen, 2.0f);
            }
#endif
        }

        /// <inheritdoc />
        public bool Equals(Sprite9SlicingBrush other)
        {
            return other != null && Sprite == other.Sprite && Filter == other.Filter;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is Sprite9SlicingBrush other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(Sprite, (int)Filter);
        }

        /// <inheritdoc />
        public int CompareTo(object obj)
        {
            return Equals(obj) ? 1 : 0;
        }
    }
}
