// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.DllWrappers;
using PrimalEditor.Editors;
using PrimalEditor.GameProject;
using PrimalEditor.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PrimalEditor.Content;

enum PrimitiveMeshType
{
    Plane,
    Cube,
    UvSphere,
    IcoSphere,
    Cylinder,
    Capsule
}

// NOTE: copy of element_type enum in ContentTools Geometry.h
enum ElementsType : uint
{
    PositionOnly = 0x00,
    StaticNormal = 0x01,
    StaticNormalTexture = 0x03,
    StaticColor = 0x04,
    Skeletal = 0x08,
    SkeletalColor = Skeletal | StaticColor,
    SkeletalNormal = Skeletal | StaticNormal,
    SkeletalNormalColor = SkeletalNormal | StaticColor,
    SkeletalNormalTexture = Skeletal | StaticNormalTexture,
    SkeletalNormalTextureColor = SkeletalNormalTexture | StaticColor,
}

enum PrimitiveTopology
{
    PointList = 1,
    LineList,
    LineStrip,
    TriangleList,
    TriangleStrip,
}

[Flags]
enum GeometryAssetFlags : long
{
    None = 0,
    Skeletal = 1 << 0,
}

class MeshInfo : ViewModelBase
{
    public string Name { get; init; }

    public byte[] Icon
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

    public int IndexCount { get; init; }
    public int VertexCount { get; init; }
    public int TriangleCount { get; init; }
}
class LodInfo
{
    public string Name { get; init; }
    public float Threshold { get; init; }
    public List<MeshInfo> Meshes { get; init; }
}

class GeometryMetadata : AssetMetadata
{
    public string Name { get; init; }
    public List<LodInfo> LODs { get; init; }
}

class Mesh : ViewModelBase
{
    public static int PositionSize => sizeof(float) * 3;

    public int ElementSize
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

    public int VertexCount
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

    public int IndexSize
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

    public int IndexCount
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

    public string Name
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

    public AssetInfo Skeleton
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                if (value == null || value.Guid == Guid.Empty || value.Type != AssetType.Skeleton)
                {
                    Logger.Log(MessageType.Error, $"Invalid skeleton in mesh {Name}");
                }
                OnPropertyChanged();
            }
        }
    }

    public ElementsType ElementsType { get; set; }

    public PrimitiveTopology PrimitiveTopology { get; set; }

    public byte[] Positions { get; set; }
    public byte[] Elements { get; set; }
    public byte[] Indices { get; set; }
}

class MeshLOD : ViewModelBase
{
    public string Name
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

    public float LodThreshold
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
    }

    public List<Mesh> Meshes { get; } = [];
}

class LODGroup : ViewModelBase
{
    public string Name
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

    public List<MeshLOD> LODs { get; } = [];
}

class GeometryImportSettings : ViewModelBase, IAssetImportSettings
{
    public bool CalculateNormals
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

    public bool CalculateTangents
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

    public float SmoothingAngle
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
    }

    public bool ReverseHandedness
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

    public bool ImportEmbeddedTextures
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

    public bool ImportAnimations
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

    public bool CoalesceMeshes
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

    public GeometryImportSettings()
    {
        CalculateNormals = false;
        CalculateTangents = true;
        SmoothingAngle = 178f;
        ReverseHandedness = false;
        ImportEmbeddedTextures = true;
        ImportAnimations = true;
        CoalesceMeshes = false;
    }

    public void ToBinary(BinaryWriter writer)
    {
        writer.Write(CalculateNormals);
        writer.Write(CalculateTangents);
        writer.Write(SmoothingAngle);
        writer.Write(ReverseHandedness);
        writer.Write(ImportEmbeddedTextures);
        writer.Write(ImportAnimations);
        writer.Write(CoalesceMeshes);
    }

    public void FromBinary(BinaryReader reader)
    {
        CalculateNormals = reader.ReadBoolean();
        CalculateTangents = reader.ReadBoolean();
        SmoothingAngle = reader.ReadSingle();
        ReverseHandedness = reader.ReadBoolean();
        ImportEmbeddedTextures = reader.ReadBoolean();
        ImportAnimations = reader.ReadBoolean();
        CoalesceMeshes = reader.ReadBoolean();
    }
}

