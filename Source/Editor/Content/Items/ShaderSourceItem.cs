// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEngine;

namespace FlaxEditor.Content
{
    /// <summary>
    /// Content item that contains shader source code.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.ContentItem" />
    public class ShaderSourceItem : ContentItem
    {
        private static FlaxEngine.GUI.IBrush _brushShader;
        private static FlaxEngine.GUI.IBrush _brushHlsl;

        /// <summary>
        /// Initializes a new instance of the <see cref="ShaderSourceItem"/> class.
        /// </summary>
        /// <param name="path">The path to the item.</param>
        public ShaderSourceItem(string path)
        : base(path)
        {
            if (_brushShader == null)
            {
                _brushShader = new Thumbnails.DocumentIconBrush
                {
                    Icon = Editor.Instance.Icons.Lighting_ReflectionProbe,
                    IconTint = Color.FromRGB(Utilities.Constants.ColorPurpleFX),
                };
                _brushHlsl = new Thumbnails.DocumentIconBrush
                {
                    Icon = Editor.Instance.Icons.Lighting_ReflectionProbe,
                    IconTint = Color.FromRGB(Utilities.Constants.ColorPhysics),
                };
            }
            ShowFileExtension = true;
            ThumbnailBrush = path.EndsWith(".shader", System.StringComparison.OrdinalIgnoreCase) ? _brushShader : _brushHlsl;
        }

        /// <inheritdoc />
        public override ContentItemType ItemType => ContentItemType.Asset;

        /// <inheritdoc />
        public override ContentItemSearchFilter SearchFilter => ContentItemSearchFilter.Shader;

        /// <inheritdoc />
        public override string TypeDescription => "Shader Source Code";
    }
}
