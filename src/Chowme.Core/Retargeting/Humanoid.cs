using System.Globalization;
using System.Text;

namespace Chowme.Core;

/// <summary>Standard humanoid bones used for retargeting animations from one rig to another.</summary>
public enum HumanBoneId
{
    Hips,
    Spine,
    Chest,
    UpperChest,
    Neck,
    Head,
    LeftShoulder,
    LeftUpperArm,
    LeftLowerArm,
    LeftHand,
    RightShoulder,
    RightUpperArm,
    RightLowerArm,
    RightHand,
    LeftUpperLeg,
    LeftLowerLeg,
    LeftFoot,
    LeftToes,
    RightUpperLeg,
    RightLowerLeg,
    RightFoot,
    RightToes,
    LeftThumbProximal,
    LeftThumbIntermediate,
    LeftThumbDistal,
    LeftIndexProximal,
    LeftIndexIntermediate,
    LeftIndexDistal,
    LeftMiddleProximal,
    LeftMiddleIntermediate,
    LeftMiddleDistal,
    LeftRingProximal,
    LeftRingIntermediate,
    LeftRingDistal,
    LeftLittleProximal,
    LeftLittleIntermediate,
    LeftLittleDistal,
    RightThumbProximal,
    RightThumbIntermediate,
    RightThumbDistal,
    RightIndexProximal,
    RightIndexIntermediate,
    RightIndexDistal,
    RightMiddleProximal,
    RightMiddleIntermediate,
    RightMiddleDistal,
    RightRingProximal,
    RightRingIntermediate,
    RightRingDistal,
    RightLittleProximal,
    RightLittleIntermediate,
    RightLittleDistal
}

/// <summary>One humanoid bone slot with its localization key.</summary>
public sealed record HumanBoneDef(HumanBoneId Id, string NameKey);