class Geometry : Asset
{
    private readonly List<LODGroup> _lodGroups = [];
    private readonly Dictionary<MeshLOD, byte[]> _skeletons = [];
    private readonly List<byte[]> _animationClips = [];
    private static readonly Lock _lock = new();

    public static AssetInfo Default => DefaultAssets.DefaultGeometry;

    public GeometryImportSettings ImportSettings { get; } = new();

    public List<AssetInfo> Skeletons { get; } = [];
    public bool IsSkeletal => Skeletons.Count > 0;

    public LODGroup GetLODGroup(int lodGroup = 0)
    {
        Debug.Assert(lodGroup >= 0 && lodGroup < _lodGroups.Count);
        return (lodGroup < _lodGroups.Count) ? _lodGroups[lodGroup] : null;
    }

    public void FromRawData(byte[] data)
    {
        Debug.Assert(data?.Length > 0);
        _lodGroups.Clear();

        using var reader = new BinaryReader(new MemoryStream(data));
        // skip scene name string
        var s = reader.ReadInt32();
        reader.BaseStream.Position += s;
        // get number of LODs
        var numLODGroups = reader.ReadInt32();
        Debug.Assert(numLODGroups > 0);

        for (int i = 0; i < numLODGroups; ++i)
        {
            // get LOD group's name
            s = reader.ReadInt32();
            string lodGroupName;
            if (s > 0)
            {
                var nameBytes = reader.ReadBytes(s);
                lodGroupName = Encoding.UTF8.GetString(nameBytes);
            }
            else
            {
                lodGroupName = $"lod_{ContentHelper.GetRandomString()}";
            }

            // get number of meshes in this LOD group
            var numMeshes = reader.ReadInt32();
            Debug.Assert(numMeshes > 0);
            var lodIds = new List<int>();
            var lods = new List<MeshLOD>();
            for (int j = 0; j < numMeshes; ++j)
            {
                var lodId = ReadMesh(reader, lodIds, lods);
                ReadJointData(reader, lods[lodId]);
                ReadAnimationData(reader);
            }

            var lodGroup = new LODGroup() { Name = lodGroupName };
            lods.ForEach(lodGroup.LODs.Add);

            _lodGroups.Add(lodGroup);
        }
    }

    private void ReadJointData(BinaryReader reader, MeshLOD lod)
    {
        var jointInfoBufferSize = reader.ReadInt32();
        if (jointInfoBufferSize > 0)
        {
            Debug.Assert(_skeletons.Count == 0);
            var jointInfo = reader.ReadBytes(jointInfoBufferSize);
            _skeletons[lod] = jointInfo;
        }
    }

    private void ReadAnimationData(BinaryReader reader)
    {
        var animationsBufferSize = reader.ReadInt32();
        if (animationsBufferSize > 0)
        {
            Debug.Assert(_animationClips.Count == 0);
            var bufferEnd = reader.BaseStream.Position + animationsBufferSize;
            while (reader.BaseStream.Position < bufferEnd)
            {
                var clipSize = reader.ReadInt32();
                var clipData = reader.ReadBytes(clipSize);
                _animationClips.Add(clipData);
            }
            Debug.Assert(reader.BaseStream.Position == bufferEnd);
        }
    }

