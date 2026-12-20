// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEditor.Windows;
using FlaxEditor.Windows.Assets;
using FlaxEditor.Content.Settings;

namespace FlaxEditor.Content
{
    /// <summary>
    /// <see cref="GameSettings"/> proxy.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.JsonAssetProxy" />
    public class GameSettingsProxy : JsonAssetProxy
    {
        /// <inheritdoc />
        public override EditorWindow Open(Editor editor, ContentItem item)
        {
            return new GameSettingsWindow(editor, (JsonAssetItem)item);
        }

        /// <inheritdoc />
        public override string TypeName => "FlaxEditor.Content.Settings.GameSettings";
    }
}
