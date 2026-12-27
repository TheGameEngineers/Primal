// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace PrimalEditor.Content;

class AnimationImportSettings : ViewModelBase, IAssetImportSettings
{
    // Maximum allowed world/model-space displacement of any joint's virtual vertices.
    // Default assumes meter-scale assets (1 mm); use ~0.1f for centimeter-scale rigs.
    public float MaxPositionError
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
    } = 0.001f;

    // 0 = auto-derive per-joint shell radius from Skeleton.InverseBindPoses (recommended).
    // > 0 = force a fixed world-space shell radius for every joint.
    public float VirtualVertexRadius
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
    } = 0f;

    public void FromBinary(BinaryReader reader)
    {
        MaxPositionError = reader.ReadSingle();
        VirtualVertexRadius = reader.ReadSingle();
    }

    public void ToBinary(BinaryWriter writer)
    {
        writer.Write(MaxPositionError);
        writer.Write(VirtualVertexRadius);
    }
}

class Animation : Asset
{
    private static int _nameCounter = 0;
    private byte[] _rawData = [];
    private byte[] _reducedData = [];

    public AssetInfo Skeleton
    {
        get;
        private set
        {
            field = value;
            if (value == null || value.Type != AssetType.Skeleton)
            {
                Logger.Log(MessageType.Error, $"Invalid skeleton GUID in animation file {FileName}");
            }
            OnPropertyChanged();
        }
    }

