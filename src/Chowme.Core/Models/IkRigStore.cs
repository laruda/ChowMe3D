using System.IO;
using System.Numerics;
using System.Text.Json;

namespace Chowme.Core;

/// <summary>Saved IK target of one limb (foot or hand) of a model clip.</summary>
public sealed class IkRigLimbRecord
{
    public string Bone { get; set; } = "";
    public float[] Target { get; set; } = new float[3];
    public bool HasPole { get; set; }
    public float[] Pole { get; set; } = new float[3];
    /// <summary>True when the pole moves with the limb body bone (see PoleAnchor).</summary>
    public bool PoleFollowsBody { get; set; }
    public string PoleAnchor { get; set; } = "";
    public float[] PoleLocal { get; set; } = new float[3];
    public float Blend { get; set; } = 1f;
    public Dictionary<int, float> BlendKeys { get; set; } = new();
}

/// <summary>Saved local Euler joint limit (degrees) of one bone.</summary>
public sealed class IkJointLimitRecord
{
    public string Bone { get; set; } = "";
    public float[] MinDegrees { get; set; } = new float[3];
    public float[] MaxDegrees { get; set; } = new float[3];
}

/// <summary>Persistent IK rig of one model clip: limb targets (feet, hands) and joint limits.</summary>
public sealed class IkRigRecord
{
    public List<IkRigLimbRecord> Limbs { get; set; } = new();
    public List<IkJointLimitRecord> Limits { get; set; } = new();
}

/// <summary>Stores IK limb targets and joint limits per model and clip in a small JSON file (bones are saved
/// by name so the records survive model reloads).</summary>
public sealed class IkRigStore
{
    private sealed class FileDto
    {
        public Dictionary<string, IkRigRecord> Records { get; set; } = new();
    }

    private readonly string _path;
    private readonly Dictionary<string, IkRigRecord> _records = new();

    public string FilePath => _path;

    public IkRigStore(string path)
    {
        _path = path;
        Load();
    }

    public void Load()
    {
        _records.Clear();
        try
        {
            if (!File.Exists(_path)) return;
            var dto = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(_path));
            if (dto?.Records == null) return;
            foreach (var pair in dto.Records)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null) continue;
                _records[pair.Key] = pair.Value;
            }
        }
        catch (Exception)
        {
            // A broken file must not block the editor: start with an empty list.
            _records.Clear();
        }
    }

    public void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_path, JsonSerializer.Serialize(new FileDto { Records = _records }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // Saving the rig preset is best effort and must never break the edit session.
        }
    }

    public IkRigRecord? Find(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        return _records.TryGetValue(key, out var record) ? record : null;
    }

    public void SaveRecord(string key, IkRigRecord record)
    {
        if (string.IsNullOrWhiteSpace(key) || record == null) return;
        if (record.Limbs.Count == 0 && record.Limits.Count == 0) _records.Remove(key);
        else _records[key] = record;
        Save();
    }

    public void Remove(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        if (_records.Remove(key)) Save();
    }

    public static float[] ToArray(Vector3 v) => new[] { v.X, v.Y, v.Z };

    public static float[]? ToArrayOrNull(Vector3? v) => v is Vector3 value ? ToArray(value) : null;

    public static bool TryToVector(float[]? values, out Vector3 v)
    {
        v = default;
        if (values == null || values.Length < 3) return false;
        if (!float.IsFinite(values[0]) || !float.IsFinite(values[1]) || !float.IsFinite(values[2])) return false;
        v = new Vector3(values[0], values[1], values[2]);
        return true;
    }
}
