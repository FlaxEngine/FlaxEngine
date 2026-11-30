// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEditor.Windows;
using FlaxEditor.Windows.Assets;
using FlaxEngine;

namespace FlaxEditor.Content
{
    /// <summary>
    /// A <see cref="SkeletonMask"/> asset proxy object.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.BinaryAssetProxy" />
    [ContentContextMenu("New/Animation/Skeleton Mask")]
    public class SkeletonMaskProxy : BinaryAssetProxy
    {
        private FlaxEngine.GUI.IBrush _thumbnailBrush;

        /// <inheritdoc />
        public override string Name => "Skeleton Mask";

        /// <inheritdoc />
        public override AssetItem ConstructItem(string path, string typeName, ref Guid id)
        {
            if (_thumbnailBrush == null)
                _thumbnailBrush = new Thumbnails.BackgroundIconBrush { Icon = Editor.Instance.Icons.Files_Mask };
            return new BinaryAssetItem(path, ref id, typeName, typeof(SkeletonMask))
            {
                ThumbnailBrush = _thumbnailBrush,
            };
        }

        /// <inheritdoc />
        public override EditorWindow Open(Editor editor, ContentItem item)
        {
            return new SkeletonMaskWindow(editor, item as AssetItem);
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0x00B31C);

        /// <inheritdoc />
        public override Type AssetType => typeof(SkeletonMask);

        /// <inheritdoc />
        public override bool CanCreate(ContentFolder targetLocation)
        {
            return targetLocation.CanHaveAssets;
        }

        /// <inheritdoc />
        public override void Create(string outputPath, object arg)
        {
            if (Editor.CreateAsset("SkeletonMask", outputPath))
                throw new Exception("Failed to create new asset.");
        }
    }
}
