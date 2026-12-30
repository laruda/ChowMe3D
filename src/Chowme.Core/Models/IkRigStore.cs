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
    /// <summary>Keyed world targets per frame (frame to target position). Outside the first and last key the
    /// limb is free and its handle follows the animation.</summary>
    public Dictionary<int, float[]> TargetKeys { get; set; } = new();
    /// <summary>Maximum IK stretch of the limb bones (0 = no stretch, 1 = up to double length).</summary>
    public float StretchMax { get; set; }
    /// <summary>Maximum compression of the limb bones with volume preservation (0 = no compression, 0.6 = 60 %).</summary>
    public float CompressMax { get; set; }
    /// <summary>Part of the limb roll that is spread along the bones (twist share, 0 to 0.5).</summary>
    public float TwistShare { get; set; }
    /// <summary>Roll the foot from heel to toe when the IK target rises or sinks.</summary>
    public bool FootRoll { get; set; }
    /// <summary>Follow the root motion of the clip on IK targets.</summary>
    public bool FollowRootMotion { get; set; }
    /// <summary>Node name of the toe bone used by foot roll (empty = automatic).</summary>
    public string ToeBone { get; set; } = "";
    public int ChainLengthOverride { get; set; }
    public string PoleBone { get; set; } = "";
    public bool TargetFollowsBody { get; set; }
    public string TargetAnchor { get; set; } = "";
    public float[] TargetLocal { get; set; } = new float[3];
    public bool AvoidCollision { get; set; }
    public float SoftLimitDeg { get; set; }
    public bool HasGroundPlane { get; set; }
    public float GroundY { get; set; }
    public bool HasEndOrientation { get; set; }
    public float[] EndOrientation { get; set; } = new float[4];
    public float EndOrientationWeight { get; set; } = 1f;
    public float ClavicleAssist { get; set; }
    public float ClavicleThreshold { get; set; } = 0.85f;
    public float HipCompensation { get; set; }
    // Professional IK tools: spline, grab, aim/roll, numeric pole, ground planes, mesh avoidance and curves.
    public bool UseSpline { get; set; }
    public float[][] SplinePoints { get; set; } = Array.Empty<float[]>();
    public bool SplineStretch { get; set; }
    public int SplineBones { get; set; } = 4;
    public bool HasGrab { get; set; }
    public string GrabBone { get; set; } = "";
    public float[] GrabLocal { get; set; } = new float[3];
    public bool GrabOrientation { get; set; }
    public float[] GrabRotation { get; set; } = new float[4] { 0f, 0f, 0f, 1f };
    public bool AvoidMeshCollision { get; set; }
    public bool UsePoleNumeric { get; set; }
    public float PoleAngleDeg { get; set; }
    public float PoleDistance { get; set; }
    public bool AutoGroundPlane { get; set; }
    public int GroundPlaneIndex { get; set; } = -1;
    public bool HasAim { get; set; }
    public float[] AimTarget { get; set; } = new float[3];
    public float AimWeight { get; set; } = 1f;
    public float RollDeg { get; set; }
    public bool FootPlant { get; set; }
    public List<IkCurveKeyRecord> BlendCurve { get; set; } = new();
    public List<IkStretchKeyRecord> StretchKeys { get; set; } = new();
}

/// <summary>Saved key of an IK blend curve: frame, value, mode and handle slopes.</summary>
public sealed class IkCurveKeyRecord
{
    public int Frame { get; set; }
    public float Value { get; set; } = 1f;
    public int Mode { get; set; }
    public float InTangent { get; set; }
    public float OutTangent { get; set; }
}

/// <summary>Saved key of the stretch curve of a limb.</summary>
public sealed class IkStretchKeyRecord
{
    public int Frame { get; set; }
    public float Value { get; set; }
}

/// <summary>Saved editor constraint (Copy Rotation, Damped Track, Locked Track, Child Of).</summary>
public sealed class IkConstraintRecord
{
    public int Kind { get; set; }
    public string Bone { get; set; } = "";
    public string TargetBone { get; set; } = "";
    public float Weight { get; set; } = 1f;
    public bool Enabled { get; set; } = true;
    public Dictionary<int, float> WeightKeys { get; set; } = new();
    public bool HasChildOffset { get; set; }
    public float[] ChildOffsetPosition { get; set; } = new float[3];
    public float[] ChildOffsetRotation { get; set; } = new float[4] { 0f, 0f, 0f, 1f };
}