    private static int ReadMesh(BinaryReader reader, List<int> lodIds, List<MeshLOD> lodList)
    {
        // get mesh's name
        var s = reader.ReadInt32();
        string meshName;
        if (s > 0)
        {
            var nameBytes = reader.ReadBytes(s);
            meshName = Encoding.UTF8.GetString(nameBytes);
        }
        else
        {
            meshName = $"mesh_{ContentHelper.GetRandomString()}";
        }

        var mesh = new Mesh() { Name = meshName };

        var lodId = reader.ReadInt32();
        mesh.ElementSize = reader.ReadInt32();
        mesh.ElementsType = (ElementsType)reader.ReadInt32();
        mesh.PrimitiveTopology = PrimitiveTopology.TriangleList; // ContentTools currently only support triangle list meshes.
        mesh.VertexCount = reader.ReadInt32();
        mesh.IndexSize = reader.ReadInt32();
        mesh.IndexCount = reader.ReadInt32();
        var lodThreshold = reader.ReadSingle();

        var elementsBufferSize = mesh.ElementSize * mesh.VertexCount;
        var indexBufferSize = mesh.IndexSize * mesh.IndexCount;

        mesh.Positions = reader.ReadBytes(Mesh.PositionSize * mesh.VertexCount);
        mesh.Elements = reader.ReadBytes(elementsBufferSize);
        mesh.Indices = reader.ReadBytes(indexBufferSize);

        MeshLOD lod;
        if (ID.IsValid(lodId) && lodIds.Contains(lodId))
        {
            lod = lodList[lodIds.IndexOf(lodId)];
        }
        else
        {
            lodIds.Add(lodId);
            lod = new MeshLOD() { Name = meshName, LodThreshold = lodThreshold };
            lodList.Add(lod);
        }

        lod.Meshes.Add(mesh);
        // Return the index of LOD to which the mesh was added
        // so it can be matched with joint data, if present.
        return lodList.IndexOf(lod);
    }

    public override bool Import(string file)
    {
        Debug.Assert(File.Exists(file));
        Debug.Assert(!string.IsNullOrEmpty(FullPath));
        var ext = Path.GetExtension(file).ToLower();

        if (ext == ".fbx")
        {
            return ImportFbx(file);
        }

        return false;
    }

    private bool ImportFbx(string file)
    {
        Logger.Log(MessageType.Info, $"Importing FBX file {file}");
        var tempPath = Application.Current.Dispatcher.Invoke(static () => Project.Current.TempFolder);
        if (string.IsNullOrEmpty(tempPath)) return false;

        lock (_lock)
        {
            Directory.CreateDirectory(tempPath);
        }

        var tempFile = $"{tempPath}{ContentHelper.GetRandomString()}.fbx";
        File.Copy(file, tempFile, true);
        bool result = false;

        try
        {
            ContentToolsAPI.ImportFbx(tempFile, this);
            result = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
            var msg = $"Failed to read {file} for import: {ex.Message}";
            Debug.WriteLine(msg);
            Logger.Log(MessageType.Error, msg);
        }

        if (ImportSettings.ImportEmbeddedTextures)
        {
            var embeddedMediaDir = $@"{tempPath}{Path.GetFileNameWithoutExtension(tempFile)}.fbm{Path.DirectorySeparatorChar}";
            if (Directory.Exists(embeddedMediaDir))
            {
                Debug.Assert(!string.IsNullOrEmpty(FullPath));
                var files = Directory.GetFiles(embeddedMediaDir);
                new ConfigureImportSettings(files, Path.GetDirectoryName(FullPath)).Import();
            }
        }

        return result;
    }

