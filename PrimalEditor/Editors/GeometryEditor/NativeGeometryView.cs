// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Utilities;
using System;
using System.ComponentModel;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PrimalEditor.Editors;

class NativeGeometryView : UserControl
{
    private readonly RenderSurfaceView _surface = new();
    private GeometryEditor _editor;
    private EventHandler<IdType> _geometryChangedHandler;
    private Window _window;

    public static readonly RoutedEvent FrameRenderedEvent =
        EventManager.RegisterRoutedEvent(nameof(FrameRendered), RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(NativeGeometryView));

    public event RoutedEventHandler FrameRendered
    {
        add => AddHandler(FrameRenderedEvent, value);
        remove => RemoveHandler(FrameRenderedEvent, value);
    }

    public NativeGeometryView()
    {
        Content = _surface;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _surface.KeyDown += OnRenderSurfaceKeyDown;
        _surface.RenderSurfaceControl.RenderFrame += OnRenderFrame;
    }

    private void OnRenderFrame(object sender, RenderFrameEventArgs e)
    {
        _ = Dispatcher.BeginInvoke(() => RaiseEvent(new RoutedEventArgs(FrameRenderedEvent)));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is GeometryEditor editor)
        {
            _editor = editor;
            _geometryChangedHandler = (_, id) =>
            {
                _surface.RenderSurfaceControl.UseLightSet(editor.LightSetKey);
                _surface.RenderSurfaceControl.SetComponentIds(
                    ID.IsValid(id) ? [id] : []);

                var target = editor.MeshRenderer?.CameraTarget ?? new();
                var position = new Vector3((float)target.X, (float)target.Y, (float)target.Z);

                _surface.RenderSurfaceControl.Focus();
                _surface.RenderSurfaceControl.FocusPosition(position);
            };

            editor.GeometryChanged += _geometryChangedHandler;
        }

        _surface.RenderSurfaceControl.IsXZLocked = true;

        _window = Window.GetWindow(this);
        _window?.Closing += OnWindowClosing;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_editor is not null && _geometryChangedHandler is not null)
        {
            _editor.GeometryChanged -= _geometryChangedHandler;
        }

        _window?.Closing -= OnWindowClosing;

        _editor = null;
        _geometryChangedHandler = null;
        _window = null;
    }

    private void OnWindowClosing(object sender, CancelEventArgs e)
    {
        (DataContext as GeometryEditor)?.Unload();
        DataContext = null;
    }

    private void OnRenderSurfaceKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F) return;

        var target = (DataContext as GeometryEditor)?.MeshRenderer?.CameraTarget ?? new();
        _surface.RenderSurfaceControl.FocusPosition(new Vector3((float)target.X, (float)target.Y, (float)target.Z));
    }
}