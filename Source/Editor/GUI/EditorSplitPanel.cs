// Copyright (c) Wojciech Figat. All rights reserved.

# if FLAX_EDITOR
using FlaxEditor.Options;
using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.GUI
{
    /// <summary>
    /// <see cref="SplitPanel"/> used in the Flax Editor.
    /// </summary>
    [HideInEditor]
    public class EditorSplitPanel : SplitPanel
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="EditorSplitPanel"/> class.
        /// </summary>
        /// <param name="orientation"></param>
        /// <param name="panel1Scroll"></param>
        /// <param name="panel2Scroll"></param>
        public EditorSplitPanel(Orientation orientation = Orientation.Horizontal, ScrollBars panel1Scroll = ScrollBars.Both, ScrollBars panel2Scroll = ScrollBars.Both)
        : base(orientation, panel1Scroll, panel2Scroll)
        {
            Editor.Instance.Options.OptionsChanged += OnEditorOptionsChanged;
            OnEditorOptionsChanged(Editor.Instance.Options.Options);
        }

        private void OnEditorOptionsChanged(EditorOptions options)
        {
            SplitterSize = options.Interface.TabSplitterSize;
            UpdateSplitRect();
            PerformLayout();
        }
                
        /// <inheritdoc/>
        public override void OnDestroy()
        {
            Editor.Instance.Options.OptionsChanged -= OnEditorOptionsChanged;
        }
    }
}
#endif
