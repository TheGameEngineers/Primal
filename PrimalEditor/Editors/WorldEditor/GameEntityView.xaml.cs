// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Components;
using PrimalEditor.Content;
using PrimalEditor.DllWrappers;
using PrimalEditor.GameDev;
using PrimalEditor.GameProject;
using PrimalEditor.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace PrimalEditor.Editors;

class NoAccessKeyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string str) return value;
        return str.Replace("_", "__");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

/// <summary>
/// Interaction logic for GameEntityView.xaml
/// </summary>
partial class GameEntityView : UserControl
{
    public static GameEntityView Instance { get; private set; }

    private string _propertyName = string.Empty;
    private bool _disableUndoRedo;

    private readonly List<(GameEntity Entity, bool IsEnabled)> _isEnabled = [];
    private readonly List<(GameEntity Entity, string Name)> _names = [];

    public GameEntityView()
    {
        InitializeComponent();
        DataContext = null;
        Instance = this;
        DataContextChanged += OnGameEntityView_DataContextChanged;
    }

    private void OnGameEntityView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (DataContext is MSEntity vm)
        {
            GetValues(vm);

            vm.PropertyChanged += (_, e) =>
            {
                _propertyName = e.PropertyName;

                if (!_disableUndoRedo)
                {
                    SetUndoRedo();
                }
            };
        }
    }

    private void GetValues(MSEntity vm)
    {
        _isEnabled.Clear();
        _names.Clear();

        _isEnabled.AddRange(vm.SelectedEntities.Select(static x => (x, x.IsEnabled)));
        _names.AddRange(vm.SelectedEntities.Select(static x => (x, x.Name)));
    }

    private void SetUndoRedo()
    {
        if (string.IsNullOrEmpty(_propertyName)) return;

        switch (_propertyName)
        {
            case nameof(MSEntity.IsEnabled):
                {
                    var vm = DataContext as MSEntity;
                    var undoAction = GetIsEnabledAction();
                    var isEnabled = vm.IsEnabled.Value;
                    SetIsEnabled([.. vm.SelectedEntities.Select(x => (x, isEnabled))]);
                    var redoAction = GetIsEnabledAction();
                    var entityMsg = vm.SelectedEntities.Count == 1 ? "entity" : "entities";
                    var enableMsg = isEnabled ? "Enable" : "Disable";
                    Project.UndoRedo.Add(new UndoRedoAction(undoAction, redoAction, $"{enableMsg} game {entityMsg}"));
                }
                break;
            case nameof(MSEntity.Name):
                {
                    var vm = DataContext as MSEntity;
                    var undoAction = GetRenameAction();
                    GetValues(vm);
                    var redoAction = GetRenameAction();
                    var entityMsg = vm.SelectedEntities.Count == 1 ? "entity" : "entities";
                    Project.UndoRedo.Add(new UndoRedoAction(undoAction, redoAction, $"Rename game {entityMsg}"));
                }
                break;
        }

        _propertyName = string.Empty;
    }

    private Action GetRenameAction()
    {
        var oldValues = _names.ToList();
        return new(() =>
        {
            _disableUndoRedo = true;
            oldValues.ForEach(static x => x.Entity.Name = x.Name);
            MSEntity.Refresh();
            GetValues(MSEntity.CurrentSelection);
            _disableUndoRedo = false;
            _propertyName = string.Empty;
        });
    }


    // NOTE: when the selection is a mix of game entities and lights, or any other heterogeneous selection, then the multi-selection type
    //       will be an MSEntity and therefore cannot handle IsEnabled property for selected lights. This is why we handle it here instead
    //       of in the UpdateGameEntities method of the ViewModel. This maybe a design flaw, worth revisiting in the future.
    private void SetIsEnabled(List<(GameEntity Entity, bool IsEnabled)> selection)
    {
        List<IdType> ids = [];
        List<ulong> lightSetKeys = [];
        List<int> isEnabled = [];

        selection.ForEach(item =>
        {
            item.Entity.IsEnabled = item.IsEnabled;

            if (item.Entity is Light light)
            {
                ids.Add(light.LightId);
                lightSetKeys.Add(LightSet.GetKey(light.LightSetKey));
                isEnabled.Add(light.IsEnabled ? 1 : 0);
            }
        });

        if (ids.Count > 0)
        {
            EngineAPI.SetLightIsEnabled([.. ids], [.. lightSetKeys], [.. isEnabled], ids.Count);
        }

        Project.Current.UpdateScene();
        MSEntity.Refresh();
        GetValues(MSEntity.CurrentSelection);
    }

    private Action GetIsEnabledAction()
    {
        var oldValues = _isEnabled.ToList();
        return new(() =>
        {
            _disableUndoRedo = true;
            SetIsEnabled(oldValues);
            _disableUndoRedo = false;
            _propertyName = string.Empty;
        });
    }

    private void OnAddComponent_Button_PreviewMouse_LBD(object sender, MouseButtonEventArgs e)
    {
        var menu = FindResource("addComponentMenu") as ContextMenu;
        var btn = sender as ToggleButton;
        btn.IsChecked = true;
        menu.Placement = PlacementMode.Bottom;
        menu.PlacementTarget = btn;
        menu.MinWidth = btn.ActualWidth + 5.0;
        menu.IsOpen = true;
    }

    private static void ResetComponent(
        List<(GameEntity Entity, Component Component, int Index)> changedEntities,
        Action<GameEntity, Component, int> action)
    {
        var scene = changedEntities[0].Entity.ParentScene;
        var enableList = scene.DisableAndUpdate([.. changedEntities.Select(x => x.Entity)]);
        try
        {
            changedEntities.ForEach(x => action(x.Entity, x.Component, x.Index));
            MSEntity.RestoreEntityStates(changedEntities.Select(x => x.Entity));
        }
        finally
        {
            scene.EnableAndUpdate(enableList);
            MSEntity.Refresh();
        }
    }

    private void AddComponent(ComponentType componentType, object data)
    {
        var creationFunction = ComponentFactory.GetCreationFunction(componentType);
        var changedEntities = new List<(GameEntity Entity, Component Component, int Index)>();
        var vm = DataContext as MSEntity;
        var enableList = vm.ParentScene.DisableAndUpdate(vm.SelectedEntities);

        try
        {
            foreach (var entity in vm.SelectedEntities)
            {
                var component = creationFunction(entity, data);
                if (entity.AddComponent(component))
                {
                    changedEntities.Add((entity, component, entity.Components.Count - 1));
                }
            }
        }
        finally
        {
            vm.ParentScene.EnableAndUpdate(enableList);
        }

        if (changedEntities.Count > 0)
        {
            MSEntity.Refresh();

            Project.UndoRedo.Add(new UndoRedoAction(
                () => ResetComponent(changedEntities, static (entity, component, _) => entity.RemoveComponent(component)),
                () => ResetComponent(changedEntities, static (entity, component, index) => entity.AddComponent(component, index)),
                $"Add {componentType} component"));
        }
    }

    private void RemoveComponent(Type componentType)
    {
        var changedEntities = new List<(GameEntity Entity, Component Component, int Index)>();
        var vm = DataContext as MSEntity;
        var enableList = vm.ParentScene.DisableAndUpdate(vm.SelectedEntities);

        try
        {
            foreach (var entity in vm.SelectedEntities)
            {
                if (entity.GetComponent(componentType) is { } component)
                {
                    var index = entity.Components.IndexOf(component);
                    entity.RemoveComponent(component);
                    changedEntities.Add((entity, component, index));
                }
            }
        }
        finally
        {
            vm.ParentScene.EnableAndUpdate(enableList);
        }

        if (changedEntities.Count > 0)
        {
            ResetComponent(changedEntities, static (_, _, _) => { });
            MSEntity.Refresh();

            Project.UndoRedo.Add(new UndoRedoAction(
                () => ResetComponent(changedEntities, static (entity, component, index) => entity.AddComponent(component, index)),
                () => ResetComponent(changedEntities, static (entity, component, _) => entity.RemoveComponent(component)),
                $"Remove {componentType} component"));
        }
    }

    private bool CanMoveComponent(IMSComponent component, int direction)
    {
        if (component is null or MSTransform || DataContext is not MSEntity vm) return false;

        var componentType = GetComponentType(component);
        return vm.SelectedEntities.Any(entity =>
        {
            var selectedComponent = entity.GetComponent(componentType);
            if (selectedComponent is null) return false;

            var index = entity.Components.IndexOf(selectedComponent);
            var targetIndex = index + direction;
            return targetIndex > 0 && targetIndex < entity.Components.Count;
        });
    }

    private void MoveComponent(IMSComponent component, int direction)
    {
        if (!CanMoveComponent(component, direction) || DataContext is not MSEntity vm) return;

        var componentType = GetComponentType(component);
        var movedComponents = new List<(GameEntity Entity, Component Component, int OldIndex, int NewIndex)>();

        foreach (var entity in vm.SelectedEntities)
        {
            var selectedComponent = entity.GetComponent(componentType);
            if (selectedComponent is null) continue;

            var index = entity.Components.IndexOf(selectedComponent);
            var targetIndex = index + direction;
            if (targetIndex <= 0 || targetIndex >= entity.Components.Count) continue;

            if (entity.MoveComponent(selectedComponent, targetIndex))
            {
                movedComponents.Add((entity, selectedComponent, index, targetIndex));
            }
        }

        if (movedComponents.Count > 0)
        {
            MSEntity.Refresh();
            var oldIndices = movedComponents.Select(static x => (x.Entity, x.Component, x.OldIndex)).ToList();
            var newIndices = movedComponents.Select(static x => (x.Entity, x.Component, x.NewIndex)).ToList();
            var componentName = componentType.Name;
            var entityLabel = vm.SelectedEntities.Count == 1 ? "entity" : "entities";

            Project.UndoRedo.Add(new UndoRedoAction(
                () => SetComponentIndices(oldIndices),
                () => SetComponentIndices(newIndices),
                $"Move {componentName} component {(direction == -1 ? "up" : "down")} for game {entityLabel}"));
        }
    }

    private static void SetComponentIndices(List<(GameEntity Entity, Component Component, int Index)> components)
    {
        components.ForEach(static c => c.Entity.MoveComponent(c.Component, c.Index));
        MSEntity.Refresh();
    }

    private static Type GetComponentType(IMSComponent component)
        => component switch
        {
            MSTransform => typeof(Transform),
            MSGeometry => typeof(Components.Geometry),
            MSScript => typeof(Script),
            _ => throw new ArgumentException("Unknown component type")
        };

    private void OnAddScriptComponent(object sender, RoutedEventArgs e)
    {
        AddComponent(ComponentType.Script, (sender as MenuItem).Tag as string);
    }

    private void OnAddGeometryComponent(object sender, RoutedEventArgs e)
    {
        AddComponent(ComponentType.Geometry, DefaultAssets.DefaultGeometry);
    }

    private void OnCreateNewScript_MenuItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        new NewScriptDialog().ShowDialog();
    }

    private void OnMoveUpComponent(object sender, ExecutedRoutedEventArgs e)
    {
        MoveComponent(e.Parameter as IMSComponent, -1);
    }

    private void CanMoveUpComponent(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = CanMoveComponent(e.Parameter as IMSComponent, -1);
    }

    private void OnMoveDownComponent(object sender, ExecutedRoutedEventArgs e)
    {
        MoveComponent(e.Parameter as IMSComponent, 1);
    }

    private void CanMoveDownComponent(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = CanMoveComponent(e.Parameter as IMSComponent, 1);
    }

    private void OnRemoveComponent(object sender, ExecutedRoutedEventArgs e)
    {
        var componentType = GetComponentType(e.Parameter as IMSComponent);
        if (e.Parameter is not MSTransform)
        {
            RemoveComponent(componentType);
        }
    }

    private void CanRemoveComponent(object sender, CanExecuteRoutedEventArgs e)
    {
        var component = e.Parameter;
        e.CanExecute = component is not MSTransform;
    }
}