/// <summary>Finds humanoid bones in a model by common rig naming conventions in English, Spanish and Japanese (Mixamo, VRM, PMX, Rigify, generic).</summary>
public static class HumanoidRigDetector
{
    public static readonly HumanBoneDef[] AllBones =
    {
        new(HumanBoneId.Hips, "yoink.bone.hips"),
        new(HumanBoneId.Spine, "yoink.bone.spine"),
        new(HumanBoneId.Chest, "yoink.bone.chest"),
        new(HumanBoneId.UpperChest, "yoink.bone.upperchest"),
        new(HumanBoneId.Neck, "yoink.bone.neck"),
        new(HumanBoneId.Head, "yoink.bone.head"),
        new(HumanBoneId.LeftShoulder, "yoink.bone.leftshoulder"),
        new(HumanBoneId.LeftUpperArm, "yoink.bone.leftupperarm"),
        new(HumanBoneId.LeftLowerArm, "yoink.bone.leftlowerarm"),
        new(HumanBoneId.LeftHand, "yoink.bone.lefthand"),
        new(HumanBoneId.RightShoulder, "yoink.bone.rightshoulder"),
        new(HumanBoneId.RightUpperArm, "yoink.bone.rightupperarm"),
        new(HumanBoneId.RightLowerArm, "yoink.bone.rightlowerarm"),
        new(HumanBoneId.RightHand, "yoink.bone.righthand"),
        new(HumanBoneId.LeftUpperLeg, "yoink.bone.leftupperleg"),
        new(HumanBoneId.LeftLowerLeg, "yoink.bone.leftlowerleg"),
        new(HumanBoneId.LeftFoot, "yoink.bone.leftfoot"),
        new(HumanBoneId.LeftToes, "yoink.bone.lefttoes"),
        new(HumanBoneId.RightUpperLeg, "yoink.bone.rightupperleg"),
        new(HumanBoneId.RightLowerLeg, "yoink.bone.rightlowerleg"),
        new(HumanBoneId.RightFoot, "yoink.bone.rightfoot"),
        new(HumanBoneId.RightToes, "yoink.bone.righttoes"),
        new(HumanBoneId.LeftThumbProximal, "yoink.bone.leftthumbproximal"),
        new(HumanBoneId.LeftThumbIntermediate, "yoink.bone.leftthumbintermediate"),
        new(HumanBoneId.LeftThumbDistal, "yoink.bone.leftthumbdistal"),
        new(HumanBoneId.LeftIndexProximal, "yoink.bone.leftindexproximal"),
        new(HumanBoneId.LeftIndexIntermediate, "yoink.bone.leftindexintermediate"),
        new(HumanBoneId.LeftIndexDistal, "yoink.bone.leftindexdistal"),
        new(HumanBoneId.LeftMiddleProximal, "yoink.bone.leftmiddleproximal"),
        new(HumanBoneId.LeftMiddleIntermediate, "yoink.bone.leftmiddleintermediate"),
        new(HumanBoneId.LeftMiddleDistal, "yoink.bone.leftmiddledistal"),
        new(HumanBoneId.LeftRingProximal, "yoink.bone.leftringproximal"),
        new(HumanBoneId.LeftRingIntermediate, "yoink.bone.leftringintermediate"),
        new(HumanBoneId.LeftRingDistal, "yoink.bone.leftringdistal"),
        new(HumanBoneId.LeftLittleProximal, "yoink.bone.leftlittleproximal"),
        new(HumanBoneId.LeftLittleIntermediate, "yoink.bone.leftlittleintermediate"),
        new(HumanBoneId.LeftLittleDistal, "yoink.bone.leftlittledistal"),
        new(HumanBoneId.RightThumbProximal, "yoink.bone.rightthumbproximal"),
        new(HumanBoneId.RightThumbIntermediate, "yoink.bone.rightthumbintermediate"),
        new(HumanBoneId.RightThumbDistal, "yoink.bone.rightthumbdistal"),
        new(HumanBoneId.RightIndexProximal, "yoink.bone.rightindexproximal"),
        new(HumanBoneId.RightIndexIntermediate, "yoink.bone.rightindexintermediate"),
        new(HumanBoneId.RightIndexDistal, "yoink.bone.rightindexdistal"),
        new(HumanBoneId.RightMiddleProximal, "yoink.bone.rightmiddleproximal"),
        new(HumanBoneId.RightMiddleIntermediate, "yoink.bone.rightmiddleintermediate"),
        new(HumanBoneId.RightMiddleDistal, "yoink.bone.rightmiddledistal"),
        new(HumanBoneId.RightRingProximal, "yoink.bone.rightringproximal"),
        new(HumanBoneId.RightRingIntermediate, "yoink.bone.rightringintermediate"),
        new(HumanBoneId.RightRingDistal, "yoink.bone.rightringdistal"),
        new(HumanBoneId.RightLittleProximal, "yoink.bone.rightlittleproximal"),
        new(HumanBoneId.RightLittleIntermediate, "yoink.bone.rightlittleintermediate"),
        new(HumanBoneId.RightLittleDistal, "yoink.bone.rightlittledistal")
    };

