// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Content;
using PrimalEditor.Utilities;
using System.ComponentModel;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PrimalEditor.Editors;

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
