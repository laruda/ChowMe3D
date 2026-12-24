using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Chowme.Core;

/// <summary>
/// Small self-contained VRML 2.0 / VRML97 reader. Assimp does not include a VRML importer, so Chowme
/// interprets the common scene graph nodes (Transform, Group, Shape, IndexedFaceSet, primitives, Material,
/// ImageTexture, DEF/USE).
/// </summary>
public static class VrmlLoader
{
    private sealed class VNode
    {
        public string Type = "";
        public Dictionary<string, object?> Fields = new(StringComparer.Ordinal);
    }

    private enum TokKind { Word, Number, String, LBrace, RBrace, LBracket, RBracket, Comma, End }

    private readonly record struct Token(TokKind Kind, string Text);

    private sealed class Tokenizer
    {
        private readonly string _s;
        private int _i;
        public Tokenizer(string s) { _s = s; }

        private void SkipSpaceAndComments()
        {
            while (_i < _s.Length)
            {
                char c = _s[_i];
                if (char.IsWhiteSpace(c)) { _i++; continue; }
                if (c == '#')
                {
                    while (_i < _s.Length && _s[_i] != '\n') _i++;
                    continue;
                }
                break;
            }
        }

        public Token Next()
        {
            SkipSpaceAndComments();
            if (_i >= _s.Length) return new Token(TokKind.End, "");
            char c = _s[_i];
            switch (c)
            {
                case '{': _i++; return new Token(TokKind.LBrace, "{");
                case '}': _i++; return new Token(TokKind.RBrace, "}");
                case '[': _i++; return new Token(TokKind.LBracket, "[");
                case ']': _i++; return new Token(TokKind.RBracket, "]");
                case ',': _i++; return new Token(TokKind.Comma, ",");
            }

            if (c == '"' || c == '\'')
            {
                char quote = c;
                _i++;
                var sb = new StringBuilder();
                while (_i < _s.Length && _s[_i] != quote)
                {
                    if (_s[_i] == '\\' && _i + 1 < _s.Length)
                    {
                        _i++;
                        sb.Append(_s[_i] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => _s[_i] });
                    }
                    else sb.Append(_s[_i]);
                    _i++;
                }
                if (_i < _s.Length) _i++;
                return new Token(TokKind.String, sb.ToString());
            }