    // Aliases are checked in order. Sided bones accept left/right in several languages and L/R suffixes.
    private static readonly (HumanBoneId Id, bool Sided, string[] Aliases)[] BaseRules =
    {
        (HumanBoneId.Hips, false, new[] { "hips", "hip", "pelvis", "waist", "caderas", "cadera", "cintura", "pelvico", "下半身", "腰", "骨盤", "こし" }),
        (HumanBoneId.Spine, false, new[] { "spine", "torso", "columna", "columnavertebral", "espina", "espalda", "上半身", "背骨", "せぼね", "脊椎", "背中" }),
        (HumanBoneId.Chest, false, new[] { "spine1", "chest", "pecho", "torax", "上半身2", "胸", "むね" }),
        (HumanBoneId.UpperChest, false, new[] { "spine2", "spine3", "upperchest", "chest2", "chestupper", "pechoalto", "pechosuperior", "上半身3", "上胸", "胸上" }),
        (HumanBoneId.Neck, false, new[] { "neck", "cuello", "cerviz", "首", "くび", "頸", "頸部" }),
        (HumanBoneId.Head, false, new[] { "head", "cabeza", "craneo", "頭", "あたま", "頭部", "ヘッド" }),
        (HumanBoneId.LeftShoulder, true, new[] { "shoulder", "collar", "clavicle", "hombro", "clavicula", "肩", "鎖骨" }),
        (HumanBoneId.LeftUpperArm, true, new[] { "upperarm", "uparm", "arm", "armupper", "brazo", "brazosuperior", "brazoup", "上腕", "腕", "うわうで", "にのうで" }),
        (HumanBoneId.LeftLowerArm, true, new[] { "lowerarm", "forearm", "loarm", "elbow", "antebrazo", "brazobajo", "brazolower", "codo", "前腕", "下腕", "ひじ", "肘", "まえうで" }),
        (HumanBoneId.LeftHand, true, new[] { "hand", "wrist", "mano", "muneca", "手首", "手", "てくび", "リスト", "ハンド" }),
        (HumanBoneId.RightShoulder, true, new[] { "shoulder", "collar", "clavicle", "hombro", "clavicula", "肩", "鎖骨" }),
        (HumanBoneId.RightUpperArm, true, new[] { "upperarm", "uparm", "arm", "armupper", "brazo", "brazosuperior", "brazoup", "上腕", "腕", "うわうで", "にのうで" }),
        (HumanBoneId.RightLowerArm, true, new[] { "lowerarm", "forearm", "loarm", "elbow", "antebrazo", "brazobajo", "brazolower", "codo", "前腕", "下腕", "ひじ", "肘", "まえうで" }),
        (HumanBoneId.RightHand, true, new[] { "hand", "wrist", "mano", "muneca", "手首", "手", "てくび", "リスト", "ハンド" }),
        (HumanBoneId.LeftUpperLeg, true, new[] { "upperleg", "upleg", "thigh", "muslo", "脚", "足", "太もも", "ふともも", "もも", "腿" }),
        (HumanBoneId.LeftLowerLeg, true, new[] { "lowerleg", "shin", "calf", "knee", "rodilla", "espinilla", "pantorrilla", "下腿", "ひざ", "膝", "すね", "ふくらはぎ", "脛" }),
        (HumanBoneId.LeftFoot, true, new[] { "foot", "ankle", "pie", "tobillo", "足首", "足", "あしくび" }),
        (HumanBoneId.LeftToes, true, new[] { "toe", "toes", "toebase", "toetip", "dedos", "dedosdelpie", "dedospie", "punta", "punteradelpie", "puntera", "つま先", "足先", "つまさき", "爪先" }),
        (HumanBoneId.RightUpperLeg, true, new[] { "upperleg", "upleg", "thigh", "muslo", "脚", "足", "太もも", "ふともも", "もも", "腿" }),
        (HumanBoneId.RightLowerLeg, true, new[] { "lowerleg", "shin", "calf", "knee", "rodilla", "espinilla", "pantorrilla", "下腿", "ひざ", "膝", "すね", "ふくらはぎ", "脛" }),
        (HumanBoneId.RightFoot, true, new[] { "foot", "ankle", "pie", "tobillo", "足首", "足", "あしくび" }),
        (HumanBoneId.RightToes, true, new[] { "toe", "toes", "toebase", "toetip", "dedos", "dedosdelpie", "dedospie", "punta", "punteradelpie", "puntera", "つま先", "足先", "つまさき", "爪先" })
    };

    private static readonly (HumanBoneId Id, bool Sided, string[] Aliases)[] Rules = BaseRules.Concat(BuildFingerRules()).ToArray();

