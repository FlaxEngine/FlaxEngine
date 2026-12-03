// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using FlaxEditor.CustomEditors.Dedicated;
using FlaxEditor.CustomEditors.Editors;
using FlaxEditor.Scripting;
using FlaxEngine;
using FlaxEngine.Interop;
using FlaxEngine.Utilities;
using FlaxEngine.GUI;
using FlaxEditor.GUI.Input;

namespace FlaxEditor.CustomEditors
{
    internal static partial class CustomEditorsUtil
    {
        /// <summary>
        /// Properties panel bar with list of group filter buttons to toggle sections visibility.
        /// </summary>
        private sealed class GroupsBar : TilesPanel
        {
            private sealed class ButtonBrush : IBrush
            {
                public bool IsSelected = false;

                public Float2 Size => Float2.One;

                public int CompareTo(object obj)
                {
                    return 0;
                }

                public void Draw(Rectangle rect, Color color)
                {
                    Render2D.FillRectangle(rect, color);
                    if (IsSelected)
                        Render2D.FillRectangle(new Rectangle(0, 0, rect.Width, 3), Style.Current.BackgroundSelected);
                }
            }

            private CustomEditorPresenter _presenter;
            private Panel _propertiesPanel;

            public GroupsBar(CustomEditorPresenter presenter, Panel propertiesPanel)
            {
                UseTileSize = false;
                AutoResize = true;
                _presenter = presenter;
                presenter.AfterLayout += OnAfterLayout;
                presenter.FilterChanged += OnFilterChanged;
                _propertiesPanel = propertiesPanel;
            }

            private void OnAfterLayout(LayoutElementsContainer layout)
            {
                // Update group filter buttons
                var groupNames = _presenter.GetRootGroupNames();
                if (groupNames.Length <= 1)
                {
                    // Hide groups panel when no need to show anything
                    Visible = false;
                    _presenter.ApplyGroupFilter(string.Empty);
                    DisposeChildren();
                    SetHeight(Top);
                    return;
                }

                // Reset filter when selected group doesn't exist anymore
                if (!string.IsNullOrEmpty(_presenter.GroupFilterText) && !groupNames.Contains(_presenter.GroupFilterText, StringComparer.OrdinalIgnoreCase))
                {
                    _presenter.ApplyGroupFilter(string.Empty);
                }

                // Create buttons
                DisposeChildren();
                Visible = true;
                IsLayoutLocked = true;
                AddButton("All", string.Empty);
                foreach (var groupName in groupNames)
                    AddButton(groupName, groupName);
                OnFilterChanged();
                IsLayoutLocked = false;

                // Layout buttons and adjust top container size
                PerformLayout();
                SetHeight(Bottom);
            }

            private void OnFilterChanged()
            {
                // Update selected button
                var groupFilterText = _presenter.GroupFilterText;
                var style = Style.Current;
                foreach (var c in Children)
                {
                    if (c is Button button && button.BackgroundBrush is ButtonBrush brush)
                    {
                        brush.IsSelected = string.Equals((string)button.Tag, groupFilterText, StringComparison.OrdinalIgnoreCase);
                        button.TextColor = brush.IsSelected ? style.Foreground : style.ForegroundDisabled;
                    }
                }
            }

            private void SetHeight(float y)
            {
                Parent.Height = y;
                var offsets = _propertiesPanel.Offsets;
                offsets.Top = Parent.Y + y;
                _propertiesPanel.Offsets = offsets;
            }

            private void AddButton(string text, string groupName)
            {
                var style = Style.Current;
                var width = Mathf.Max(style.FontMedium.MeasureText(text).X + 18, 34);
                var name = groupName ?? string.Empty;
                var button = new Button
                {
                    Text = text,
                    Tag = groupName,
                    HasBorder = false,
                    BackgroundColor = Color.Transparent,
                    BackgroundBrush = new ButtonBrush(),
                    Margin = new Margin(2),
                    TooltipText = string.IsNullOrEmpty(groupName) ? "Show all property groups." : $"Show only {groupName} properties.",
                    Size = new Float2(width, 20),
                    Parent = this,
                };
                button.ButtonClicked += OnButtonClicked;
            }

            private void OnButtonClicked(Button button)
            {
                _presenter.ApplyGroupFilter((string)button.Tag);
            }

            protected override void OnSizeChanged()
            {
                base.OnSizeChanged();

                if (_propertiesPanel != null && Visible)
                {
                    SetHeight(Bottom);
                }
            }

            public override void OnDestroy()
            {
                _propertiesPanel = null;
                _presenter = null;

                base.OnDestroy();
            }
        }

        internal static readonly Dictionary<Type, string> InBuildTypeNames = new Dictionary<Type, string>()
        {
            { typeof(bool), "bool" },
            { typeof(byte), "byte" },
            { typeof(sbyte), "sbyte" },
            { typeof(char), "char" },
            { typeof(short), "short" },
            { typeof(ushort), "ushort" },
            { typeof(int), "int" },
            { typeof(uint), "uint" },
            { typeof(long), "ulong" },
            { typeof(float), "float" },
            { typeof(double), "double" },
            { typeof(decimal), "decimal" },
            { typeof(string), "string" },
        };

        internal static void BuildSearchBar(ContainerControl parent, out SearchBox searchBox, float topOffset = 0)
        {
            var margin = Utilities.Constants.UIMargin;
            var headerPanel = new ContainerControl
            {
                AnchorPreset = AnchorPresets.HorizontalStretchTop,
                BackgroundColor = Style.Current.Background,
                IsScrollable = false,
                Offsets = new Margin(0, 0, topOffset, TextBoxBase.DefaultHeight + margin * 2),
                Parent = parent,
            };
            searchBox = new SearchBox
            {
                AnchorPreset = AnchorPresets.HorizontalStretchTop,
                Parent = headerPanel,
                Bounds = new Rectangle(margin, margin, headerPanel.Width - margin * 2, TextBoxBase.DefaultHeight),
            };
        }