    public string ClipName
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
    } = $"AnimationClip{++_nameCounter:D3}";

    public float FramesPerSecond
    {
        get;
        private set
        {
            value = float.Max(value, 0);
            if (!field.IsTheSameAs(value))
            {
                field = value;
                OnPropertyChanged();
            }
        }
    } = 0f;

    public int FrameCount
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
    } = 0;

    public float ReductionRatio
    {
        get;
        private set
        {
            if (!field.IsTheSameAs(value))
            {
                field = value;
                OnPropertyChanged();
            }
        }
    }

    public AnimationImportSettings ImportSettings { get; } = new();

    public Vector3[][] TranslationsPerJoint { get; private set; } = [];
    public Vector4[][] RotationsPerJoint { get; private set; } = [];
    public Vector3[][] ScalesPerJoint { get; private set; } = [];

    public Vector2[][] ReducedTranslations { get; private set; } = [];
    public Vector4[][] ReducedRotations { get; private set; } = [];
    public int[][] ReducedRotationFrames { get; private set; } = [];
    public Vector2[][] ReducedScales { get; private set; } = [];

    public override AssetMetadata GetMetadata()
    {
        throw new NotImplementedException();
    }

    public override bool Import(string file)
    {
        throw new NotImplementedException();
    }

    public override bool Load(string file)
    {
        Debug.Assert(File.Exists(file));
        Debug.Assert(Path.GetExtension(file).Equals(AssetFileExtension, StringComparison.OrdinalIgnoreCase));
        using var reader = new BinaryReader(File.Open(file, FileMode.Open, FileAccess.Read));

        ReadAssetFileHeader(reader);
        ImportSettings.FromBinary(reader);
        var skeletonGuid = Guid.ReadFromBinary(reader);
        Skeleton = AssetRegistry.GetAssetInfo(skeletonGuid);

        var dataLength = reader.ReadInt32();
        if (dataLength > 0 && reader.ReadBytes(dataLength) is { } rawData)
        {
            UnpackAnimationData(rawData);
        }

        dataLength = reader.ReadInt32();
        if (dataLength > 0 && reader.ReadBytes(dataLength) is { } reducedData)
        {
            _reducedData = reducedData;
            UnpackReducedData();
            FullPath = file;
            return true;
        }

        throw new InvalidDataException($"Error while reading animation data from {file}");
    }

    public override byte[] PackForEngine()
    {
        throw new NotImplementedException();
    }

    public override List<AssetInfo> GetReferencedAssets() => Skeleton != null && Skeleton.Guid != Guid.Empty ? [Skeleton] : [];

    public override IEnumerable<string> Save(string file)
    {
        Debug.Assert(_rawData.Length > 0);
        var animationFileName = file;
        var savedFiles = new List<string>();
        if (_rawData.Length == 0) return savedFiles;

        try
        {
            PackReducedData();
            if (_reducedData.Length == 0) return savedFiles;
            Guid = TryGetAssetInfo(animationFileName) is { } info && info.Type == Type ? info.Guid : Guid.NewGuid();
            Hash = ContentHelper.ComputeHash(_rawData);
            var uri = new Uri("pack://application:,,,/Resources/Content/Animation.png");
            Icon = BitmapHelper.CreateThumbnail(uri, ContentInfo.IconWidth, ContentInfo.IconWidth);

            using (var writer = new BinaryWriter(File.Open(animationFileName, FileMode.Create, FileAccess.Write)))
            {
                WriteAssetFileHeader(writer);
                ImportSettings.ToBinary(writer);
                Skeleton.Guid.WriteToBinary(writer);
                writer.Write(_rawData.Length);
                writer.Write(_rawData);
                writer.Write(_reducedData.Length);
                writer.Write(_reducedData);
            }

            Logger.Log(MessageType.Info, $"Saved animation to {animationFileName}");
            savedFiles.Add(animationFileName);
            FullPath = animationFileName;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
            Logger.Log(MessageType.Error, $"Failed to save skeleton to {file}\n{ex.Message}");
        }

        return savedFiles;
    }

    // Iterative Douglas–Peucker simplification: preserves the endpoints and
    // retains points whose value deviates from linear interpolation by more than tolerance.
    // NOTE: this method is not used here, but I kept it since it can be used to reduce any series
    //       of floating point values and we might need it for some other things than animations.
    private static Vector2[] ReducePoints(float[] values, float tolerance)
    {
        ArgumentNullException.ThrowIfNull(values);

        var count = values.Length;
        var points = new Vector2[count];

        for (int i = 0; i < count; ++i)
        {
            points[i] = new Vector2(values[i], i);
        }

        if (count < 3 || tolerance <= 0f) return points;

        var retained = new bool[count];
        retained[0] = true;
        retained[^1] = true;

        var segments = new Stack<(int Start, int End)>();
        segments.Push((0, count - 1));

        while (segments.Count > 0)
        {
            var (start, end) = segments.Pop();
            var first = points[start];
            var last = points[end];
            var frameDelta = last.Y - first.Y;
            var slope = (last.X - first.X) / frameDelta;
            var maxDeviation = (double)tolerance;
            var maxDeviationIndex = -1;

            for (var i = start + 1; i < end; ++i)
            {
                var point = points[i];
                var expectedValue = first.X + (point.Y - first.Y) * slope;
                var deviation = double.Abs(point.X - expectedValue);
                if (deviation > maxDeviation)
                {
                    maxDeviation = deviation;
                    maxDeviationIndex = i;
                }
            }

            if (maxDeviationIndex != -1)
            {
                retained[maxDeviationIndex] = true;
                segments.Push((start, maxDeviationIndex));
                segments.Push((maxDeviationIndex, end));
            }
        }

        var retainedPoints = new List<Vector2>();
        for (var i = 0; i < count; ++i)
        {
            if (retained[i])
                retainedPoints.Add(points[i]);
        }

        return [.. retainedPoints];
    }

    // NOTE: this method is not used here, but I kept it since it can be used to reduce any
    //       series of quaternions and we might need it for some other things than animations.
    private static (Vector4[] Quaternions, int[] Frames) ReduceQuaternions(Vector4[] values, float maxAngularErrorRadians)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (!double.IsFinite(maxAngularErrorRadians) || maxAngularErrorRadians < 0)
            throw new ArgumentOutOfRangeException(nameof(maxAngularErrorRadians));

        var count = values.Length;

        var normalizedRotations = new Vector4[count];
        var quaternions = new Quaternion[count];

        for (var i = 0; i < count; ++i)
        {
            var rotation = values[i];
            var quaternion = new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W);
            var lengthSquared = quaternion.LengthSquared();
            if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-12f)
                throw new InvalidDataException($"Invalid rotation quaternion at frame {i}.");

            quaternion = Quaternion.Normalize(quaternion);
            quaternions[i] = quaternion;
            normalizedRotations[i] = new(quaternion.X, quaternion.Y, quaternion.Z, quaternion.W);
        }

        if (count < 3)
            return (normalizedRotations, Enumerable.Range(0, count).ToArray());

        var retained = new bool[count];
        retained[0] = true;
        retained[^1] = true;

        // Squared 4D chord distance: ||q1 - q2||^2 = 2 - 2*cos(theta/2) = 4*sin^2(theta/4)
        var halfHalfAngle = Math.Min(maxAngularErrorRadians, Math.PI) * 0.25;
        var sinQuarter = Math.Sin(halfHalfAngle);
        var maxChordDistSqThreshold = 4.0 * sinQuarter * sinQuarter;

        var segments = new Stack<(int Start, int End)>();
        segments.Push((0, count - 1));

        while (segments.Count > 0)
        {
            var (start, end) = segments.Pop();
            var startRotation = quaternions[start];
            var endRotation = quaternions[end];
            if (Quaternion.Dot(startRotation, endRotation) < 0)
            {
                endRotation = -endRotation;
            }

            var maxDistSq = maxChordDistSqThreshold;
            var maxErrorIndex = -1;
            for (var i = start + 1; i < end; ++i)
            {
                var amount = (float)(i - start) / (end - start);
                var reconstructed = Quaternion.Normalize(Quaternion.Slerp(startRotation, endRotation, amount));
                if (Quaternion.Dot(quaternions[i], reconstructed) < 0)
                {
                    reconstructed = -reconstructed;
                }

                var distSq = (double)(quaternions[i] - reconstructed).LengthSquared();
                if (distSq > maxDistSq)
                {
                    maxDistSq = distSq;
                    maxErrorIndex = i;
                }
            }

            if (maxErrorIndex != -1)
            {
                retained[maxErrorIndex] = true;
                segments.Push((start, maxErrorIndex));
                segments.Push((maxErrorIndex, end));
            }
        }

        var compressedRotations = new List<Vector4>();
        var frameIndices = new List<int>();
        for (var i = 0; i < count; ++i)
        {
            if (retained[i])
            {
                compressedRotations.Add(normalizedRotations[i]);
                frameIndices.Add(i);
            }
        }

        return (compressedRotations.ToArray(), frameIndices.ToArray());
    }

    /// <summary>
    /// Reduces the animation's translation, rotation, and scale curves while preserving the sampled
    /// world-space motion of the skeleton within the configured position-error tolerance.
    /// </summary>
    /// <param name="skeleton">The skeleton hierarchy used to evaluate joint and descendant motion.</param>
    /// <remarks>
    /// This method and all of its local methods were largely generated using AI.
    /// The reducer builds original (“baseline”) world transforms for every joint and frame. It also assigns each joint a local
    /// probe radius:
    /// -	A positive VirtualVertexRadius is used as the desired world-space radius.
    /// -	Otherwise, radii are estimated from bind - pose bone lengths, with parent and median - length fallbacks for joints
    ///     where a length cannot be derived.
    /// -	Bind poses are used when available and well-conditioned; the frame-zero world pose is the fallback.
    /// Error is based on the displacement of six local axis probes—one at each positive and negative X, Y, and Z radius—after
    /// transforming them by the candidate and baseline world matrices. The method compares squared displacement against
    /// MaxPositionError squared. Thus, the tolerance is intended to constrain the sampled probe positions, not to compare
    /// quaternion or scale values directly.
    /// 
    /// The method stores which frames are retained for each joint and channel. Each joint has seven independently sampled
    /// channels: translation X/Y/Z, scale X/Y/Z, and rotation.
    /// 
    /// 1.	Seed keys with Douglas–Peucker-style subdivision.
    ///     Every channel starts with its first and last frames retained.For each interval, the method interpolates the channel
    ///     between those endpoints—linear interpolation for translation/scale and spherical interpolation (Slerp) for
    ///     rotation—then finds the most significant sample that exceeds the tolerance. That frame becomes a key, and the
    ///     interval is split and tested again. At zero tolerance, midpoint splits avoid a quadratic worst case when an exact
    ///     mismatch is found.Small animations run this pass sequentially; larger ones run independent channel reductions in
    ///     parallel.
    /// 2.	Reconstruct and repair the combined pose.
    ///     The method samples all channels from the seeded keys to form a complete reduced pose at every frame, then computes
    ///     world transforms and baseline errors.It scans interior frames and joints for errors above tolerance.For an offending
    ///     joint, it considers restoring a raw source value on any channel of that joint or one of its ancestors. It adds the
    ///     candidate key that most reduces the target joint’s error, recomputes the affected subtree over the interpolation
    ///     interval, and repeats until no more keys are added.
    /// 3.	Prune redundant keys.
    ///     Working from leaves toward the root, the method tests whether each interior key can be removed. It checks the
    ///     samples between that key’s surviving neighbors using the interpolated replacement.If removing the key would exceed
    ///     the tolerance anywhere in the affected subtree, the key is restored.This pass removes keys made unnecessary by the
    ///     repair pass while retaining the error bound.
    /// </remarks>
    public void Reduce(Skeleton skeleton)
    {
        var numJoints = TranslationsPerJoint.Length;
        if (skeleton is null)
            throw new InvalidOperationException("Animation must have a skeleton before it can be reduced.");
        if (FrameCount <= 0)
            throw new InvalidDataException("Animation must contain at least one frame.");
        if (numJoints == 0 || RotationsPerJoint.Length != numJoints || ScalesPerJoint.Length != numJoints)
            throw new InvalidDataException("Animation transform curves do not have matching joint counts.");

        var hierarchy = skeleton.JointHierarchy;
        if (hierarchy.Count != numJoints)
            throw new InvalidDataException("Animation and skeleton joint counts do not match.");

        var positionTolerance = ImportSettings.MaxPositionError;
        var configuredRadius = ImportSettings.VirtualVertexRadius;
        if (!float.IsFinite(positionTolerance) || positionTolerance < 0f)
            throw new InvalidDataException("Animation position error tolerance must be finite and non-negative.");
        if (!float.IsFinite(configuredRadius) || configuredRadius < 0f)
            throw new InvalidDataException("Virtual vertex radius must be finite and non-negative.");

        for (var joint = 0; joint < numJoints; ++joint)
        {
            if (TranslationsPerJoint[joint].Length != FrameCount ||
                RotationsPerJoint[joint].Length != FrameCount ||
                ScalesPerJoint[joint].Length != FrameCount)
                throw new InvalidDataException($"Animation curves for joint {joint} do not match the frame count.");

            for (var frame = 0; frame < FrameCount; ++frame)
            {
                var translation = TranslationsPerJoint[joint][frame];
                var scale = ScalesPerJoint[joint][frame];
                if (!float.IsFinite(translation.X) || !float.IsFinite(translation.Y) || !float.IsFinite(translation.Z))
                    throw new InvalidDataException($"Invalid translation at joint {joint}, frame {frame}.");
                if (!float.IsFinite(scale.X) || !float.IsFinite(scale.Y) || !float.IsFinite(scale.Z))
                    throw new InvalidDataException($"Invalid scale at joint {joint}, frame {frame}.");
            }
        }

        var children = new List<int>[numJoints];
        for (var joint = 0; joint < numJoints; ++joint)
            children[joint] = [];

        for (var joint = 1; joint < numJoints; ++joint)
        {
            var parent = hierarchy[joint];
            if (parent < 0 || parent >= joint)
                throw new InvalidDataException($"Invalid parent index {parent} for joint {joint}.");
            children[parent].Add(joint);
        }

        // Normalize rotations once.
        var normalizedRotations = new Quaternion[numJoints][];
        for (var joint = 0; joint < numJoints; ++joint)
        {
            normalizedRotations[joint] = new Quaternion[FrameCount];
            for (var frame = 0; frame < FrameCount; ++frame)
            {
                var value = RotationsPerJoint[joint][frame];
                var q = new Quaternion(value.X, value.Y, value.Z, value.W);
                var lenSq = q.LengthSquared();
                if (!float.IsFinite(lenSq) || lenSq <= 1e-12f)
                    throw new InvalidDataException($"Invalid rotation quaternion at joint {joint}, frame {frame}.");
                normalizedRotations[joint][frame] = Quaternion.Normalize(q);
            }
        }

        if (FrameCount <= 2)
        {
            EmitOutput(CreateAllRetained(true));
            return;
        }

        // Precompute sorted subtrees (parent < child guarantees topological order) and ancestor chains.
        var subtreeJoints = new int[numJoints][];
        var ancestorsAndSelf = new int[numJoints][];
        for (var joint = 0; joint < numJoints; ++joint)
        {
            var subtree = new List<int>();
            var pending = new Stack<int>();
            pending.Push(joint);
            while (pending.Count > 0)
            {
                var cur = pending.Pop();
                subtree.Add(cur);
                foreach (var child in children[cur])
                    pending.Push(child);
            }
            subtree.Sort();
            subtreeJoints[joint] = [.. subtree];

            var chain = new List<int>();
            for (var cur = joint; ; cur = hierarchy[cur])
            {
                chain.Add(cur);
                if (cur == 0) break;
            }
            ancestorsAndSelf[joint] = [.. chain];
        }

        // Precompute baseline local and world poses (only Matrix4x4 needed per joint/frame).
        var baseLocalT = new Vector3[FrameCount][];
        var baseLocalR = new Quaternion[FrameCount][];
        var baseLocalS = new Vector3[FrameCount][];
        var baseWorld = new Matrix4x4[FrameCount][];

        Parallel.For(0, FrameCount, frame =>
        {
            var lt = new Vector3[numJoints];
            var lr = new Quaternion[numJoints];
            var ls = new Vector3[numJoints];
            var w = new Matrix4x4[numJoints];

            for (var joint = 0; joint < numJoints; ++joint)
            {
                lt[joint] = TranslationsPerJoint[joint][frame];
                lr[joint] = normalizedRotations[joint][frame];
                ls[joint] = ScalesPerJoint[joint][frame];

                var local = ComposeLocal(ls[joint], lr[joint], lt[joint]);
                w[joint] = joint == 0 ? local : local * w[hierarchy[joint]];
            }

            baseLocalT[frame] = lt;
            baseLocalR[frame] = lr;
            baseLocalS[frame] = ls;
            baseWorld[frame] = w;
        });

        // Per-joint local-space probe radii (forms a world-space sphere in bind pose).
        var shellLocal = ComputeLocalShellRadii(skeleton, configuredRadius);
        var toleranceSq = positionTolerance * positionTolerance;

        // Slot layout: 0..2 = Translation XYZ, 3..5 = Scale XYZ, 6 = Rotation.
        var retained = CreateAllRetained(false);

        // Stage 1: Fast parallel Douglas–Peucker seed.
        var curveCount = numJoints * 7;
        if ((long)numJoints * FrameCount < 4096)
        {
            var ws = new Matrix4x4[numJoints];
            for (var curve = 0; curve < curveCount; ++curve)
                ReduceCurveStage1(curve / 7, curve % 7, ws);
        }
        else
        {
            Parallel.For(
                0,
                curveCount,
                () => new Matrix4x4[numJoints],
                (curve, _, ws) =>
                {
                    ReduceCurveStage1(curve / 7, curve % 7, ws);
                    return ws;
                },
                _ => { });
        }

        // Build actual combined pose from Stage 1 keys.
        var curLocalT = new Vector3[FrameCount][];
        var curLocalR = new Quaternion[FrameCount][];
        var curLocalS = new Vector3[FrameCount][];
        var curWorld = new Matrix4x4[FrameCount][];
        var curErrorSq = new float[FrameCount][];

        Parallel.For(0, FrameCount, frame =>
        {
            curLocalT[frame] = new Vector3[numJoints];
            curLocalR[frame] = new Quaternion[numJoints];
            curLocalS[frame] = new Vector3[numJoints];
            curWorld[frame] = new Matrix4x4[numJoints];
            curErrorSq[frame] = new float[numJoints];

            for (var joint = 0; joint < numJoints; ++joint)
            {
                curLocalT[frame][joint] = new Vector3(
                    SampleScalar(TranslationsPerJoint[joint], 0, retained[joint][0], frame),
                    SampleScalar(TranslationsPerJoint[joint], 1, retained[joint][1], frame),
                    SampleScalar(TranslationsPerJoint[joint], 2, retained[joint][2], frame));
                curLocalS[frame][joint] = new Vector3(
                    SampleScalar(ScalesPerJoint[joint], 0, retained[joint][3], frame),
                    SampleScalar(ScalesPerJoint[joint], 1, retained[joint][4], frame),
                    SampleScalar(ScalesPerJoint[joint], 2, retained[joint][5], frame));
                curLocalR[frame][joint] = SampleRotation(joint, retained[joint][6], frame);

                UpdateJointWorldAndError(frame, joint);
            }
        });

        // Stage 2: Coupled global repair — guarantees every joint's virtual vertices are within tolerance.
        var chainBuf = new int[numJoints];
        bool anyFixed;
        do
        {
            anyFixed = false;
            for (var frame = 1; frame < FrameCount - 1; ++frame)
            {
                for (var joint = 0; joint < numJoints; ++joint)
                {
                    while (curErrorSq[frame][joint] > toleranceSq)
                    {
                        var bestAnc = -1;
                        var bestSlot = -1;
                        var bestErrSq = float.PositiveInfinity;

                        foreach (var anc in ancestorsAndSelf[joint])
                        {
                            for (var slot = 0; slot < 7; ++slot)
                            {
                                if (retained[anc][slot][frame])
                                    continue;

                                var (candT, candR, candS) = GetRawCandidate(anc, slot, frame);
                                var errSq = EvaluateSingleTargetErrorSq(anc, slot, frame, joint, candT, candR, candS, chainBuf);
                                if (bestAnc == -1 || errSq < bestErrSq)
                                {
                                    bestAnc = anc;
                                    bestSlot = slot;
                                    bestErrSq = errSq;
                                }
                            }
                        }

                        if (bestAnc == -1)
                            break;

                        var keys = retained[bestAnc][bestSlot];
                        FindExclusiveBracket(keys, frame, out var prev, out var next);
                        keys[frame] = true;
                        RecomputeSubtree(bestAnc, bestSlot, prev + 1, next - 1);
                        anyFixed = true;
                    }
                }
            }
        } while (anyFixed);

        // Stage 3: Leaf-to-root pruning pass drops keys rendered redundant by Stage 2 repairs.
        var pruneWorkspace = new Matrix4x4[numJoints];
        for (var joint = numJoints - 1; joint >= 0; --joint)
        {
            for (var slot = 0; slot < 7; ++slot)
            {
                var keys = retained[joint][slot];
                for (var frame = 1; frame < FrameCount - 1; ++frame)
                {
                    if (!keys[frame])
                        continue;

                    FindExclusiveBracket(keys, frame, out var prev, out var next);
                    var span = (float)(next - prev);

                    var canRemove = TestRemovalSample(frame);
                    if (canRemove)
                    {
                        for (var sample = prev + 1; sample < next; ++sample)
                        {
                            if (sample == frame) continue;
                            if (!TestRemovalSample(sample))
                            {
                                canRemove = false;
                                break;
                            }
                        }
                    }

                    if (!canRemove)
                        continue;

                    keys[frame] = false;
                    var recomputedMaxSq = RecomputeSubtree(joint, slot, prev + 1, next - 1);
                    if (recomputedMaxSq > toleranceSq)
                    {
                        // Guard against tiny delta-matrix rounding drift near the tolerance boundary.
                        keys[frame] = true;
                        RecomputeSubtree(joint, slot, prev + 1, next - 1);
                    }

                    // Tests one frame as though this key had been removed and the curve interpolated
                    // between its surviving neighbors. The pose is evaluated against the current
                    // reduced animation, and the sample passes only if the affected subtree stays
                    // within the configured position-error threshold.
                    bool TestRemovalSample(int sample)
                    {
                        var t = (sample - prev) / span;
                        var (candT, candR, candS) = GetInterpolatedCandidate(joint, slot, sample, prev, next, t);
                        var errSq = EvaluateSubtreeErrorSq(
                            joint, slot, sample, candT, candR, candS,
                            curLocalT, curLocalR, curLocalS, curWorld,
                            refIsBaseline: false, abortAbove: toleranceSq, pruneWorkspace);
                        return errSq <= toleranceSq;
                    }
                }
            }
        }

        EmitOutput(retained);

        // LOCAL HELPERS

        // Builds one local-space probe radius per joint. A positive fixedRadius is used directly as
        // the desired world-space radius; otherwise radii are estimated from bind-pose bone lengths,
        // with parent/median fallbacks for joints whose lengths cannot be derived. Valid bind poses
        // convert those world radii into local-axis radii so the probes represent the same world
        // size despite bind-pose scale. Missing or unusable inverse binds fall back to frame zero.
        Vector3[] ComputeLocalShellRadii(Skeleton skel, float fixedRadius)
        {
            var radii = new Vector3[numJoints];
            var bindWorld = new Matrix4x4[numJoints];
            var bindValid = new bool[numJoints];
            var invBinds = skel.InverseBindPoses;

            for (var j = 0; j < numJoints; ++j)
            {
                if (j < invBinds.Count && TryInvertWellConditioned(invBinds[j], out var bw))
                {
                    bindWorld[j] = bw;
                    bindValid[j] = true;
                }
                else
                {
                    // Fallback to frame-0 world pose if an inverse bind pose is missing or singular.
                    bindWorld[j] = baseWorld[0][j];
                    bindValid[j] = IsFiniteAffine(in bindWorld[j]);
                }
            }

            var worldRadius = new float[numJoints];
            if (fixedRadius > 0f)
            {
                Array.Fill(worldRadius, fixedRadius);
            }
            else
            {
                var boneLengths = new List<float>();
                for (var j = 0; j < numJoints; ++j)
                {
                    var maxChildLen = 0f;
                    foreach (var child in children[j])
                    {
                        if (!bindValid[j] || !bindValid[child]) continue;
                        var len = Vector3.Distance(bindWorld[j].Translation, bindWorld[child].Translation);
                        if (float.IsFinite(len) && len > maxChildLen)
                            maxChildLen = len;
                    }

                    if (maxChildLen > 1e-6f)
                    {
                        worldRadius[j] = maxChildLen;
                        boneLengths.Add(maxChildLen);
                    }
                }

                boneLengths.Sort();
                var fallbackWorldRadius = boneLengths.Count > 0 ? boneLengths[boneLengths.Count / 2] : 1f;

                // Topological order (parent < child) ensures worldRadius[parent] is already populated.
                for (var j = 0; j < numJoints; ++j)
                {
                    if (worldRadius[j] > 0f) continue;

                    var parentLen = 0f;
                    if (j > 0)
                    {
                        var p = hierarchy[j];
                        if (bindValid[j] && bindValid[p])
                            parentLen = Vector3.Distance(bindWorld[j].Translation, bindWorld[p].Translation);
                        if (parentLen <= 1e-6f)
                            parentLen = worldRadius[p];
                    }

                    worldRadius[j] = parentLen > 1e-6f ? 0.5f * parentLen : fallbackWorldRadius;
                }
            }

            for (var j = 0; j < numJoints; ++j)
            {
                var r = worldRadius[j];
                if (!bindValid[j])
                {
                    radii[j] = new Vector3(r);
                    continue;
                }

                var sx = new Vector3(bindWorld[j].M11, bindWorld[j].M12, bindWorld[j].M13).Length();
                var sy = new Vector3(bindWorld[j].M21, bindWorld[j].M22, bindWorld[j].M23).Length();
                var sz = new Vector3(bindWorld[j].M31, bindWorld[j].M32, bindWorld[j].M33).Length();

                radii[j] = new Vector3(
                    sx > 1e-6f ? r / sx : r,
                    sy > 1e-6f ? r / sy : r,
                    sz > 1e-6f ? r / sz : r);
            }

            return radii;
        }

        // Allocates the retained-key mask indexed by joint, transform slot, then frame. The seven
        // slots are translation XYZ, scale XYZ, and rotation; fillAll selects either every frame
        // (lossless output) or no frames (the reducer seeds endpoints afterward).
        bool[][][] CreateAllRetained(bool fillAll)
        {
            var result = new bool[numJoints][][];
            for (var joint = 0; joint < numJoints; ++joint)
            {
                result[joint] = new bool[7][];
                for (var slot = 0; slot < 7; ++slot)
                {
                    var keys = new bool[FrameCount];
                    Array.Fill(keys, fillAll);
                    result[joint][slot] = keys;
                }
            }
            return result;
        }

        // Seeds one joint/slot curve with iterative Douglas–Peucker subdivision. Each candidate
        // segment interpolates only this slot while other local channels remain at their source
        // samples, then measures the resulting subtree displacement. The largest violating sample
        // is retained and its two subsegments are processed; at zero tolerance, midpoint splits
        // avoid quadratic behavior while preserving samples that differ from interpolation.
        void ReduceCurveStage1(int joint, int slot, Matrix4x4[] ws)
        {
            var keys = retained[joint][slot];
            Array.Fill(keys, false);
            keys[0] = true;
            keys[^1] = true;

            var segments = new Stack<(int Start, int End)>();
            segments.Push((0, FrameCount - 1));
            var abort = positionTolerance == 0f ? 0f : float.PositiveInfinity;

            while (segments.Count > 0)
            {
                var (start, end) = segments.Pop();
                if (end - start <= 1) continue;

                var maxErrorSq = toleranceSq;
                var maxErrorFrame = -1;
                var hitExactMismatch = false;
                var span = (float)(end - start);

                for (var sample = start + 1; sample < end; ++sample)
                {
                    var t = (sample - start) / span;
                    var candT = baseLocalT[sample][joint];
                    var candR = baseLocalR[sample][joint];
                    var candS = baseLocalS[sample][joint];

                    if (slot < 3)
                        candT[slot] = float.Lerp(TranslationsPerJoint[joint][start][slot], TranslationsPerJoint[joint][end][slot], t);
                    else if (slot < 6)
                        candS[slot - 3] = float.Lerp(ScalesPerJoint[joint][start][slot - 3], ScalesPerJoint[joint][end][slot - 3], t);
                    else
                        candR = Quaternion.Normalize(Quaternion.Slerp(normalizedRotations[joint][start], normalizedRotations[joint][end], t));

                    var errSq = EvaluateSubtreeErrorSq(
                        joint, slot, sample, candT, candR, candS,
                        baseLocalT, baseLocalR, baseLocalS, baseWorld,
                        refIsBaseline: true, abortAbove: abort, ws);

                    if (positionTolerance == 0f && errSq > 0f)
                    {
                        hitExactMismatch = true;
                        break;
                    }

                    if (errSq > maxErrorSq)
                    {
                        maxErrorSq = errSq;
                        maxErrorFrame = sample;
                    }
                }

                // Midpoint split prevents O(F^2) degradation when MaxPositionError == 0.
                var splitFrame = hitExactMismatch ? (start + end) / 2 : maxErrorFrame;
                if (splitFrame >= 0)
                {
                    keys[splitFrame] = true;
                    segments.Push((start, splitFrame));
                    segments.Push((splitFrame, end));
                }
            }
        }

        // Creates a pose candidate by replacing exactly one channel in the current reduced pose
        // with its original value at frame. Stage 2 uses this to estimate the benefit of adding a
        // key without changing the other channels already reduced at that frame.
        (Vector3 T, Quaternion R, Vector3 S) GetRawCandidate(int joint, int slot, int frame)
        {
            var t = curLocalT[frame][joint];
            var r = curLocalR[frame][joint];
            var s = curLocalS[frame][joint];
            if (slot < 3) t[slot] = TranslationsPerJoint[joint][frame][slot];
            else if (slot < 6) s[slot - 3] = ScalesPerJoint[joint][frame][slot - 3];
            else r = normalizedRotations[joint][frame];
            return (t, r, s);
        }

        // Creates a candidate for removing a key: one scalar channel is linearly interpolated
        // between prev and next, or the rotation is slerped between those frames. All other
        // channels remain at their current reduced values for frame.
        (Vector3 T, Quaternion R, Vector3 S) GetInterpolatedCandidate(int joint, int slot, int frame, int prev, int next, float amount)
        {
            var t = curLocalT[frame][joint];
            var r = curLocalR[frame][joint];
            var s = curLocalS[frame][joint];
            if (slot < 3) t[slot] = float.Lerp(TranslationsPerJoint[joint][prev][slot], TranslationsPerJoint[joint][next][slot], amount);
            else if (slot < 6) s[slot - 3] = float.Lerp(ScalesPerJoint[joint][prev][slot - 3], ScalesPerJoint[joint][next][slot - 3], amount);
            else r = Quaternion.Normalize(Quaternion.Slerp(normalizedRotations[joint][prev], normalizedRotations[joint][next], amount));
            return (t, r, s);
        }

        // Rebuilds a joint's world matrix from its current reduced local pose and its parent's
        // already-computed world matrix, then stores and returns its squared probe displacement
        // from the original pose at the same frame.
        float UpdateJointWorldAndError(int frame, int joint)
        {
            var local = ComposeLocal(curLocalS[frame][joint], curLocalR[frame][joint], curLocalT[frame][joint]);
            curWorld[frame][joint] = joint == 0 ? local : local * curWorld[frame][hierarchy[joint]];

            var errSq = ShellErrorSquared(in curWorld[frame][joint], in baseWorld[frame][joint], shellLocal[joint]);
            curErrorSq[frame][joint] = errSq;
            return errSq;
        }

        // Resamples the selected channel at rootJoint over the requested frame range, then
        // recomputes world transforms and errors for that joint's subtree in parent-before-child
        // order. Returns the largest squared error encountered, which lets pruning verify its
        // removal after the updated pose has been applied to the working buffers.
        float RecomputeSubtree(int rootJoint, int slot, int startFrame, int endFrame)
        {
            var subtree = subtreeJoints[rootJoint];
            var keys = retained[rootJoint][slot];
            var maxErrSq = 0f;

            for (var frame = startFrame; frame <= endFrame; ++frame)
            {
                if (slot < 3)
                    curLocalT[frame][rootJoint][slot] = SampleScalar(TranslationsPerJoint[rootJoint], slot, keys, frame);
                else if (slot < 6)
                    curLocalS[frame][rootJoint][slot - 3] = SampleScalar(ScalesPerJoint[rootJoint], slot - 3, keys, frame);
                else
                    curLocalR[frame][rootJoint] = SampleRotation(rootJoint, keys, frame);

                foreach (var node in subtree)
                {
                    var errSq = UpdateJointWorldAndError(frame, node);
                    if (errSq > maxErrSq) maxErrSq = errSq;
                }
            }

            return maxErrSq;
        }

        // Measures the maximum squared probe displacement in joint's subtree for a hypothetical
        // replacement of one local channel. For translation it uses the common world-space shift;
        // for rotation/scale it uses a relative-matrix shortcut when the old world matrix is
        // invertible and well-conditioned, otherwise it performs exact forward kinematics. The
        // reference pose may be the source pose (Stage 1) or current reduced pose (repair/pruning);
        // abortAbove permits early exit once the threshold is exceeded.
        float EvaluateSubtreeErrorSq(
            int joint, int slot, int frame,
            Vector3 candT, Quaternion candR, Vector3 candS,
            Vector3[][] refLocalT, Quaternion[][] refLocalR, Vector3[][] refLocalS,
            Matrix4x4[][] refWorld, bool refIsBaseline, float abortAbove, Matrix4x4[] ws)
        {
            var newLocal = ComposeLocal(candS, candR, candT);
            var newWorldJ = joint == 0 ? newLocal : newLocal * refWorld[frame][hierarchy[joint]];
            var oldWorldJ = refWorld[frame][joint];
            var subtree = subtreeJoints[joint];

            // Pure translation shifts every descendant by the exact same world vector.
            if (slot < 3)
            {
                var deltaPos = newWorldJ.Translation - oldWorldJ.Translation;
                if (refIsBaseline)
                    return deltaPos.LengthSquared();

                var maxErrSq = 0f;
                foreach (var node in subtree)
                {
                    var shifted = refWorld[frame][node];
                    shifted.M41 += deltaPos.X;
                    shifted.M42 += deltaPos.Y;
                    shifted.M43 += deltaPos.Z;

                    var errSq = ShellErrorSquared(in shifted, in baseWorld[frame][node], shellLocal[node]);
                    if (errSq > maxErrSq) maxErrSq = errSq;
                    if (maxErrSq > abortAbove) return maxErrSq;
                }
                return maxErrSq;
            }

            // Rotation or scale: W_k' = W_k * inv(W_j) * W_j' when W_j is well-conditioned.
            // Skip the delta shortcut at tolerance == 0 to avoid false splits from ULP rounding.
            if (positionTolerance > 0f && TryInvertWellConditioned(in oldWorldJ, out var invOldWorldJ))
            {
                var deltaMat = invOldWorldJ * newWorldJ;
                var maxErrSq = 0f;

                foreach (var node in subtree)
                {
                    var w = node == joint ? newWorldJ : refWorld[frame][node] * deltaMat;
                    var errSq = ShellErrorSquared(in w, in baseWorld[frame][node], shellLocal[node]);
                    if (errSq > maxErrSq) maxErrSq = errSq;
                    if (maxErrSq > abortAbove) return maxErrSq;
                }
                return maxErrSq;
            }

            // Exact FK fallback (singular joints or lossless tolerance == 0).
            ws[joint] = newWorldJ;
            for (var i = 1; i < subtree.Length; ++i)
            {
                var node = subtree[i];
                var local = ComposeLocal(refLocalS[frame][node], refLocalR[frame][node], refLocalT[frame][node]);
                ws[node] = local * ws[hierarchy[node]];
            }

            var fallbackMaxErrSq = 0f;
            foreach (var node in subtree)
            {
                var errSq = ShellErrorSquared(in ws[node], in baseWorld[frame][node], shellLocal[node]);
                if (errSq > fallbackMaxErrSq) fallbackMaxErrSq = errSq;
                if (fallbackMaxErrSq > abortAbove) return fallbackMaxErrSq;
            }
            return fallbackMaxErrSq;
        }

        // Estimates the error at one target joint if an ancestor's channel at frame were restored
        // to its raw value. Translation is evaluated as a shared subtree shift; rotation/scale use
        // a relative-matrix transform when safe, with a chain-based forward-kinematics fallback.
        // The chain buffer is caller-owned scratch space used only by that fallback.
        float EvaluateSingleTargetErrorSq(
            int anc, int slot, int frame, int targetJoint,
            Vector3 candT, Quaternion candR, Vector3 candS, int[] chain)
        {
            var newLocal = ComposeLocal(candS, candR, candT);
            var newWorldAnc = anc == 0 ? newLocal : newLocal * curWorld[frame][hierarchy[anc]];

            if (slot < 3)
            {
                var deltaPos = newWorldAnc.Translation - curWorld[frame][anc].Translation;
                var shifted = curWorld[frame][targetJoint];
                shifted.M41 += deltaPos.X;
                shifted.M42 += deltaPos.Y;
                shifted.M43 += deltaPos.Z;
                return ShellErrorSquared(in shifted, in baseWorld[frame][targetJoint], shellLocal[targetJoint]);
            }

            Matrix4x4 targetWorld;
            if (targetJoint == anc)
            {
                targetWorld = newWorldAnc;
            }
            else if (positionTolerance > 0f && TryInvertWellConditioned(in curWorld[frame][anc], out var invOldAnc))
            {
                targetWorld = curWorld[frame][targetJoint] * (invOldAnc * newWorldAnc);
            }
            else
            {
                var len = 0;
                for (var cur = targetJoint; ; cur = hierarchy[cur])
                {
                    chain[len++] = cur;
                    if (cur == anc) break;
                }
                targetWorld = newWorldAnc;
                for (var i = len - 2; i >= 0; --i)
                {
                    var node = chain[i];
                    targetWorld = ComposeLocal(curLocalS[frame][node], curLocalR[frame][node], curLocalT[frame][node]) * targetWorld;
                }
            }

            return ShellErrorSquared(in targetWorld, in baseWorld[frame][targetJoint], shellLocal[targetJoint]);
        }

        // Samples one translation or scale component from its retained keys. Exact retained frames
        // return the source value; other frames linearly interpolate between the nearest retained
        // frames found on either side.
        float SampleScalar(Vector3[] values, int axis, bool[] keys, int frame)
        {
            if (keys[frame]) return values[frame][axis];
            FindBracket(keys, frame, out var prev, out var next);
            if (prev == next) return values[prev][axis];
            var t = (float)(frame - prev) / (next - prev);
            return float.Lerp(values[prev][axis], values[next][axis], t);
        }

        // Samples the joint's normalized rotation curve. Retained frames return their normalized
        // source quaternion; intervening frames use normalized spherical interpolation between
        // the nearest retained keys.
        Quaternion SampleRotation(int joint, bool[] keys, int frame)
        {
            var src = normalizedRotations[joint];
            if (keys[frame]) return src[frame];
            FindBracket(keys, frame, out var prev, out var next);
            if (prev == next) return src[prev];
            var t = (float)(frame - prev) / (next - prev);
            return Quaternion.Normalize(Quaternion.Slerp(src[prev], src[next], t));
        }

        // Converts the final retained-key mask into the serialized/editor-facing reduced curves:
        // scalar translation and scale channels store (value, frame), while rotations store
        // quaternions alongside integer frame indices. Consecutive quaternion signs are aligned
        // to avoid representational sign flips, then the overall reduction ratio is recalculated.
        void EmitOutput(bool[][][] finalKeys)
        {
            ReducedTranslations = new Vector2[numJoints * 3][];
            ReducedRotations = new Vector4[numJoints][];
            ReducedRotationFrames = new int[numJoints][];
            ReducedScales = new Vector2[numJoints * 3][];

            for (var joint = 0; joint < numJoints; ++joint)
            {
                for (var axis = 0; axis < 3; ++axis)
                {
                    var tOut = new List<Vector2>();
                    var sOut = new List<Vector2>();
                    var tKeys = finalKeys[joint][axis];
                    var sKeys = finalKeys[joint][axis + 3];

                    for (var frame = 0; frame < FrameCount; ++frame)
                    {
                        if (tKeys[frame]) tOut.Add(new(TranslationsPerJoint[joint][frame][axis], frame));
                        if (sKeys[frame]) sOut.Add(new(ScalesPerJoint[joint][frame][axis], frame));
                    }

                    ReducedTranslations[joint * 3 + axis] = [.. tOut];
                    ReducedScales[joint * 3 + axis] = [.. sOut];
                }

                var rOut = new List<Vector4>();
                var fOut = new List<int>();
                var rKeys = finalKeys[joint][6];
                for (var frame = 0; frame < FrameCount; ++frame)
                {
                    if (!rKeys[frame]) continue;
                    var q = normalizedRotations[joint][frame];
                    if (rOut.Count > 0)
                    {
                        var prev = rOut[^1];
                        if (q.X * prev.X + q.Y * prev.Y + q.Z * prev.Z + q.W * prev.W < 0f)
                            q = -q;
                    }
                    rOut.Add(new(q.X, q.Y, q.Z, q.W));
                    fOut.Add(frame);
                }

                ReducedRotations[joint] = [.. rOut];
                ReducedRotationFrames[joint] = [.. fOut];
            }

            ReductionRatio = CalculateReductionRatio();
        }

        // Composes a System.Numerics row-vector local transform in scale, rotation, translation
        // order, matching the hierarchy multiplication used throughout the reducer.
        static Matrix4x4 ComposeLocal(Vector3 scale, Quaternion rotation, Vector3 translation) =>
            Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);

        // Returns the exact maximum squared displacement over the six local axis probes
        // (±r.X,0,0), (0,±r.Y,0), and (0,0,±r.Z), after transforming them by matrices a and b.
        // For each axis pair, the absolute cross term selects whichever sign produces the larger
        // displacement; the maximum of the three axis results is returned.
        static float ShellErrorSquared(in Matrix4x4 a, in Matrix4x4 b, Vector3 r)
        {
            var tx = a.M41 - b.M41;
            var ty = a.M42 - b.M42;
            var tz = a.M43 - b.M43;
            var tSq = tx * tx + ty * ty + tz * tz;

            var dxx = a.M11 - b.M11;
            var dxy = a.M12 - b.M12;
            var dxz = a.M13 - b.M13;
            var xSq = tSq + r.X * r.X * (dxx * dxx + dxy * dxy + dxz * dxz)
                          + 2f * r.X * MathF.Abs(tx * dxx + ty * dxy + tz * dxz);

            var dyx = a.M21 - b.M21;
            var dyy = a.M22 - b.M22;
            var dyz = a.M23 - b.M23;
            var ySq = tSq + r.Y * r.Y * (dyx * dyx + dyy * dyy + dyz * dyz)
                          + 2f * r.Y * MathF.Abs(tx * dyx + ty * dyy + tz * dyz);

            var dzx = a.M31 - b.M31;
            var dzy = a.M32 - b.M32;
            var dzz = a.M33 - b.M33;
            var zSq = tSq + r.Z * r.Z * (dzx * dzx + dzy * dzy + dzz * dzz)
                          + 2f * r.Z * MathF.Abs(tx * dzx + ty * dzy + tz * dzz);

            return MathF.Max(xSq, MathF.Max(ySq, zSq));
        }

        // Checks that every component used by an affine transform is finite. Perspective-column
        // entries are intentionally excluded because reducer matrices are composed as affine poses.
        static bool IsFiniteAffine(in Matrix4x4 m) =>
            float.IsFinite(m.M11) && float.IsFinite(m.M12) && float.IsFinite(m.M13) &&
            float.IsFinite(m.M21) && float.IsFinite(m.M22) && float.IsFinite(m.M23) &&
            float.IsFinite(m.M31) && float.IsFinite(m.M32) && float.IsFinite(m.M33) &&
            float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43);

        // Inverts an affine matrix only when its three basis rows are non-degenerate and its
        // determinant is not too small relative to their lengths. This avoids unstable relative-
        // transform shortcuts; failure returns false and leaves inv default so callers can use FK.
        static bool TryInvertWellConditioned(in Matrix4x4 m, out Matrix4x4 inv)
        {
            var rx = new Vector3(m.M11, m.M12, m.M13);
            var ry = new Vector3(m.M21, m.M22, m.M23);
            var rz = new Vector3(m.M31, m.M32, m.M33);
            var lx = rx.Length();
            var ly = ry.Length();
            var lz = rz.Length();
            var det = Vector3.Dot(rx, Vector3.Cross(ry, rz));

            if (lx <= 1e-5f || ly <= 1e-5f || lz <= 1e-5f || MathF.Abs(det) <= 1e-3f * lx * ly * lz)
            {
                inv = default;
                return false;
            }

            if (Matrix4x4.Invert(m, out inv) && IsFiniteAffine(in inv))
                return true;

            inv = default;
            return false;
        }

        // Finds the retained key at or immediately before frame and the retained key at or
        // immediately after it. Endpoints are guaranteed to be retained by the reducer, so both
        // searches terminate; if frame itself is retained, prev and next are equal to frame.
        static void FindBracket(bool[] keys, int frame, out int prev, out int next)
        {
            prev = frame;
            while (prev > 0 && !keys[prev]) --prev;
            next = frame;
            while (next < keys.Length - 1 && !keys[next]) ++next;
        }

        // Finds the retained keys strictly before and after frame, which is assumed to be a
        // retained interior key being considered for removal. These keys become the interpolation
        // endpoints if that key is deleted.
        static void FindExclusiveBracket(bool[] keys, int frame, out int prev, out int next)
        {
            prev = frame - 1;
            while (prev > 0 && !keys[prev]) --prev;
            next = frame + 1;
            while (next < keys.Length - 1 && !keys[next]) ++next;
        }
    }

    // Expects data to contain:
    // u32  num_joints
    // u32  clip_name_length
    // u8*  clip_name_string
    // f32  frames_per_second
    // u32  frame_count
    // math::v3[joint_count * frame_count] translations
    // math::v4[joint_count * frame_count] rotation_quaternions
    // math::v3[joint_count * frame_count] scales
    //
    private void UnpackAnimationData(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0) throw new InvalidDataException("Missing joint data");
        _rawData = data;
        using var reader = new BinaryReader(new MemoryStream(data));
        var numJoints = reader.ReadInt32();
        if (numJoints <= 0) throw new InvalidDataException("Invalid number of joints");

        var nameLength = reader.ReadInt32();
        var clipName = "AnimationClip";
        if (nameLength > 0)
        {
            var nameBytes = reader.ReadBytes(nameLength);
            clipName = Encoding.UTF8.GetString(nameBytes);
        }

        ClipName = clipName;
        FramesPerSecond = reader.ReadSingle();
        if (FramesPerSecond == 0) throw new InvalidDataException("Invalid frame rate for animation clip.");
        FrameCount = reader.ReadInt32();
        if (FrameCount == 0) throw new InvalidDataException("Invalid frame count for animation clip.");

        TranslationsPerJoint = new Vector3[numJoints][];
        for (int i = 0; i < numJoints; ++i)
        {
            var translations = new Vector3[FrameCount];
            for (int j = 0; j < FrameCount; ++j)
            {
                Vector3 translation;
                translation.X = reader.ReadSingle();
                translation.Y = reader.ReadSingle();
                translation.Z = reader.ReadSingle();
                translations[j] = translation;
            }
            TranslationsPerJoint[i] = translations;
        }

        RotationsPerJoint = new Vector4[numJoints][];
        for (int i = 0; i < numJoints; ++i)
        {
            var rotations = new Vector4[FrameCount];
            for (int j = 0; j < FrameCount; ++j)
            {
                Vector4 rotation;
                rotation.X = reader.ReadSingle();
                rotation.Y = reader.ReadSingle();
                rotation.Z = reader.ReadSingle();
                rotation.W = reader.ReadSingle();
                rotations[j] = rotation;
            }
            RotationsPerJoint[i] = rotations;
        }

        ScalesPerJoint = new Vector3[numJoints][];
        for (int i = 0; i < numJoints; ++i)
        {
            var scales = new Vector3[FrameCount];
            for (int j = 0; j < FrameCount; ++j)
            {
                Vector3 scale;
                scale.X = reader.ReadSingle();
                scale.Y = reader.ReadSingle();
                scale.Z = reader.ReadSingle();
                scales[j] = scale;
            }
            ScalesPerJoint[i] = scales;
        }
    }

    private void PackReducedData()
    {
        var numJoints = TranslationsPerJoint.Length;
        if (ReducedTranslations.Length != numJoints * 3 || ReducedRotations.Length != numJoints ||
            ReducedRotationFrames.Length != numJoints || ReducedScales.Length != numJoints * 3)
            throw new InvalidDataException("Mismatching joint count for animation curves.");

        try
        {
            using var writer = new BinaryWriter(new MemoryStream());

            writer.Write(numJoints);

            foreach (var translations in ReducedTranslations)
            {
                writer.Write(translations.Length);
                foreach (var t in translations)
                {
                    writer.Write(t.X);
                    writer.Write(t.Y);
                }
            }

            var index = 0;
            foreach (var rotations in ReducedRotations)
            {
                if (ReducedRotationFrames[index++].Length != rotations.Length)
                {
                    throw new InvalidDataException($"Mismatch in reduced rotations data for {ClipName}");
                }

                writer.Write(rotations.Length);
                foreach (var r in rotations)
                {
                    writer.Write(r.X);
                    writer.Write(r.Y);
                    writer.Write(r.Z);
                    writer.Write(r.W);
                }
            }

            foreach (var frames in ReducedRotationFrames)
            {
                writer.Write(frames.Length);
                foreach (var f in frames)
                {
                    writer.Write(f);
                }
            }

            foreach (var scales in ReducedScales)
            {
                writer.Write(scales.Length);
                foreach (var s in scales)
                {
                    writer.Write(s.X);
                    writer.Write(s.Y);
                }
            }

            writer.Flush();
            _reducedData = (writer.BaseStream as MemoryStream).ToArray();
        }
        catch (Exception ex)
        {
            Logger.Log(MessageType.Error, $"Failed to pack reduced animation data for {ClipName}\n{ex.Message}");
            throw;
        }
    }

    private void UnpackReducedData()
    {
        Debug.Assert(_reducedData?.Length > 0);
        if (!(_reducedData?.Length > 0))
        {
            throw new InvalidDataException($"Missing reduced animation data for {ClipName}");
        }

        try
        {
            using var reader = new BinaryReader(new MemoryStream(_reducedData));

            var numJoints = reader.ReadInt32();
            Debug.Assert(numJoints == TranslationsPerJoint.Length);
            if (numJoints != TranslationsPerJoint.Length)
            {
                throw new InvalidDataException($"Number of joints in reduced animation data doesn't match animation data {ClipName}");
            }

            ReducedTranslations = new Vector2[numJoints * 3][];
            ReducedRotations = new Vector4[numJoints][];
            ReducedRotationFrames = new int[numJoints][];
            ReducedScales = new Vector2[numJoints * 3][];

            for (int i = 0; i < numJoints * 3; ++i)
            {
                var frameCount = reader.ReadInt32();
                var translations = new Vector2[frameCount];

                for (int frameIndex = 0; frameIndex < frameCount; ++frameIndex)
                {
                    translations[frameIndex] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                }

                ReducedTranslations[i] = translations;
            }

            for (int i = 0; i < numJoints; ++i)
            {
                var frameCount = reader.ReadInt32();
                var rotations = new Vector4[frameCount];

                for (int frameIndex = 0; frameIndex < frameCount; ++frameIndex)
                {
                    rotations[frameIndex] = new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                }

                ReducedRotations[i] = rotations;
            }

            for (int i = 0; i < numJoints; ++i)
            {
                var frameCount = reader.ReadInt32();
                var frames = new int[frameCount];

                for (int frameIndex = 0; frameIndex < frameCount; ++frameIndex)
                {
                    frames[frameIndex] = reader.ReadInt32();
                }

                ReducedRotationFrames[i] = frames;
            }

            for (int i = 0; i < numJoints * 3; ++i)
            {
                var frameCount = reader.ReadInt32();
                var scales = new Vector2[frameCount];

                for (int frameIndex = 0; frameIndex < frameCount; ++frameIndex)
                {
                    scales[frameIndex] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                }

                ReducedScales[i] = scales;
            }

            ReductionRatio = CalculateReductionRatio();
        }
        catch (Exception ex)
        {
            Logger.Log(MessageType.Error, $"Failed to pack reduced animation data for {ClipName}\n{ex.Message}");
            throw;
        }
    }

    private float CalculateReductionRatio()
    {
        long originalPointCount = 0;
        foreach (var curve in TranslationsPerJoint)
            originalPointCount += (long)curve.Length * 3;
        foreach (var curve in RotationsPerJoint)
            originalPointCount += curve.Length;
        foreach (var curve in ScalesPerJoint)
            originalPointCount += (long)curve.Length * 3;

        if (originalPointCount == 0)
            return 0f;

        long reducedPointCount = 0;
        foreach (var curve in ReducedTranslations)
            reducedPointCount += curve.Length;
        foreach (var curve in ReducedRotations)
            reducedPointCount += curve.Length;
        foreach (var curve in ReducedScales)
            reducedPointCount += curve.Length;

        return (float)reducedPointCount / originalPointCount;
    }

    public bool SetSkeleton(Skeleton skeleton)
    {
        Debug.Assert(skeleton != null);
        if (skeleton.Guid == Skeleton.Guid) return true;

        if (skeleton.JointHierarchy.Count == TranslationsPerJoint.Length)
        {
            Skeleton = skeleton.GetAssetInfo();
            return true;
        }

        return false;
    }

    public Animation() : base(AssetType.Animation) { }

    public Animation(AssetInfo assetInfo) : this()
    {
        Debug.Assert(assetInfo != null && assetInfo.Guid != Guid.Empty);
        Debug.Assert(File.Exists(assetInfo.FullPath) && assetInfo.Type == Type);
        Load(assetInfo.FullPath);
    }

    public Animation(byte[] data, AssetInfo skeleton) : this()
    {
        if (skeleton == null || skeleton.Guid == Guid.Empty) throw new InvalidDataException("Invalid skeleton GUID");
        Debug.Assert(data?.Length > 0);
        Skeleton = skeleton;
        UnpackAnimationData(data);
        Reduce(new(skeleton));
    }
}