    /// <summary>Finger bones (5 fingers x 3 segments x 2 hands) with aliases for Mixamo, VRM, MMD, Biped, Rigify, Spanish and Japanese names.</summary>
    private static IEnumerable<(HumanBoneId Id, bool Sided, string[] Aliases)> BuildFingerRules()
    {
        string[] fingers = { "thumb", "index", "middle", "ring", "little" };
        string[][] enNames =
        {
            new[] { "thumb", "handthumb" },
            new[] { "index", "indexfinger", "handindex", "findex" },
            new[] { "middle", "middlefinger", "handmiddle", "fmiddle" },
            new[] { "ring", "ringfinger", "handring", "fring" },
            new[] { "little", "littlefinger", "pinky", "pinkie", "handlittle", "handpinky", "flittle", "fpinky" }
        };
        string[][] esNames =
        {
            new[] { "pulgar" },
            new[] { "indice" },
            new[] { "medio", "dedomedio", "corazon" },
            new[] { "anular" },
            new[] { "menique" }
        };
        string[][] jaNames =
        {
            new[] { "親指" },
            new[] { "人指", "人差し指" },
            new[] { "中指" },
            new[] { "薬指" },
            new[] { "小指" }
        };
        string[][] enSeg =
        {
            new[] { "proximal", "metacarpal", "base", "1", "01", "a" },
            new[] { "intermediate", "middle", "2", "02", "b" },
            new[] { "distal", "tip", "3", "03", "c" }
        };
        string[][] esSeg =
        {
            new[] { "1", "proximal", "base" },
            new[] { "2", "intermedio", "medio" },
            new[] { "3", "distal", "punta" }
        };
        string[] segNames = { "Proximal", "Intermediate", "Distal" };
        string[] sides = { "Left", "Right" };
        for (int f = 0; f < fingers.Length; f++)
        {
            for (int seg = 0; seg < 3; seg++)
            {
                var aliases = new List<string>();
                foreach (string n in enNames[f])
                    foreach (string s in enSeg[seg]) aliases.Add(n + s);
                if (seg == 0)
                {
                    aliases.AddRange(enNames[f]);
                    aliases.AddRange(esNames[f]);
                    aliases.AddRange(jaNames[f]);
                }
                foreach (string n in esNames[f])
                    foreach (string s in esSeg[seg]) aliases.Add(n + s);
                // MMD: thumb uses 0/1/2, the other fingers use 1/2/3; the tip bone ends with 先.
                int mmd = seg + (f == 0 ? 0 : 1);
                foreach (string n in jaNames[f])
                {
                    aliases.Add(n + mmd);
                    if (seg == 2) aliases.Add(n + "先");
                }
                // Biped: Finger0/Finger01/Finger02 (thumb), Finger1/Finger11/Finger12 (index), ...
                aliases.Add(seg == 0 ? $"finger{f}" : $"finger{f}{seg}");
                string[] aliasArray = aliases.Distinct().ToArray();
                string cap = char.ToUpperInvariant(fingers[f][0]) + fingers[f][1..];
                yield return ((HumanBoneId)Enum.Parse(typeof(HumanBoneId), sides[0] + cap + segNames[seg]), true, aliasArray);
                yield return ((HumanBoneId)Enum.Parse(typeof(HumanBoneId), sides[1] + cap + segNames[seg]), true, aliasArray);
            }
        }
    }

    // "leg" and "pierna" are resolved separately (ambiguous thigh/shin names) but still take side markers.
    private static readonly HashSet<string> SidedCores = Rules
        .Where(r => r.Sided)
        .SelectMany(r => r.Aliases)
        .Concat(new[] { "leg", "pierna" })
        .ToHashSet(StringComparer.Ordinal);

    private static readonly HashSet<string> KnownAliases = Rules
        .SelectMany(r => r.Aliases)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>Aliases used to detect the bone, in matching order.</summary>
    public static IReadOnlyList<string> AliasesFor(HumanBoneId bone)
    {
        foreach (var rule in Rules)
            if (rule.Id == bone) return rule.Aliases;
        return Array.Empty<string>();
    }

    private static readonly string[] RigPrefixes =
    {
        "mixamorig", "armature", "valvebiped", "bip001", "bip01", "def", "org"
    };

    private static readonly string[] FillerHeads =
    {
        "def", "bone", "bones", "sk", "skel", "skeleton", "jnt", "joint", "bn", "bnt"
    };

    private static readonly string[] IgnoredTokens =
    {
        "end", "ik", "nub", "twist", "helper", "dummy", "socket", "marker", "target", "ctrl", "control",
        "jiggle", "physics", "rigid", "collider", "constraint",
        // Japanese MMD helpers: twist bones, IK controls, dummy and operation bones.
        "捩", "制御", "操作", "ダミー", "補助"
    };

