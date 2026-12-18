// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEditor.Content.Thumbnails;
using FlaxEditor.Windows;
using FlaxEditor.Windows.Assets;
using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.Content
{
    /// <summary>
    /// A <see cref="FontAsset"/> asset proxy object.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.BinaryAssetProxy" />
    public class FontProxy : BinaryAssetProxy
    {
        /// <inheritdoc />
        public override string Name => "Font";

        /// <inheritdoc />
        public override bool CanReimport(ContentItem item)
        {
            return true;
        }

        /// <inheritdoc />
        public override EditorWindow Open(Editor editor, ContentItem item)
        {
            return new FontAssetWindow(editor, (AssetItem)item);
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0x2D74B2);

        /// <inheritdoc />
        public override Type AssetType => typeof(FontAsset);

        /// <inheritdoc />
        public override void OnThumbnailDrawPrepare(ThumbnailRequest request)
        {
            GetPreviewText(request, out var text, out var font);
            font.CacheText(text);
        }

        /// <inheritdoc />
        public override void OnThumbnailDrawBegin(ThumbnailRequest request, ContainerControl guiRoot, GPUContext context)
        {
            GetPreviewText(request, out var text, out var font);
            var panel = new Panel
            {
                ClipChildren = false,
                CullChildren = false,
                AnchorPreset = AnchorPresets.StretchAll,
                Offsets = Margin.Zero,
                BackgroundColor = Style.Current.DarkBackground,
                Parent = guiRoot,
            };
            var label = new Label
            {
                ClipText = false,
                AutoFitText = true,
                Font = new FontReference(font),
                Text = text,
                AnchorPreset = AnchorPresets.StretchAll,
                Offsets = new Margin(5.0f),
                Parent = panel,
            };
        }

        private static void GetPreviewText(ThumbnailRequest request, out string text, out FlaxEngine.Font font)
        {
            var asset = FlaxEngine.Content.Load<FontAsset>(request.Item.ID);
            text = asset.FamilyName.Replace(' ', '\n');
            font = asset.CreateFont(12);
        }
    }
}