    public override bool Load(string file)
    {
        Debug.Assert(File.Exists(file));
        Debug.Assert(Path.GetExtension(file).ToLower() == AssetFileExtension);

        try
        {
            byte[] data = null;
            using (var reader = new BinaryReader(File.Open(file, FileMode.Open, FileAccess.Read)))
            {
                ReadAssetFileHeader(reader);
                ImportSettings.FromBinary(reader);
                int dataLength = reader.ReadInt32();
                Debug.Assert(dataLength > 0);
                data = reader.ReadBytes(dataLength);
            }

            Debug.Assert(data?.Length > 0);
            Skeletons.Clear();

            using (var reader = new BinaryReader(new MemoryStream(data)))
            {
                LODGroup lodGroup = new() { Name = reader.ReadString() };
                var lodGroupCount = reader.ReadInt32();

                for (int i = 0; i < lodGroupCount; ++i)
                {
                    var lod = BinaryToLOD(reader);
                    lodGroup.LODs.Add(lod);

                    var skeletons = lod.Meshes
                        .Select(static m => m.Skeleton)
                        .Where(static s => s != null && s.Guid != Guid.Empty)
                        .Distinct().ToList();
                    Debug.Assert(skeletons.Count < 2); // 0 or 1 skeleton per LOD
                    skeletons.ForEach(s =>
                    {
                        if (!Skeletons.Any(sk => sk.Guid == s.Guid))
                        {
                            var skeleton = AssetRegistry.GetAssetInfo(s.Guid);
                            if (skeleton != null && skeleton.Type == AssetType.Skeleton)
                            {
                                Skeletons.Add(skeleton);
                            }
                        }
                    });
                }

                _lodGroups.Clear();
                _lodGroups.Add(lodGroup);
            }

            FullPath = file;
            // For Testing. Remove later!
            //PackForEngine();
            // For Testing. Remove later!

            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
            Logger.Log(MessageType.Error, $"Failed to load geometry asset from file: {file}\n{ex.Message}");
        }

        return false;
    }

    public override IEnumerable<string> Save(string file)
    {
        Debug.Assert(_lodGroups.Count > 0);
        var savedFiles = new List<string>();
        if (_lodGroups.Count == 0) return savedFiles;

        var path = Path.GetDirectoryName(file) + Path.DirectorySeparatorChar;
        var fileName = Path.GetFileNameWithoutExtension(file);

        try
        {
            foreach (var lodGroup in _lodGroups)
            {
                Debug.Assert(lodGroup.LODs.Count > 0);
                // Some imported files only contain animation data
                var hasMeshData = true;
                // Use the name of most detailed LOD for file name
                var meshFileName = ContentHelper.SanitizeFileName(
                    path + fileName + ((_lodGroups.Count > 1) ? "_" + ((lodGroup.LODs.Count > 1) ? lodGroup.Name : lodGroup.LODs[0].Name) : string.Empty)) + AssetFileExtension;
                // NOTE: we have to make a different id for each new asset file, but if a geometry asset file
                //       with the same name already exists then we use its guid instead.
                Guid = TryGetAssetInfo(meshFileName) is { } info && info.Type == Type ? info.Guid : Guid.NewGuid();
                AssetFlags = (long)GeometryAssetFlags.None;
                byte[] data = null;
                using (var writer = new BinaryWriter(new MemoryStream()))
                {
                    writer.Write(lodGroup.Name);
                    writer.Write(lodGroup.LODs.Count);
                    var hashes = new List<byte>();
                    foreach (var lod in lodGroup.LODs)
                    {
                        hasMeshData = lod.Meshes.Any(static m => m.VertexCount > 0);
                        var files = TrySaveJointData(lod, meshFileName, Guid);
                        var skeleton = TryGetAssetInfo(files?.FirstOrDefault() ?? string.Empty);
                        if (skeleton != null && skeleton.Guid != Guid.Empty)
                        {
                            AssetFlags |= (long)GeometryAssetFlags.Skeletal;
                        }
                        Debug.Assert(files.Count() < 2); // 0 or 1 skeleton per LOD
                        savedFiles.AddRange(files);
                        savedFiles.AddRange(TrySaveAnimationData(meshFileName, skeleton));
                        LODToBinary(lod, skeleton?.Guid ?? Guid.Empty, writer, out var hash);
                        hashes.AddRange(hash);
                    }

                    Hash = ContentHelper.ComputeHash([.. hashes]);
                    data = (writer.BaseStream as MemoryStream).ToArray();
                    Icon = GenerateIcons(lodGroup.LODs[0])[0];
                }

                Debug.Assert(!(hasMeshData && (data == null || data.Length == 0)));

                if (hasMeshData)
                {
                    using (var writer = new BinaryWriter(File.Open(meshFileName, FileMode.Create, FileAccess.Write)))
                    {
                        WriteAssetFileHeader(writer);
                        ImportSettings.ToBinary(writer);
                        writer.Write(data.Length);
                        writer.Write(data);
                    }

                    Logger.Log(MessageType.Info, $"Saved geometry to {meshFileName}");
                    savedFiles.Add(meshFileName);
                }
            }

            FullPath = file;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
            Logger.Log(MessageType.Error, $"Failed to save geometry to {file}\n{ex.Message}");
        }

        return savedFiles;
    }

