using System.IO;
using System.Numerics;
using System.Text.Json;

namespace Chowme.Core;

/// <summary>One saved pose of the pose library.</summary>
public sealed class PoseLibraryEntry
{
    public string Name { get; set; } = "";
    public PoseData Pose { get; set; } = new();
}

/// <summary>Saved poses stored in a small JSON file (name and local bone transforms).</summary>
public sealed class PoseLibrary
{
    private sealed class FileDto
    {
        public List<EntryDto> Poses { get; set; } = new();
    }

    private sealed class EntryDto
    {
        public string Name { get; set; } = "";
        public List<BoneDto> Bones { get; set; } = new();
    }

    private sealed class BoneDto
    {
        public int Node { get; set; }
        public float[] P { get; set; } = Array.Empty<float>();
        public float[] R { get; set; } = Array.Empty<float>();
        public float[] S { get; set; } = Array.Empty<float>();
    }

    private readonly string _path;

    public string FilePath => _path;
    public List<PoseLibraryEntry> Entries { get; } = new();

    public PoseLibrary(string path)
    {
        _path = path;
        Load();
    }

    public void Load()
    {
        Entries.Clear();
        try
        {
            if (!File.Exists(_path)) return;
            var dto = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(_path));
            if (dto?.Poses == null) return;
            foreach (var entry in dto.Poses)
            {
                if (string.IsNullOrWhiteSpace(entry.Name)) continue;
                var pose = new PoseData();
                foreach (var bone in entry.Bones)
                {
                    if (bone.P.Length != 3 || bone.R.Length != 4 || bone.S.Length != 3) continue;
                    pose.Bones[bone.Node] = new BoneLocalPose
                    {
                        Position = new Vector3(bone.P[0], bone.P[1], bone.P[2]),
                        Rotation = Quaternion.Normalize(new Quaternion(bone.R[0], bone.R[1], bone.R[2], bone.R[3])),
                        Scale = new Vector3(bone.S[0], bone.S[1], bone.S[2])
                    };
                }
                Entries.Add(new PoseLibraryEntry { Name = entry.Name.Trim(), Pose = pose });
            }
        }
        catch (Exception)
        {
            // A broken library file must not block the editor: start with an empty list.
            Entries.Clear();
        }
    }

    public void Save()
    {
        var dto = new FileDto();
        foreach (var entry in Entries)
        {
            var ed = new EntryDto { Name = entry.Name };
            foreach (var (node, local) in entry.Pose.Bones)
            {
                ed.Bones.Add(new BoneDto
                {
                    Node = node,
                    P = new[] { local.Position.X, local.Position.Y, local.Position.Z },
                    R = new[] { local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W },
                    S = new[] { local.Scale.X, local.Scale.Y, local.Scale.Z }
                });
            }
            dto.Poses.Add(ed);
        }
        try
        {
            string? dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_path, JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // Keep the library in memory if the file cannot be written.
        }
    }

    public PoseLibraryEntry? Find(string name) =>
        Entries.FirstOrDefault(e => string.Equals(e.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    public bool SavePose(string name, PoseData pose)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0 || pose == null) return false;
        var existing = Find(name);
        if (existing != null) existing.Pose = pose.Clone();
        else Entries.Add(new PoseLibraryEntry { Name = name, Pose = pose.Clone() });
        Save();
        return true;
    }

    public bool Remove(string name)
    {
        var existing = Find(name);
        if (existing == null) return false;
        Entries.Remove(existing);
        Save();
        return true;
    }
}
