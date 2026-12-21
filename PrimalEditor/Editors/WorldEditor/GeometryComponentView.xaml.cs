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
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PrimalEditor.Editors;

/// <summary>
/// Interaction logic for GeometryComponentView.xaml
/// </summary>
partial class GeometryComponentView : UserControl
{
    public GeometryComponentView()
    {
        InitializeComponent();
    }

    private static Components.Geometry GetGeometry(GameEntity entity) =>
        entity.GetComponent<Components.Geometry>() ?? throw new InvalidOperationException($"Entity {entity.Name} has no geometry component.");

    private static void RestoreGeometry(List<(GameEntity Entity, Guid Guid, List<AppliedMaterial> Materials)> selection)
    {
        var entities = selection.Select(static x => x.Entity).ToList();
        var scene = entities[0].ParentScene;
        var enableList = scene.DisableAndUpdate(entities);
        try
        {
            selection.ForEach(static x =>
            {
                var geometry = GetGeometry(x.Entity);
                geometry.SetGeometry(x.Guid);
                geometry.SetMaterials(x.Materials);
            });
        }
        finally
        {
            scene.EnableAndUpdate(enableList);
            MSEntity.CurrentSelection?.GetMSComponent<MSGeometry>().Refresh();
        }
    }

    private async void OnGeometry_Border_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);

            var file = files?.Where(static x => Path.GetExtension(x).ToLower() == Asset.AssetFileExtension && Asset.TryGetAssetInfo(x)?.Type == AssetType.Mesh).FirstOrDefault();
            if (!string.IsNullOrEmpty(file?.Trim()) && DataContext is MSGeometry vm)
            {
                if (Asset.TryGetAssetInfo(file) is { } assetInfo && vm.GeometryGuid != assetInfo.Guid)
                {
                    var selection = vm.SelectedComponents
                        .Where(geometry => geometry.GeometryGuid != assetInfo.Guid)
                        .Select(static geometry => geometry.Owner)
                        .ToList();
                    var undoSelection = selection.Select(entity =>
                    {
                        var geometry = GetGeometry(entity);
                        return (entity, geometry.GeometryGuid, geometry.MaterialsList);
                    }).ToList();

                    await Task.Run(() => vm.SetGeometry(assetInfo.Guid));

                    var redoSelection = selection.Select(entity =>
                    {
                        var geometry = GetGeometry(entity);
                        return (entity, assetInfo.Guid, geometry.MaterialsList);
                    }).ToList();

                    Project.UndoRedo.Add(new UndoRedoAction(
                        () => RestoreGeometry(undoSelection),
                        () => RestoreGeometry(redoSelection),
                        $"Set geometry {assetInfo.FileName}"));
                }
            }
        }
    }

    private void OnTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is TabControl tabControl && tabControl.SelectedIndex == -1) tabControl.SelectedIndex = 0;
    }

    private void OnGeometryBorder_Mouse_LBD(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1 && DataContext is MSGeometry vm && vm.GeometryGuid != Guid.Empty)
        {
            ContentBrowserView.OpenAssetEditor(AssetRegistry.GetAssetInfo(vm.GeometryGuid));
        }
    }
}
