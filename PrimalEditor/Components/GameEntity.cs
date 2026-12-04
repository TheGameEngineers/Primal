// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.DllWrappers;
using PrimalEditor.GameProject;
using PrimalEditor.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Serialization;

namespace PrimalEditor.Components;

[DataContract]
[KnownType(typeof(Transform))]
[KnownType(typeof(Script))]
[KnownType(typeof(Geometry))]
class GameEntity : ViewModelBase
{
    public IdType EntityId { get; private set; } = ID.INVALID_ID;

    public virtual bool IsActive
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                if (field)
                {
                    _components.ToList().ForEach(static x => x.Load());
                    EntityId = EngineAPI.EntityAPI.CreateGameEntity(this);
                    Debug.Assert(ID.IsValid(EntityId));
                }
                else if (ID.IsValid(EntityId))
                {
                    EngineAPI.EntityAPI.RemoveGameEntity(EntityId);
                    _components.ToList().ForEach(static x => x.Unload());
                    EntityId = ID.INVALID_ID;
                }
                OnPropertyChanged(nameof(IsActive));
            }
        }
    }

    [DataMember]
    public bool IsEnabled
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged(nameof(IsEnabled));
            }
        }
    } = true;

    [DataMember]
    public string Name
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged(nameof(Name));
            }
        }
    }

    [DataMember]
    public Scene ParentScene { get; init; }

    [DataMember(Name = nameof(Components))]
    private readonly ObservableCollection<Component> _components = [];
    public ReadOnlyObservableCollection<Component> Components { get; private set; }

    public Component GetComponent(Type type) => Components.FirstOrDefault(c => c.GetType() == type);
    public T GetComponent<T>() where T : Component => GetComponent(typeof(T)) as T;

    private bool UpdateComponent(Component component)
    {
        if (component is not Script)
        {
            return EngineAPI.EntityAPI.UpdateComponent(this, component.ToEnumType());
        }

        // NOTE: If IsHeldByCurrentThread is true, the current thread already owns the lock.
        // That ownership remains in place while this synchronous call runs, so another thread
        // cannot acquire the lock until the outer caller releases it. If the property is false,
        // the subsequent Enter() acquires the lock or waits for the current owner to release it.
        var scriptUpdateLock = Project.LockScriptUpdates;
        var lockAlreadyHeld = scriptUpdateLock.IsHeldByCurrentThread;
        if (!lockAlreadyHeld) scriptUpdateLock.Enter();

        try
        {
            if (EngineAPI.EntityAPI.UpdateComponent(this, ComponentType.Script))
            {
                var id = EngineAPI.EntityAPI.GetComponentId(component.Owner.EntityId, ComponentType.Script);
                Debug.Assert(ID.IsValid(id));
                if (Project.IsRunningInEditor && !lockAlreadyHeld && ID.IsValid(id))
                {
                    EngineAPI.BeginPlay(id);
                }
                return true;
            }
            return false;
        }
        finally { if (!lockAlreadyHeld) scriptUpdateLock.Exit(); }
    }

    public bool AddComponent(Component component, int index = -1)
    {
        ArgumentNullException.ThrowIfNull(component);

        if (component.Owner != this)
        {
            Logger.Log(MessageType.Warning, $"The {component.GetType().Name} component belongs to another entity.");
            return false;
        }

        if (!Components.Any(x => x.GetType() == component.GetType()))
        {
            component.Load();
            if (index == -1 || index >= _components.Count)
            {
                _components.Add(component);
            }
            else
            {
                _components.Insert(index, component);
            }

            if (UpdateComponent(component))
            {
                return true;
            }

            _components.Remove(component);
            component.Unload();
            return false;
        }
        Logger.Log(MessageType.Warning, $"Entity {Name} already has a {component.GetType().Name} component.");
        return false;
    }

    public bool MoveComponent(Component component, int index)
    {
        ArgumentNullException.ThrowIfNull(component);
        var currentIndex = _components.IndexOf(component);
        if (component is Transform || currentIndex < 0 || index < 1 ||
            index >= _components.Count || index == currentIndex)
        {
            return false;
        }

        _components.Move(currentIndex, index);
        return true;
    }

    public void RemoveComponent(Component component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component is Transform || !_components.Contains(component)) return; // Transform component can't be removed

        _components.Remove(component);
        UpdateComponent(component);
        component.Unload();
    }

    [OnDeserialized]
    void OnDeserialized(StreamingContext context)
    {
        if (_components != null)
        {
            Components = new ReadOnlyObservableCollection<Component>(_components);
            OnPropertyChanged(nameof(Components));
        }
    }

    public GameEntity(Scene scene)
    {
        Debug.Assert(scene != null);
        ParentScene = scene;
        _components.Add(new Transform(this));
        OnDeserialized(new StreamingContext());
    }
}

abstract class MSEntity : ViewModelBase
{
    // Enables updates to selected entities
    private bool _enableUpdates = true;

