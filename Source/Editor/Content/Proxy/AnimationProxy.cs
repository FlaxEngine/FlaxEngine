// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEditor.Windows;
using FlaxEditor.Windows.Assets;
using FlaxEngine;

namespace FlaxEditor.Content
{
    /// <summary>
    /// A <see cref="Animation"/> asset proxy object.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.BinaryAssetProxy" />
    [ContentContextMenu("New/Animation/Animation")]
    public class AnimationProxy : BinaryAssetProxy
    {
        private FlaxEngine.GUI.IBrush _thumbnailBrush;

        /// <inheritdoc />
        public override string Name => "Animation";

        /// <inheritdoc />
        public override AssetItem ConstructItem(string path, string typeName, ref Guid id)
        {
            if (_thumbnailBrush == null)
                _thumbnailBrush = new Thumbnails.BackgroundIconBrush { Icon = Editor.Instance.Icons.Files_Animation };
            return new BinaryAssetItem(path, ref id, typeName, typeof(Animation), ContentItemSearchFilter.Animation)
            {
                ThumbnailBrush = _thumbnailBrush,
            };
        }

        /// <inheritdoc />
        public override bool CanReimport(ContentItem item)
        {
            return true;
        }

        /// <inheritdoc />
        public override EditorWindow Open(Editor editor, ContentItem item)
        {
            return new AnimationWindow(editor, item as AssetItem);
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0xB37200);

        /// <inheritdoc />
        public override Type AssetType => typeof(Animation);

        /// <inheritdoc />
        public override bool CanCreate(ContentFolder targetLocation)
        {
            return targetLocation.CanHaveAssets;
        }

        /// <inheritdoc />
        public override void Create(string outputPath, object arg)
        {
            if (Editor.CreateAsset("Animation", outputPath))
                throw new Exception("Failed to create new asset.");
        }
    }
}
