// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Content;
using PrimalEditor.Utilities;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace PrimalEditor.Editors;

class TextureToIBLConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is ICollection<AssetInfo> info)
        {
            return info.Where(static x => x.Type == AssetType.Texture && (x.AssetFlags & (long)TextureFlags.IsCubeMap) != 0);
        }
        return null;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>
/// Interaction logic for GeometryEditorView.xaml
/// </summary>
partial class GeometryEditorView : UserControl
{
    public GeometryEditorView()
    {
        InitializeComponent();
    }

    private void OnAmbientLight_ComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: AssetInfo info } && DataContext is GeometryEditor editor)
        {
            editor.AmbientLight.SetEnvMap(info);
        }
    }
}