    public bool? IsEnabled
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged(nameof(IsEnabled));
            }
        }
    }

    public string Name
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged(nameof(Name));
            }
        }
    }

    public bool IsActive
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged(nameof(IsActive));
            }
        }
    }


    private readonly ObservableCollection<IMSComponent> _components = [];
    public ReadOnlyObservableCollection<IMSComponent> Components { get; }

    public List<GameEntity> SelectedEntities { get; }

    public Scene ParentScene => SelectedEntities[0].ParentScene;

    public static MSEntity CurrentSelection { get; private set; }

    /// <summary>
    /// Updates the properties of MSEntity and its list of components.
    /// </summary>
    /// <remarks>
    /// NOTE: Current selection could be null while using undo/redo rapidly with async operations
    /// such as adding/removing a geometry component. This is fine, since classes that derive
    ///  from MSEntity call Refresh() in their constructor.
    /// </remarks>
    public static void Refresh() => CurrentSelection?.Refresh_Internal();

    public T GetMSComponent<T>() where T : IMSComponent
    {
        return (T)Components.FirstOrDefault(static x => x.GetType() == typeof(T));
    }

    private void MakeComponentList()
    {
        _components.Clear();
        var firstEntity = SelectedEntities.FirstOrDefault();
        if (firstEntity == null) return;

        foreach (var component in firstEntity.Components)
        {
            var type = component.GetType();
            if (!SelectedEntities.Skip(1).Any(entity => entity.GetComponent(type) == null))
            {
                Debug.Assert(Components.FirstOrDefault(x => x.GetType() == type) == null);
                _components.Add(component.GetMultiselectionComponent(this));
            }
        }
    }

    public static int? GetMixedValue<T>(List<T> objects, Func<T, int> getProperty)
    {
        var value = getProperty(objects.First());
        return objects.Skip(1).Any(x => value != getProperty(x)) ? null : value;
    }

    public static float? GetMixedValue<T>(List<T> objects, Func<T, float> getProperty)
    {
        var value = getProperty(objects.First());
        return objects.Skip(1).Any(x => !getProperty(x).IsTheSameAs(value)) ? null : value;
    }

    public static bool? GetMixedValue<T>(List<T> objects, Func<T, bool> getProperty)
    {
        var value = getProperty(objects.First());
        return objects.Skip(1).Any(x => value != getProperty(x)) ? null : value;
    }

    public static string GetMixedValue<T>(List<T> objects, Func<T, string> getProperty)
    {
        var value = getProperty(objects.First());
        return objects.Skip(1).Any(x => value != getProperty(x)) ? null : value;
    }

    protected virtual bool UpdateGameEntities(string propertyName)
    {
        switch (propertyName)
        {
            //NOTE: IsEnabled is handled in GameEntityView because of heterogenous selections
            //      see note in GameEntityView.SetIsEnabled()
            case nameof(Name): SelectedEntities.ForEach(x => x.Name = Name); return true;
        }
        return false;
    }

    protected virtual bool UpdateMSGameEntity()
    {
        IsEnabled = GetMixedValue(SelectedEntities, new Func<GameEntity, bool>(static x => x.IsEnabled));
        Name = GetMixedValue(SelectedEntities, new Func<GameEntity, string>(static x => x.Name));
        IsActive = SelectedEntities.All(static x => x.IsActive);

        return true;
    }

    public static void Reset()
    {
        CurrentSelection = null;
    }

    private void Refresh_Internal()
    {
        _enableUpdates = false;
        UpdateMSGameEntity();
        MakeComponentList();
        _enableUpdates = true;
    }

    protected virtual void UpdateEngine()
    {
        foreach (var c in _components)
        {
            c.UpdateEngine();
        }
    }

    public static void RestoreEntityStates(IEnumerable<GameEntity> entities)
    {
        if (!entities.Any()) return;

        var currentSelection = CurrentSelection;

        var gameEntities = new List<GameEntity>();
        var dirLights = new List<GameEntity>();
        var pointLights = new List<GameEntity>();
        var spotlights = new List<GameEntity>();
        var ambientLights = new List<GameEntity>();
        var persCameras = new List<GameEntity>();
        var orthoCameras = new List<GameEntity>();

        foreach (var entity in entities)
        {
            switch (entity)
            {
                case Spotlight spotlight: spotlights.Add(spotlight); break;
                case PointLight pointLight: pointLights.Add(pointLight); break;
                case DirectionalLight directionalLight: dirLights.Add(directionalLight); break;
                case AmbientLight ambientLight: ambientLights.Add(ambientLight); break;
                case PerspectiveCamera perspectiveCamera: persCameras.Add(perspectiveCamera); break;
                case OrthographicCamera orthographicCamera: orthoCameras.Add(orthographicCamera); break;
                default: gameEntities.Add(entity); break;
            }
        }

        UpdateEngine(gameEntities, static entities => new MSGameEntity(entities));
        UpdateEngine(dirLights, static entities => new MSDirectionalLight(entities));
        UpdateEngine(pointLights, static entities => new MSPointLight(entities));
        UpdateEngine(spotlights, static entities => new MSSpotlight(entities));
        UpdateEngine(ambientLights, static entities => new MSAmbientLight(entities));
        UpdateEngine(persCameras, static entities => new MSPerspectiveCamera(entities));
        UpdateEngine(orthoCameras, static entities => new MSOrthographicCamera(entities));

        CurrentSelection = currentSelection;

        static void UpdateEngine<T>(List<GameEntity> entities, Func<List<GameEntity>, T> create) where T : MSEntity
        {
            if (entities.Count > 0) create(entities).UpdateEngine();
        }
    }

    public MSEntity(List<GameEntity> entities)
    {
        Debug.Assert(entities?.Count > 0);
        CurrentSelection = this;
        Components = new ReadOnlyObservableCollection<IMSComponent>(_components);
        SelectedEntities = entities;
        PropertyChanged += (s, e) => { if (_enableUpdates) UpdateGameEntities(e.PropertyName); };
    }
}

class MSGameEntity : MSEntity
{
    public MSGameEntity(List<GameEntity> entities) : base(entities)
    {
        Refresh();
    }
}
