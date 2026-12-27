// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PrimalEditor.Editors;

public static class CurveEditorCommands
{
    public static RoutedCommand ForwardCommand { get; } = new(nameof(ForwardCommand), typeof(AnimationCurveView), [new KeyGesture(Key.Right)]);
    public static RoutedCommand BackwardCommand { get; } = new(nameof(BackwardCommand), typeof(AnimationCurveView), [new KeyGesture(Key.Left)]);
    public static RoutedCommand GoToStartCommand { get; } = new(nameof(GoToStartCommand), typeof(AnimationCurveView), [new KeyGesture(Key.Up), new KeyGesture(Key.Home)]);
    public static RoutedCommand GoToEndCommand { get; } = new(nameof(GoToEndCommand), typeof(AnimationCurveView), [new KeyGesture(Key.Down), new KeyGesture(Key.End)]);
    public static RoutedCommand TogglePlayCommand { get; } = new(nameof(TogglePlayCommand), typeof(AnimationCurveView), [new KeyGesture(Key.Space)]);
}

/// <summary>
/// Interaction logic for AnimationEditorView.xaml
/// </summary>
public partial class AnimationEditorView : UserControl
{
    private bool _isPlaying;
    private DateTime _playStartTime;
    private int _playStartFrame;

    public AnimationEditorView()
    {
        InitializeComponent();
        jointHierarchy.SelectedJointChanged += OnSelectedJointChanged;
    }

    private void OnChannels_ToggleButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshSelectedJointChannels();
    }

    private void OnSelectedJointChanged(object sender, EventArgs e)
    {
        RefreshSelectedJointChannels();
    }

    private void RefreshSelectedJointChannels()
    {
        if (DataContext is not AnimationEditor editor || editor.Skeleton == null ||
            jointHierarchy.SelectedJoint is not { } selectedJoint)
            return;

        var jointIndex = -1;
        for (int i = 0; i < editor.Skeleton.JointNames.Count; ++i)
        {
            if (editor.Skeleton.JointNames[i] == selectedJoint.Name)
            {
                jointIndex = i;
                break;
            }
        }

        if (jointIndex < 0) return;

        var channels = (AnimationChannels)0;
        if (PosX.IsChecked == true) channels |= AnimationChannels.PositionX;
        if (PosY.IsChecked == true) channels |= AnimationChannels.PositionY;
        if (PosZ.IsChecked == true) channels |= AnimationChannels.PositionZ;
        if (RotX.IsChecked == true) channels |= AnimationChannels.RotationX;
        if (RotY.IsChecked == true) channels |= AnimationChannels.RotationY;
        if (RotZ.IsChecked == true) channels |= AnimationChannels.RotationZ;
        if (ScaleX.IsChecked == true) channels |= AnimationChannels.ScaleX;
        if (ScaleY.IsChecked == true) channels |= AnimationChannels.ScaleY;
        if (ScaleZ.IsChecked == true) channels |= AnimationChannels.ScaleZ;

        editor.ShowChannelsForJoint(jointIndex, channels);
    }

    private void OnAnimationData_CheckBox_Click(object sender, RoutedEventArgs e)
    {
        _ = Dispatcher.BeginInvoke(RefreshSelectedJointChannels);
    }

    private void OnGeometryView_FrameRendered(object sender, RoutedEventArgs e)
    {
        if(_isPlaying && DataContext is AnimationEditor vm)
        {
            var time = DateTime.Now - _playStartTime;
            vm.SetCurrentFrame(time, _playStartFrame);
        }
    }

    private void OnPlayAnimation_ToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (playToggleButton.IsChecked == true &&
            DataContext is not AnimationEditor { Animation.FrameCount: > 0 })
        {
            playToggleButton.IsChecked = false;
        }

        _isPlaying = playToggleButton.IsChecked == true;
        if (_isPlaying && DataContext is AnimationEditor vm)
        {
            _playStartFrame = vm.CurrentFrame;
            _playStartTime = DateTime.Now;
            geometryView.FrameRendered += OnGeometryView_FrameRendered;
        }
        else
        {
            geometryView.FrameRendered -= OnGeometryView_FrameRendered;
        }
    }

    private void OnForwardCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_isPlaying && DataContext is AnimationEditor vm &&
            vm.Animation is { FrameCount: > 0 } animation)
        {
            var currentFrame = Math.Clamp(vm.CurrentFrame, 0, animation.FrameCount - 1);
            vm.CurrentFrame = currentFrame == animation.FrameCount - 1 ? 0 : currentFrame + 1;
        }
    }

    private void OnBackwardCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_isPlaying && DataContext is AnimationEditor vm &&
            vm.Animation is { FrameCount: > 0 } animation)
        {
            var currentFrame = Math.Clamp(vm.CurrentFrame, 0, animation.FrameCount - 1);
            vm.CurrentFrame = currentFrame == 0 ? animation.FrameCount - 1 : currentFrame - 1;
        }
    }

    private void OnGoToStartCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_isPlaying && DataContext is AnimationEditor vm &&
            vm.Animation is { FrameCount: > 0 })
            vm.CurrentFrame = 0;
    }

    private void OnGoToEndCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_isPlaying && DataContext is AnimationEditor vm &&
            vm.Animation is { FrameCount: > 0 } animation)
        {
            vm.CurrentFrame = animation.FrameCount - 1;
        }
    }

    private void OnTogglePlayCommand(object sender, ExecutedRoutedEventArgs e)
    {
        playToggleButton.IsChecked = !_isPlaying;
        OnPlayAnimation_ToggleButton_Click(playToggleButton, default);
    }
}
