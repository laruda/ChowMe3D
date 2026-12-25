using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Chowme.Core;
using Chowme.Rendering;

// Golden render tests (offscreen Vulkan). Usage: --golden [--update]
if (args.Length >= 1 && args[0] == "--golden")
{
    bool update = args.Contains("--update");
    string root = Environment.CurrentDirectory;
    string assets = Path.Combine(root, "tests", "assets");
    string goldenDir = Path.Combine(root, "tests", "golden");
    if (!Directory.Exists(assets))
    {
        assets = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "assets"));
        goldenDir = Path.GetFullPath(Path.Combine(assets, "..", "golden"));
    }
    Directory.CreateDirectory(goldenDir);
    int fail = 0;
    const int w = 160, h = 120;

    byte[] Render(string file, Action<SceneSettings, Renderer> setup)
    {
        var settings = new SceneSettings();
        using var renderer = new Renderer((uint)w, (uint)h, settings);
        var scene = ModelLoader.Load(Path.Combine(assets, file));
        renderer.SetScene(scene);
        setup(settings, renderer);
        renderer.MarkDirty();
        var frame = new byte[w * h * 4];
        renderer.RenderOffscreenFrame(0.016, frame, w * 4);
        return frame;
    }

    void Check(string name, byte[] frame)
    {
        string path = Path.Combine(goldenDir, name + ".rgba");
        if (update || !File.Exists(path))
        {
            File.WriteAllBytes(path, frame);
            Console.WriteLine($"[GOLDEN-WRITE] {name} {w}x{h}");
            return;
        }
        byte[] expected = File.ReadAllBytes(path);
        if (expected.Length != frame.Length) { Console.WriteLine($"[FAIL] {name} size {frame.Length} != {expected.Length}"); fail++; return; }
        double sum = 0;
        for (int i = 0; i < frame.Length; i += 4)
        {
            sum += Math.Abs(frame[i] - expected[i]) + Math.Abs(frame[i + 1] - expected[i + 1]) + Math.Abs(frame[i + 2] - expected[i + 2]) + Math.Abs(frame[i + 3] - expected[i + 3]);
        }
        double mean = sum / (frame.Length / 4 * 4.0);
        bool ok = mean <= 2.0;
        if (!ok) fail++;
        Console.WriteLine($"[{(ok ? "OK" : "FAIL")}] {name} meanDiff={mean:0.###}");
    }

    Check("helmet_pbr", Render("DamagedHelmet.glb", (_, r) => { r.SelectAnimation(-1); }));
    Check("fox_onion", Render("Fox.glb", (s, r) =>
    {
        r.SelectAnimation(0);
        r.SetAnimationTime(0.5);
        s.OnionSkinEnabled = true;
        s.OnionSkinFrames = 2;
        s.OnionSkinPastColor = new Vector3(1f, 0.32f, 0.36f);
        s.OnionSkinFutureColor = new Vector3(0.32f, 0.65f, 1f);
        s.OnionSkinOpacity = 0.45f;
    }));
    Console.WriteLine(fail == 0 ? "golden: all passed" : $"golden: {fail} failed");
    return fail == 0 ? 0 : 1;
}

// Headless loader smoke test. Usage: Chowme.Tests <file> [file...]
// With no arguments, every supported file under tests/assets is loaded.
if (args.Length >= 3 && args[0] == "--envraw")
{
    byte[] rawBytes = File.ReadAllBytes(args[1]);
    var (rw, rh, rrgba) = args[1].EndsWith(".exr", StringComparison.OrdinalIgnoreCase) ? ExrDecoder.Decode(rawBytes) : HdrDecoder.Decode(rawBytes);
    var outBytes = new byte[rrgba.Length * 4];
    Buffer.BlockCopy(rrgba, 0, outBytes, 0, outBytes.Length);
    File.WriteAllBytes(args[2], outBytes);
    File.WriteAllText(args[2] + ".txt", $"{rw} {rh}");
    Console.WriteLine($"wrote {rw}x{rh} to {args[2]}");
    return 0;
}

