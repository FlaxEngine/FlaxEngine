// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEditor.CustomEditors.Elements;
using FlaxEngine;

namespace FlaxEditor.CustomEditors.Editors
{
    /// <summary>
    /// Default implementation of the inspector used to view pointer properties.
    /// </summary>
    [CustomEditor(typeof(IntPtr)), DefaultEditor]
    public sealed class PtrEditor : CustomEditor
    {
        private LabelElement _label;

        private string Text
        {
            get
            {
                if (Values[0] == null)
                    return "0";
                if (Values[0] is IntPtr asIntPtr)
                    return asIntPtr.ToString("x");
                return Values[0].ToString();
            }
        }

        /// <inheritdoc />
        public override DisplayStyle Style => DisplayStyle.Inline;

        /// <inheritdoc />
        public override void Initialize(LayoutElementsContainer layout)
        {
            _label = layout.Label(Text);
        }

        /// <inheritdoc />
        public override void Refresh()
        {
            base.Refresh();

            _label.Label.Text = Text;
        }
    }
}
