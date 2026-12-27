// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Content;
using PrimalEditor.Utilities;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PrimalEditor.Editors;

[Flags]
enum AnimationChannels
{
    PositionX = 0x0001,
    PositionY = 0x0002,
    PositionZ = 0x0004,
    RotationX = 0x0008,
    RotationY = 0x0010,
    RotationZ = 0x0020,
    ScaleX = 0x0040,
    ScaleY = 0x0080,
    ScaleZ = 0x0100,

    PositionMask = PositionX | PositionY | PositionZ,
    RotationMask = RotationX | RotationY | RotationZ,
    ScaleMask = ScaleX | ScaleY | ScaleZ,
}

class AnimationEditor : ViewModelBase, IAssetEditor
{
    private static readonly Color _editorRed = (Color)Application.Current.Resources["Editor.RedColor"];
    private static readonly Color _editorGreen = (Color)Application.Current.Resources["Editor.GreenColor"];
    private static readonly Color _editorBlue = (Color)Application.Current.Resources["Editor.BlueColor"];

    private Guid _assetGuid = Guid.Empty;
    private bool _canSaveChanges;
    private int _lastShownJointIndex = -1;
    private AnimationChannels _lastShownChannels;

    public ICommand ReduceCommand { get; init; }
    public ICommand SaveCommand { get; init; }


