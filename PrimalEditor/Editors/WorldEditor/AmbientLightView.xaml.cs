// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Components;
using PrimalEditor.Content;
using PrimalEditor.GameProject;
using PrimalEditor.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PrimalEditor.Editors;

/// <summary>
/// Interaction logic for AmbientLightView.xaml
/// </summary>
public partial class AmbientLightView : UserControl
{
    public AmbientLightView()
    {
        InitializeComponent();
    }

    private static void ResetEnvMap(List<(AmbientLight Light, AssetInfo EnvMap)> selection)
    {
        var result = true;
        selection.ForEach(x => result &= x.Light.SetEnvMap(x.EnvMap));
        MSEntity.Refresh();

        if(!result)
        {
            Logger.Log(MessageType.Warning, "Failed to set environment map for one or more selected ambient lights.");
        }
    }

    private void OnEnvMap_Border_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            var vm = (sender as FrameworkElement).DataContext as MSAmbientLight;
            var textures = files
                .Where(static x => Path.GetExtension(x).ToLower() == Asset.AssetFileExtension && Asset.TryGetAssetInfo(x)?.Type == AssetType.Texture);

            var undoSelection = vm.SelectedLights.Select(static x => (x, x.EnvMap)).ToList();

            foreach (var texture in textures)
            {
                var newEnvMap = Asset.TryGetAssetInfo(texture);
                // TODO: implement asset flags for AssetInfo so we can determine if a texture is a cube map without having to read it.
                if (newEnvMap != null && vm.SetEnvMap(newEnvMap))
                {
                    var redoSelection = vm.SelectedLights.Select(x => (x, newEnvMap)).ToList();

                    Project.UndoRedo.Add(new UndoRedoAction(
                        () => ResetEnvMap(undoSelection),
                        () => ResetEnvMap(redoSelection),
                        $"Ambient light environment map changed {newEnvMap.FileName}"));
                    break;
                }
            }
        }
    }

    private void OnEnvMapBorder_Mouse_LBD(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1 && sender is FrameworkElement { DataContext: MSAmbientLight vm })
        {
            ContentBrowserView.OpenAssetEditor(AssetRegistry.GetAssetInfo(vm.EnvMap.Guid));
        }
    }
}