if (args.Length >= 4 && args[0] == "--envpx")
{
    string path = args[1];
    byte[] raw = File.ReadAllBytes(path);
    var (pw, ph, prgba) = path.EndsWith(".exr", StringComparison.OrdinalIgnoreCase) ? ExrDecoder.Decode(raw) : HdrDecoder.Decode(raw);
    Console.WriteLine($"size {pw}x{ph}");
    for (int a = 2; a + 1 < args.Length; a += 2)
    {
        int row = int.Parse(args[a]); int col = int.Parse(args[a + 1]);
        int i = (row * pw + col) * 4;
        Console.WriteLine($"px({row},{col}) = {prgba[i]:0.######} {prgba[i + 1]:0.######} {prgba[i + 2]:0.######} {prgba[i + 3]:0.######}");
    }
    return 0;
}

if (args.Length >= 2 && args[0] == "--env")
{
    int envFail = 0;
    foreach (var f in args.Skip(1))
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var env = EnvironmentLoader.Load(f);
            sw.Stop();
            Console.WriteLine($"[OK] {env.FileName} {env.FormatName} {env.Width}x{env.Height} sky={env.AverageSky.X:0.###},{env.AverageSky.Y:0.###},{env.AverageSky.Z:0.###} ground={env.AverageGround.X:0.###},{env.AverageGround.Y:0.###},{env.AverageGround.Z:0.###} ms={sw.ElapsedMilliseconds}");
        }
        catch (Exception ex)
        {
            sw.Stop();
            envFail++;
            Console.WriteLine($"[FAIL] {Path.GetFileName(f)} {ex.Message}");
        }
    }
    return envFail == 0 ? 0 : 1;
}

if (args.Length >= 2 && args[0] == "--diag")
{
    foreach (var f in args.Skip(1))
    {
        var s = ModelLoader.Load(f);
        Console.WriteLine($"== {Path.GetFileName(f)} nodes={s.Nodes.Count} meshes={s.Meshes.Count} anims={s.Animations.Count} bounds={s.Bounds.Size.X:0.###}x{s.Bounds.Size.Y:0.###}x{s.Bounds.Size.Z:0.###}");
        for (int i = 0; i < Math.Min(s.Nodes.Count, 8); i++)
        {
            var n = s.Nodes[i];
            Matrix4x4.Decompose(n.BaseLocal, out var sc, out var nq, out var tr);
            Console.WriteLine($"  node[{i}] '{n.Name}' parent={n.Parent} children=[{string.Join(",", n.Children)}] scale={sc.X:0.####},{sc.Y:0.####},{sc.Z:0.####} pos={tr.X:0.###},{tr.Y:0.###},{tr.Z:0.###}");
        }
        foreach (var m in s.Meshes)
        {
            var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
            foreach (var v in m.WorldVertices) { min = Vector3.Min(min, v.Position); max = Vector3.Max(max, v.Position); }
            Console.WriteLine($"  mesh '{m.Name}' node={m.NodeIndex} skinned={m.IsSkinned} animated={m.Animated} worldSize={(max - min)}");
            if (m.Skin != null)
            {
                Console.WriteLine($"    bones={m.Skin.BoneNodes.Length} firstBoneNode={m.Skin.BoneNodes.FirstOrDefault()} w0=[{m.Skin.VertexBoneWeights[0]},{m.Skin.VertexBoneWeights[1]},{m.Skin.VertexBoneWeights[2]},{m.Skin.VertexBoneWeights[3]}]");
                var bm = m.Skin.BoneOffsets[0]; Matrix4x4.Decompose(bm, out var bs, out var bq, out var bt);
                Console.WriteLine($"    boneOffset0 scale={bs} pos={bt}");
            }
        }
        for (int i = 0; i < Math.Min(s.Nodes.Count, 12); i++)
        {
            var n = s.Nodes[i];
            Console.WriteLine($"  N{i} {n.Name} p={n.Parent} pos={n.BasePosition} rot={n.BaseRotation} sc={n.BaseScale}");
        }
        if (s.Animations.Count > 0)
        {
            var a0 = s.Animations[0];
            Console.WriteLine($"  anim0 '{a0.Name}' tps={a0.TicksPerSecond} dur={a0.Duration} channels={a0.Channels.Count}");
            foreach (var ch in a0.Channels.Take(6))
            {
                string pk = ch.PositionKeys.Length > 0 ? $"pos={ch.PositionKeys[0].Value} t={ch.PositionKeys[0].Time:0.###} n={ch.PositionKeys.Length}" : "";
                string rk = ch.RotationKeys.Length > 0 ? $"rot={ch.RotationKeys[0].Value} t={ch.RotationKeys[0].Time:0.###} n={ch.RotationKeys.Length}" : "";
                string sk = ch.ScalingKeys.Length > 0 ? $"scl={ch.ScalingKeys[0].Value} t={ch.ScalingKeys[0].Time:0.###} n={ch.ScalingKeys.Length}" : "";
                Console.WriteLine($"    ch node={ch.NodeIndex} '{s.Nodes[ch.NodeIndex].Name}' {pk} {rk} {sk}");
            }
        }
        var an = new SceneAnimator(s);
        for (int a = -1; a < Math.Min(s.Animations.Count, 3); a++)
        {
            an.Apply(a, 0);
            s.RecalculateBounds();
            Console.WriteLine($"  apply({a}) -> bounds={s.Bounds.Size.X:0.###}x{s.Bounds.Size.Y:0.###}x{s.Bounds.Size.Z:0.###}");
        }
    }
    return 0;
}