    private IEnumerable<string> TrySaveJointData(MeshLOD lod, string meshFileName, Guid meshGuid)
    {
        if (_skeletons.TryGetValue(lod, out var rawData))
        {
            var path = Path.GetDirectoryName(meshFileName) + Path.DirectorySeparatorChar;
            var fileName = Path.GetFileNameWithoutExtension(meshFileName);

            try
            {
                var skeleton = new Skeleton(rawData, meshGuid);
                var skeletonFileName = ContentHelper.SanitizeFileName($"{path}{fileName}_joints") + AssetFileExtension;
                return skeleton.Save(skeletonFileName);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
                Logger.Log(MessageType.Error, $"Failed to save skeleton asset.\n{ex.Message}");
            }
        }

        return [];
    }

    private List<string> TrySaveAnimationData(string meshFileName, AssetInfo skeleton)
    {
        var savedFiles = new List<string>();
        var path = Path.GetDirectoryName(meshFileName) + Path.DirectorySeparatorChar;
        var fileName = Path.GetFileNameWithoutExtension(meshFileName);

        foreach (var rawData in _animationClips)
        {
            try
            {
                var animation = new Animation(rawData, skeleton);
                var animationFileName = ContentHelper.SanitizeFileName($"{path}{fileName}_{animation.ClipName.Replace(' ', '_')}") + AssetFileExtension;
                savedFiles.AddRange(animation.Save(animationFileName));
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
                Logger.Log(MessageType.Error, $"Failed to save animation asset.\n{ex.Message}");
            }
        }

        return savedFiles;
    }

    /// <summary>
    /// Packs the geometry into a byte array which can be used by the engine.
    /// </summary>
    /// <returns>
    /// Returns a byte array that contains
    /// struct{
    ///     u32 lod_count,
    ///     f32 lod_thresholds[lod_count],
    ///     u32 submesh_counts[lod_count],
    ///     u32 size_of_mesh_data,
    ///     struct{
    ///         u8 positions[sizeof(f32) * 3 * vertex_count],     // sizeof(positions) must be a multiple of 4 bytes. Pad if needed.
    ///         u8 elements[elements_size * vertex_count],        // sizeof(elements) must be a multiple of 4 bytes. Pad if needed.
    ///         u8 indices[index_size * index_count],             // sizeof(indices) must be a multiple of 4 bytes. Pad if needed.
    ///     } submesh_data[total_submesh_count]
    /// 
    ///     struct{
    ///         u32 elements_size, u32 vertex_count,
    ///         u32 index_count, u32 elements_type, u32 primitive_topology
    ///      } submesh_info[total_submesh_count]
    /// } geometry;
    /// </returns>
    public override byte[] PackForEngine()
    {
        using var writer = new BinaryWriter(new MemoryStream());

        var lods = GetLODGroup().LODs;

        writer.Write(lods.Count);
        lods.ForEach(lod => writer.Write(lod.LodThreshold));
        lods.ForEach(lod => writer.Write(lod.Meshes.Count));

        var sizeOfSubmeshesPosition = writer.BaseStream.Position;
        writer.Write(0);

        lods.ForEach(lod => lod.Meshes.ForEach(mesh =>
        {
            var alignedPositionBuffer = new byte[MathUtil.AlignSizeUp(mesh.Positions.Length, 4)];
            Array.Copy(mesh.Positions, alignedPositionBuffer, mesh.Positions.Length);
            var alignedElementBuffer = new byte[MathUtil.AlignSizeUp(mesh.Elements.Length, 4)];
            Array.Copy(mesh.Elements, alignedElementBuffer, mesh.Elements.Length);
            var alignedIndexBuffer = new byte[MathUtil.AlignSizeUp(mesh.Indices.Length, 4)];
            Array.Copy(mesh.Indices, alignedIndexBuffer, mesh.Indices.Length);

            writer.Write(alignedPositionBuffer);
            writer.Write(alignedElementBuffer);
            writer.Write(alignedIndexBuffer);
        }));

        var endOfSubmeshes = writer.BaseStream.Position;
        var sizeOfSubmeshes = (int)(endOfSubmeshes - sizeOfSubmeshesPosition - sizeof(int));

        writer.BaseStream.Position = sizeOfSubmeshesPosition;
        writer.Write(sizeOfSubmeshes);
        writer.BaseStream.Position = endOfSubmeshes;

        lods.ForEach(lod => lod.Meshes.ForEach(mesh =>
        {
            writer.Write(mesh.ElementSize);
            writer.Write(mesh.VertexCount);
            writer.Write(mesh.IndexCount);
            writer.Write((int)mesh.ElementsType);
            writer.Write((int)mesh.PrimitiveTopology);
        }));

        writer.Flush();
        var data = (writer.BaseStream as MemoryStream)?.ToArray();
        Debug.Assert(data?.Length > 0);

        // For Testing. Remove later!
        //using (var fs = new FileStream(@"..\..\x64\model.model", FileMode.Create))
        //{
        //    fs.Write(data, 0, data.Length);
        //}
        // For Testing. Remove later!

        return data;
    }