/// <summary>Saved local Euler joint limit (degrees) of one bone.</summary>
public sealed class IkJointLimitRecord
{
    public string Bone { get; set; } = "";
    public float[] MinDegrees { get; set; } = new float[3];
    public float[] MaxDegrees { get; set; } = new float[3];
    /// <summary>Hinge axis of the bone: -1 free, 0 X, 1 Y, 2 Z.</summary>
    public int HingeAxis { get; set; } = -1;
}

/// <summary>Persistent IK rig of one model clip: limb targets (feet, hands) and joint limits.</summary>
public sealed class IkRigRecord
{
    public List<IkRigLimbRecord> Limbs { get; set; } = new();
    public List<IkJointLimitRecord> Limits { get; set; } = new();
    public List<IkConstraintRecord> Constraints { get; set; } = new();
    public List<float> GroundPlanes { get; set; } = new();
    public int Iterations { get; set; } = 24;
    public float Tolerance { get; set; } = 0.0005f;
    /// <summary>Search tags of an IK pose library entry (space separated).</summary>
    public string Tags { get; set; } = "";
    /// <summary>Base64 PNG thumbnail of an IK pose library entry.</summary>
    public string Thumbnail { get; set; } = "";
    /// <summary>Swing-twist limits per bone (bone, swing deg, twist min deg, twist max deg).</summary>
    public List<IkSwingTwistRecord> SwingTwists { get; set; } = new();
}

/// <summary>Saved swing-twist limit of one bone.</summary>
public sealed class IkSwingTwistRecord
{
    public string Bone { get; set; } = "";
    public float SwingDeg { get; set; }
    public float TwistMinDeg { get; set; } = -180f;
    public float TwistMaxDeg { get; set; } = 180f;
}

/// <summary>Stores IK limb targets and joint limits per model and clip in a small JSON file (bones are saved
/// by name so the records survive model reloads).</summary>
public sealed class IkRigStore
{
    private sealed class FileDto
    {
        public Dictionary<string, IkRigRecord> Records { get; set; } = new();
        public Dictionary<string, IkRigRecord> Presets { get; set; } = new();
    }

    private readonly string _path;
    private readonly Dictionary<string, IkRigRecord> _records = new();
    private readonly Dictionary<string, IkRigRecord> _presets = new();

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
            _presets.Clear();
            if (dto.Presets != null)
                foreach (var pair in dto.Presets)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null) continue;
                    _presets[pair.Key] = pair.Value;
                }
        }
        catch (Exception)
        {
            // A broken file must not block the editor: start with an empty list.
            _records.Clear();
            _presets.Clear();
        }
    }

    public void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_path, JsonSerializer.Serialize(new FileDto { Records = _records, Presets = _presets }, new JsonSerializerOptions { WriteIndented = true }));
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

    /// <summary>Named IK rig presets that can be reused across models (bones are matched by name).</summary>
    public IReadOnlyList<string> PresetNames => _presets.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase).ToList();

    public IkRigRecord? FindPreset(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return _presets.TryGetValue(name, out var record) ? record : null;
    }

    public void SavePreset(string name, IkRigRecord record, string? tags = null, string? thumbnail = null)
    {
        if (string.IsNullOrWhiteSpace(name) || record == null) return;
        if (tags != null) record.Tags = tags;
        if (thumbnail != null) record.Thumbnail = thumbnail;
        if (record.Limbs.Count == 0 && record.Limits.Count == 0 && record.Constraints.Count == 0) _presets.Remove(name.Trim());
        else _presets[name.Trim()] = record;
        Save();
    }

    /// <summary>IK pose library entries whose name, tags or limb bones contain the search text.</summary>
    public IReadOnlyList<string> SearchPresets(string? query)
    {
        string q = (query ?? "").Trim();
        if (q.Length == 0) return PresetNames;
        var result = new List<string>();
        foreach (var pair in _presets.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            bool hit = pair.Key.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || (pair.Value.Tags ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase);
            if (!hit)
            {
                foreach (var limb in pair.Value.Limbs)
                    if (!string.IsNullOrEmpty(limb.Bone) && limb.Bone.Contains(q, StringComparison.OrdinalIgnoreCase)) { hit = true; break; }
            }
            if (hit) result.Add(pair.Key);
        }
        return result;
    }

    public void RemovePreset(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        if (_presets.Remove(name)) Save();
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