int failures = 0, passed = 0;
var files = args.Length > 0 ? args.ToList() : Discover();
if (files.Count == 0)
{
    Console.Error.WriteLine("No test files found.");
    return 2;
}

foreach (var file in files)
{
    var sw = Stopwatch.StartNew();
    try
    {
        var scene = ModelLoader.Load(file);
        sw.Stop();
        string anims = scene.Animations.Count == 0
            ? "-"
            : string.Join(", ", scene.Animations.Take(6).Select(a => $"{a.Name}({a.Duration:0.0}s,{a.Channels.Count}ch)")) + (scene.Animations.Count > 6 ? $" +{scene.Animations.Count - 6}" : "");
        Console.WriteLine($"[OK] {Path.GetFileName(file),-32} {scene.FormatName,-6} meshes={scene.MeshCount,3} verts={scene.TotalVertices,8} tris={scene.TotalTriangles,8} mats={scene.MaterialCount,2} tex={scene.TextureCount,2} anims={scene.Animations.Count,2} bounds={scene.Bounds.Size.X:0.##}x{scene.Bounds.Size.Y:0.##}x{scene.Bounds.Size.Z:0.##} {sw.ElapsedMilliseconds}ms");
        if (scene.Animations.Count > 0) Console.WriteLine($"     anims: {anims}");
        if (scene.Warnings.Count > 0) Console.WriteLine($"     warnings: {string.Join(" | ", scene.Warnings.Take(4))}" + (scene.Warnings.Count > 4 ? $" +{scene.Warnings.Count - 4}" : ""));
        passed++;
    }
    catch (Exception ex)
    {
        sw.Stop();
        Console.WriteLine($"[FAIL] {Path.GetFileName(file),-32} {ex.GetType().Name}: {ex.Message.Replace('\n', ' ')}");
        if (Environment.GetEnvironmentVariable("CHOWME_TEST_TRACE") == "1") Console.WriteLine(ex.ToString());
        failures++;
    }
}

Console.WriteLine($"\n{passed} passed, {failures} failed");
return failures == 0 ? 0 : 1;

static List<string> Discover()
{
    var dir = AppContext.BaseDirectory;
    for (int i = 0; i < 8 && dir != null; i++, dir = Path.GetDirectoryName(dir))
    {
        string assets = Path.Combine(dir, "tests", "assets");
        if (Directory.Exists(assets))
        {
            var preferred = new[]
            {
                "DamagedHelmet.glb", "Fox.glb", "RobotExpressive.glb", "SambaDancing.fbx", "StanfordBunny.fbx",
                "monkey_embedded_texture.fbx", "male02\\male02.obj", "stormtrooper.dae", "pr2_head_pan.stl",
                "Lucy100k.ply", "cube_gears_prod_req.3mf", "ogro.md2", "SimpleCube.md5mesh", "kwxport_test_cubewithvcolors.x",
                "anim_test.x", "meshWithTexture.wrl", "HelloWorld.wrl", "MotionCaptureROM.usdc", "usd_textured.usdz"
            };
            var result = new List<string>();
            foreach (var rel in preferred)
            {
                string p = Path.Combine(assets, rel);
                if (File.Exists(p)) result.Add(p);
            }
            return result;
        }
    }
    return new List<string>();
}