    // TODO:
    //public override List<AssetInfo> GetReferencedAssets() => Skeletons;

    private static void LODToBinary(MeshLOD lod, Guid skeletonGuid, BinaryWriter writer, out byte[] hash)
    {
        writer.Write(lod.Name);
        writer.Write(lod.LodThreshold);
        writer.Write(lod.Meshes.Count);

        var meshDataBegin = writer.BaseStream.Position;

        foreach (var mesh in lod.Meshes)
        {
            writer.Write(mesh.Name);
            writer.Write(mesh.ElementSize);
            writer.Write((int)mesh.ElementsType);
            writer.Write((int)mesh.PrimitiveTopology);
            writer.Write(mesh.VertexCount);
            writer.Write(mesh.IndexSize);
            writer.Write(mesh.IndexCount);
            writer.Write(mesh.Positions);
            writer.Write(mesh.Elements);
            writer.Write(mesh.Indices);
            skeletonGuid.WriteToBinary(writer);
        }

        var meshDataSize = writer.BaseStream.Position - meshDataBegin;
        Debug.Assert(meshDataSize > 0);
        var buffer = (writer.BaseStream as MemoryStream).ToArray();
        hash = ContentHelper.ComputeHash(buffer, (int)meshDataBegin, (int)meshDataSize);
    }

    private static MeshLOD BinaryToLOD(BinaryReader reader)
    {
        var lod = new MeshLOD
        {
            Name = reader.ReadString(),
            LodThreshold = reader.ReadSingle()
        };
        var meshCount = reader.ReadInt32();

        for (int i = 0; i < meshCount; ++i)
        {
            var mesh = new Mesh()
            {
                Name = reader.ReadString(),
                ElementSize = reader.ReadInt32(),
                ElementsType = (ElementsType)reader.ReadInt32(),
                PrimitiveTopology = (PrimitiveTopology)reader.ReadInt32(),
                VertexCount = reader.ReadInt32(),
                IndexSize = reader.ReadInt32(),
                IndexCount = reader.ReadInt32()
            };

            mesh.Positions = reader.ReadBytes(Mesh.PositionSize * mesh.VertexCount);
            mesh.Elements = reader.ReadBytes(mesh.ElementSize * mesh.VertexCount);
            mesh.Indices = reader.ReadBytes(mesh.IndexSize * mesh.IndexCount);
            var skeletonGuid = Guid.ReadFromBinary(reader);
            mesh.Skeleton = AssetRegistry.GetAssetInfo(skeletonGuid);
            lod.Meshes.Add(mesh);
        }

        return lod;
    }