    /// <summary>Detects humanoid bones in a scene. The result maps each found bone to a node index.</summary>
    public static Dictionary<HumanBoneId, int> Detect(ModelScene scene)
    {
        var result = new Dictionary<HumanBoneId, int>();
        int n = scene.Nodes.Count;
        if (n == 0) return result;

        var side = new int[n];       // -1 left, 0 center, 1 right
        var core = new string[n];
        var usable = new bool[n];
        for (int i = 1; i < n; i++) // node 0 is the model root
        {
            var (s, c) = Split(scene.Nodes[i].Name);
            side[i] = s;
            core[i] = c;
            usable[i] = c.Length > 0 && !IsIgnored(scene.Nodes[i].Name);
        }

        // Mixamo names the upper leg "UpLeg" and the lower leg "Leg"; other rigs use "Leg" (or "Pierna"/"脚") for the upper leg.
        bool HasUpperLegToken(int wantedSide)
        {
            for (int i = 1; i < n; i++)
            {
                if (!usable[i] || side[i] != wantedSide) continue;
                if (core[i] is "upperleg" or "upleg" or "thigh" or "muslo" or "太もも" or "ふともも" or "もも" or "腿") return true;
            }
            return false;
        }
        bool hasUpperLeft = HasUpperLegToken(-1);
        bool hasUpperRight = HasUpperLegToken(1);

        var used = new HashSet<int>();
        foreach (var (id, sided, aliases) in Rules)
        {
            string idName = id.ToString();
            int wantedSide = idName.StartsWith("Left", StringComparison.Ordinal) ? -1
                : idName.StartsWith("Right", StringComparison.Ordinal) ? 1 : 0;

            int found = -1;
            int foundScore = 0;
            foreach (string alias in aliases)
            {
                for (int i = 1; i < n; i++)
                {
                    if (!usable[i] || used.Contains(i)) continue;
                    if (sided ? side[i] != wantedSide : side[i] != 0) continue;
                    int score = MatchScore(core[i], alias);
                    if (score > foundScore)
                    {
                        found = i;
                        foundScore = score;
                        if (score == 3) break;
                    }
                }
                if (foundScore == 3) break;
            }

            // Ambiguous "leg": upper leg unless the rig has a dedicated "upleg"/"thigh" bone on this side.
            if (found < 0 && sided && id is HumanBoneId.LeftUpperLeg or HumanBoneId.RightUpperLeg or HumanBoneId.LeftLowerLeg or HumanBoneId.RightLowerLeg)
            {
                bool upperToken = wantedSide < 0 ? hasUpperLeft : hasUpperRight;
                bool wantLower = id is HumanBoneId.LeftLowerLeg or HumanBoneId.RightLowerLeg;
                if (wantLower == upperToken)
                {
                    for (int i = 1; i < n; i++)
                    {
                        if (!usable[i] || used.Contains(i) || side[i] != wantedSide) continue;
                        if (core[i] is "leg" or "pierna" or "脚") { found = i; foundScore = 3; break; }
                    }
                }
            }

            if (found >= 0)
            {
                result[id] = found;
                used.Add(found);
            }
        }

        // Rigs without toe bones use the foot bone as toes.
        if (!result.ContainsKey(HumanBoneId.LeftToes) && result.TryGetValue(HumanBoneId.LeftFoot, out int leftFoot))
            result[HumanBoneId.LeftToes] = leftFoot;
        if (!result.ContainsKey(HumanBoneId.RightToes) && result.TryGetValue(HumanBoneId.RightFoot, out int rightFoot))
            result[HumanBoneId.RightToes] = rightFoot;
        return result;
    }

    private static int MatchScore(string core, string alias)
    {
        if (string.Equals(core, alias, StringComparison.Ordinal)) return 3;

        // "spine001" style names: ignore trailing digits unless the full name is itself a known alias (spine1, chest2).
        if (core.Length > alias.Length && core.StartsWith(alias, StringComparison.Ordinal) && !KnownAliases.Contains(core))
        {
            bool digitsOnly = true;
            for (int i = alias.Length; i < core.Length; i++)
                if (!char.IsDigit(core[i])) { digitsOnly = false; break; }
            if (digitsOnly) return 2;
        }

        // "DEF-spine" style names: alias at the end with a known filler head.
        if (core.Length > alias.Length && core.EndsWith(alias, StringComparison.Ordinal))
        {
            string head = core[..^alias.Length];
            foreach (string filler in FillerHeads)
                if (string.Equals(head, filler, StringComparison.Ordinal)) return 1;
        }
        return 0;
    }

    private static bool IsIgnored(string rawName)
    {
        // "+" marks extra/IK helper bones in many PMX models (左腕+, 左ひじ+).
        if (rawName.Contains('+') || rawName.Contains('＋')) return true;
        string compact = Compact(rawName);
        foreach (string token in IgnoredTokens)
            if (compact.Contains(token, StringComparison.Ordinal)) return true;
        return false;
    }