        internal static void BuildSearchBar(ContainerControl parent, out SearchBox searchBox, out Panel propertiesPanel, float topOffset = 0)
        {
            BuildSearchBar(parent, out searchBox, topOffset);
            propertiesPanel = new Panel(ScrollBars.Vertical)
            {
                AnchorPreset = AnchorPresets.StretchAll,
                Offsets = new Margin(0, 0, searchBox.Parent.Bottom, 0),
                Parent = parent,
            };
        }

        internal static void BuildGroupsBar(ContainerControl parent, SearchBox searchBox, Panel propertiesPanel, CustomEditorPresenter presenter)
        {
            var margin = Utilities.Constants.UIMargin;
            var tilesPanel = new GroupsBar(presenter, propertiesPanel)
            {
                AnchorPreset = AnchorPresets.HorizontalStretchTop,
                Visible = false,
                Parent = searchBox.Parent,
                Bounds = new Rectangle(searchBox.X, searchBox.Bottom + margin, searchBox.Width, 0.0f),
            };
        }

        /// <summary>
        /// Gets the type name for UI. Handles in-build types like System.Single and returns float.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <returns>The result.</returns>
        public static string GetTypeNameUI(Type type)
        {
            if (!InBuildTypeNames.TryGetValue(type, out var result))
            {
                result = type.Name;
            }
            return result;
        }

        internal static CustomEditor CreateEditor(ValueContainer values, CustomEditor overrideEditor, bool canUseRefPicker = true)
        {
            // Check if use provided editor
            if (overrideEditor != null)
                return overrideEditor;
            ScriptType targetType = values.Type;

            // Special case if property is a pure object type and all values are the same type
            if (targetType.Type == typeof(object) && values.Count > 0 && values[0] != null && !values.HasDifferentTypes)
                return CreateEditor(TypeUtils.GetObjectType(values[0]), canUseRefPicker);

            // Special case if property is interface but the value is implemented as Scripting Object that should use reference picker (or all interface impl are by Scripting Objects)
            if (canUseRefPicker && targetType.IsInterface && values.Count > 0 && values[0] is FlaxEngine.Object)
                return new FlaxObjectRefEditor();

            // Use editor for the property type
            return CreateEditor(targetType, canUseRefPicker);
        }

        internal static CustomEditor CreateEditor(ScriptType targetType, bool canUseRefPicker = true)
        {
            if (targetType == ScriptType.Null)
                return new GenericEditor();
            if (targetType.IsArray)
            {
                if (targetType.Type == null)
                    return new ArrayEditor();
                if (targetType.Type.GetArrayRank() != 1)
                    return new GenericEditor(); // Not-supported multidimensional array

                // Allow using custom editor for array of custom type
                var customEditorType = Internal_GetCustomEditor(targetType.Type);
                if (customEditorType != null)
                    return (CustomEditor)Activator.CreateInstance(customEditorType);

                return new ArrayEditor();
            }
            var targetTypeType = TypeUtils.GetType(targetType);
            if (canUseRefPicker)
            {
                // TODO: add generic way of CustomEditor for ref pickers (use it on AssetRefEditor/GPUTextureEditor/...)
                if (typeof(Asset).IsAssignableFrom(targetTypeType))
                    return new AssetRefEditor();
                if (typeof(GPUTexture).IsAssignableFrom(targetTypeType))
                    return new GPUTextureEditor();
                if (typeof(FlaxEngine.Object).IsAssignableFrom(targetTypeType))
                    return new FlaxObjectRefEditor();
            }

            // Use custom editor
            {
                var checkType = targetTypeType;
                do
                {
                    var customEditorType = Internal_GetCustomEditor(checkType);
                    if (customEditorType != null)
                        return (CustomEditor)Activator.CreateInstance(customEditorType);
                    checkType = checkType.BaseType;

                    // Skip if cannot use ref editors
                    if (!canUseRefPicker && checkType == typeof(FlaxEngine.Object))
                        break;
                } while (checkType != null);
            }

            // Use attribute editor
            var attributes = targetType.GetAttributes(false);
            var customEditorAttribute = (CustomEditorAttribute)attributes.FirstOrDefault(x => x is CustomEditorAttribute);
            if (customEditorAttribute != null)
                return (CustomEditor)Activator.CreateInstance(customEditorAttribute.Type);

            // Select default editor (based on type)
            if (targetType.IsEnum)
                return new EnumEditor();
            if (targetType.IsGenericType)
            {
                if (targetTypeType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                    return new DictionaryEditor();

                // Use custom editor
                var genericTypeDefinition = targetType.GetGenericTypeDefinition();
                var customEditorType = Internal_GetCustomEditor(genericTypeDefinition);
                if (customEditorType != null)
                    return (CustomEditor)Activator.CreateInstance(customEditorType);
            }
            if (typeof(FlaxEngine.Object).IsAssignableFrom(targetTypeType))
                return new ScriptingObjectEditor();

            // The most generic editor
            return new GenericEditor();
        }

        [LibraryImport("FlaxEngine", EntryPoint = "CustomEditorsUtilInternal_GetCustomEditor", StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(StringMarshaller))]
        [return: MarshalUsing(typeof(SystemTypeMarshaller))]
        internal static partial Type Internal_GetCustomEditor([MarshalUsing(typeof(SystemTypeMarshaller))] Type targetType);
    }
}
