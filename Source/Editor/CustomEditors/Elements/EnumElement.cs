// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using FlaxEditor.GUI;
using FlaxEngine;
using FlaxEngine.GUI;

namespace FlaxEditor.CustomEditors.Elements
{
    /// <summary>
    /// The enum editor element.
    /// </summary>
    /// <seealso cref="FlaxEditor.CustomEditors.LayoutElement" />
    public class EnumElement : LayoutElement
    {
        private EnumComboBox _comboBox;
        private EnumRadioButtons _radioButtons;

        /// <summary>
        /// The combo box used to show enum values. Can be null for enums that use radio buttons.
        /// </summary>
        public EnumComboBox ComboBox => _comboBox;

        /// <summary>
        /// The combo box used to show enum values. Can be null for enums that use combo box.
        /// </summary>
        RadioButtons RadioButtons => _radioButtons;

        /// <summary>
        /// Gets or sets the value of the enum.
        /// </summary>
        public long Value
        {
            get => _comboBox != null ? _comboBox.Value : _radioButtons.Value;
            set
            {
                if (_comboBox != null)
                    _comboBox.Value = value;
                else
                    _radioButtons.Value = value;
            }
        }

        /// <summary>
        /// Gets or sets the value of the enum (may not be int).
        /// </summary>
        public object EnumTypeValue
        {
            get => _comboBox != null ? _comboBox.EnumTypeValue : _radioButtons.EnumTypeValue;
            set
            {
                if (_comboBox != null)
                    _comboBox.EnumTypeValue = value;
                else
                    _radioButtons.EnumTypeValue = value;
            }
        }

        /// <summary>
        /// Occurs when value gets changed.
        /// </summary>
        public event Action ValueChanged;

        /// <summary>
        /// Initializes a new instance of the <see cref="EnumElement"/> class.
        /// </summary>
        /// <param name="type">The enum type.</param>
        /// <param name="customBuildEntriesDelegate">The custom entries layout builder. Allows to hide existing or add different enum values to editor.</param>
        /// <param name="formatMode">The formatting mode.</param>
        /// <param name="valueChanged">Action to call on value changes. Disables calling public ValueChanged event.</param>
        public EnumElement(Type type, EnumComboBox.BuildEntriesDelegate customBuildEntriesDelegate = null, EnumDisplayAttribute.FormatMode formatMode = EnumDisplayAttribute.FormatMode.Default, Action valueChanged = null)
        {
            EnumComboBox.Create(type, out _comboBox, out _radioButtons, customBuildEntriesDelegate, formatMode);
            if (valueChanged != null)
            {
                if (_comboBox != null)
                    _comboBox.ValueChanged += valueChanged;
                else
                    _radioButtons.ValueChanged += valueChanged;
            }
            else
            {

                if (_comboBox != null)
                    _comboBox.ValueChanged += OnValueChanged;
                else
                    _radioButtons.ValueChanged += OnValueChanged;
            }
        }

        private void OnValueChanged()
        {
            ValueChanged?.Invoke();
        }

        /// <inheritdoc />
        public override Control Control => _comboBox != null ? _comboBox : _radioButtons;
    }
}
