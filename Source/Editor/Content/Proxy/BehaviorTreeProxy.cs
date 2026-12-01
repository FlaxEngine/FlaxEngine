// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.IO;
using FlaxEditor.Windows;
using FlaxEditor.Windows.Assets;
using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.Content
{
    /// <summary>
    /// A <see cref="BehaviorTree"/> asset proxy object.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.BinaryAssetProxy" />
    [ContentContextMenu("New/AI/Behavior Tree")]
    public class BehaviorTreeProxy : BinaryAssetProxy
    {
        private FlaxEngine.GUI.IBrush _thumbnailBrush;

        /// <inheritdoc />
        public override string Name => "Behavior Tree";

        /// <inheritdoc />
        public override AssetItem ConstructItem(string path, string typeName, ref Guid id)
        {
            if (_thumbnailBrush == null)
                _thumbnailBrush = new Thumbnails.BackgroundIconBrush { Icon = Editor.Instance.Icons.Navigation_NavMeshAgent };
            return new BinaryAssetItem(path, ref id, typeName, typeof(BehaviorTree))
            {
                ThumbnailBrush = _thumbnailBrush
            };
        }

        /// <inheritdoc />
        public override bool CanReimport(ContentItem item)
        {
            return false;
        }

        /// <inheritdoc />
        public override EditorWindow Open(Editor editor, ContentItem item)
        {
            return new BehaviorTreeWindow(editor, item as BinaryAssetItem);
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0x3256A8);

        /// <inheritdoc />
        public override Type AssetType => typeof(BehaviorTree);

        /// <inheritdoc />
        public override bool CanCreate(ContentFolder targetLocation)
        {
            return targetLocation.CanHaveAssets;
        }

        /// <inheritdoc />
        public override void Create(string outputPath, object arg)
        {
            if (Editor.CreateAsset("BehaviorTree", outputPath))
                throw new Exception("Failed to create new asset.");
        }
    }
}