    internal static List<byte[]> GenerateIcons(MeshLOD lod, bool createIconPerSubmesh = false)
    {
        var ready = new AutoResetEvent(false);
        var width = ContentInfo.IconWidth * 4;
        var height = width;
        var iconList = new List<byte[]>();
        var color = (Color)Application.Current.FindResource("Editor.Window.GrayColor1");

        Thread thread = new(() =>
        {
            // Set up Dispatcher exception handling
            Dispatcher.CurrentDispatcher.UnhandledException += (s, e) =>
                Debug.WriteLine($"Dispatcher Exception: {e.Exception.Message}");

            // Create our context, and install it:
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(
                    Dispatcher.CurrentDispatcher));

            // Perform all UI operations on the Dispatcher
            Dispatcher.CurrentDispatcher.Invoke(() =>
            {
                try
                {
                    // NOTE: it's not good practice to use a WPF control (view) in the ViewModel.
                    //       But we need to make an exception for this case, for as long as we don't
                    //       have a graphics renderer that we can use for screenshots.
                    GeometryView view = new()
                    {
                        Background = new SolidColorBrush(color),
                        DataContext = new MeshRenderer(lod, null, null),
                        Width = width,
                        Height = height,
                    };

                    for (int i = createIconPerSubmesh ? 0 : -1; i < lod.Meshes.Count; ++i)
                    {
                        view.SetGeometry(i);
                        view.Measure(new Size(width, height));
                        view.Arrange(new Rect(0, 0, width, height));
                        view.UpdateLayout();
                        // Create an image that's 4x larger, so it's softened when it's scaled down.
                        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Default);
                        bmp.Render(view);
                        iconList.Add(BitmapHelper.CreateThumbnail(bmp, ContentInfo.IconWidth, ContentInfo.IconWidth));
                        if (i == -1) break;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Render Exception: {ex.Message}\nStackTrace: {ex.StackTrace}");
                    throw;
                }
                finally
                {
                    ready.Set();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });

            Dispatcher.Run();
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        ready.WaitOne();
        thread.Join();

        return iconList;
    }

    private static void GenerateAndSetIcons(List<MeshInfo> meshes, MeshLOD lod)
    {
        var iconList = GenerateIcons(lod, true);
        var index = 0;
        meshes.ForEach(mesh => mesh.Icon = iconList[index++]);
    }

    public override GeometryMetadata GetMetadata()
    {
        var lodGroup = GetLODGroup();
        if (lodGroup == null) return new() { LODs = [] };
        var lods = new List<LodInfo>();

        foreach (var lod in lodGroup.LODs)
        {
            LodInfo lodInfo = new() { Name = lod.Name, Threshold = lod.LodThreshold, Meshes = [] };
            lods.Add(lodInfo);

            foreach (var mesh in lod.Meshes)
            {
                MeshInfo meshInfo = new()
                {
                    Name = mesh.Name,
                    Icon = Icon,
                    IndexCount = mesh.IndexCount,
                    TriangleCount = mesh.IndexCount / 3,
                    VertexCount = mesh.VertexCount
                };

                lodInfo.Meshes.Add(meshInfo);
            }
            _ = Task.Run(() => GenerateAndSetIcons(lodInfo.Meshes, lod));
        }

        return new() { Name = lodGroup.Name, LODs = lods };
    }

    public Geometry() : base(AssetType.Mesh) { }

    public Geometry(IAssetImportSettings importSettings) : this()
    {
        Debug.Assert(importSettings is GeometryImportSettings);
        ImportSettings = (GeometryImportSettings)importSettings;
    }

    public Geometry(AssetInfo assetInfo) : this()
    {
        Debug.Assert(assetInfo != null && assetInfo.Guid != Guid.Empty);
        Debug.Assert(File.Exists(assetInfo.FullPath) && assetInfo.Type == Type);
        Load(assetInfo.FullPath);
    }
}
