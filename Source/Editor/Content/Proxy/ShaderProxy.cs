// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEditor.Windows;
using FlaxEngine;
using FlaxEngine.Utilities;

namespace FlaxEditor.Content
{
    /// <summary>
    /// A <see cref="Shader"/> asset proxy object.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.BinaryAssetProxy" />
    public sealed class ShaderProxy : BinaryAssetProxy
    {
        private static FlaxEngine.GUI.IBrush _brush;

        /// <inheritdoc />
        public override string Name => "Shader";

        /// <inheritdoc />
        public override AssetItem ConstructItem(string path, string typeName, ref Guid id)
        {
            if (_brush == null)
            {
                _brush = new Thumbnails.DocumentIconBrush
                {
                    Icon = Editor.Instance.Icons.Lighting_ReflectionProbe,
                    IconTint = AccentColor,
                };
            }
            return new BinaryAssetItem(path, ref id, typeName, TypeUtils.GetType(typeName).Type, ContentItemSearchFilter.Shader)
            {
                ThumbnailBrush = _brush,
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
            var assetItem = (BinaryAssetItem)item;
            var asset = FlaxEngine.Content.Load<Shader>(assetItem.ID);
            if (asset)
            {
                var source = Editor.GetShaderSourceCode(asset);
                Utilities.EditorUtils.ShowSourceCodeWindow(source, "Shader Source", item.RootWindow?.Window);
            }
            return null;
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0x7542f5);

        /// <inheritdoc />
        public override Type AssetType => typeof(Shader);
    }
}