            int start = _i;
            while (_i < _s.Length)
            {
                char d = _s[_i];
                if (char.IsWhiteSpace(d) || d is '{' or '}' or '[' or ']' or ',' or '#' or '"' or '\'') break;
                _i++;
            }
            string word = _s.Substring(start, _i - start);
            if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                return new Token(TokKind.Number, word);
            return new Token(TokKind.Word, word);
        }
    }

    private sealed class Parser
    {
        private readonly Tokenizer _tz;
        private Token _cur;
        private Token _next;
        private bool _hasNext;
        private int _pos;
        private readonly Dictionary<string, VNode> _defs = new(StringComparer.Ordinal);

        public Parser(string text)
        {
            _tz = new Tokenizer(text);
            _cur = _tz.Next();
        }

        private Token PeekNext()
        {
            if (!_hasNext)
            {
                _next = _tz.Next();
                _hasNext = true;
            }
            return _next;
        }

        private Token Advance()
        {
            var prev = _cur;
            _pos++;
            if (_hasNext)
            {
                _cur = _next;
                _hasNext = false;
            }
            else
            {
                _cur = _tz.Next();
            }
            return prev;
        }

        private bool IsWord(string w) => _cur.Kind == TokKind.Word && string.Equals(_cur.Text, w, StringComparison.OrdinalIgnoreCase);

        public List<VNode> ParseDocument()
        {
            var nodes = new List<VNode>();
            while (_cur.Kind != TokKind.End)
            {
                if (_cur.Kind == TokKind.Comma) { Advance(); continue; }
                if (IsWord("PROTO") || IsWord("EXTERNPROTO"))
                {
                    // Skip unsupported prototype declarations conservatively.
                    SkipPrototype();
                    continue;
                }
                var n = ParseTopLevelNode();
                if (n != null) nodes.Add(n);
            }
            return nodes;
        }

        private void SkipPrototype()
        {
            Advance();
            int depth = 0;
            while (_cur.Kind != TokKind.End)
            {
                if (_cur.Kind == TokKind.LBracket) depth++;
                else if (_cur.Kind == TokKind.RBracket) depth = Math.Max(0, depth - 1);
                else if (_cur.Kind == TokKind.LBrace) { Advance(); depth += 1000; continue; }
                else if (_cur.Kind == TokKind.RBrace) { Advance(); depth -= 1000; if (depth <= 0) return; continue; }
                Advance();
            }
        }

        private VNode? ParseTopLevelNode() => ParseValue() as VNode;

        private object? ParseValue()
        {
            if (_cur.Kind == TokKind.LBracket)
            {
                Advance();
                var list = new List<object?>();
                while (_cur.Kind is not TokKind.RBracket and not TokKind.End)
                {
                    if (_cur.Kind == TokKind.Comma) { Advance(); continue; }
                    int before = _pos;
                    var v = ParseValue();
                    if (v != null) list.Add(v);
                    if (_pos == before) Advance();
                }
                if (_cur.Kind == TokKind.RBracket) Advance();
                return list;
            }

            if (_cur.Kind == TokKind.String) return Advance().Text;

            if (_cur.Kind == TokKind.Number)
            {
                var nums = new List<double>();
                while (_cur.Kind == TokKind.Number)
                {
                    if (double.TryParse(Advance().Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                        nums.Add(d);
                }
                return nums.ToArray();
            }

            if (_cur.Kind == TokKind.Word)
            {
                string w = _cur.Text;
                if (w.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) { Advance(); return true; }
                if (w.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) { Advance(); return false; }
                if (w.Equals("NULL", StringComparison.OrdinalIgnoreCase)) { Advance(); return null; }
                if (w.Equals("DEF", StringComparison.OrdinalIgnoreCase))
                {
                    Advance();
                    string name = _cur.Kind == TokKind.Word || _cur.Kind == TokKind.String ? Advance().Text : "";
                    var def = ParseNode();
                    if (!string.IsNullOrEmpty(name) && def != null) _defs[name] = def;
                    return def;
                }
                if (w.Equals("USE", StringComparison.OrdinalIgnoreCase))
                {
                    Advance();
                    string name = _cur.Kind == TokKind.Word || _cur.Kind == TokKind.String ? Advance().Text : "";
                    return _defs.TryGetValue(name, out var existing) ? existing : null;
                }
                if (w.Equals("ROUTE", StringComparison.OrdinalIgnoreCase))
                {
                    Advance();
                    // ROUTE a.b TO c.d: skip the next three words.
                    for (int i = 0; i < 3 && _cur.Kind != TokKind.End; i++) Advance();
                    return null;
                }
                if (w.Equals("IS", StringComparison.OrdinalIgnoreCase))
                {
                    Advance();
                    if (_cur.Kind != TokKind.End) Advance();
                    return null;
                }
                if (PeekNext().Kind == TokKind.LBrace)
                {
                    var parsed = ParseNode();
                    if (parsed != null) return parsed;
                    return null;
                }
                return Advance().Text;
            }

            if (_cur.Kind == TokKind.RBrace) return null;
            if (_cur.Kind == TokKind.End) return null;
            Advance();
            return null;
        }

        private VNode? ParseNode()
        {
            if (_cur.Kind != TokKind.Word) { Advance(); return null; }
            string type = Advance().Text;
            if (type.Equals("DEF", StringComparison.OrdinalIgnoreCase) || type.Equals("USE", StringComparison.OrdinalIgnoreCase))
                return ParseValue() as VNode;
            if (_cur.Kind != TokKind.LBrace) return null;
            Advance();

            var node = new VNode { Type = type };
            while (_cur.Kind is not TokKind.RBrace and not TokKind.End)
            {
                if (_cur.Kind == TokKind.Comma) { Advance(); continue; }
                if (_cur.Kind != TokKind.Word)
                {
                    Advance();
                    continue;
                }
                string field = Advance().Text;
                if (_cur.Kind == TokKind.RBrace) break;
                if (_cur.Kind == TokKind.Word && _cur.Text.Equals("IS", StringComparison.OrdinalIgnoreCase))
                {
                    Advance();
                    if (_cur.Kind != TokKind.End) Advance();
                    node.Fields[field] = null;
                    continue;
                }
                var value = ParseValue();
                node.Fields[field] = value;
            }
            if (_cur.Kind == TokKind.RBrace) Advance();
            return node;
        }
    }

    private sealed class Builder
    {
        public readonly ModelScene Scene = new();
        public readonly Matrix4x4 RootTransform = Matrix4x4.Identity;
        public readonly List<string> Warnings = new();
        public int ShapeCounter;
        private readonly Dictionary<string, TextureData?> _textureCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly string _baseDir;

        public Builder(string baseDir) { _baseDir = baseDir; }

        public TextureData? LoadTexture(string url)
        {
            if (_textureCache.TryGetValue(url, out var cached)) return cached;
            TextureData? td = null;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
            {
                Warnings.Add($"Remote VRML texture is not downloaded: {url}");
            }
            else
            {
                string rel = url.Replace('\\', '/');
                try { rel = Uri.UnescapeDataString(rel); } catch { /* keep */ }
                string candidate = Path.Combine(_baseDir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(candidate)) candidate = Path.Combine(_baseDir, Path.GetFileName(rel));
                if (File.Exists(candidate))
                {
                    td = TextureDecoder.TryDecodeFile(candidate, Warnings);
                }
                else Warnings.Add($"Texture not found: {url}");
            }
            _textureCache[url] = td;
            if (td != null) Scene.Textures.Add(td);
            return td;
        }

        public void AddMesh(string name, List<VertexData> worldVerts, List<uint> indices, MaterialData material, int originalVertices, int originalTriangles)
        {
            if (indices.Count == 0 || worldVerts.Count == 0) return;
            Scene.Materials.Add(material);
            var mesh = new MeshData
            {
                Name = name,
                MaterialIndex = Scene.Materials.Count - 1,
                NodeIndex = -1,
                Vertices = worldVerts.ToArray(),
                Indices = indices.ToArray(),
                WorldVertices = worldVerts.ToArray(),
                Animated = false
            };
            Scene.Meshes.Add(mesh);
        }
    }

    public static ModelScene Load(string path, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        string fullPath = Path.GetFullPath(path);
        string text;
        try { text = File.ReadAllText(fullPath); }
        catch (Exception ex) { throw new ModelLoadException($"Could not read '{Path.GetFileName(path)}': {ex.Message}", ex); }

        ct.ThrowIfCancellationRequested();
        if (text.Length == 0) throw new ModelLoadException("The VRML file is empty.");

        List<VNode> roots;
        try
        {
            roots = new Parser(text).ParseDocument();
        }
        catch (Exception ex)
        {
            throw new ModelLoadException($"Invalid VRML file: {ex.Message}", ex);
        }

        if (Environment.GetEnvironmentVariable("CHOWME_VRML_DEBUG") == "1")
            Console.Error.WriteLine("VRML roots: " + string.Join(" | ", roots.Select(r => r.Type + "{" + string.Join(",", r.Fields.Keys) + "}")));

        var builder = new Builder(Path.GetDirectoryName(fullPath) ?? "");
        builder.Scene.FilePath = fullPath;
        builder.Scene.FileName = Path.GetFileName(fullPath);
        var uiRoot = new SceneTreeNode { Name = builder.Scene.FileName, Kind = "root" };
        builder.Scene.Tree.Add(uiRoot);
        var uiGroup = new SceneTreeNode { Name = "VRML scene", Kind = "group" };
        uiRoot.Children.Add(uiGroup);

        foreach (var node in roots)
        {
            ct.ThrowIfCancellationRequested();
            ProcessNode(node, Matrix4x4.Identity, builder, uiGroup, ct);
        }

        if (builder.Scene.Meshes.Count == 0)
            throw new ModelLoadException("The VRML file contains no supported geometry (Shape / IndexedFaceSet / primitives).");

        builder.Scene.Warnings.AddRange(builder.Warnings.Distinct());
        // Geometry is already baked in world space; add an identity root node so the animator/base pose stays valid.
        builder.Scene.Nodes.Add(new NodeData { Name = builder.Scene.FileName, Parent = -1, BaseLocal = Matrix4x4.Identity });
        _ = new SceneAnimator(builder.Scene);
        builder.Scene.RecalculateBounds();
        builder.Scene.ImportSeconds = sw.Elapsed.TotalSeconds;
        return builder.Scene;
    }

    private static void ProcessNode(VNode? node, Matrix4x4 transform, Builder builder, SceneTreeNode uiParent, CancellationToken ct)
    {
        if (node == null) return;
        ct.ThrowIfCancellationRequested();
        switch (node.Type.ToUpperInvariant())
        {
            case "TRANSFORM":
            {
                var local = BuildTransform(node);
                var world = local * transform;
                var group = new SceneTreeNode { Name = "Transform", Kind = "group" };
                uiParent.Children.Add(group);
                foreach (var child in Children(node, "children")) ProcessNode(child, world, builder, group, ct);
                break;
            }
            case "GROUP":
            case "COLLISION":
            case "ANCHOR":
            case "BILLBOARD":
            {
                foreach (var child in Children(node, "children")) ProcessNode(child, transform, builder, uiParent, ct);
                break;
            }
            case "LOD":
            case "SWITCH":
            {
                var kids = Children(node, "children") ?? Children(node, "choice");
                if (kids == null) break;
                if (node.Type.Equals("SWITCH", StringComparison.OrdinalIgnoreCase))
                {
                    int which = (int)GetDouble(node, "whichChoice", 0);
                    var chosen = Children(node, "choice");
                    VNode? child = which >= 0 && which < kids.Count ? kids[which] : (chosen != null && which >= 0 && which < chosen.Count ? chosen[which] : null);
                    if (child != null) ProcessNode(child, transform, builder, uiParent, ct);
                }
                else
                {
                    var child = GetNode(node, "level", 0) ?? (kids.Count > 0 ? kids[0] : null);
                    if (child != null) ProcessNode(child, transform, builder, uiParent, ct);
                }
                break;
            }
            case "SHAPE":
                ProcessShape(node, transform, builder, uiParent);
                break;
            default:
                // Viewpoint, Background, NavigationInfo, WorldInfo, AudioClip, Script, etc. are intentionally ignored.
                break;
        }
    }

    private static VNode? GetNode(VNode node, string field, int index = 0)
    {
        if (!node.Fields.TryGetValue(field, out var v)) return null;
        if (v is VNode single) return index == 0 ? single : null;
        if (v is List<object?> list)
        {
            int n = 0;
            foreach (var item in list)
            {
                if (item is VNode vn)
                {
                    if (n == index) return vn;
                    n++;
                }
            }
        }
        return null;
    }

    private static List<VNode>? Children(VNode node, string field)
    {
        if (!node.Fields.TryGetValue(field, out var v)) return null;
        if (v is VNode single) return new List<VNode> { single };
        if (v is List<object?> list)
        {
            var res = new List<VNode>();
            foreach (var item in list) if (item is VNode vn) res.Add(vn);
            return res;
        }
        return null;
    }

    private static double[]? GetNumbers(VNode? node, string field)
    {
        if (node == null || !node.Fields.TryGetValue(field, out var v)) return null;
        if (v is double[] arr) return arr;
        if (v is double d) return new[] { d };
        if (v is List<object?> list)
        {
            var all = new List<double>();
            foreach (var item in list)
            {
                if (item is double[] row) all.AddRange(row);
                else if (item is double val) all.Add(val);
            }
            return all.Count > 0 ? all.ToArray() : null;
        }
        return null;
    }

    private static double GetDouble(VNode node, string field, double fallback)
    {
        var a = GetNumbers(node, field);
        return a is { Length: > 0 } && double.IsFinite(a[0]) ? a[0] : fallback;
    }

    private static bool GetBool(VNode node, string field, bool fallback)
    {
        if (node.Fields.TryGetValue(field, out var v) && v is bool b) return b;
        return fallback;
    }

    private static string? GetString(VNode node, string field)
    {
        if (!node.Fields.TryGetValue(field, out var v)) return null;
        if (v is string s) return s;
        if (v is List<object?> list) return list.OfType<string>().FirstOrDefault();
        return null;
    }

    private static List<string> GetStrings(VNode node, string field)
    {
        var result = new List<string>();
        if (!node.Fields.TryGetValue(field, out var v)) return result;
        if (v is string s) result.Add(s);
        else if (v is List<object?> list)
            foreach (var item in list) if (item is string str) result.Add(str);
        return result;
    }

    private static Vector3 Vec3(double[]? a, int offset, Vector3 fallback)
    {
        if (a == null || a.Length < offset + 3) return fallback;
        return new Vector3((float)a[offset], (float)a[offset + 1], (float)a[offset + 2]);
    }

    private static Matrix4x4 BuildTransform(VNode node)
    {
        var t = Vec3(GetNumbers(node, "translation"), 0, Vector3.Zero);
        var s = Vec3(GetNumbers(node, "scale"), 0, Vector3.One);
        var r = GetNumbers(node, "rotation");
        var m = Matrix4x4.CreateScale(s);
        if (r is { Length: >= 4 } && MathF.Abs((float)r[3]) > 1e-8f)
        {
            var axis = new Vector3((float)r[0], (float)r[1], (float)r[2]);
            if (axis.LengthSquared() > 1e-12f && float.IsFinite(axis.X) && float.IsFinite(axis.Y) && float.IsFinite(axis.Z))
                m = m * Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), (float)r[3]);
        }
        return m * Matrix4x4.CreateTranslation(t);
    }

    private static void ProcessShape(VNode shape, Matrix4x4 transform, Builder builder, SceneTreeNode uiParent)
    {
        var appearance = GetNode(shape, "appearance");
        var geometry = GetNode(shape, "geometry");
        if (Environment.GetEnvironmentVariable("CHOWME_VRML_DEBUG") == "1")
            Console.Error.WriteLine($"VRML shape: geometry={geometry?.Type ?? "<null>"} fields={(geometry != null ? string.Join(",", geometry.Fields.Keys) : "-")} rawType={shape.Fields.GetValueOrDefault("geometry")?.GetType().Name}");
        if (geometry == null) return;

        var material = BuildMaterial(appearance, builder);
        string name = string.IsNullOrWhiteSpace(geometry.Type) ? $"Shape {++builder.ShapeCounter}" : $"{geometry.Type} {++builder.ShapeCounter}";
        var uiMesh = new SceneTreeNode { Name = name, Kind = "mesh" };
        uiParent.Children.Add(uiMesh);

        var local = BuildGeometry(geometry, material, builder);
        if (local == null || local.Vertices.Count == 0 || local.Indices.Count == 0) return;

        bool ccw = GetBool(geometry, "ccw", true);
        var indices = local.Indices;
        if (!ccw)
        {
            for (int i = 0; i + 2 < indices.Count; i += 3)
                (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
        }

        // Transform the local geometry into world space. Normals use the inverse-transpose.
        Matrix4x4 normalMatrix = Matrix4x4.Invert(transform, out var inv) ? Matrix4x4.Transpose(inv) : transform;
        var worldVerts = new List<VertexData>(local.Vertices.Count);
        foreach (var v in local.Vertices)
        {
            var wp = Vector3.Transform(v.Position, transform);
            var wn = Vector3.TransformNormal(v.Normal, normalMatrix);
            wn = wn.LengthSquared() > 1e-12f && float.IsFinite(wn.X) && float.IsFinite(wn.Y) && float.IsFinite(wn.Z)
                ? Vector3.Normalize(wn)
                : Vector3.UnitY;
            worldVerts.Add(new VertexData(wp, wn, v.TexCoord, v.Color));
        }
        builder.AddMesh(name, worldVerts, indices, material, local.Vertices.Count, local.Indices.Count / 3);
        uiMesh.MeshIndex = builder.Scene.Meshes.Count - 1;
    }

    private static MaterialData BuildMaterial(VNode? appearance, Builder builder)
    {
        var mat = new MaterialData
        {
            Name = appearance != null ? "VRML material" : "VRML default",
            BaseColor = new Vector4(0.8f, 0.8f, 0.8f, 1f),
            Roughness = 0.7f,
            Metallic = 0f,
            DoubleSided = true
        };
        if (appearance == null) return mat;

        var materialNode = GetNode(appearance, "material");
        if (materialNode != null)
        {
            var dc = GetNumbers(materialNode, "diffuseColor");
            var baseColor = Vec3(dc, 0, new Vector3(0.8f, 0.8f, 0.8f));
            float transparency = Math.Clamp((float)GetDouble(materialNode, "transparency", 0), 0f, 1f);
            var sc = Vec3(GetNumbers(materialNode, "specularColor"), 0, Vector3.Zero);
            var ec = Vec3(GetNumbers(materialNode, "emissiveColor"), 0, Vector3.Zero);
            float shininess = Math.Clamp((float)GetDouble(materialNode, "shininess", 0.2), 0f, 1f);
            mat.BaseColor = new Vector4(Math.Clamp(baseColor.X, 0, 1), Math.Clamp(baseColor.Y, 0, 1), Math.Clamp(baseColor.Z, 0, 1), 1f - transparency);
            mat.Emissive = new Vector4(MathF.Max(0, ec.X), MathF.Max(0, ec.Y), MathF.Max(0, ec.Z), 1f);
            float exp = MathF.Max(1f, shininess * 128f);
            mat.Roughness = Math.Clamp(MathF.Sqrt(2f / (exp + 2f)), 0.08f, 1f);
            if (sc.LengthSquared() > 0.2f) mat.Metallic = 0.15f;
            if (transparency > 0.001f) mat.AlphaMode = AlphaMode.Blend;
        }

        var textureNode = GetNode(appearance, "texture");
        if (textureNode != null && textureNode.Type.Equals("ImageTexture", StringComparison.OrdinalIgnoreCase))
        {
            var urls = GetStrings(textureNode, "url");
            foreach (var url in urls)
            {
                if (string.IsNullOrWhiteSpace(url)) continue;
                var td = builder.LoadTexture(url.Trim());
                if (td != null) { mat.BaseColorTexture = td; break; }
            }
            if (mat.BaseColorTexture != null && mat.BaseColor.X + mat.BaseColor.Y + mat.BaseColor.Z < 0.05f)
                mat.BaseColor = new Vector4(1, 1, 1, mat.BaseColor.W); // black factor should not hide the texture
        }
        return mat;
    }

    private sealed class LocalGeometry
    {
        public List<VertexData> Vertices = new();
        public List<uint> Indices = new();
    }

    private static LocalGeometry? BuildGeometry(VNode geometry, MaterialData material, Builder builder)
    {
        switch (geometry.Type.ToUpperInvariant())
        {
            case "INDEXEDFACESET":
                return BuildIndexedFaceSet(geometry);
            case "BOX":
            {
                var size = Vec3(GetNumbers(geometry, "size"), 0, new Vector3(2, 2, 2));
                return BuildBox(new Vector3(MathF.Abs(size.X), MathF.Abs(size.Y), MathF.Abs(size.Z)));
            }
            case "SPHERE":
                return BuildSphere(MathF.Abs((float)GetDouble(geometry, "radius", 1)));
            case "CYLINDER":
                return BuildCylinder(MathF.Abs((float)GetDouble(geometry, "radius", 1)), MathF.Abs((float)GetDouble(geometry, "height", 2)));
            case "CONE":
                return BuildCone(MathF.Abs((float)GetDouble(geometry, "bottomRadius", 1)), MathF.Abs((float)GetDouble(geometry, "height", 2)));
            default:
                builder.Warnings.Add($"VRML geometry '{geometry.Type}' is not supported and was skipped.");
                return null;
        }
    }

    private static LocalGeometry? BuildIndexedFaceSet(VNode geometry)
    {
        var coordNode = GetNode(geometry, "coord");
        var points = GetNumbers(coordNode, "point");
        var coordIndex = GetNumbers(geometry, "coordIndex");
        if (Environment.GetEnvironmentVariable("CHOWME_VRML_DEBUG") == "1")
            Console.Error.WriteLine($"VRML IFS: coord={(coordNode != null ? string.Join(",", coordNode.Fields.Keys) : "<null>")} points={(points?.Length ?? -1)} index={(coordIndex?.Length ?? -1)}");
        if (points == null || coordIndex == null || points.Length < 3) return null;
        int pointCount = points.Length / 3;

        var texCoordNode = GetNode(geometry, "texCoord");
        var uvRaw = GetNumbers(texCoordNode, "point");
        var texCoordIndex = GetNumbers(geometry, "texCoordIndex");
        int uvCount = uvRaw != null ? uvRaw.Length / 2 : 0;

        var normalNode = GetNode(geometry, "normal");
        var normalsRaw = GetNumbers(normalNode, "vector");
        var normalIndex = GetNumbers(geometry, "normalIndex");
        int normalCount = normalsRaw != null ? normalsRaw.Length / 3 : 0;
        bool normalsPerVertex = GetBool(geometry, "normalPerVertex", true);
        bool hasPerCornerNormals = normalIndex != null && normalIndex.Length == coordIndex.Length && normalsPerVertex;
        bool hasPerVertexIndexedNormals = normalIndex != null && normalIndex.Length == coordIndex.Length && !normalsPerVertex;

        // Expand every polygon into triangles with per-corner attributes, indexing the original point arrays.
        var cornerPoint = new List<int>();
        var cornerUv = new List<int>();
        var cornerNormal = new List<int>();
        for (int i = 0; i < coordIndex.Length; i++)
        {
            if (coordIndex[i] < 0) continue;
            cornerPoint.Add((int)coordIndex[i]);
            cornerUv.Add(-1);
            cornerNormal.Add(-1);
        }
        // texCoordIndex/normalIndex arrays are parallel to coordIndex (including -1 terminators) when present.
        if (texCoordIndex != null && texCoordIndex.Length == coordIndex.Length)
        {
            int c = 0;
            for (int i = 0; i < coordIndex.Length; i++)
            {
                if (coordIndex[i] < 0) continue;
                if (texCoordIndex[i] >= 0) cornerUv[c] = (int)texCoordIndex[i];
                c++;
            }
        }
        if (normalIndex != null && normalIndex.Length == coordIndex.Length)
        {
            int c = 0;
            for (int i = 0; i < coordIndex.Length; i++)
            {
                if (coordIndex[i] < 0) continue;
                if (normalIndex[i] >= 0) cornerNormal[c] = (int)normalIndex[i];
                c++;
            }
        }

        var position = new List<Vector3>();
        for (int i = 0; i < pointCount; i++) position.Add(new Vector3((float)points[i * 3], (float)points[i * 3 + 1], (float)points[i * 3 + 2]));

        var uvs = new List<Vector2>();
        if (uvRaw != null)
        {
            for (int i = 0; i < uvCount; i++) uvs.Add(new Vector2((float)uvRaw[i * 2], (float)uvRaw[i * 2 + 1]));
        }
        var normals = new List<Vector3>();
        if (normalsRaw != null)
        {
            for (int i = 0; i < normalCount; i++) normals.Add(new Vector3((float)normalsRaw[i * 3], (float)normalsRaw[i * 3 + 1], (float)normalsRaw[i * 3 + 2]));
        }

        // Build polygons as runs of compact corner indices (the -1 terminators are not corners), then fan-triangulate.
        var triCorners = new List<(int A, int B, int C)>();
        int coordPos = 0, compactPos = 0;
        for (int i = 0; i <= coordIndex.Length; i++)
        {
            if (i == coordIndex.Length || coordIndex[i] < 0)
            {
                int count = i - coordPos;
                for (int k = 1; k + 1 < count; k++)
                    triCorners.Add((compactPos, compactPos + k, compactPos + k + 1));
                coordPos = i + 1;
                compactPos += count;
            }
        }

        // Compute smooth normals when the file provides none.
        var computed = new Vector3[pointCount];
        if (normals.Count == 0)
        {
            foreach (var t in triCorners)
            {
                int ia = cornerPoint[t.A], ib = cornerPoint[t.B], ic = cornerPoint[t.C];
                if ((uint)ia >= (uint)pointCount || (uint)ib >= (uint)pointCount || (uint)ic >= (uint)pointCount) continue;
                var n = Vector3.Cross(position[ib] - position[ia], position[ic] - position[ia]);
                computed[ia] += n; computed[ib] += n; computed[ic] += n;
            }
            for (int i = 0; i < computed.Length; i++)
                computed[i] = computed[i].LengthSquared() > 1e-12f ? Vector3.Normalize(computed[i]) : Vector3.UnitY;
        }

        var geo = new LocalGeometry();
        var vertexMap = new Dictionary<(int, int, int), int>();
        int VertexFor(int corner)
        {
            int p = cornerPoint[corner];
            int uvI = cornerUv[corner];
            int nI = cornerNormal[corner];

            // If no explicit texCoordIndex, VRML uses the point index into TextureCoordinate.
            if (uvI < 0 && texCoordIndex == null && uvCount > 0) uvI = p;
            if (uvI < 0 || uvI >= uvCount) uvI = -1;
            if (uvI >= 0 && texCoordIndex == null) { /* keep */ }

            int effectiveNormal = nI;
            if (normals.Count > 0)
            {
                if (!hasPerCornerNormals && !hasPerVertexIndexedNormals && nI < 0 && p < normals.Count) effectiveNormal = p;
                if (hasPerVertexIndexedNormals && effectiveNormal >= 0 && effectiveNormal >= normalCount) effectiveNormal = -1;
            }
            var key = (p, uvI, effectiveNormal);
            if (vertexMap.TryGetValue(key, out int existing)) return existing;

            Vector3 pos = (uint)p < (uint)pointCount ? position[p] : Vector3.Zero;
            Vector2 uv = uvI >= 0 ? new Vector2(uvs[uvI].X, 1f - uvs[uvI].Y) : Vector2.Zero;
            Vector3 nrm;
            if (normals.Count > 0 && effectiveNormal >= 0 && effectiveNormal < normalCount)
                nrm = normals[effectiveNormal].LengthSquared() > 1e-12f ? Vector3.Normalize(normals[effectiveNormal]) : computed[Math.Clamp(p, 0, pointCount - 1)];
            else
                nrm = computed[Math.Clamp(p, 0, pointCount - 1)];

            int id = geo.Vertices.Count;
            geo.Vertices.Add(new VertexData(pos, nrm, uv));
            vertexMap[key] = id;
            return id;
        }

        foreach (var t in triCorners)
        {
            int ia = cornerPoint[t.A], ib = cornerPoint[t.B], ic = cornerPoint[t.C];
            if ((uint)ia >= (uint)pointCount || (uint)ib >= (uint)pointCount || (uint)ic >= (uint)pointCount) continue;
            uint a = (uint)VertexFor(t.A), b = (uint)VertexFor(t.B), c = (uint)VertexFor(t.C);
            if (a == b || b == c || a == c) continue;
            geo.Indices.Add(a); geo.Indices.Add(b); geo.Indices.Add(c);
        }
        return geo;
    }

    private static LocalGeometry BuildBox(Vector3 size)
    {
        Vector3 h = size * 0.5f;
        var geo = new LocalGeometry();
        void Face(Vector3 origin, Vector3 u, Vector3 v, Vector3 normal)
        {
            uint b = (uint)geo.Vertices.Count;
            geo.Vertices.Add(new VertexData(origin, normal, new Vector2(0, 1)));
            geo.Vertices.Add(new VertexData(origin + u, normal, new Vector2(1, 1)));
            geo.Vertices.Add(new VertexData(origin + u + v, normal, new Vector2(1, 0)));
            geo.Vertices.Add(new VertexData(origin + v, normal, new Vector2(0, 0)));
            geo.Indices.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
        }
        Face(new Vector3(-h.X, -h.Y, h.Z), new Vector3(size.X, 0, 0), new Vector3(0, size.Y, 0), Vector3.UnitZ);
        Face(new Vector3(h.X, -h.Y, -h.Z), new Vector3(-size.X, 0, 0), new Vector3(0, size.Y, 0), -Vector3.UnitZ);
        Face(new Vector3(h.X, -h.Y, h.Z), new Vector3(0, 0, -size.Z), new Vector3(0, size.Y, 0), Vector3.UnitX);
        Face(new Vector3(-h.X, -h.Y, -h.Z), new Vector3(0, 0, size.Z), new Vector3(0, size.Y, 0), -Vector3.UnitX);
        Face(new Vector3(-h.X, h.Y, h.Z), new Vector3(size.X, 0, 0), new Vector3(0, 0, -size.Z), Vector3.UnitY);
        Face(new Vector3(-h.X, -h.Y, -h.Z), new Vector3(size.X, 0, 0), new Vector3(0, 0, size.Z), -Vector3.UnitY);
        return geo;
    }

    private static LocalGeometry BuildSphere(float radius)
    {
        const int seg = 28, rings = 18;
        var geo = new LocalGeometry();
        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            float phi = v * MathF.PI;
            for (int s = 0; s <= seg; s++)
            {
                float u = (float)s / seg;
                float theta = u * MathF.PI * 2f;
                var n = new Vector3(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
                geo.Vertices.Add(new VertexData(n * radius, n, new Vector2(u, 1f - v)));
            }
        }
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < seg; s++)
            {
                uint a = (uint)(r * (seg + 1) + s);
                uint b = a + 1;
                uint c = a + (uint)(seg + 1);
                uint d = c + 1;
                geo.Indices.AddRange(new[] { a, b, c, b, d, c });
            }
        }
        return geo;
    }

    private static LocalGeometry BuildCylinder(float radius, float height)
    {
        const int seg = 28;
        var geo = new LocalGeometry();
        float h = height * 0.5f;
        // Side
        for (int s = 0; s <= seg; s++)
        {
            float u = (float)s / seg;
            float a = u * MathF.PI * 2f;
            var n = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            geo.Vertices.Add(new VertexData(n * radius + new Vector3(0, h, 0), n, new Vector2(u, 1)));
            geo.Vertices.Add(new VertexData(n * radius + new Vector3(0, -h, 0), n, new Vector2(u, 0)));
        }
        for (int s = 0; s < seg; s++)
        {
            uint a = (uint)(s * 2);
            geo.Indices.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
        }
        // Caps
        for (int cap = 0; cap < 2; cap++)
        {
            uint center = (uint)geo.Vertices.Count;
            float y = cap == 0 ? h : -h;
            Vector3 n = cap == 0 ? Vector3.UnitY : -Vector3.UnitY;
            geo.Vertices.Add(new VertexData(new Vector3(0, y, 0), n, new Vector2(0.5f, 0.5f)));
            for (int s = 0; s <= seg; s++)
            {
                float a = (float)s / seg * MathF.PI * 2f;
                var p = new Vector3(MathF.Cos(a) * radius, y, MathF.Sin(a) * radius);
                geo.Vertices.Add(new VertexData(p, n, new Vector2(0.5f + MathF.Cos(a) * 0.5f, 0.5f - MathF.Sin(a) * 0.5f)));
            }
            for (int s = 0; s < seg; s++)
            {
                uint a = center + 1 + (uint)s, b = a + 1;
                if (cap == 0) geo.Indices.AddRange(new[] { center, b, a });
                else geo.Indices.AddRange(new[] { center, a, b });
            }
        }
        return geo;
    }

    private static LocalGeometry BuildCone(float radius, float height)
    {
        const int seg = 28;
        var geo = new LocalGeometry();
        float h = height * 0.5f;
        float slantY = radius / MathF.Max(height, 1e-5f);
        for (int s = 0; s <= seg; s++)
        {
            float u = (float)s / seg;
            float a = u * MathF.PI * 2f;
            var n = Vector3.Normalize(new Vector3(MathF.Cos(a), slantY, MathF.Sin(a)));
            geo.Vertices.Add(new VertexData(new Vector3(0, h, 0), n, new Vector2(u, 1)));
            geo.Vertices.Add(new VertexData(new Vector3(MathF.Cos(a) * radius, -h, MathF.Sin(a) * radius), n, new Vector2(u, 0)));
        }
        for (int s = 0; s < seg; s++)
        {
            uint a = (uint)(s * 2);
            geo.Indices.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 });
        }
        // Base
        uint center = (uint)geo.Vertices.Count;
        geo.Vertices.Add(new VertexData(new Vector3(0, -h, 0), -Vector3.UnitY, new Vector2(0.5f, 0.5f)));
        for (int s = 0; s <= seg; s++)
        {
            float a = (float)s / seg * MathF.PI * 2f;
            geo.Vertices.Add(new VertexData(new Vector3(MathF.Cos(a) * radius, -h, MathF.Sin(a) * radius), -Vector3.UnitY, new Vector2(0.5f + MathF.Cos(a) * 0.5f, 0.5f + MathF.Sin(a) * 0.5f)));
        }
        for (int s = 0; s < seg; s++)
        {
            uint a = center + 1 + (uint)s, b = a + 1;
            geo.Indices.AddRange(new[] { center, a, b });
        }
        return geo;
    }
}