    public AssetEditorState State
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    }

    public Asset Asset => Animation;

    public Animation Animation
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    }

    public bool ShowAnimationData
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
                if (!field) ShowReducedData = true;
            }
        }
    } = true;

    public bool ShowReducedData
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
                if (!field) ShowAnimationData = true;
            }
        }
    }

    public SkeletonEditor SkeletonEditor { get; } = new();
    public Skeleton Skeleton => SkeletonEditor.Skeleton;
    private readonly ObservableCollection<ChartSeries> _series = [];
    public ReadOnlyObservableCollection<ChartSeries> Series { get; }

    public int CurrentFrame
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    }

    public double PlaybackSpeed
    {
        get;
        set
        {
            if (!field.IsTheSameAs(value))
            {
                field = value;
                OnPropertyChanged();
            }
        }
    } = 1.0;

    public void SetCurrentFrame(TimeSpan time, int startFrame)
    {
        if (Animation is not { FrameCount: > 0 } animation ||
            !float.IsFinite(animation.FramesPerSecond) || animation.FramesPerSecond <= 0 ||
            !double.IsFinite(PlaybackSpeed))
        {
            return;
        }

        var framePosition = startFrame + time.TotalSeconds * PlaybackSpeed * animation.FramesPerSecond;
        if (!double.IsFinite(framePosition))
        {
            return;
        }

        var wrappedFrame = framePosition % animation.FrameCount;
        if (wrappedFrame < 0)
        {
            wrappedFrame += animation.FrameCount;
        }

        var roundedFrame = (int)Math.Round(wrappedFrame);
        CurrentFrame = roundedFrame == animation.FrameCount ? 0 : roundedFrame;
    }

    public void ShowChannelsForJoint(int jointIndex, AnimationChannels channels)
    {
        _series.Clear();

        if (Animation is null || Skeleton is null)
        {
            return;
        }

        var isValidJoint = jointIndex >= 0 &&
            jointIndex < Animation.TranslationsPerJoint.Length &&
            jointIndex < Animation.RotationsPerJoint.Length &&
            jointIndex < Animation.ScalesPerJoint.Length &&
            jointIndex < Skeleton.JointHierarchy.Count;
        Debug.Assert(isValidJoint);
        if (!isValidJoint)
        {
            return;
        }

        _lastShownJointIndex = jointIndex;
        _lastShownChannels = channels;

        MakeSeries(Animation.TranslationsPerJoint[jointIndex], channels, AnimationChannels.PositionMask);
        MakeSeries(Animation.ReducedTranslations, jointIndex, channels, AnimationChannels.PositionMask);

        var hasRotations = (channels & AnimationChannels.RotationMask) != 0;
        if (hasRotations)
        {
            var rotations = Animation.RotationsPerJoint[jointIndex];
            MakeSeries(EulerFromQuaternion(rotations), channels, AnimationChannels.RotationMask);
            MakeSeries(EulerFromQuaternion(Animation.ReducedRotations[jointIndex]), channels, AnimationChannels.RotationMask, Animation.ReducedRotationFrames[jointIndex]);
        }
        MakeSeries(Animation.ScalesPerJoint[jointIndex], channels, AnimationChannels.ScaleMask);
        MakeSeries(Animation.ReducedScales, jointIndex, channels, AnimationChannels.ScaleMask);
    }

    private void MakeSeries(Vector2[][] pointsPerJoint, int jointIndex, AnimationChannels channels, AnimationChannels groupMask)
    {
        if (!ShowReducedData)
        {
            return;
        }

        var (groupName, xChannel, yChannel, zChannel) = GetChannelGroup(groupMask);

        void AddAxisSeries(string name, Color color, AnimationChannels channel, int channelNumber)
        {
            if ((channels & channel) == 0)
            {
                return;
            }

            var chartSeries = CreateChartSeries(name, color, isReduced: true);

            Debug.Assert(pointsPerJoint.Length > jointIndex * 3 + channelNumber);
            var points = pointsPerJoint[jointIndex * 3 + channelNumber];

            foreach (var point in points)
            {
                chartSeries.Points.Add(new(point.Y, point.X));
            }

            _series.Add(chartSeries);
        }

        AddAxisSeries($"{groupName} X", _editorRed, xChannel, 0);
        AddAxisSeries($"{groupName} Y", _editorGreen, yChannel, 1);
        AddAxisSeries($"{groupName} Z", _editorBlue, zChannel, 2);
    }

    private void MakeSeries(Vector3[] values, AnimationChannels channels, AnimationChannels groupMask, int[] frameIndices = null)
    {
        var isReduced = frameIndices is not null;
        if (isReduced ? !ShowReducedData : !ShowAnimationData)
        {
            return;
        }

        if (isReduced && frameIndices.Length != values.Length)
        {
            throw new ArgumentException("Frame indices must match the number of values.", nameof(frameIndices));
        }

        var (groupName, xChannel, yChannel, zChannel) = GetChannelGroup(groupMask);

        void AddAxisSeries(string name, Color color, AnimationChannels channel, Func<Vector3, float> component)
        {
            if ((channels & channel) == 0)
            {
                return;
            }

            var chartSeries = CreateChartSeries(name, color, isReduced);

            for (int frame = 0; frame < values.Length; ++frame)
            {
                var frameIndex = frameIndices is null ? frame : frameIndices[frame];
                chartSeries.Points.Add(new(frameIndex, component(values[frame])));
            }

            _series.Add(chartSeries);
        }

        AddAxisSeries($"{groupName} X", _editorRed, xChannel, static value => value.X);
        AddAxisSeries($"{groupName} Y", _editorGreen, yChannel, static value => value.Y);
        AddAxisSeries($"{groupName} Z", _editorBlue, zChannel, static value => value.Z);
    }

    private static (string Name, AnimationChannels X, AnimationChannels Y, AnimationChannels Z) GetChannelGroup(AnimationChannels groupMask)
    {
        return groupMask switch
        {
            AnimationChannels.PositionMask =>
                ("Position", AnimationChannels.PositionX, AnimationChannels.PositionY, AnimationChannels.PositionZ),
            AnimationChannels.RotationMask =>
                ("Rotation", AnimationChannels.RotationX, AnimationChannels.RotationY, AnimationChannels.RotationZ),
            _ => ("Scale", AnimationChannels.ScaleX, AnimationChannels.ScaleY, AnimationChannels.ScaleZ)
        };
    }

    private ChartSeries CreateChartSeries(string name, Color color, bool isReduced)
    {
        var chartSeries = new ChartSeries
        {
            Name = name,
            Stroke = isReduced && ShowAnimationData ? Brushes.Orange : new SolidColorBrush(color),
            StrokeThickness = 1.0,
        };

        if (isReduced)
        {
            chartSeries.MarkerSize = 5;
            chartSeries.MarkerBrush = Brushes.Yellow;
            chartSeries.MarkerShape = PenLineCap.Round;
        }

        return chartSeries;
    }

    private static Vector3[] EulerFromQuaternion(Vector4[] rotations)
    {
        var eulerAngles = new Vector3[rotations.Length];
        for (int i = 0; i < rotations.Length; ++i)
        {
            var rotation = rotations[i];
            var x = rotation.X;
            var y = rotation.Y;
            var z = rotation.Z;
            var w = rotation.W;

            var roll = float.Atan2(2.0f * (w * x + y * z), 1.0f - 2.0f * (x * x + y * y));
            var sinPitch = float.Clamp(2.0f * (w * y - z * x), -1.0f, 1.0f);
            var pitch = float.Asin(sinPitch);
            var yaw = float.Atan2(2.0f * (w * z + x * y), 1.0f - 2.0f * (y * y + z * z));

            eulerAngles[i] = new(float.RadiansToDegrees(roll), float.RadiansToDegrees(pitch), float.RadiansToDegrees(yaw));
        }

        return eulerAngles;
    }

    public bool CheckAssetGuid(Guid guid) => _assetGuid == guid;

    public async Task SetAsset(AssetInfo info)
    {
        try
        {
            Debug.Assert(info != null && File.Exists(info.FullPath));
            _assetGuid = info.Guid;
            var animation = new Animation();
            State = AssetEditorState.Loading;

            await Task.Run(() => animation.Load(info.FullPath));
            Animation = animation;
            await SkeletonEditor.SetAsset(animation.Skeleton);
            ShowChannelsForJoint(0, AnimationChannels.PositionX);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
            Logger.Log(MessageType.Error, $"Failed to set animation for use in animation editor. File: {info.FullPath}\n{ex.Message}");
        }
        finally
        {
            State = AssetEditorState.Done;
        }
    }

    private async Task OnReduceCommand(object _)
    {
        if (Animation == null || Skeleton == null) return;

        State = AssetEditorState.Processing;
        try
        {
            await Task.Run(() => Animation.Reduce(Skeleton));
            ShowChannelsForJoint(_lastShownJointIndex, _lastShownChannels);
            _canSaveChanges = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
            Logger.Log(MessageType.Error, $"Failed to reduce animation. File: {Animation.FullPath}\n{ex.Message}");
        }
        finally
        {
            State = AssetEditorState.Done;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task OnSaveCommand(object _)
    {
        if (!_canSaveChanges || Animation == null) return;

        State = AssetEditorState.Saving;
        await Task.Run(Animation.SaveAsset);
        _canSaveChanges = false;
        State = AssetEditorState.Done;
    }

    public AnimationEditor()
    {
        Series = new(_series);
        ReduceCommand = new RelayCommand<object>(async x => await OnReduceCommand(x), (x) => Animation != null && Skeleton != null);
        SaveCommand = new RelayCommand<object>(async x => await OnSaveCommand(x), (x) => _canSaveChanges && Animation != null);
    }

}