    private static string Compact(string rawName)
    {
        string name = rawName ?? "";
        int cut = name.LastIndexOfAny(new[] { ':', '|', '/' });
        if (cut >= 0 && cut + 1 < name.Length) name = (name[(cut + 1)..]);
        // FormKC folds fullwidth digits/letters used by MMD models (上半身２ -> 上半身2).
        var sb = new StringBuilder(name.Length);
        foreach (char raw in name.Normalize(NormalizationForm.FormKC).Normalize(NormalizationForm.FormD))
        {
            // Drop Latin diacritics (muñeca -> muneca) but keep Japanese dakuten (ひざ, ふくらはぎ).
            if (CharUnicodeInfo.GetUnicodeCategory(raw) == UnicodeCategory.NonSpacingMark)
            {
                if (raw >= '\u0300' && raw <= '\u036F') continue;
                sb.Append(raw);
                continue;
            }
            if (char.IsLetterOrDigit(raw)) sb.Append(char.ToLowerInvariant(raw));
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static (int Side, string Core) Split(string rawName)
    {
        string compact = Compact(rawName);

        // Strip common rig prefixes (Mixamo, Blender armatures, 3ds Max Biped, Valve).
        bool stripped = true;
        while (stripped)
        {
            stripped = false;
            foreach (string prefix in RigPrefixes)
            {
                if (compact.StartsWith(prefix, StringComparison.Ordinal) && compact.Length > prefix.Length)
                {
                    compact = compact[prefix.Length..];
                    stripped = true;
                    break;
                }
            }
        }

        // VRM: J_Bip_C_Hips, J_Bip_L_UpperArm, J_Bip_R_LowerLeg.
        if (compact.StartsWith("jbip", StringComparison.Ordinal) && compact.Length > 5)
        {
            compact = compact[4..];
            if (compact[0] is 'c' or 'l' or 'r')
            {
                char marker = compact[0];
                compact = compact[1..];
                if (marker == 'l') return (-1, compact);
                if (marker == 'r') return (1, compact);
            }
        }

        // Spanish side words inside the name: Brazo_Izquierdo, PiernaDerecha.
        if (TryStripSideWord(ref compact, "izquierd", out _)) return (-1, compact);
        if (TryStripSideWord(ref compact, "derech", out _)) return (1, compact);

        if (compact.StartsWith("left", StringComparison.Ordinal)) return (-1, compact[4..]);
        if (compact.StartsWith("right", StringComparison.Ordinal)) return (1, compact[5..]);
        if (compact.StartsWith('左')) return (-1, compact[1..]);
        if (compact.StartsWith('右')) return (1, compact[1..]);

        // Biped: "L UpperArm" after stripping "bip01" becomes "lupperarm".
        if (compact.Length > 1 && (compact[0] == 'l' || compact[0] == 'r') && IsSidedCoreToken(compact[1..]))
            return (compact[0] == 'l' ? -1 : 1, compact[1..]);

        // Blender Spanish suffixes: Brazo.I, Brazo.D (also .L/.R) and BrazoIzq / BrazoDer.
        if (compact.EndsWith("izq", StringComparison.Ordinal) && compact.Length > 3 && IsSidedCoreToken(compact[..^3]))
            return (-1, compact[..^3]);
        if (compact.EndsWith("der", StringComparison.Ordinal) && compact.Length > 3 && IsSidedCoreToken(compact[..^3]))
            return (1, compact[..^3]);
        if (compact.Length > 2)
        {
            char suffix = compact[^1];
            string prefix = compact[..^1];
            if (IsSidedCoreToken(prefix))
            {
                if (suffix is 'l' or 'i') return (-1, prefix);
                if (suffix is 'r' or 'd') return (1, prefix);
            }
        }
        return (0, compact);
    }

    /// <summary>True when the core names a sided bone, also allowing a trailing number (Toe0, Spine1 is not sided).</summary>
    private static bool IsSidedCoreToken(string core)
    {
        if (SidedCores.Contains(core)) return true;
        int end = core.Length;
        while (end > 0 && char.IsDigit(core[end - 1])) end--;
        return end > 0 && end < core.Length && SidedCores.Contains(core[..end]);
    }

    private static bool TryStripSideWord(ref string compact, string stem, out bool found)
    {
        found = false;
        int index = compact.IndexOf(stem, StringComparison.Ordinal);
        if (index < 0) return false;
        int end = index + stem.Length;
        if (end < compact.Length && compact[end] is 'a' or 'o') end++;
        string reduced = compact.Remove(index, end - index);
        if (reduced.Length == 0) return false;
        compact = reduced;
        found = true;
        return true;
    }
}
