// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEditor.GUI;
using FlaxEngine;
using FlaxEngine.GUI;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;

namespace FlaxEditor
{
    /// <summary>
    /// Button that can be selected - only single one from a group.
    /// </summary>
    class RadioButton : Button
    {
        public bool IsSelected = false;

        public RadioButton()
        {
            HasBorder = false;
            BackgroundColor = Color.Transparent;
        }

        public override void DrawSelf()
        {
            var style = Style.Current;
            TextColor = IsSelected ? style.Foreground : style.ForegroundDisabled;

            base.DrawSelf();

            if (IsSelected)
                Render2D.FillRectangle(new Rectangle(0, 0, Width, 3), style.BackgroundSelected * (EnabledInHierarchy ? 1.0f : 0.6f));
        }
    }

    /// <summary>
    /// Radio buttons list with a single one that can be selected.
    /// </summary>
    class RadioButtons : TilesPanel
    {
        public RadioButton Selected
        {
            get
            {
                foreach (var c in Children)
                {
                    if (c is RadioButton button && button.IsSelected)
                        return button;
                }
                return null;
            }
            set
            {

                foreach (var c in Children)
                {
                    if (c is RadioButton button)
                        button.IsSelected = button == value;
                }
            }
        }

        public object SelectedTag
        {
            get
            {
                foreach (var c in Children)
                {
                    if (c is RadioButton button && button.IsSelected)
                        return button.Tag;
                }
                return null;
            }
            set
            {
                foreach (var c in Children)
                {
                    if (c is RadioButton button)
                        button.IsSelected = button.Tag == value;
                }
            }
        }

        public RadioButtons()
        {
            UseTileSize = false;
            AutoSize = true;
            ExpandChild = ExpandChildMode.EvenScale;
        }
    }


    /// <summary>
    /// Enum editor via radio buttons.
    /// </summary>
    class EnumRadioButtons : RadioButtons
    {
        private Type _type;
        private bool _isFlags;
        private bool _hasValueSet;

        /// <summary>
        /// Gets or sets the value of the enum (may not be int).
        /// </summary>
        public object EnumTypeValue
        {
            get => Enum.ToObject(_type, Value);
            set => Value = Convert.ToInt64(value);
        }

        /// <summary>
        /// Gets or sets the value.
        /// </summary>
        public long Value
        {
            get
            {
                long value = 0;
                foreach (var c in Children)
                {
                    if (c is RadioButton button && button.IsSelected)
                    {
                        value |= (long)button.Tag;
                        if (!_isFlags)
                            break;
                    }
                }
                return value;
            }
            set
            {
                if (_hasValueSet && Value == value)
                    return;
                _hasValueSet = true;
                if (_isFlags)
                {
                    // Check if there is a specific button that contains all flags
                    bool found = false;
                    foreach (var c in Children)
                    {
                        if (c is RadioButton button)
                        {
                            var e = (long)button.Tag;
                            button.IsSelected = e == value;
                            found |= button.IsSelected;
                        }
                    }
                    if (!found)
                    {
                        // Collection of flags
                        foreach (var c in Children)
                        {
                            if (c is RadioButton button)
                            {
                                var e = (long)button.Tag;
                                button.IsSelected = (e != 0 || value == 0) && (e & value) == e;
                            }
                        }
                    }
                }
                else
                {
                    // Single value
                    foreach (var c in Children)
                    {
                        if (c is RadioButton button)
                            button.IsSelected = (long)button.Tag == value;
                    }
                }
                ValueChanged?.Invoke();
            }
        }

        /// <summary>
        /// Occurs when value gets changed.
        /// </summary>
        public event Action ValueChanged;

        public EnumRadioButtons(Type type, List<EnumComboBox.Entry> entries)
        {
            _type = type;
            _isFlags = type.GetCustomAttribute<FlagsAttribute>() != null;

            // Special case for small enum with flags where all combinations are listed in entries
            if (_isFlags && (IsFullFlagsEnum(entries, 1) || IsFullFlagsEnum(entries, 2)))
            {
                // Use default UI logic to select a single value
                _isFlags = false;
            }

            var entriesSpan = CollectionsMarshal.AsSpan(entries);
            var style = Style.Current;
            BackgroundColor = style.TextBoxBackground;
            for (int i = 0; i < entries.Count; i++)
            {
                ref var e = ref entriesSpan[i];
                var width = Mathf.Max(style.FontMedium.MeasureText(e.Name).X + 10, 34);
                var button = new RadioButton
                {
                    Tag = e.Value,
                    Text = e.Name,
                    TooltipText = e.Tooltip,
                    Margin = new Margin(0, 0, 1, 0),
                    Size = new Float2(width, EnumComboBox.DefaultHeight),
                    Parent = this,
                };
                button.ButtonClicked += OnButtonClicked;
            }
        }

        private bool IsFullFlagsEnum(List<EnumComboBox.Entry> entries, int size)
        {
            // Check size and first/last values
            if (entries[0].Value == 0 && entries[entries.Count - 1].Value == ((1 << size) - 1))
            {
                // Check all bits
                for (int i = 0; i < entries.Count - 2; i++)
                {
                    var bit = 1 << i;
                    if (entries[i + 1].Value != bit)
                        return false;
                }
                return true;
            }
            return false;
        }

        private void OnButtonClicked(Button button)
        {
            var value = (long)button.Tag;

            if (_isFlags && value != 0)
            {
                // Calculate value that will be set after change of flag
                long valueAfter = Value;
                if (((RadioButton)button).IsSelected)
                {
                    // Remove from flags selection
                    valueAfter &= ~value;
                }
                else
                {
                    // Add to flags selection
                    valueAfter |= value;
                }
                value = valueAfter;
            }

            Value = value;
        }
    }
}
