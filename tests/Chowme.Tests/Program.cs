using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chowme.Core;
using Chowme.Rendering;

// Anime slider tests: Softness and Rim lighting mix must change rendered pixels, progressively.
// Usage: --slider-test
if (args.Length >= 1 && args[0] == "--yoink-test")
{
    int yoinkFailures = Chowme.Tests.YoinkIdeasTests.Run();
    Console.WriteLine(yoinkFailures == 0 ? "yoink-test: all passed" : $"yoink-test: {yoinkFailures} failed");
    return yoinkFailures == 0 ? 0 : 1;
}

if (args.Length >= 1 && args[0] == "--slider-test")
{
    string root = Environment.CurrentDirectory;
    string assetsDir = Path.Combine(root, "tests", "assets");
    if (!Directory.Exists(assetsDir))
        assetsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "assets"));
    const int w = 400, h = 320;

    byte[] RenderAnime(Action<SceneSettings> setup)
    {
        var settings = new SceneSettings { Shading = "anime" };
        using var renderer = new Renderer((uint)w, (uint)h, settings);
        var scene = ModelLoader.Load(Path.Combine(assetsDir, "DamagedHelmet.glb"));
        foreach (var m in scene.Materials) m.BaseColor = new Vector4(0.8f, 0.8f, 0.8f, 1f);
        renderer.SetScene(scene);
        setup(settings);
        renderer.MarkDirty();
        var frame = new byte[w * h * 4];
        renderer.RenderOffscreenFrame(0.016, frame, w * 4);
        return frame;
    }

    (int Pixels, double Mean) Diff(byte[] a, byte[] b)
    {
        int changed = 0;
        long sum = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            int d = Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
            sum += d;
            if (d > 12) changed++;
        }
        return (changed, sum / (double)(a.Length / 4));
    }

    int fail = 0;
    void Report(string name, bool ok, string detail)
    {
        if (!ok) fail++;
        Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name} {detail}");
    }

    // Softness: rim off, anime shadow softness fixed; slider goes 0 -> 0.25 -> 0.5 -> 1.
    var soft0 = RenderAnime(s => { s.ToonRim = 0f; s.AnimeShadowSoftness = 0.5f; s.ToonSoftness = 0f; });
    var soft25 = RenderAnime(s => { s.ToonRim = 0f; s.AnimeShadowSoftness = 0.5f; s.ToonSoftness = 0.25f; });
    var soft50 = RenderAnime(s => { s.ToonRim = 0f; s.AnimeShadowSoftness = 0.5f; s.ToonSoftness = 0.5f; });
    var soft100 = RenderAnime(s => { s.ToonRim = 0f; s.AnimeShadowSoftness = 0.5f; s.ToonSoftness = 1f; });
    var s25 = Diff(soft0, soft25);
    var s50 = Diff(soft0, soft50);
    var s100 = Diff(soft0, soft100);
    Console.WriteLine($"softness 0->0.25: {s25.Pixels} px, mean {s25.Mean:0.00}");
    Console.WriteLine($"softness 0->0.50: {s50.Pixels} px, mean {s50.Mean:0.00}");
    Console.WriteLine($"softness 0->1.00: {s100.Pixels} px, mean {s100.Mean:0.00}");
    Report("anime-softness-changes-pixels", s100.Pixels >= 300, $"({s100.Pixels} px, need >= 300)");
    Report("anime-softness-progressive", s25.Pixels > 0 && s25.Pixels < s50.Pixels && s50.Pixels < s100.Pixels
        && s25.Mean < s50.Mean && s50.Mean < s100.Mean,
        "(0.25 < 0.50 < 1.00 in pixels and mean)");

    // Rim lighting mix: rim fixed at 1, softness fixed; mix goes 0 -> 0.5 -> 1.
    var rim0 = RenderAnime(s => { s.ToonRim = 1f; s.ToonSoftness = 0.5f; s.AnimeShadowSoftness = 0.5f; s.ToonRimLightingMix = 0f; });
    var rim50 = RenderAnime(s => { s.ToonRim = 1f; s.ToonSoftness = 0.5f; s.AnimeShadowSoftness = 0.5f; s.ToonRimLightingMix = 0.5f; });
    var rim100 = RenderAnime(s => { s.ToonRim = 1f; s.ToonSoftness = 0.5f; s.AnimeShadowSoftness = 0.5f; s.ToonRimLightingMix = 1f; });
    var r50 = Diff(rim0, rim50);
    var r100 = Diff(rim0, rim100);
    Console.WriteLine($"rimmix 0->0.50: {r50.Pixels} px, mean {r50.Mean:0.00}");
    Console.WriteLine($"rimmix 0->1.00: {r100.Pixels} px, mean {r100.Mean:0.00}");
    Report("anime-rimmix-changes-pixels", r100.Pixels >= 600, $"({r100.Pixels} px, need >= 600)");
    Report("anime-rimmix-progressive", r50.Pixels > 0 && r50.Pixels < r100.Pixels && r50.Mean < r100.Mean,
        "(0.50 < 1.00 in pixels and mean)");

    Console.WriteLine(fail == 0 ? "slider-test: all passed" : $"slider-test: {fail} failed");
    return fail == 0 ? 0 : 1;
}

// Feature tests for compare-independent shared features: caches, presets, session, onion reference, MatCap presets.
// Usage: --feature-test
if (args.Length >= 1 && args[0] == "--feature-test")
{
    string root = Environment.CurrentDirectory;
    string assetsDir = Path.Combine(root, "tests", "assets");
    if (!Directory.Exists(assetsDir))
        assetsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "assets"));
    int fail = 0;
    void Report(string name, bool ok, string detail = "")
    {
        if (!ok) fail++;
        Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name} {detail}");
    }

    // Disk cache roundtrip + BC7 counters.
    string cacheKey = "test_" + Guid.NewGuid().ToString("N");
    RenderCache.Save("bc7", cacheKey, new byte[] { 1, 2, 3, 4 });
    var loadedCache = RenderCache.TryLoad("bc7", cacheKey);
    Report("cache-roundtrip", loadedCache != null && loadedCache.SequenceEqual(new byte[] { 1, 2, 3, 4 }));

    const int w = 160, h = 120;
    byte[] RenderSceneFile(string file, Action<SceneSettings> configure, Action<SceneSettings, ModelScene, Renderer>? setup = null)
    {
        var settings = new SceneSettings();
        using var renderer = new Renderer((uint)w, (uint)h, settings);
        var scene = ModelLoader.Load(Path.Combine(assetsDir, file));
        configure(settings);
        renderer.SetScene(scene);
        setup?.Invoke(settings, scene, renderer);
        renderer.MarkDirty();
        var frame = new byte[w * h * 4];
        renderer.RenderOffscreenFrame(0.016, frame, w * 4);
        return frame;
    }
    int PixelDiff(byte[] a, byte[] b)
    {
        int changed = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            int d = Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
            if (d > 12) changed++;
        }
        return changed;
    }

    // BC7 cache: first render compiles/encodes (miss), second fresh renderer hits disk cache.
    RenderCache.ResetStats();
    RenderSceneFile("DamagedHelmet.glb", s => { s.TextureCompression = "bc7"; s.CompressTexturesBc7 = true; });
    int bm1 = RenderCache.Bc7Misses, bh1 = RenderCache.Bc7Hits;
    RenderSceneFile("DamagedHelmet.glb", s => { s.TextureCompression = "bc7"; s.CompressTexturesBc7 = true; });
    int bm2 = RenderCache.Bc7Misses - bm1, bh2 = RenderCache.Bc7Hits - bh1;
    Report("bc7-disk-cache", bh1 + bh2 > 0, $"(first miss={bm1} hit={bh1}, second miss={bm2} hit={bh2})");

    // Tessellation cache: height-map tessellation should populate and reuse the tess disk cache.
    RenderCache.ResetStats();
    void TessSetup(SceneSettings s, ModelScene scene, Renderer r)
    {
        s.TessellationEnabled = true;
        s.TessellationLevel = 2;
        var hb = new byte[16 * 16 * 4];
        for (int i = 0; i < hb.Length; i += 4) { hb[i] = 128; hb[i + 1] = 128; hb[i + 2] = 200; hb[i + 3] = 255; }
        for (int mi = 0; mi < scene.Meshes.Count; mi++)
            scene.MeshMaps[mi] = new MapOverrideConfig
            {
                HeightMap = new TextureData { Name = "test-height", Width = 16, Height = 16, Rgba = hb },
                HeightScale = 0.05f
            };
    }
    RenderSceneFile("DamagedHelmet.glb", _ => { }, TessSetup);
    int tm1 = RenderCache.TessMisses, th1 = RenderCache.TessHits;
    RenderSceneFile("DamagedHelmet.glb", _ => { }, TessSetup);
    int th2 = RenderCache.TessHits - th1;
    Report("tessellation-disk-cache", tm1 + th1 + th2 > 0, $"(first miss={tm1} hit={th1}, second hit={th2})");

    // MatCap profile store roundtrip for a named dummy scene.
    string fakePath = Path.Combine(Path.GetTempPath(), "chowme_matcap_test_" + Guid.NewGuid().ToString("N") + ".glb");
    var profileScene = new ModelScene { FilePath = fakePath, FileName = Path.GetFileName(fakePath) };
    var profileSettings = new SceneSettings { MatCapEnabled = true, MatCapPreset = "warm", MatCapIntensity = 1.75f, MatCapRotationDeg = 40f };
    MatCapProfileStore.Save(profileScene, MatCapProfile.Capture(profileSettings));
    var loadedProfile = MatCapProfileStore.Load(profileScene);
    var applied = new SceneSettings();
    loadedProfile?.ApplyTo(applied);
    Report("matcap-profile-roundtrip", loadedProfile != null && applied.MatCapEnabled && applied.MatCapPreset == "warm" && Math.Abs(applied.MatCapIntensity - 1.75f) < 0.001f);
    try { string pdir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chowme", "matcap-profiles"); if (Directory.Exists(pdir)) foreach (var f in Directory.GetFiles(pdir, Path.GetFileNameWithoutExtension(fakePath) + "_*.json")) File.Delete(f); } catch { }

    // MatCap presets must visibly change the rendered helmet.
    var matNeutral = RenderSceneFile("DamagedHelmet.glb", s => { s.MatCapEnabled = true; s.MatCapPreset = "neutral"; });
    var matMetal = RenderSceneFile("DamagedHelmet.glb", s => { s.MatCapEnabled = true; s.MatCapPreset = "metal"; });
    var matWarm = RenderSceneFile("DamagedHelmet.glb", s => { s.MatCapEnabled = true; s.MatCapPreset = "warm"; });
    int matDiff = PixelDiff(matNeutral, matMetal);
    Report("matcap-preset-pixels", matDiff > 100 && PixelDiff(matNeutral, matWarm) > 50, $"(neutral->metal {matDiff} px, neutral->warm {PixelDiff(matNeutral, matWarm)} px)");

    // Onion reference pose and silhouette-only must change pixels on Fox.
    byte[] RenderFox(Action<SceneSettings, Renderer> setup) => RenderSceneFile("Fox.glb", _ => { }, (s, _, r) =>
    {
        r.SelectAnimation(0);
        r.SetAnimationTime(0.5);
        s.OnionSkinEnabled = true;
        s.OnionSkinFrames = 1;
        setup(s, r);
    });
    var onionPlain = RenderFox((_, _) => { });
    var onionRef = RenderFox((s, _) => { s.OnionSkinReferenceEnabled = true; s.OnionSkinReferenceTime = 0.2; });
    var onionSil = RenderFox((s, _) => { s.OnionSkinFrames = 2; s.OnionSkinSilhouette = true; });
    var onionSilOff = RenderFox((s, _) => { s.OnionSkinFrames = 2; s.OnionSkinSilhouette = false; });
    int refDiff = PixelDiff(onionPlain, onionRef);
    int silDiff = PixelDiff(onionSilOff, onionSil);
    Report("onion-reference-pixels", refDiff > 100, $"({refDiff} px)");
    Report("onion-silhouette-pixels", silDiff > 50, $"({silDiff} px)");

    // Lightweight texture/material reload keeps the same scene and mesh buffers and updates output.
    {
        var hotSettings = new SceneSettings();
        using var hotRenderer = new Renderer((uint)w, (uint)h, hotSettings);
        var hotScene = ModelLoader.Load(Path.Combine(assetsDir, "DamagedHelmet.glb"));
        hotRenderer.SetScene(hotScene);
        hotRenderer.SelectAnimation(-1);
        var hotFrameA = new byte[w * h * 4];
        hotRenderer.RenderOffscreenFrame(0.016, hotFrameA, w * 4);
        var freshScene = ModelLoader.Load(Path.Combine(assetsDir, "DamagedHelmet.glb"));
        foreach (var mat in freshScene.Materials)
        {
            mat.BaseColor = new Vector4(0.9f, 0.15f, 0.12f, 1f);
            mat.BaseColorTexture = null;
        }
        hotScene.Textures.Clear();
        hotScene.Textures.AddRange(freshScene.Textures);
        for (int i = 0; i < hotScene.Materials.Count; i++) hotScene.Materials[i] = freshScene.Materials[i];
        var listener = new System.Diagnostics.Stopwatch();
        listener.Start();
        hotRenderer.ReloadTexturesAndMaterials();
        listener.Stop();
        var hotFrameB = new byte[w * h * 4];
        hotRenderer.RenderOffscreenFrame(0.016, hotFrameB, w * 4);
        int hotDiff = PixelDiff(hotFrameA, hotFrameB);
        Report("hot-reload-textures-materials", hotDiff > 100, $"({hotDiff} px, {listener.ElapsedMilliseconds} ms)");
    }

    Console.WriteLine(fail == 0 ? "feature-test: all passed" : $"feature-test: {fail} failed");
    return fail == 0 ? 0 : 1;
}

// Shader contract tests: manifest generated in build, bytecode hashes, UBO sizes
// against the C# structs, and actionable failure when a binding is missing.
// Usage: --contract-test
if (args.Length >= 1 && args[0] == "--contract-test")
{
    int fail = 0;
    void Report(string name, bool ok, string detail = "")
    {
        if (!ok) fail++;
        Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name} {detail}");
    }

    Report("manifest-schema", ShaderRegistry.SchemaVersion == 1, $"(schema {ShaderRegistry.SchemaVersion})");
    int variantCount = ShaderRegistry.Variants.Count();
    Report("manifest-variants", variantCount == 20, $"({variantCount} variants)");

    // The fragment entry must exist as three independent variants.
    foreach (string shadingVariant in new[] { "pbr.PSMain", "toon.PSMain", "anime.PSMain" })
    {
        try
        {
            var v = ShaderRegistry.Resolve(shadingVariant);
            Report($"shading-variant-{shadingVariant}", v.Stage == "fragment" && v.Entry == "PSMain", $"({v.Size} bytes)");
        }
        catch (Exception ex)
        {
            Report($"shading-variant-{shadingVariant}", false, $"({ex.Message})");
        }
    }

    foreach (var variant in ShaderRegistry.Variants)
    {
        try
        {
            ShaderRegistry.LoadSpirv(variant);
            Report($"spirv-{variant.Id}", true, $"({variant.Size} bytes, sha256 ok)");
        }
        catch (Exception ex)
        {
            Report($"spirv-{variant.Id}", false, $"({ex.Message})");
        }
    }

    // Every variant must fit a pipeline layout made of the known layout pieces.
    var union = ShaderLayouts.Scene.Concat(ShaderLayouts.Material)
        .Concat(ShaderLayouts.EnvSet1).Concat(ShaderLayouts.EnvSet2)
        .Concat(ShaderLayouts.BgImageSet2).Concat(ShaderLayouts.PostSet1).ToArray();
    foreach (var variant in ShaderRegistry.Variants)
    {
        try
        {
            ShaderRegistry.ValidateShader(variant.Id, variant.Entry, variant.Stage, union);
            Report($"contract-{variant.Id}", true);
        }
        catch (Exception ex)
        {
            Report($"contract-{variant.Id}", false, $"({ex.Message})");
        }
    }

    // UBO sizes: compare the cbuffer size in the manifest with the actual C# structs.
    try
    {
        var sceneType = typeof(Renderer).GetNestedType("SceneUniform", System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("SceneUniform no encontrado");
        var materialType = typeof(Renderer).GetNestedType("MaterialUniform", System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("MaterialUniform no encontrado");
        int sceneSize = System.Runtime.InteropServices.Marshal.SizeOf(sceneType);
        int materialSize = System.Runtime.InteropServices.Marshal.SizeOf(materialType);
        ShaderRegistry.ValidateBuffer("SceneCB", sceneSize);
        ShaderRegistry.ValidateBuffer("MaterialCB", materialSize);
        Report("ubo-size-scene", true, $"({sceneSize} bytes)");
        Report("ubo-size-material", true, $"({materialSize} bytes)");

        // Phase 3: per-object shader values are resolved on CPU; no Obj* duplicates remain
        // in MaterialUniform, and SceneUniform no longer carries the global shader copies.
        var materialFields = materialType.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(f => f.Name).ToList();
        var sceneFields = sceneType.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(f => f.Name).ToList();
        bool noObjFields = !materialFields.Any(n => n.StartsWith("Obj", StringComparison.Ordinal));
        bool noGlobalCopies = !sceneFields.Contains("ToonTweaks") && !sceneFields.Contains("AnimeToggles") && !sceneFields.Contains("PbrParams");
        Report("ubo-no-obj-duplicates", noObjFields && noGlobalCopies,
            noObjFields && noGlobalCopies ? $"({materialFields.Count} material fields)" : "(quedan campos Obj* o copias globales)");
    }
    catch (Exception ex)
    {
        Report("ubo-sizes", false, $"({ex.Message})");
    }

    // Stale detection: shader_manifest.json must come from the current Shaders.cs.
    string? shaderSource = null;
    for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir != null; dir = dir.Parent)
    {
        string candidate = Path.Combine(dir.FullName, "src", "Chowme.Rendering", "Shaders.cs");
        if (File.Exists(candidate)) { shaderSource = candidate; break; }
    }
    if (shaderSource != null)
    {
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(shaderSource))).ToLowerInvariant();
        Report("manifest-not-stale", hash == ShaderRegistry.SourceHash,
            hash == ShaderRegistry.SourceHash ? "" : "(ejecuta python tools/compile_shaders.py)");
    }
    else
    {
        Report("manifest-not-stale", false, "(no se encontró Shaders.cs)");
    }

    // A missing binding must fail with the shader name and the slot, not crash later.
    try
    {
        ShaderRegistry.ValidateShader("pbr.PSMain", "PSMain", "fragment", ShaderLayouts.Scene);
        Report("missing-binding-fails", false, "(no lanzó ShaderContractException)");
    }
    catch (ShaderContractException ex)
    {
        bool actionable = ex.Message.Contains("pbr.PSMain") && ex.Message.Contains("set 1 binding 0");
        Report("missing-binding-fails", actionable, actionable ? "" : $"({ex.Message})");
    }
    catch (Exception ex)
    {
        Report("missing-binding-fails", false, $"({ex.GetType().Name}: {ex.Message})");
    }

    Console.WriteLine(fail == 0 ? "contract-test: all passed" : $"contract-test: {fail} failed");
    return fail == 0 ? 0 : 1;
}

// Runs every automated test suite. Usage: --all-tests
if (args.Length >= 1 && args[0] == "--all-tests")
{
    string exe = Environment.ProcessPath ?? "dotnet";
    string dll = System.Reflection.Assembly.GetExecutingAssembly().Location;
    string[] modes = { "--contract-test", "--golden", "--slider-test", "--feature-test" };
    int fail = 0;
    foreach (string mode in modes)
    {
        Console.WriteLine($"=== {mode} ===");
        var psi = new ProcessStartInfo { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
        psi.FileName = exe;
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) psi.ArgumentList.Add(dll);
        psi.ArgumentList.Add(mode);
        using var proc = Process.Start(psi);
        proc?.WaitForExit();
        int code = proc?.ExitCode ?? 1;
        Console.WriteLine($"=== {mode}: {(code == 0 ? "PASS" : "FAIL")} (exit {code}) ===");
        if (code != 0) fail++;
    }
    Console.WriteLine(fail == 0 ? "all-tests: all passed" : $"all-tests: {fail} suite(s) failed");
    return fail == 0 ? 0 : 1;
}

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
    Check("fox_onion_reference", Render("Fox.glb", (s, r) =>
    {
        r.SelectAnimation(0);
        r.SetAnimationTime(0.5);
        s.OnionSkinEnabled = true;
        s.OnionSkinFrames = 1;
        s.OnionSkinReferenceEnabled = true;
        s.OnionSkinReferenceTime = 0.2;
    }));
    Check("fox_onion_silhouette", Render("Fox.glb", (s, r) =>
    {
        r.SelectAnimation(0);
        r.SetAnimationTime(0.5);
        s.OnionSkinEnabled = true;
        s.OnionSkinFrames = 2;
        s.OnionSkinSilhouette = true;
    }));
    Check("helmet_matcap_metal", Render("DamagedHelmet.glb", (s, r) =>
    {
        r.SelectAnimation(-1);
        s.MatCapEnabled = true;
        s.MatCapPreset = "metal";
    }));
    Check("helmet_anime", Render("DamagedHelmet.glb", (s, r) =>
    {
        r.SelectAnimation(-1);
        s.Shading = "anime";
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

// Bone detection diagnostic. Usage: --detect-test <model-file> [more files...]
if (args.Length >= 2 && args[0] == "--detect-test")
{
    int detectFailures = 0;
    foreach (string file in args.Skip(1))
    {
        try
        {
            var scene = ModelLoader.Load(file);
            var map = HumanoidRigDetector.Detect(scene);
            Console.WriteLine($"{Path.GetFileName(file)}: nodes={scene.Nodes.Count} bones={map.Count}/22");
            foreach (var def in HumanoidRigDetector.AllBones)
            {
                string nodeName = map.TryGetValue(def.Id, out int index) ? $"{scene.Nodes[index].Name} (#{index})" : "-";
                Console.WriteLine($"  {def.Id,-16} {nodeName}");
                if (!map.ContainsKey(def.Id)) detectFailures++;
            }
            if (scene.Vrm != null) Console.WriteLine($"  vrm humanoid bones: {scene.Vrm.HumanoidBones}");
        }
        catch (Exception ex)
        {
            detectFailures++;
            Console.WriteLine($"{Path.GetFileName(file)}: ERROR {ex.Message}");
        }
    }
    return detectFailures == 0 ? 0 : 1;
}

// Curve key dialog Apply test: frame, value, tangents, weights, occupied frame and undo grouping.
// Usage: --key-edit-test
if (args.Length >= 1 && args[0] == "--key-edit-test")
{
    int keyFailures = 0;
    void CheckKey(string name, bool ok, string detail = "")
    {
        if (!ok) keyFailures++;
        Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name} {detail}");
    }
    const int Node = 7;
    AnimationData MakeAnim(KeyInterpolation interpolation, bool auto = false, bool weighted = false)
    {
        var anim = new AnimationData { Name = "KeyEdit", Duration = 1.0, TicksPerSecond = 30, Fps = 30 };
        var channel = new AnimationChannelData { NodeIndex = Node };
        channel.PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = interpolation, InWeight = 0.5f, OutWeight = 0.5f },
            new VectorKeyData
            {
                Time = 10, Value = new Vector3(1, 2, 3), Interpolation = interpolation,
                InTangent = new Vector3(0.1f, 0.2f, 0.3f), OutTangent = new Vector3(0.15f, 0.4f, 0.25f),
                InWeight = 0.5f, OutWeight = 0.75f, AutoTangent = auto, WeightedTangent = weighted
            },
            new VectorKeyData { Time = 20, Value = new Vector3(2, 4, 6), Interpolation = interpolation, InWeight = 0.5f, OutWeight = 0.5f }
        };
        anim.Channels.Add(channel);
        return anim;
    }
    VectorKeyData? KeyAt(AnimationEditSession s, int frame) =>
        s.GetCurveKeys(Node, AnimationPropertyKind.Position)?.FirstOrDefault(k => s.FrameOfTime(k.Time) == frame);
    float KeyAxis(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
    const int Axis = 1;
    var keyRef = new AnimationKeyRef(Node, AnimationPropertyKind.Position, 10);
    const float Tps = 30f;

    // 1. Apply changes all fields, moves the frame and undoes in one step.
    {
        var session = new AnimationEditSession(null, MakeAnim(KeyInterpolation.Linear));
        bool ok = session.TryApplyKeyEdit(keyRef, 15, Axis, 7.25f, 12f, -6f, 1.5f, 2f, true, out var updated);
        var key = KeyAt(session, 15);
        bool fields = ok && updated.Frame == 15 && key != null && KeyAt(session, 10) == null &&
            MathF.Abs(key!.Value.Y - 7.25f) < 1e-5f && MathF.Abs(key.Value.X - 1f) < 1e-5f && MathF.Abs(key.Value.Z - 3f) < 1e-5f &&
            MathF.Abs(key.InWeight - 1.5f) < 1e-5f && MathF.Abs(key.OutWeight - 2f) < 1e-5f &&
            key.Interpolation == KeyInterpolation.Cubic && key.WeightedTangent && !key.AutoTangent &&
            MathF.Abs(KeyAxis(key.InTangent, Axis) * key.InWeight * Tps - 12f) < 1e-3f &&
            MathF.Abs(KeyAxis(key.OutTangent, Axis) * key.OutWeight * Tps - (-6f)) < 1e-3f &&
            session.SelectedKeys.Count == 1 && session.SelectedKeys[0] == updated;
        CheckKey("apply-all-fields", fields, ok ? "" : "returned false");
        session.Undo();
        var back = KeyAt(session, 10);
        bool undo = KeyAt(session, 15) == null && back != null && back.Interpolation == KeyInterpolation.Linear &&
            MathF.Abs(back.Value.Y - 2f) < 1e-5f && MathF.Abs(back.InWeight - 0.5f) < 1e-5f &&
            MathF.Abs(back.OutWeight - 0.75f) < 1e-5f && MathF.Abs(back.InTangent.Y - 0.2f) < 1e-5f &&
            MathF.Abs(back.OutTangent.Y - 0.4f) < 1e-5f;
        CheckKey("apply-single-undo", undo);
    }

    // 2. Occupied frame rejects the whole edit with no changes and no undo entry.
    {
        var session = new AnimationEditSession(null, MakeAnim(KeyInterpolation.Linear));
        bool ok = session.TryApplyKeyEdit(keyRef, 20, Axis, 9f, 30f, -30f, 2f, 2f, true, out var updated);
        var k10 = KeyAt(session, 10);
        var k20 = KeyAt(session, 20);
        bool intact = !ok && updated == keyRef && !session.CanUndo && !session.CanRedo && k10 != null && k20 != null &&
            MathF.Abs(k10!.Value.Y - 2f) < 1e-5f && k10.Interpolation == KeyInterpolation.Linear &&
            MathF.Abs(k10.InWeight - 0.5f) < 1e-5f && MathF.Abs(k10.OutWeight - 0.75f) < 1e-5f &&
            MathF.Abs(k10.InTangent.Y - 0.2f) < 1e-5f && MathF.Abs(k10.OutTangent.Y - 0.4f) < 1e-5f &&
            MathF.Abs(k20!.Value.Y - 4f) < 1e-5f;
        CheckKey("occupied-frame-atomic", intact, $"returned={ok} canUndo={session.CanUndo}");
        bool badFrame = session.TryApplyKeyEdit(keyRef, 31, Axis, 9f, 30f, -30f, 2f, 2f, true, out _) ||
            session.TryApplyKeyEdit(keyRef, -1, Axis, 9f, 30f, -30f, 2f, 2f, true, out _) ||
            session.TryApplyKeyEdit(keyRef, 12, Axis, float.NaN, 3f, 9f, 0.5f, 0.75f, true, out _);
        CheckKey("invalid-edit-rejected", !badFrame && !session.CanUndo && KeyAt(session, 10) != null && KeyAt(session, 12) == null);
    }

    // 3. Changing only frame/value keeps a Linear key Linear; identical Apply does not add undo.
    {
        var anim = MakeAnim(KeyInterpolation.Linear);
        var session = new AnimationEditSession(null, anim);
        bool noop = session.TryApplyKeyEdit(keyRef, 10, Axis, 2f, 3f, 9f, 0.5f, 0.75f, true, out var same);
        CheckKey("noop-apply-no-undo", noop && same == keyRef && !session.CanUndo && KeyAt(session, 10)!.Interpolation == KeyInterpolation.Linear);
        bool ok = session.TryApplyKeyEdit(keyRef, 12, Axis, 5f, 3f, 9f, 0.5f, 0.75f, true, out var updated);
        var key = KeyAt(session, 12);
        bool keep = ok && updated.Frame == 12 && key != null && key.Interpolation == KeyInterpolation.Linear &&
            !key.AutoTangent && !key.WeightedTangent && MathF.Abs(key.Value.Y - 5f) < 1e-5f &&
            MathF.Abs(key.InTangent.Y - 0.2f) < 1e-5f && MathF.Abs(key.OutTangent.Y - 0.4f) < 1e-5f &&
            MathF.Abs(key.InWeight - 0.5f) < 1e-5f && MathF.Abs(key.OutWeight - 0.75f) < 1e-5f;
        CheckKey("linear-preserved-frame-value", keep);
        session.Undo();
        CheckKey("linear-preserved-undo", KeyAt(session, 10) != null && KeyAt(session, 12) == null && KeyAt(session, 10)!.Interpolation == KeyInterpolation.Linear);
    }

    // 4. Weight change keeps the shown effective slope (value per second).
    {
        var session = new AnimationEditSession(null, MakeAnim(KeyInterpolation.Cubic, weighted: true));
        bool ok = session.TryApplyKeyEdit(keyRef, 10, Axis, 2f, 3f, 9f, 1.25f, 0.25f, true, out _);
        var key = KeyAt(session, 10);
        bool weights = ok && key != null && key.Interpolation == KeyInterpolation.Cubic && key.WeightedTangent &&
            MathF.Abs(key.InWeight - 1.25f) < 1e-5f && MathF.Abs(key.OutWeight - 0.25f) < 1e-5f &&
            MathF.Abs(KeyAxis(key.InTangent, Axis) * key.InWeight * Tps - 3f) < 1e-3f &&
            MathF.Abs(KeyAxis(key.OutTangent, Axis) * key.OutWeight * Tps - 9f) < 1e-3f;
        CheckKey("weight-change-keeps-slope", weights);
    }

    // 5. Changing only the value keeps an Auto key Auto.
    {
        var session = new AnimationEditSession(null, MakeAnim(KeyInterpolation.Cubic, auto: true));
        bool ok = session.TryApplyKeyEdit(keyRef, 10, Axis, 8f, 3f, 9f, 0.5f, 0.75f, true, out _);
        var key = KeyAt(session, 10);
        bool auto = ok && key != null && key.AutoTangent && key.Interpolation == KeyInterpolation.Cubic &&
            MathF.Abs(key.Value.Y - 8f) < 1e-5f && MathF.Abs(key.InTangent.Y - 0.2f) < 1e-5f &&
            MathF.Abs(key.OutTangent.Y - 0.4f) < 1e-5f && MathF.Abs(key.InWeight - 0.5f) < 1e-5f;
        CheckKey("auto-preserved-value-change", auto);
    }

    Console.WriteLine(keyFailures == 0 ? "key-edit-test: all passed" : $"key-edit-test: {keyFailures} failed");
    return keyFailures == 0 ? 0 : 1;
}

// Muscle groups test with a real humanoid model. Usage: --muscle-test [model]
if (args.Length >= 1 && args[0] == "--muscle-test")
{
    string root = Environment.CurrentDirectory;
    string assetsDir = Path.Combine(root, "tests", "assets");
    if (!Directory.Exists(assetsDir))
        assetsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "assets"));
    string modelPath = args.Length > 1 ? args[1] : Path.Combine(assetsDir, "RobotExpressive.glb");
    int muscleFailures = 0;
    void Check(string name, bool ok, string detail)
    {
        if (!ok) muscleFailures++;
        Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name} {detail}");
    }
    var scene = ModelLoader.Load(modelPath);
    var map = HumanoidRigDetector.Detect(scene);
    Console.WriteLine($"muscle model={Path.GetFileName(modelPath)} humanoid={map.Count}");
    // Use the model rest pose (no channels) so direction checks do not depend on the clip pose at frame 0.
    var anim = new AnimationData { Name = "Rest", Duration = 1.0, TicksPerSecond = 30, Fps = 30 };
    var session = new AnimationEditSession(scene, anim) { AutoKey = AutoKeyMode.Off };
    var driver = new MuscleGroupDriver(session, map);
    Vector3 Pos(HumanBoneId id) => map.TryGetValue(id, out int n) && session.TryGetWorkingWorldPosition(n, out var p) ? p : Vector3.Zero;
    bool Has(params HumanBoneId[] ids) => ids.All(map.ContainsKey);
    MuscleControlDef Def(string key) => MuscleGroups.Controls.First(c => c.Key == key);
    static int KeyCount(AnimationEditSession s)
    {
        int count = 0;
        foreach (var ch in s.Animation.Channels)
        {
            count += ch.PositionKeys.Length + ch.ScalingKeys.Length;
            count += ch.RotationMode == RotationMode.Euler && ch.EulerKeys.Length > 0
                ? ch.EulerKeys.Length : ch.RotationKeys.Length;
        }
        return count;
    }
    static Dictionary<int, (Vector3 P, Quaternion R, Vector3 S)> CaptureLocals(AnimationEditSession s, int nodeCount)
    {
        var result = new Dictionary<int, (Vector3 P, Quaternion R, Vector3 S)>();
        for (int i = 0; i < nodeCount; i++)
            if (s.TryGetWorkingLocal(i, out var p, out var r, out var sc))
                result[i] = (p, Quaternion.Normalize(r), sc);
        return result;
    }
    static bool LocalsMatch(Dictionary<int, (Vector3 P, Quaternion R, Vector3 S)> a,
        Dictionary<int, (Vector3 P, Quaternion R, Vector3 S)> b, float tolerance)
    {
        if (a.Count != b.Count) return false;
        foreach (var (node, v) in a)
        {
            if (!b.TryGetValue(node, out var w)) return false;
            if (Vector3.Distance(v.P, w.P) > tolerance) return false;
            if (MathF.Abs(Quaternion.Dot(v.R, w.R)) < 1f - 1e-5f) return false;
            if (Vector3.Distance(v.S, w.S) > tolerance) return false;
        }
        return true;
    }
    static float PinDrift(AnimationEditSession s, MuscleGroupDriver d)
    {
        float max = 0f;
        foreach (var (node, target) in d.PinTargets)
            if (s.TryGetWorkingWorldPosition(node, out var now))
                max = MathF.Max(max, Vector3.Distance(now, target));
        return max;
    }
    static double QuatAngleDeg(Quaternion a, Quaternion b)
    {
        a = Quaternion.Normalize(a);
        b = Quaternion.Normalize(b);
        return 2.0 * Math.Acos(Math.Min(1.0, Math.Abs(Quaternion.Dot(a, b)))) * 180.0 / Math.PI;
    }
    void Reset()
    {
        session.ResetPose();
        driver.PinAnkles = false;
        driver.PinToes = false;
        driver.CapturePins(true);
    }

    Check("humanoid-map", Has(HumanBoneId.Hips, HumanBoneId.Head, HumanBoneId.LeftUpperArm, HumanBoneId.RightUpperArm,
        HumanBoneId.LeftHand, HumanBoneId.RightHand, HumanBoneId.LeftUpperLeg, HumanBoneId.RightUpperLeg,
        HumanBoneId.LeftLowerLeg, HumanBoneId.RightLowerLeg, HumanBoneId.LeftFoot, HumanBoneId.RightFoot,
        HumanBoneId.LeftToes, HumanBoneId.RightToes), $"{map.Count} bones");

    Vector3 Up = Vector3.Normalize(Pos(HumanBoneId.Head) - Pos(HumanBoneId.Hips));
    Vector3 Left = Pos(HumanBoneId.LeftUpperArm) - Pos(HumanBoneId.RightUpperArm);
    Left -= Up * Vector3.Dot(Left, Up);
    Left = Left.LengthSquared() > 1e-8f ? Vector3.Normalize(Left) : Vector3.Cross(Up, Vector3.UnitZ);
    Vector3 Fwd = Pos(HumanBoneId.LeftToes) - Pos(HumanBoneId.LeftFoot);
    Fwd -= Up * Vector3.Dot(Fwd, Up);
    Fwd = Fwd.LengthSquared() > 1e-8f ? Vector3.Normalize(Fwd) : Vector3.Normalize(Vector3.Cross(Left, Up));
    float height = Vector3.Distance(Pos(HumanBoneId.Hips), Pos(HumanBoneId.Head));
    float thr = MathF.Max(0.02f, height * 0.01f);
    float smallThr = MathF.Max(0.002f, height * 0.001f);
    Console.WriteLine($"axes up={Up} left={Left} fwd={Fwd} height={height:F2}");

    // Upper body.
    Reset();
    {
        var before = Pos(HumanBoneId.Head);
        driver.Apply(Def("upper.bend"), 0.5f);
        Vector3 d = Pos(HumanBoneId.Head) - before;
        Check("upper.bend-forward", Vector3.Dot(d, Fwd) > thr, $"dFwd={Vector3.Dot(d, Fwd):F2}");
    }
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftHand);
        var r0 = Pos(HumanBoneId.RightHand);
        driver.Apply(Def("upper.twist"), 0.5f);
        float dl = Vector3.Dot(Pos(HumanBoneId.LeftHand) - l0, Fwd);
        float dr = Vector3.Dot(Pos(HumanBoneId.RightHand) - r0, Fwd);
        Check("upper.twist-left", dl < -thr && dr > thr, $"leftFwd={dl:F2} rightFwd={dr:F2}");
    }
    Reset();
    {
        var before = Pos(HumanBoneId.Head);
        driver.Apply(Def("upper.side"), 0.5f);
        float dl = Vector3.Dot(Pos(HumanBoneId.Head) - before, Left);
        Check("upper.side-left", dl > thr, $"dLeft={dl:F2}");
    }
    Reset();
    {
        var before = Pos(HumanBoneId.Head);
        driver.Apply(Def("upper.head.nod"), 0.5f);
        Vector3 d = Pos(HumanBoneId.Head) - before;
        Check("head.nod-up", Vector3.Dot(d, Fwd) < -smallThr && Vector3.Dot(d, Up) > 0, $"dFwd={Vector3.Dot(d, Fwd):F2} dUp={Vector3.Dot(d, Up):F2}");
    }
    Reset();
    {
        var before = Pos(HumanBoneId.Head);
        driver.Apply(Def("upper.head.turn"), 0.5f);
        float dl = Vector3.Dot(Pos(HumanBoneId.Head) - before, Left);
        Check("head.turn-left", dl > 0, $"dLeft={dl:F2}");
    }
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftHand);
        var r0 = Pos(HumanBoneId.RightHand);
        driver.Apply(Def("upper.arm.raise"), 0.5f);
        float lu = Vector3.Dot(Pos(HumanBoneId.LeftHand) - l0, Up);
        float ru = Vector3.Dot(Pos(HumanBoneId.RightHand) - r0, Up);
        Check("arm.raise-up", lu > thr && ru > thr, $"leftUp={lu:F2} rightUp={ru:F2}");
    }
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftHand);
        var r0 = Pos(HumanBoneId.RightHand);
        driver.Apply(Def("upper.arm.forward"), 0.5f);
        float lf = Vector3.Dot(Pos(HumanBoneId.LeftHand) - l0, Fwd);
        float rf = Vector3.Dot(Pos(HumanBoneId.RightHand) - r0, Fwd);
        Check("arm.forward", lf > thr && rf > thr, $"leftFwd={lf:F2} rightFwd={rf:F2}");
    }
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftHand);
        var r0 = Pos(HumanBoneId.RightHand);
        driver.Apply(Def("upper.elbow"), 0.5f);
        float lf = Vector3.Dot(Pos(HumanBoneId.LeftHand) - l0, Fwd);
        float rf = Vector3.Dot(Pos(HumanBoneId.RightHand) - r0, Fwd);
        Check("elbow.forward", lf > thr && rf > thr, $"leftFwd={lf:F2} rightFwd={rf:F2}");
    }

    // Lower body.
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftLowerLeg);
        var r0 = Pos(HumanBoneId.RightLowerLeg);
        driver.Apply(Def("lower.legs.flex"), 0.5f);
        float lf = Vector3.Dot(Pos(HumanBoneId.LeftLowerLeg) - l0, Fwd);
        float rf = Vector3.Dot(Pos(HumanBoneId.RightLowerLeg) - r0, Fwd);
        Check("legs.flex-knees-forward", lf > thr && rf > thr, $"leftFwd={lf:F2} rightFwd={rf:F2}");
    }
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftLowerLeg);
        var r0 = Pos(HumanBoneId.RightLowerLeg);
        driver.Apply(Def("lower.hip"), 0.5f);
        float lf = Vector3.Dot(Pos(HumanBoneId.LeftLowerLeg) - l0, Fwd);
        float rf = Vector3.Dot(Pos(HumanBoneId.RightLowerLeg) - r0, Fwd);
        Check("hip-forward", lf > thr && rf > thr, $"leftFwd={lf:F2} rightFwd={rf:F2}");
    }
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftFoot);
        var r0 = Pos(HumanBoneId.RightFoot);
        driver.Apply(Def("lower.knee"), 0.5f);
        Vector3 ld = Pos(HumanBoneId.LeftFoot) - l0;
        Vector3 rd = Pos(HumanBoneId.RightFoot) - r0;
        Check("knee-back", Vector3.Dot(ld, Fwd) < -thr && Vector3.Dot(rd, Fwd) < -thr && Vector3.Dot(ld, Up) > 0,
            $"leftFwd={Vector3.Dot(ld, Fwd):F2} rightFwd={Vector3.Dot(rd, Fwd):F2}");
    }
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftToes);
        var r0 = Pos(HumanBoneId.RightToes);
        driver.Apply(Def("lower.ankle"), 0.5f);
        float lUp = Vector3.Dot(Pos(HumanBoneId.LeftToes) - l0, Up);
        float rUp = Vector3.Dot(Pos(HumanBoneId.RightToes) - r0, Up);
        Check("ankle-down", lUp < -smallThr && rUp < -smallThr, $"leftUp={lUp:F2} rightUp={rUp:F2}");
    }
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftLowerLeg);
        var r0 = Pos(HumanBoneId.RightLowerLeg);
        driver.Apply(Def("lower.open"), 0.5f);
        float ll = Vector3.Dot(Pos(HumanBoneId.LeftLowerLeg) - l0, Left);
        float rl = Vector3.Dot(Pos(HumanBoneId.RightLowerLeg) - r0, Left);
        Check("legs.open", ll > thr && rl < -thr, $"leftLeft={ll:F2} rightLeft={rl:F2}");
    }

    // Hands.
    Reset();
    {
        var l0 = Pos(HumanBoneId.LeftIndexDistal);
        var r0 = Pos(HumanBoneId.RightIndexDistal);
        driver.Apply(Def("hands.wrist"), 0.5f);
        float lu = Vector3.Dot(Pos(HumanBoneId.LeftIndexDistal) - l0, Up);
        float ru = Vector3.Dot(Pos(HumanBoneId.RightIndexDistal) - r0, Up);
        Check("wrist-down", lu < -smallThr && ru < -smallThr, $"leftUp={lu:F2} rightUp={ru:F2}");
    }
    (string Key, HumanBoneId Left, HumanBoneId Right)[] fingerChecks =
    {
        ("hands.thumb", HumanBoneId.LeftThumbDistal, HumanBoneId.RightThumbDistal),
        ("hands.index", HumanBoneId.LeftIndexDistal, HumanBoneId.RightIndexDistal),
        ("hands.middle", HumanBoneId.LeftMiddleDistal, HumanBoneId.RightMiddleDistal),
        ("hands.ring", HumanBoneId.LeftRingDistal, HumanBoneId.RightRingDistal),
        ("hands.little", HumanBoneId.LeftLittleDistal, HumanBoneId.RightLittleDistal)
    };
    foreach (var (key, leftTip, rightTip) in fingerChecks)
    {
        if (!Has(leftTip, rightTip, HumanBoneId.LeftHand, HumanBoneId.RightHand)) continue;
        Reset();
        float lb = Vector3.Distance(Pos(leftTip), Pos(HumanBoneId.LeftHand));
        float rb = Vector3.Distance(Pos(rightTip), Pos(HumanBoneId.RightHand));
        driver.Apply(Def(key), 0.5f);
        float la = Vector3.Distance(Pos(leftTip), Pos(HumanBoneId.LeftHand));
        float ra = Vector3.Distance(Pos(rightTip), Pos(HumanBoneId.RightHand));
        float minGain = MathF.Max(0.001f, height * 0.001f);
        Check(key + "-curl", lb - la > minGain && rb - ra > minGain,
            $"left {lb:F2}->{la:F2} right {rb:F2}->{ra:F2}");
    }
    Reset();
    {
        float lb = Vector3.Distance(Pos(HumanBoneId.LeftIndexDistal), Pos(HumanBoneId.LeftHand));
        float rb = Vector3.Distance(Pos(HumanBoneId.RightIndexDistal), Pos(HumanBoneId.RightHand));
        driver.Apply(Def("hands.fist"), 0.5f);
        float la = Vector3.Distance(Pos(HumanBoneId.LeftIndexDistal), Pos(HumanBoneId.LeftHand));
        float ra = Vector3.Distance(Pos(HumanBoneId.RightIndexDistal), Pos(HumanBoneId.RightHand));
        float minGain = MathF.Max(0.001f, height * 0.001f);
        Check("hands.fist-curl", lb - la > minGain && rb - ra > minGain, $"left {lb:F2}->{la:F2} right {rb:F2}->{ra:F2}");
    }

    // Undo/Redo must restore muscle pose edits even with Auto-key Off (no curve changes).
    Reset();
    {
        var before = Pos(HumanBoneId.Head);
        session.BeginEditGroup();
        driver.Apply(Def("upper.bend"), 1.0f);
        session.EndEditGroup();
        float moved = Vector3.Distance(Pos(HumanBoneId.Head), before);
        bool undoOk = session.Undo();
        float afterUndo = Vector3.Distance(Pos(HumanBoneId.Head), before);
        bool redoOk = session.Redo();
        float afterRedo = Vector3.Distance(Pos(HumanBoneId.Head), before);
        float undoDriftMax = MathF.Max(1e-4f, height * 5e-4f);
        Check("undo-redo-pose-auto-off", moved > thr && undoOk && afterUndo < undoDriftMax && redoOk && afterRedo > thr,
            $"moved={moved:F2} undoDrift={afterUndo:F5} redoDist={afterRedo:F2}");
    }

    // Auto-key Generate: one grouped slider adjustment is one undo step, including pinned ankles or toes.
    float historyPoseTolerance = MathF.Max(1e-4f, height * 5e-4f);
    float pinTolerance = MathF.Max(1e-4f, height * 5e-4f);
    void RunAutoKeyHistoryCase(string name, string controlKey, bool ankles, bool toes, AnimationData? source = null)
    {
        var s = new AnimationEditSession(scene, source ?? new AnimationData { Name = "History", Duration = 1.0, TicksPerSecond = 30, Fps = 30 })
        {
            AutoKey = AutoKeyMode.Generate
        };
        var d = new MuscleGroupDriver(s, map) { PinAnkles = ankles, PinToes = toes };
        s.ResetPose();
        d.CapturePins(true);
        var before = CaptureLocals(s, scene.Nodes.Count);
        int keysBefore = KeyCount(s);
        s.BeginEditGroup();
        d.Apply(Def(controlKey), 1.0f);
        s.EndEditGroup();
        var after = CaptureLocals(s, scene.Nodes.Count);
        int keysAfter = KeyCount(s);
        float driftAfter = PinDrift(s, d);
        bool changed = !LocalsMatch(before, after, historyPoseTolerance);
        bool pinOk = (!ankles && !toes) || driftAfter < pinTolerance;

        bool undoOk = s.Undo();
        int keysUndo = KeyCount(s);
        bool undoState = LocalsMatch(CaptureLocals(s, scene.Nodes.Count), before, historyPoseTolerance)
            && keysUndo == keysBefore && !s.CanUndo && s.CanRedo;
        s.ResetPose();
        bool undoKeys = LocalsMatch(CaptureLocals(s, scene.Nodes.Count), before, historyPoseTolerance);

        bool redoOk = s.Redo();
        int keysRedo = KeyCount(s);
        bool redoState = LocalsMatch(CaptureLocals(s, scene.Nodes.Count), after, historyPoseTolerance)
            && keysRedo == keysAfter && s.CanUndo && !s.CanRedo;
        float driftRedo = PinDrift(s, d);
        bool pinRedo = (!ankles && !toes) || driftRedo < pinTolerance;
        s.ResetPose();
        bool redoKeys = LocalsMatch(CaptureLocals(s, scene.Nodes.Count), after, historyPoseTolerance);

        Check(name, changed && keysAfter > 0 && keysAfter >= keysBefore && pinOk && undoOk && undoState && undoKeys
            && redoOk && redoState && pinRedo && redoKeys,
            $"changed={changed} keys={keysBefore}->{keysAfter} undoKeys={keysUndo} redoKeys={keysRedo} undo={undoOk} redo={redoOk} pinDrift={driftAfter:F5}/{driftRedo:F5}");
    }
    RunAutoKeyHistoryCase("undo-redo-autokey-slider", "upper.bend", false, false);
    RunAutoKeyHistoryCase("undo-redo-autokey-pin-ankles", "lower.legs.flex", true, false);
    RunAutoKeyHistoryCase("undo-redo-autokey-pin-toes", "lower.legs.flex", false, true);

    // Auto-key Update with pinned ankles: existing keys are updated, the group is one undo step, and pose and keys stay consistent.
    {
        var s = new AnimationEditSession(scene, new AnimationData { Name = "HistoryUpdate", Duration = 1.0, TicksPerSecond = 30, Fps = 30 })
        {
            AutoKey = AutoKeyMode.Generate
        };
        var d = new MuscleGroupDriver(s, map) { PinAnkles = true };
        s.ResetPose();
        d.CapturePins(true);
        s.BeginEditGroup();
        d.Apply(Def("lower.legs.flex"), 0.5f);
        s.EndEditGroup();
        var baseline = CaptureLocals(s, scene.Nodes.Count);
        int keysBaseline = KeyCount(s);
        s.AutoKey = AutoKeyMode.Update;
        s.BeginEditGroup();
        d.Apply(Def("lower.legs.flex"), 0.5f);
        s.EndEditGroup();
        var updated = CaptureLocals(s, scene.Nodes.Count);
        int keysUpdated = KeyCount(s);
        float driftUpdated = PinDrift(s, d);
        bool changed = !LocalsMatch(baseline, updated, historyPoseTolerance);

        bool undoOk = s.Undo();
        bool undoState = LocalsMatch(CaptureLocals(s, scene.Nodes.Count), baseline, historyPoseTolerance)
            && KeyCount(s) == keysBaseline && s.CanRedo;
        s.ResetPose();
        bool undoKeys = LocalsMatch(CaptureLocals(s, scene.Nodes.Count), baseline, historyPoseTolerance);

        bool redoOk = s.Redo();
        float driftRedo = PinDrift(s, d);
        bool redoState = LocalsMatch(CaptureLocals(s, scene.Nodes.Count), updated, historyPoseTolerance)
            && KeyCount(s) == keysUpdated && !s.CanRedo;
        s.ResetPose();
        bool redoKeys = LocalsMatch(CaptureLocals(s, scene.Nodes.Count), updated, historyPoseTolerance);

        Check("undo-redo-autokey-update-pin-ankles", changed && keysUpdated == keysBaseline && driftUpdated < pinTolerance
            && undoOk && undoState && undoKeys && redoOk && redoState && redoKeys && driftRedo < pinTolerance,
            $"changed={changed} keys={keysBaseline}->{keysUpdated} undo={undoOk} redo={redoOk} pinDrift={driftUpdated:F5}/{driftRedo:F5}");
    }

    // Pin tests: pinned parts stay in place and the hips move down.
    Reset();
    driver.PinAnkles = true;
    driver.CapturePins(true);
    Vector3 pinLeftFoot = Pos(HumanBoneId.LeftFoot), pinRightFoot = Pos(HumanBoneId.RightFoot), hips = Pos(HumanBoneId.Hips);
    driver.Apply(Def("lower.legs.flex"), 0.5f);
    driver.Apply(Def("lower.knee"), 0.3f);
    float lfDrift = Vector3.Distance(pinLeftFoot, Pos(HumanBoneId.LeftFoot));
    float rfDrift = Vector3.Distance(pinRightFoot, Pos(HumanBoneId.RightFoot));
    float hipDrop = -Vector3.Dot(Pos(HumanBoneId.Hips) - hips, Up);
    Check("pin-ankles", lfDrift < pinTolerance && rfDrift < pinTolerance && hipDrop > smallThr,
        $"leftDrift={lfDrift:F5} rightDrift={rfDrift:F5} hipDown={hipDrop:F2}");

    Reset();
    driver.PinToes = true;
    driver.CapturePins(true);
    Vector3 lt = Pos(HumanBoneId.LeftToes), rt = Pos(HumanBoneId.RightToes), hips2 = Pos(HumanBoneId.Hips);
    driver.Apply(Def("lower.legs.flex"), 0.5f);
    driver.Apply(Def("lower.ankle"), 0.3f);
    float ltDrift = Vector3.Distance(lt, Pos(HumanBoneId.LeftToes));
    float rtDrift = Vector3.Distance(rt, Pos(HumanBoneId.RightToes));
    float hipDrop2 = -Vector3.Dot(Pos(HumanBoneId.Hips) - hips2, Up);
    Check("pin-toes", ltDrift < pinTolerance && rtDrift < pinTolerance && hipDrop2 > smallThr,
        $"leftDrift={ltDrift:F5} rightDrift={rtDrift:F5} hipDown={hipDrop2:F2}");

    Reset();
    driver.PinAnkles = true;
    driver.PinToes = true;
    driver.CapturePins(true);
    Vector3 bothLeftFoot = Pos(HumanBoneId.LeftFoot), bothRightFoot = Pos(HumanBoneId.RightFoot);
    driver.Apply(Def("lower.legs.flex"), 0.5f);
    Check("pin-both-ankles-priority",
        Vector3.Distance(bothLeftFoot, Pos(HumanBoneId.LeftFoot)) < pinTolerance && Vector3.Distance(bothRightFoot, Pos(HumanBoneId.RightFoot)) < pinTolerance,
        $"leftDrift={Vector3.Distance(bothLeftFoot, Pos(HumanBoneId.LeftFoot)):F5} rightDrift={Vector3.Distance(bothRightFoot, Pos(HumanBoneId.RightFoot)):F5}");

    // Pin check on a real clip pose (if the file has an animation), to cover rotated or scaled roots.
    var clip = scene.Animations.FirstOrDefault(a => a.Channels.Count > 0);
    if (clip != null)
    {
        var clipSession = new AnimationEditSession(scene, clip) { AutoKey = AutoKeyMode.Off };
        var clipDriver = new MuscleGroupDriver(clipSession, map);
        clipSession.ResetPose();
        clipDriver.PinAnkles = true;
        clipDriver.CapturePins(true);
        Vector3 ClipPos(HumanBoneId id) => map.TryGetValue(id, out int n) && clipSession.TryGetWorkingWorldPosition(n, out var p) ? p : Vector3.Zero;
        Vector3 clipLeftFoot = ClipPos(HumanBoneId.LeftFoot), clipRightFoot = ClipPos(HumanBoneId.RightFoot);
        clipDriver.Apply(Def("lower.legs.flex"), 0.5f);
        float clipLeftDrift = Vector3.Distance(clipLeftFoot, ClipPos(HumanBoneId.LeftFoot));
        float clipRightDrift = Vector3.Distance(clipRightFoot, ClipPos(HumanBoneId.RightFoot));
        float exactPinTolerance = MathF.Max(1e-3f, height * 2e-5f);
        Check("pin-ankles-animated-asymmetric", clipLeftDrift < exactPinTolerance && clipRightDrift < exactPinTolerance,
            $"leftDrift={clipLeftDrift:F5} rightDrift={clipRightDrift:F5}");
        RunAutoKeyHistoryCase("undo-redo-autokey-pin-animated", "lower.legs.flex", true, false, clip);
    }

    // IK on the real rig: the left foot reaches a nearby target by rotating the humanoid leg bones, skipping
    // Assimp transform helper nodes (they stay untouched and get no keys).
    if (Has(HumanBoneId.LeftFoot, HumanBoneId.LeftUpperLeg, HumanBoneId.LeftLowerLeg))
    {
        var ikSession = new AnimationEditSession(scene, new AnimationData { Name = "IK", Duration = 1.0, TicksPerSecond = 30, Fps = 30 })
        {
            AutoKey = AutoKeyMode.Generate, IkPlane = IkPlane.XY
        };
        int footNode = map[HumanBoneId.LeftFoot];
        int upperNode = map[HumanBoneId.LeftUpperLeg];
        int lowerNode = map[HumanBoneId.LeftLowerLeg];
        ikSession.TryGetWorkingWorldPosition(footNode, out var ikFootStart);
        ikSession.TryGetWorkingLocal(upperNode, out _, out var ikUpperBefore, out _);
        ikSession.TryGetWorkingLocal(lowerNode, out _, out var ikLowerBefore, out _);
        Vector3 ikTarget = ikFootStart + Up * (height * 0.05f) + Fwd * (height * 0.12f);
        bool ikSolved = ikSession.SolveIk(footNode, ikTarget);
        ikSession.TryGetWorkingWorldPosition(footNode, out var ikFootEnd);
        ikSession.TryGetWorkingLocal(upperNode, out _, out var ikUpperAfter, out _);
        ikSession.TryGetWorkingLocal(lowerNode, out _, out var ikLowerAfter, out _);
        float ikError = Vector3.Distance(ikFootEnd, ikTarget);
        double ikUpperDeg = QuatAngleDeg(ikUpperAfter, ikUpperBefore);
        double ikLowerDeg = QuatAngleDeg(ikLowerAfter, ikLowerBefore);
        bool ikHelpersKept = true;
        for (int i = 0; i < scene.Nodes.Count && ikHelpersKept; i++)
        {
            string name = scene.Nodes[i].Name ?? "";
            if (!name.Contains("$AssimpFbx$", StringComparison.OrdinalIgnoreCase)) continue;
            ikSession.TryGetWorkingLocal(i, out var hp, out var hr, out var hs);
            ikHelpersKept = Vector3.Distance(hp, scene.Nodes[i].BasePosition) < 1e-4f
                && QuatAngleDeg(hr, scene.Nodes[i].BaseRotation) < 0.01
                && Vector3.Distance(hs, scene.Nodes[i].BaseScale) < 1e-4f;
        }
        bool ikHelperKeys = ikSession.Animation.Channels.Any(c => c.NodeIndex >= 0 && c.NodeIndex < scene.Nodes.Count
            && (scene.Nodes[c.NodeIndex].Name ?? "").Contains("$AssimpFbx$", StringComparison.OrdinalIgnoreCase));
        bool ikRealKeys = ikSession.Animation.Channels.Any(c => c.NodeIndex == upperNode || c.NodeIndex == lowerNode);
        Check("ik-real-rig", ikSolved && ikError < MathF.Max(1e-3f, height * 1e-3f) && (ikUpperDeg > 0.1 || ikLowerDeg > 0.1)
            && ikHelpersKept && !ikHelperKeys && ikRealKeys,
            $"err={ikError:F5} upper={ikUpperDeg:0.##} lower={ikLowerDeg:0.##} helpers={ikHelpersKept} helperKeys={ikHelperKeys} realKeys={ikRealKeys}");
    }

    Console.WriteLine(muscleFailures == 0 ? "muscle-test: all passed" : $"muscle-test: {muscleFailures} failed");
    return muscleFailures == 0 ? 0 : 1;
}

// Retarget + FBX export round-trip test. Usage: --retarget-test [target] [source]
if (args.Length >= 1 && args[0] == "--retarget-test")
{
    string root = Environment.CurrentDirectory;
    string assetsDir = Path.Combine(root, "tests", "assets");
    if (!Directory.Exists(assetsDir))
        assetsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "assets"));
    string targetPath = args.Length > 1 ? args[1] : Path.Combine(assetsDir, "RobotExpressive.glb");
    string sourcePath = args.Length > 2 ? args[2] : Path.Combine(assetsDir, "SambaDancing.fbx");
    int retargetFailures = 0;
    void Check(string name, bool ok, string detail)
    {
        if (!ok) retargetFailures++;
        Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name} {detail}");
    }

    var target = ModelLoader.Load(targetPath);
    var source = ModelLoader.Load(sourcePath);
    var targetMap = HumanoidRigDetector.Detect(target);
    var sourceMap = HumanoidRigDetector.Detect(source);
    Console.WriteLine($"target bones {targetMap.Count}: " + string.Join(", ", targetMap.OrderBy(k => k.Key).Select(k => $"{k.Key}={target.Nodes[k.Value].Name}")));
    Console.WriteLine($"source bones {sourceMap.Count}: " + string.Join(", ", sourceMap.OrderBy(k => k.Key).Select(k => $"{k.Key}={source.Nodes[k.Value].Name}")));
    Check("target-humanoid", targetMap.Count >= 10 && targetMap.ContainsKey(HumanBoneId.Hips), $"{targetMap.Count} bones");
    Check("source-humanoid", sourceMap.Count >= 10 && sourceMap.ContainsKey(HumanBoneId.Hips), $"{sourceMap.Count} bones");

    // Multilingual bone detection: Spanish, Japanese and VRM names must resolve to all 22 bones.
    static ModelScene SyntheticRig(params string[] names)
    {
        var s = new ModelScene { FileName = "synthetic", FilePath = "synthetic" };
        s.Nodes.Add(new NodeData { Name = "Root" });
        foreach (string name in names) s.Nodes.Add(new NodeData { Name = name });
        return s;
    }
    void CheckRig(string label, ModelScene rig, params string[] names)
    {
        for (int i = 0; i < names.Length; i++) rig.Nodes[i + 1].Name = names[i];
        var map = HumanoidRigDetector.Detect(rig);
        Console.WriteLine($"{label} bones {map.Count}: " + string.Join(", ", map.OrderBy(k => k.Key).Select(k => $"{k.Key}={rig.Nodes[k.Value].Name}")));
        Check($"{label}-humanoid", map.Count == 22, $"{map.Count}/22");
    }
    var spanishRig = SyntheticRig(new string[22]);
    CheckRig("spanish", spanishRig, "Cadera", "Columna", "Pecho", "PechoAlto", "Cuello", "Cabeza",
        "HombroIzquierdo", "BrazoIzquierdo", "CodoIzquierdo", "MuñecaIzquierda",
        "HombroDerecho", "BrazoDerecho", "AntebrazoDerecho", "ManoDerecha",
        "MusloIzquierdo", "RodillaIzquierda", "PieIzquierdo", "DedosIzquierdo",
        "MusloDerecho", "PantorrillaDerecha", "PieDerecho", "DedosDerecho");
    var japaneseRig = SyntheticRig(new string[22]);
    CheckRig("japanese", japaneseRig, "下半身", "上半身", "胸", "上胸", "首", "頭",
        "左肩", "左腕", "左ひじ", "左手首", "右肩", "右腕", "右ひじ", "右手首",
        "左もも", "左ひざ", "左足首", "左つま先", "右もも", "右ひざ", "右足首", "右つま先");
    var vrmRig = SyntheticRig(new string[22]);
    CheckRig("vrm", vrmRig, "J_Bip_C_Hips", "J_Bip_C_Spine", "J_Bip_C_Chest", "J_Bip_C_UpperChest", "J_Bip_C_Neck", "J_Bip_C_Head",
        "J_Bip_L_Shoulder", "J_Bip_L_UpperArm", "J_Bip_L_LowerArm", "J_Bip_L_Hand",
        "J_Bip_R_Shoulder", "J_Bip_R_UpperArm", "J_Bip_R_LowerArm", "J_Bip_R_Hand",
        "J_Bip_L_UpperLeg", "J_Bip_L_LowerLeg", "J_Bip_L_Foot", "J_Bip_L_Toes",
        "J_Bip_R_UpperLeg", "J_Bip_R_LowerLeg", "J_Bip_R_Foot", "J_Bip_R_Toes");

    // Blender Spanish suffixes: Brazo.I / Brazo.D, BrazoIzq / BrazoDer, and Pierna as shin when Muslo exists.
    var spanishBlenderRig = SyntheticRig(new string[22]);
    CheckRig("spanish-blender", spanishBlenderRig, "Caderas", "Columna", "Pecho", "PechoAlto", "Cuello", "Cabeza",
        "Hombro.I", "Brazo.I", "Antebrazo.I", "Mano.I",
        "Hombro.D", "Brazo.D", "Antebrazo.D", "Mano.D",
        "Muslo.I", "Pierna.I", "Pie.I", "Dedos.I",
        "Muslo.D", "Pierna.D", "Pie.D", "Dedos.D");
    var spanishAbbrevRig = SyntheticRig(new string[22]);
    CheckRig("spanish-abbrev", spanishAbbrevRig, "Pelvis", "Espalda", "Tórax", "PechoAlto", "Cuello", "Cabeza",
        "HombroIzq", "BrazoIzq", "CodoIzq", "MuñecaIzq",
        "HombroDer", "BrazoDer", "AntebrazoDer", "ManoDer",
        "PiernaIzq", "RodillaIzq", "PieIzq", "DedosIzq",
        "PiernaDer", "RodillaDer", "PieDer", "DedosDer");

    // Rigify-style names: DEF-spine, DEF-upper_arm.L, DEF-thigh.R...
    var rigifyRig = SyntheticRig(new string[22]);
    CheckRig("rigify", rigifyRig, "DEF-pelvis", "DEF-spine", "DEF-chest", "DEF-upper_chest", "DEF-neck", "DEF-head",
        "DEF-shoulder.L", "DEF-upper_arm.L", "DEF-forearm.L", "DEF-hand.L",
        "DEF-shoulder.R", "DEF-upper_arm.R", "DEF-forearm.R", "DEF-hand.R",
        "DEF-thigh.L", "DEF-shin.L", "DEF-foot.L", "DEF-toe.L",
        "DEF-thigh.R", "DEF-shin.R", "DEF-foot.R", "DEF-toe.R");
    Check("rigify-def-spine", rigifyRig.Nodes[HumanoidRigDetector.Detect(rigifyRig)[HumanBoneId.Spine]].Name == "DEF-spine", "DEF-spine -> Spine");

    // 3ds Max Biped names: Bip01 L Thigh, Bip01 Spine1, Bip01 L Toe0...
    var bipedRig = SyntheticRig(new string[22]);
    CheckRig("biped", bipedRig, "Bip01 Pelvis", "Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2", "Bip01 Neck", "Bip01 Head",
        "Bip01 L Clavicle", "Bip01 L UpperArm", "Bip01 L Forearm", "Bip01 L Hand",
        "Bip01 R Clavicle", "Bip01 R UpperArm", "Bip01 R Forearm", "Bip01 R Hand",
        "Bip01 L Thigh", "Bip01 L Calf", "Bip01 L Foot", "Bip01 L Toe0",
        "Bip01 R Thigh", "Bip01 R Calf", "Bip01 R Foot", "Bip01 R Toe0");
    var bipedMap = HumanoidRigDetector.Detect(bipedRig);
    Check("biped-l-thigh", bipedMap.TryGetValue(HumanBoneId.LeftUpperLeg, out int bipedThigh) && bipedRig.Nodes[bipedThigh].Name == "Bip01 L Thigh", "Bip01 L Thigh -> LeftUpperLeg");

    // Real MMD / PMX naming: fullwidth ２ (上半身２), IK/twist/helper bones (左腕+, 左腕捩, 左足D, 左足0, 左足先EX).
    var mmdRig = SyntheticRig("センター", "グルーブ", "腰", "下半身", "上半身", "上半身２", "首", "頭",
        "左肩", "左腕", "左腕+", "左腕捩", "左腕ＩＫ", "左ひじ", "左ひじ+", "左手首",
        "右肩", "右腕", "右腕+", "右ひじ", "右手首",
        "左足0", "左足", "左足D", "左ひざ", "左足首", "左つま先", "左足先EX",
        "右足", "右ひざ", "右足首", "右つま先");
    var mmdMap = HumanoidRigDetector.Detect(mmdRig);
    string MmdName(HumanBoneId id) => mmdMap.TryGetValue(id, out int idx) ? mmdRig.Nodes[idx].Name : "-";
    Console.WriteLine($"mmd-real bones {mmdMap.Count}: " + string.Join(", ", mmdMap.OrderBy(k => k.Key).Select(k => $"{k.Key}={MmdName(k.Key)}")));
    Check("mmd-fullwidth-chest", MmdName(HumanBoneId.Chest) == "上半身２", $"Chest={MmdName(HumanBoneId.Chest)}");
    Check("mmd-skip-arm-helpers", MmdName(HumanBoneId.LeftUpperArm) == "左腕", $"LeftUpperArm={MmdName(HumanBoneId.LeftUpperArm)}");
    Check("mmd-skip-leg-helpers", MmdName(HumanBoneId.LeftUpperLeg) == "左足", $"LeftUpperLeg={MmdName(HumanBoneId.LeftUpperLeg)}");
    Check("mmd-skip-toe-helpers", MmdName(HumanBoneId.LeftToes) == "左つま先", $"LeftToes={MmdName(HumanBoneId.LeftToes)}");
    Check("mmd-no-upperchest", !mmdMap.ContainsKey(HumanBoneId.UpperChest) && mmdMap.Count == 21, $"{mmdMap.Count}/21");

    // Fase A (1): finger bones and toes fallback.
    var fingerRig = SyntheticRig(new string[52]);
    var fingerNames = new List<string>
    {
        "J_Bip_C_Hips", "J_Bip_C_Spine", "J_Bip_C_Chest", "J_Bip_C_UpperChest", "J_Bip_C_Neck", "J_Bip_C_Head",
        "J_Bip_L_Shoulder", "J_Bip_L_UpperArm", "J_Bip_L_LowerArm", "J_Bip_L_Hand",
        "J_Bip_R_Shoulder", "J_Bip_R_UpperArm", "J_Bip_R_LowerArm", "J_Bip_R_Hand",
        "J_Bip_L_UpperLeg", "J_Bip_L_LowerLeg", "J_Bip_L_Foot", "J_Bip_L_Toes",
        "J_Bip_R_UpperLeg", "J_Bip_R_LowerLeg", "J_Bip_R_Foot", "J_Bip_R_Toes"
    };
    foreach (string side in new[] { "L", "R" })
        foreach (string finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
            foreach (string seg in new[] { "Proximal", "Intermediate", "Distal" })
                fingerNames.Add($"J_Bip_{side}_{finger}{seg}");
    for (int i = 0; i < fingerRig.Nodes.Count - 1; i++) fingerRig.Nodes[i + 1].Name = fingerNames[i];
    var fingerMap = HumanoidRigDetector.Detect(fingerRig);
    Check("fingers-vrm", fingerMap.Count == 52
        && fingerRig.Nodes[fingerMap[HumanBoneId.LeftIndexProximal]].Name == "J_Bip_L_IndexProximal"
        && fingerRig.Nodes[fingerMap[HumanBoneId.RightLittleDistal]].Name == "J_Bip_R_LittleDistal"
        && fingerRig.Nodes[fingerMap[HumanBoneId.LeftThumbProximal]].Name == "J_Bip_L_ThumbProximal", $"{fingerMap.Count}/52");
    var mixamoFingerRig = SyntheticRig(
        "mixamorig:LeftHandThumb1", "mixamorig:LeftHandIndex2", "mixamorig:RightHandRing3",
        "右親指1", "左中指1", "右小指３",
        "Bip01 L Finger1", "Bip01 R Finger12",
        "DEF-ring.03.L", "f_middle.03.R");
    var mixamoFingerMap = HumanoidRigDetector.Detect(mixamoFingerRig);
    bool FingerIs(HumanBoneId id, string expected)
        => mixamoFingerMap.TryGetValue(id, out int idx) && mixamoFingerRig.Nodes[idx].Name == expected;
    Check("fingers-multilingual", FingerIs(HumanBoneId.LeftThumbProximal, "mixamorig:LeftHandThumb1")
        && FingerIs(HumanBoneId.LeftIndexIntermediate, "mixamorig:LeftHandIndex2")
        && FingerIs(HumanBoneId.RightRingDistal, "mixamorig:RightHandRing3")
        && FingerIs(HumanBoneId.RightThumbIntermediate, "右親指1")
        && FingerIs(HumanBoneId.LeftMiddleProximal, "左中指1")
        && FingerIs(HumanBoneId.RightLittleDistal, "右小指３")
        && FingerIs(HumanBoneId.LeftIndexProximal, "Bip01 L Finger1")
        && FingerIs(HumanBoneId.RightIndexDistal, "Bip01 R Finger12")
        && FingerIs(HumanBoneId.LeftRingDistal, "DEF-ring.03.L")
        && FingerIs(HumanBoneId.RightMiddleDistal, "f_middle.03.R")
        && mixamoFingerMap.Count == 10, $"{mixamoFingerMap.Count} finger bones");
    var noToesRig = SyntheticRig("Hips", "Spine", "Chest", "Neck", "Head", "LeftUpperArm", "LeftLowerArm", "LeftHand",
        "RightUpperArm", "RightLowerArm", "RightHand", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot",
        "RightUpperLeg", "RightLowerLeg", "RightFoot");
    var noToesMap = HumanoidRigDetector.Detect(noToesRig);
    Check("toes-fallback-foot", noToesMap.TryGetValue(HumanBoneId.LeftToes, out int fbLeft) && noToesMap.TryGetValue(HumanBoneId.LeftFoot, out int ffLeft) && fbLeft == ffLeft
        && noToesMap.TryGetValue(HumanBoneId.RightToes, out int fbRight) && noToesMap.TryGetValue(HumanBoneId.RightFoot, out int ffRight) && fbRight == ffRight,
        $"toes={noToesMap.Count(id => id.Key is HumanBoneId.LeftToes or HumanBoneId.RightToes)} fallback");

    // Fase A (2, 3): time adjustments (speed, trim, loop, offset) and root offset.
    static AnimationData MakeSpin(double duration, int node)
    {
        var anim = new AnimationData { Name = "spin", Duration = duration, TicksPerSecond = 30 };
        int frames = Math.Max(1, (int)Math.Round(duration * 30));
        var rk = new QuaternionKeyData[frames + 1];
        var pk = new VectorKeyData[frames + 1];
        for (int f = 0; f <= frames; f++)
        {
            double t = f / 30.0;
            float angle = (float)(Math.Min(t, duration) / duration * MathF.PI / 2f);
            rk[f] = new QuaternionKeyData { Time = f, Value = Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle) };
            pk[f] = new VectorKeyData { Time = f, Value = new Vector3((float)t, 0, 0) };
        }
        anim.Channels.Add(new AnimationChannelData { NodeIndex = node, RotationKeys = rk, PositionKeys = pk });
        return anim;
    }
    static Vector3 SampleTestPos(AnimationData anim, double seconds)
    {
        var keys = anim.Channels[0].PositionKeys;
        double tick = seconds * anim.TicksPerSecond;
        if (tick <= keys[0].Time) return keys[0].Value;
        if (tick >= keys[^1].Time) return keys[^1].Value;
        int lo = 0;
        while (lo + 1 < keys.Length && keys[lo + 1].Time <= tick) lo++;
        var a = keys[lo]; var b = keys[lo + 1];
        float f = b.Time > a.Time ? (float)((tick - a.Time) / (b.Time - a.Time)) : 0;
        return Vector3.Lerp(a.Value, b.Value, f);
    }
    static double QuatAngleDeg(Quaternion q) => 2.0 * Math.Acos(Math.Min(1.0, Math.Abs(q.W))) * 180.0 / Math.PI;
    static double AngleBetweenDeg(Quaternion a, Quaternion b)
    {
        a = Quaternion.Normalize(a);
        b = Quaternion.Normalize(b);
        return 2.0 * Math.Acos(Math.Min(1.0, Math.Abs(Quaternion.Dot(a, b)))) * 180.0 / Math.PI;
    }
    static Quaternion SampleTestRot(AnimationData anim, double seconds)
    {
        var keys = anim.Channels[0].RotationKeys;
        double tick = seconds * anim.TicksPerSecond;
        if (tick <= keys[0].Time) return keys[0].Value;
        if (tick >= keys[^1].Time) return keys[^1].Value;
        int lo = 0;
        while (lo + 1 < keys.Length && keys[lo + 1].Time <= tick) lo++;
        var a = keys[lo]; var b = keys[lo + 1];
        float f = b.Time > a.Time ? (float)((tick - a.Time) / (b.Time - a.Time)) : 0;
        return Quaternion.Normalize(Quaternion.Slerp(a.Value, b.Value, f));
    }
    var spin = MakeSpin(1.0, 1);
    var fastSpin = AnimationRetargeter.AdjustTime(spin, 2.0, 0, 0, 1, 0);
    Check("adjust-speed", fastSpin != null && Math.Abs(fastSpin.Duration - 0.5) < 0.05 && Math.Abs(SampleTestPos(fastSpin, 0.25).X - 0.5) < 0.06,
        fastSpin == null ? "null" : $"dur={fastSpin.Duration:0.###} pos(0.25).x={SampleTestPos(fastSpin, 0.25).X:0.###}");
    var trimmedSpin = AnimationRetargeter.AdjustTime(spin, 1.0, 0.25, 0.75, 1, 0);
    Check("adjust-trim", trimmedSpin != null && Math.Abs(trimmedSpin.Duration - 0.5) < 0.05
        && Math.Abs(SampleTestPos(trimmedSpin, 0).X - 0.25) < 0.06 && Math.Abs(SampleTestPos(trimmedSpin, 0.45).X - 0.70) < 0.08,
        trimmedSpin == null ? "null" : $"dur={trimmedSpin.Duration:0.###} start={SampleTestPos(trimmedSpin, 0).X:0.###}");
    var loopedSpin = AnimationRetargeter.AdjustTime(spin, 1.0, 0.25, 0.75, 3, 0);
    Check("adjust-loop", loopedSpin != null && Math.Abs(loopedSpin.Duration - 1.5) < 0.05
        && Math.Abs(SampleTestPos(loopedSpin, 0).X - SampleTestPos(loopedSpin, 0.5).X) < 0.02
        && Math.Abs(SampleTestPos(loopedSpin, 0.5).X - SampleTestPos(loopedSpin, 1.0).X) < 0.02,
        loopedSpin == null ? "null" : $"dur={loopedSpin.Duration:0.###}");
    var delayedSpin = AnimationRetargeter.AdjustTime(spin, 1.0, 0, 0, 1, 0.5);
    Check("adjust-delay", delayedSpin != null && Math.Abs(delayedSpin.Duration - 1.5) < 0.05
        && Math.Abs(SampleTestPos(delayedSpin, 0).X) < 0.02 && Math.Abs(SampleTestPos(delayedSpin, 0.75).X - 0.25) < 0.06,
        delayedSpin == null ? "null" : $"dur={delayedSpin.Duration:0.###}");
    var advancedSpin = AnimationRetargeter.AdjustTime(spin, 1.0, 0, 0, 1, -0.25);
    Check("adjust-advance", advancedSpin != null && Math.Abs(advancedSpin.Duration - 0.75) < 0.05 && Math.Abs(SampleTestPos(advancedSpin, 0).X - 0.25) < 0.06,
        advancedSpin == null ? "null" : $"dur={advancedSpin.Duration:0.###}");
    var offsetSpin = MakeSpin(1.0, 1);
    AnimationRetargeter.OffsetRoot(offsetSpin, 1, new Vector3(1f, 2f, 3f));
    var offsetPos = SampleTestPos(offsetSpin, 0);
    Check("root-offset", Math.Abs(offsetPos.X - 1f) < 1e-4 && Math.Abs(offsetPos.Y - 2f) < 1e-4 && Math.Abs(offsetPos.Z - 3f) < 1e-4, $"pos={offsetPos}");

    // Fase B (11): bake to a frame range and fps.
    var rangeBaked = AnimationRetargeter.Resample(spin, 15, 30, 30);
    Check("resample-range", rangeBaked != null && rangeBaked.TicksPerSecond == 30 && Math.Abs(rangeBaked.Duration - 0.5) < 0.05
        && rangeBaked.Channels[0].PositionKeys.Length == 16
        && Math.Abs(SampleTestPos(rangeBaked, 0).X - 0.5) < 0.06 && Math.Abs(SampleTestPos(rangeBaked, 0.45).X - 0.95) < 0.06,
        rangeBaked == null ? "null" : $"dur={rangeBaked.Duration:0.###} tps={rangeBaked.TicksPerSecond} start={SampleTestPos(rangeBaked, 0).X:0.###}");
    var bake60 = AnimationRetargeter.Resample(spin, 0, 0, 60);
    Check("resample-60fps", bake60 != null && bake60.TicksPerSecond == 60 && Math.Abs(bake60.Duration - 1.0) < 0.05
        && bake60.Channels[0].PositionKeys.Length == 61 && Math.Abs(SampleTestPos(bake60, 0.5).X - 0.5) < 0.06,
        bake60 == null ? "null" : $"dur={bake60.Duration:0.###} tps={bake60.TicksPerSecond} keys={bake60.Channels[0].PositionKeys.Length}");
    var shortBake = AnimationRetargeter.Resample(spin, 0, 30, 60);
    Check("resample-half-range", shortBake != null && shortBake.TicksPerSecond == 60 && Math.Abs(shortBake.Duration - 0.5) < 0.05
        && shortBake.Channels[0].PositionKeys.Length == 31,
        shortBake == null ? "null" : $"dur={shortBake.Duration:0.###} keys={shortBake.Channels[0].PositionKeys.Length}");

    // Fase A (5): fixed pose and blend of two target animations.
    var composeScene = new ModelScene { FileName = "compose", FilePath = "compose" };
    composeScene.Nodes.Add(new NodeData { Name = "Root" });
    composeScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0, BasePosition = new Vector3(0, 1, 0), BaseLocal = Matrix4x4.CreateTranslation(0, 1, 0) });
    var pose0 = AnimationComposer.BuildPose(spin, 0, "p0");
    var poseHalf = AnimationComposer.BuildPose(spin, 0.5, "p05");
    var pose1 = AnimationComposer.BuildPose(spin, 1.0, "p1");
    Check("compose-pose", poseHalf != null && poseHalf.Duration <= 0.05 && poseHalf.Channels.Count == 1
        && Math.Abs(QuatAngleDeg(SampleTestRot(poseHalf, 0)) - 45.0) < 3.0,
        poseHalf == null ? "null" : $"dur={poseHalf.Duration:0.###} angle={QuatAngleDeg(SampleTestRot(poseHalf, 0)):0.##}");
    var blend = pose0 != null && pose1 != null ? AnimationComposer.Blend(composeScene, pose0, pose1, 0.5, "mix") : null;
    var blendA = pose0 != null && pose1 != null ? AnimationComposer.Blend(composeScene, pose0, pose1, 0.0, "a") : null;
    Check("compose-blend", blend != null && blendA != null
        && Math.Abs(QuatAngleDeg(SampleTestRot(blend, 0)) - 45.0) < 3.0 && Math.Abs(QuatAngleDeg(SampleTestRot(blendA, 0))) < 1.0,
        blend == null ? "null" : $"angle={QuatAngleDeg(SampleTestRot(blend, 0)):0.##}");
    var morphBlendA = new AnimationData { Name = "morphA", Duration = 1.0, TicksPerSecond = 10 };
    morphBlendA.MorphChannels.Add(new MorphChannelData
    {
        MeshIndex = 0,
        TargetIndex = 2,
        Keys = new[] { new MorphKeyData { Time = 0, Value = 0f }, new MorphKeyData { Time = 10, Value = 1f } }
    });
    var morphBlendB = new AnimationData { Name = "morphB", Duration = 1.0, TicksPerSecond = 10 };
    morphBlendB.MorphChannels.Add(new MorphChannelData
    {
        MeshIndex = 0,
        TargetIndex = 2,
        Keys = new[] { new MorphKeyData { Time = 0, Value = 1f }, new MorphKeyData { Time = 10, Value = 1f } }
    });
    var morphBlend = AnimationComposer.Blend(composeScene, morphBlendA, morphBlendB, 0.5, "morphmix", 10);
    float morphBlendMid = morphBlend != null && morphBlend.MorphChannels.Count == 1
        ? AnimationSampler.SampleMorph(morphBlend.MorphChannels[0].Keys, 5)
        : float.NaN;
    var morphJoin = AnimationComposer.JoinWithCrossfade(composeScene, morphBlendA, morphBlendB, 0.0, "morphjoin", 10);
    bool morphJoinOk = morphJoin != null && morphJoin.MorphChannels.Count == 1 && morphJoin.Playable;
    Check("compose-blend-morph", morphBlend != null && morphBlend.MorphChannels.Count == 1
        && morphBlend.MorphChannels[0].MeshIndex == 0 && morphBlend.MorphChannels[0].TargetIndex == 2
        && Math.Abs(morphBlendMid - 0.75f) < 1e-3f && morphJoinOk,
        $"mid={morphBlendMid:0.###} join={morphJoinOk}");

    // Loop check and join with crossfade.
    var loopBefore = LoopCloser.Check(spin);
    var loopClosed = LoopCloser.CloseLoop(spin, "closed");
    var loopAfter = loopClosed != null ? LoopCloser.Check(loopClosed) : null;
    Check("loop-check-close", loopBefore != null && !loopBefore.Closes && loopBefore.MaxRotationDeg > 45
        && loopAfter != null && loopAfter.Closes && loopAfter.MaxRotationDeg < 1.0 && loopAfter.MaxPosition < 1e-3
        && loopClosed!.Channels[0].PositionKeys.Length == spin.Channels[0].PositionKeys.Length,
        loopBefore == null || loopAfter == null ? "null" : $"before={loopBefore.MaxRotationDeg:0.#} after={loopAfter.MaxRotationDeg:0.###}");
    var joined = fastSpin != null ? AnimationComposer.JoinWithCrossfade(composeScene, spin, fastSpin, 0.25, "join") : null;
    Check("compose-join", joined != null && Math.Abs(joined.Duration - 1.25) < 0.05 && joined.TicksPerSecond == 30
        && Math.Abs(SampleTestPos(joined, 0).X) < 0.05 && Math.Abs(SampleTestPos(joined, 0.5).X - 0.5) < 0.05
        && Math.Abs(SampleTestPos(joined, 0.875).X - 0.5625) < 0.05
        && Math.Abs(SampleTestPos(joined, 1.267).X - 1.0) < 0.02,
        joined == null ? "null" : $"dur={joined.Duration:0.###} mid={SampleTestPos(joined, 0.5).X:0.###} end={SampleTestPos(joined, 1.25).X:0.###}");

    // Fase H1: interpolation modes, tangents and the common animation evaluator.
    var curveKeys = new[]
    {
        new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Step },
        new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0), Interpolation = KeyInterpolation.Cubic, OutTangent = new Vector3(2, 0, 0) },
        new VectorKeyData { Time = 20, Value = new Vector3(20, 0, 0) }
    };
    float stepX = AnimationSampler.SampleVector(curveKeys, 5).X;
    float cubicX = AnimationSampler.SampleVector(curveKeys, 15).X;
    Check("curve-step-cubic", Math.Abs(stepX) < 1e-4f && Math.Abs(cubicX - 17.5f) < 1e-3f, $"step={stepX:0.###} cubic={cubicX:0.###}");
    var weightedKeys = new[]
    {
        new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0), Interpolation = KeyInterpolation.Cubic, OutTangent = new Vector3(2, 0, 0), OutWeight = 0.5f },
        new VectorKeyData { Time = 20, Value = new Vector3(20, 0, 0) }
    };
    float weightedX = AnimationSampler.SampleVector(weightedKeys, 15).X;
    Check("curve-tangent-weight", Math.Abs(weightedX - 16.25f) < 1e-3f, $"x={weightedX:0.###}");
    var morphKeys = new[]
    {
        new MorphKeyData { Time = 0, Value = 0f, Interpolation = KeyInterpolation.Step },
        new MorphKeyData { Time = 10, Value = 1f, Interpolation = KeyInterpolation.Cubic },
        new MorphKeyData { Time = 20, Value = 0f }
    };
    float morphStep = AnimationSampler.SampleMorph(morphKeys, 5);
    float morphCubic = AnimationSampler.SampleMorph(morphKeys, 15);
    Check("curve-morph", Math.Abs(morphStep) < 1e-4f && Math.Abs(morphCubic - 0.5f) < 1e-3f, $"step={morphStep:0.###} cubic={morphCubic:0.###}");

    var cubicAnim = new AnimationData { Name = "cubic", Duration = 1.0, TicksPerSecond = 30 };
    cubicAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero, Interpolation = KeyInterpolation.Cubic },
            new VectorKeyData { Time = 30, Value = new Vector3(10, 0, 0) }
        }
    });
    float expectedMid = AnimationSampler.SampleVector(cubicAnim.Channels[0].PositionKeys, 15).X;
    var cubicBaked = AnimationRetargeter.Resample(cubicAnim, 0, 0, 60);
    var cubicPose = AnimationComposer.BuildPose(cubicAnim, 0.5, "pose");
    float bakedMid = cubicBaked != null && cubicBaked.Channels.Count > 0 && cubicBaked.Channels[0].PositionKeys.Length > 30 ? cubicBaked.Channels[0].PositionKeys[30].Value.X : float.NaN;
    float poseMid = cubicPose != null && cubicPose.Channels.Count > 0 && cubicPose.Channels[0].PositionKeys.Length > 0 ? cubicPose.Channels[0].PositionKeys[0].Value.X : float.NaN;
    Check("curve-bake-evaluator", Math.Abs(expectedMid - 5f) < 1e-3f && Math.Abs(bakedMid - expectedMid) < 1e-3f && Math.Abs(poseMid - expectedMid) < 1e-3f
        && AnimationSampler.RequiresBake(cubicAnim), $"mid={expectedMid:0.###} baked={bakedMid:0.###} pose={poseMid:0.###}");

    var eulerChannel = new AnimationChannelData
    {
        NodeIndex = 1,
        RotationMode = RotationMode.Euler,
        EulerKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero },
            new VectorKeyData { Time = 10, Value = new Vector3(0, 90, 0) }
        }
    };
    Quaternion eulerMid = AnimationSampler.SampleRotation(eulerChannel, 5);
    double eulerMidDeg = AngleBetweenDeg(eulerMid, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4f));
    Vector3 eulerSample = new(30, -40, 15);
    Vector3 eulerBack = AnimationSampler.ToEuler(AnimationSampler.FromEuler(eulerSample));
    double eulerRound = Math.Max(Math.Abs(eulerBack.X - eulerSample.X), Math.Max(Math.Abs(eulerBack.Y - eulerSample.Y), Math.Abs(eulerBack.Z - eulerSample.Z)));
    Check("rotation-euler", eulerMidDeg < 0.05 && eulerRound < 0.05, $"midDiff={eulerMidDeg:0.###} round={eulerRound:0.###}");

    var progressiveChannel = new AnimationChannelData
    {
        NodeIndex = 1,
        RotationMode = RotationMode.ProgressiveQuaternion,
        RotationKeys = new[]
        {
            new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
            new QuaternionKeyData { Time = 10, Value = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f) }
        },
        ProgressionKeys = new[]
        {
            new ScalarKeyData { Time = 0, Value = 0f },
            new ScalarKeyData { Time = 5, Value = 80f },
            new ScalarKeyData { Time = 10, Value = 90f }
        }
    };
    Quaternion progressiveMid = AnimationSampler.SampleRotation(progressiveChannel, 5);
    double progressiveDeg = QuatAngleDeg(progressiveMid);
    Check("rotation-progressive", Math.Abs(progressiveDeg - 80.0) < 0.5, $"deg={progressiveDeg:0.##}");

    var evalScene = new ModelScene { FileName = "eval", FilePath = "eval" };
    evalScene.Nodes.Add(new NodeData { Name = "Root" });
    evalScene.Nodes.Add(new NodeData { Name = "Joint", Parent = 0, BasePosition = Vector3.Zero, BaseLocal = Matrix4x4.Identity });
    evalScene.Nodes.Add(new NodeData { Name = "Tip", Parent = 1, BasePosition = new Vector3(1, 0, 0), BaseLocal = Matrix4x4.CreateTranslation(1, 0, 0) });
    var evalAnim = new AnimationData { Name = "eval", Duration = 1.0, TicksPerSecond = 1 };
    evalAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Step },
            new VectorKeyData { Time = 1, Value = new Vector3(5, 0, 0) }
        },
        RotationMode = RotationMode.Euler,
        EulerKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero },
            new VectorKeyData { Time = 1, Value = new Vector3(0, 90, 0) }
        }
    });
    evalScene.Animations.Add(evalAnim);
    var evalAnimator = new SceneAnimator(evalScene);
    evalAnimator.Apply(0, 0.25);
    bool evalStepOk = evalAnimator.TryGetNodeWorldPosition(1, out var evalPosEarly) && Math.Abs(evalPosEarly.X) < 1e-4f;
    evalAnimator.Apply(0, 0.5);
    bool evalMidOk = evalAnimator.TryGetNodeWorldPosition(2, out var evalTip) && Math.Abs(evalTip.X - 0.7071f) < 0.01f && Math.Abs(evalTip.Z + 0.7071f) < 0.01f;
    evalAnimator.Apply(0, 1.0);
    bool evalEndOk = evalAnimator.TryGetNodeWorldPosition(2, out var evalTipEnd) && Math.Abs(evalTipEnd.X - 5f) < 0.01f && Math.Abs(evalTipEnd.Z + 1f) < 0.01f;
    Check("sampler-preview", evalStepOk && evalMidOk && evalEndOk, $"step={evalStepOk} mid={(evalMidOk ? evalTip.X : float.NaN):0.###},{(evalMidOk ? evalTip.Z : float.NaN):0.###} end={(evalEndOk ? evalTipEnd.X : float.NaN):0.###},{(evalEndOk ? evalTipEnd.Z : float.NaN):0.###}");

    string curveDir = Path.Combine(Path.GetTempPath(), "chowme-retarget-test");
    Directory.CreateDirectory(curveDir);
    string curveGlbPath = Path.Combine(curveDir, "curve-export.glb");
    var exportCurveAnim = new AnimationData { Name = "CurveExport", TicksPerSecond = 2, Duration = 1.0 };
    exportCurveAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = target.Nodes.Count > 1 ? 1 : 0,
        RotationMode = RotationMode.Euler,
        EulerKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero },
            new VectorKeyData { Time = 2, Value = new Vector3(0, 90, 0) }
        }
    });
    SceneExporter.Export(target, curveGlbPath, ModelExportFormat.Glb, new[] { exportCurveAnim });
    var curveReloaded = ModelLoader.Load(curveGlbPath);
    var curveReloadedAnim = curveReloaded.Animations.FirstOrDefault(a => a.Playable);
    var curveReloadedChannel = curveReloadedAnim?.Channels.FirstOrDefault(c => c.RotationKeys.Length > 0);
    Quaternion curveExportMid = curveReloadedAnim != null && curveReloadedChannel != null
        ? AnimationSampler.SampleRotation(curveReloadedChannel, 0.5 * curveReloadedAnim.TicksPerSecond)
        : Quaternion.Identity;
    double curveExportDeg = AngleBetweenDeg(curveExportMid, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4f));
    Check("curves-export-bake", curveReloadedAnim != null && curveReloadedChannel != null && curveExportDeg < 2.0,
        $"degDiff={curveExportDeg:0.###} tps={(curveReloadedAnim != null ? curveReloadedAnim.TicksPerSecond : 0)}");

    // Fase H2: Animation Editor session (rows, frame cursor, key add/delete/move/copy/paste and undo).
    var editorScene = new ModelScene { FileName = "editor", FilePath = "editor" };
    editorScene.Nodes.Add(new NodeData { Name = "Root" });
    editorScene.Nodes.Add(new NodeData { Name = "Hand", Parent = 0 });
    editorScene.Nodes.Add(new NodeData { Name = "Head", Parent = 0 });
    var editorAnim = new AnimationData { Name = "editMe", Duration = 2.0, TicksPerSecond = 10 };
    editorAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0) },
            new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(20, 0, 0) }
        },
        RotationKeys = new[]
        {
            new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
            new QuaternionKeyData { Time = 20, Value = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f) }
        },
        ScalingKeys = new[] { new VectorKeyData { Time = 0, Value = Vector3.One } }
    });
    editorAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 2,
        RotationMode = RotationMode.Euler,
        EulerKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero },
            new VectorKeyData { Time = 20, Value = new Vector3(0, 90, 0) }
        }
    });
    var editSession = new AnimationEditSession(editorScene, editorAnim);
    var editorRows = editSession.Rows();
    Check("editor-rows", editSession.Fps == 10 && editSession.LastFrame == 20 && editorRows.Count == 4
        && editorRows[0].NodeName == "Hand" && editorRows[0].Kind == AnimationPropertyKind.Position && editorRows[0].Frames.SequenceEqual(new[] { 0, 10, 20 })
        && editorRows[1].Kind == AnimationPropertyKind.Rotation && editorRows[1].Frames.SequenceEqual(new[] { 0, 20 })
        && editorRows[2].Kind == AnimationPropertyKind.Scale && editorRows[2].Frames.SequenceEqual(new[] { 0 })
        && editorRows[3].NodeIndex == 2 && editorRows[3].Kind == AnimationPropertyKind.Rotation && editorRows[3].Frames.SequenceEqual(new[] { 0, 20 }),
        $"fps={editSession.Fps} last={editSession.LastFrame} rows={editorRows.Count}");

    bool addedKey = editSession.AddKey(1, AnimationPropertyKind.Position, 5);
    var posAfterAdd = editSession.Animation.Channels[0].PositionKeys;
    var keyAt5 = posAfterAdd.FirstOrDefault(k => Math.Abs(k.Time - 5) < 1e-6);
    Check("editor-add-key", addedKey && keyAt5 != null && Math.Abs(keyAt5.Value.X - 5f) < 1e-3f
        && !editSession.AddKey(1, AnimationPropertyKind.Position, 5)
        && editSession.Rows()[0].Frames.SequenceEqual(new[] { 0, 5, 10, 20 }),
        keyAt5 == null ? "missing" : $"x={keyAt5.Value.X:0.###} frames={string.Join(",", editSession.Rows()[0].Frames)}");

    editSession.SetCurrentFrame(5);
    editSession.SelectKey(new AnimationKeyRef(1, AnimationPropertyKind.Position, 5), false);
    int movedFrames = editSession.MoveSelectedKeys(3);
    var posAfterMove = editSession.Animation.Channels[0].PositionKeys;
    var movedKey = posAfterMove.FirstOrDefault(k => Math.Abs(k.Time - 8) < 1e-6);
    Check("editor-move-key", movedFrames == 3 && movedKey != null && Math.Abs(movedKey.Value.X - 5f) < 1e-3f
        && editSession.SelectedKeys.Count == 1 && editSession.SelectedKeys[0].Frame == 8
        && editSession.Rows()[0].Frames.SequenceEqual(new[] { 0, 8, 10, 20 }),
        $"moved={movedFrames} found={movedKey != null} sel={editSession.SelectedKeys.FirstOrDefault().Frame}");

    editSession.SelectKey(new AnimationKeyRef(1, AnimationPropertyKind.Position, 0), false);
    int clampLow = editSession.MoveSelectedKeys(-4);
    editSession.SelectKey(new AnimationKeyRef(1, AnimationPropertyKind.Position, 20), false);
    int clampHigh = editSession.MoveSelectedKeys(99);
    Check("editor-move-clamp", clampLow == 0 && clampHigh == 0 && editSession.Rows()[0].Frames.SequenceEqual(new[] { 0, 8, 10, 20 }),
        $"low={clampLow} high={clampHigh}");

    editSession.SelectKey(new AnimationKeyRef(1, AnimationPropertyKind.Position, 8), false);
    int copied = editSession.CopySelectedKeys();
    editSession.SetCurrentFrame(2);
    int pasted = editSession.PasteAtCursor();
    var pastedKey = editSession.Animation.Channels[0].PositionKeys.FirstOrDefault(k => Math.Abs(k.Time - 2) < 1e-6);
    Check("editor-copy-paste", copied == 1 && pasted == 1 && pastedKey != null && Math.Abs(pastedKey.Value.X - 5f) < 1e-3f
        && editSession.SelectedKeys.Count == 1 && editSession.SelectedKeys[0].Frame == 2
        && editSession.Rows()[0].Frames.SequenceEqual(new[] { 0, 2, 8, 10, 20 }),
        $"copied={copied} pasted={pasted} x={(pastedKey != null ? pastedKey.Value.X : float.NaN):0.###}");

    bool undoOk = editSession.Undo() && editSession.Rows()[0].Frames.SequenceEqual(new[] { 0, 8, 10, 20 });
    bool redoOk = editSession.Redo() && editSession.Rows()[0].Frames.SequenceEqual(new[] { 0, 2, 8, 10, 20 });
    Check("editor-undo-redo", undoOk && redoOk && editSession.HasChanges && editSession.CanUndo && !editSession.CanRedo,
        $"undo={undoOk} redo={redoOk}");

    editSession.SelectKey(new AnimationKeyRef(1, AnimationPropertyKind.Position, 2), false);
    int deleted = editSession.DeleteSelectedKeys();
    Check("editor-delete-key", deleted == 1 && editSession.SelectedKeys.Count == 0
        && editSession.Rows()[0].Frames.SequenceEqual(new[] { 0, 8, 10, 20 }),
        $"deleted={deleted} frames={string.Join(",", editSession.Rows()[0].Frames)}");

    bool addedEuler = editSession.AddKey(2, AnimationPropertyKind.Rotation, 10);
    var eulerKeys = editSession.Animation.Channels[1].EulerKeys;
    var eulerKey10 = eulerKeys.FirstOrDefault(k => Math.Abs(k.Time - 10) < 1e-6);
    Check("editor-euler-key", addedEuler && eulerKey10 != null && Math.Abs(eulerKey10.Value.Y - 45f) < 0.01f,
        eulerKey10 == null ? "missing" : $"y={eulerKey10.Value.Y:0.###}");

    var cubicEditorAnim = new AnimationData { Name = "cubicEdit", Duration = 2.0, TicksPerSecond = 10 };
    cubicEditorAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Cubic, OutTangent = new Vector3(10, 0, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(20, 0, 0) }
        }
    });
    var cubicEditSession = new AnimationEditSession(editorScene, cubicEditorAnim);
    bool addedCubic = cubicEditSession.AddKey(1, AnimationPropertyKind.Position, 10);
    var cubicInserted = cubicEditSession.Animation.Channels[0].PositionKeys.FirstOrDefault(k => Math.Abs(k.Time - 10) < 1e-6);
    Check("editor-add-cubic-key", addedCubic && cubicInserted != null && cubicInserted.Interpolation == KeyInterpolation.Cubic
        && Math.Abs(cubicInserted.Value.X - 35f) < 0.05f,
        cubicInserted == null ? "missing" : $"x={cubicInserted.Value.X:0.###} interp={cubicInserted.Interpolation}");

    var curveCloneSource = new AnimationData { Name = "cloneCurves", Duration = 1.0, TicksPerSecond = 10 };
    curveCloneSource.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        RotationMode = RotationMode.ProgressiveQuaternion,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(1, 2, 3), Interpolation = KeyInterpolation.Cubic, InTangent = new Vector3(4, 5, 6), OutTangent = new Vector3(7, 8, 9), InWeight = 0.5f, OutWeight = 0.25f }
        },
        RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = Quaternion.Identity, Interpolation = KeyInterpolation.Step } },
        ProgressionKeys = new[] { new ScalarKeyData { Time = 0, Value = 3f, Interpolation = KeyInterpolation.Cubic, OutTangent = 2f } },
        EulerKeys = new[] { new VectorKeyData { Time = 0, Value = new Vector3(10, 20, 30) } }
    });
    var curveClone = AnimationCloner.Clone(curveCloneSource);
    var cloneCh = curveClone.Channels[0];
    Check("editor-clone-curves", cloneCh.RotationMode == RotationMode.ProgressiveQuaternion
        && cloneCh.PositionKeys[0].Interpolation == KeyInterpolation.Cubic && cloneCh.PositionKeys[0].OutTangent == new Vector3(7, 8, 9)
        && cloneCh.PositionKeys[0].OutWeight == 0.25f && cloneCh.RotationKeys[0].Interpolation == KeyInterpolation.Step
        && cloneCh.ProgressionKeys.Length == 1 && cloneCh.ProgressionKeys[0].OutTangent == 2f && cloneCh.EulerKeys[0].Value == new Vector3(10, 20, 30),
        $"mode={cloneCh.RotationMode} posKeys={cloneCh.PositionKeys.Length}");

    // Fase H3: curvas y tangentes (Auto, Libre, Lineal, Constante y Peso) y edición de valores desde la curva.
    var autoKeys = new[]
    {
        new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true },
        new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true },
        new VectorKeyData { Time = 20, Value = new Vector3(30, 0, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true }
    };
    float autoMid = AnimationSampler.SampleVector(autoKeys, 5).X;
    float autoMidEnd = AnimationSampler.SampleVector(autoKeys, 15).X;
    var weightedAutoKeys = new[]
    {
        new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true },
        new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true, OutWeight = 0.5f, InWeight = 0.5f },
        new VectorKeyData { Time = 20, Value = new Vector3(30, 0, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true }
    };
    float autoWeightedMid = AnimationSampler.SampleVector(weightedAutoKeys, 5).X;
    var autoAnim = new AnimationData { Name = "autoBake", Duration = 2.0, TicksPerSecond = 10 };
    autoAnim.Channels.Add(new AnimationChannelData { NodeIndex = 0, PositionKeys = autoKeys });
    bool autoBake = AnimationSampler.RequiresBake(autoAnim);
    Check("curves-auto-tangent", Math.Abs(autoMid - 3.125f) < 1e-3f && Math.Abs(autoMidEnd - 21.875f) < 1e-3f
        && Math.Abs(autoWeightedMid - 4.0625f) < 1e-3f && autoBake,
        $"mid={autoMid:0.####} end={autoMidEnd:0.####} weighted={autoWeightedMid:0.####} bake={autoBake}");

    var tangentScene = new ModelScene { FileName = "tangent", FilePath = "tangent" };
    tangentScene.Nodes.Add(new NodeData { Name = "Root" });
    tangentScene.Nodes.Add(new NodeData { Name = "Arm", Parent = 0 });
    var tangentAnim = new AnimationData { Name = "tangents", Duration = 2.0, TicksPerSecond = 10 };
    tangentAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0) },
            new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(30, 0, 0) }
        }
    });
    var tangentSession = new AnimationEditSession(tangentScene, tangentAnim);
    var middleKey = new AnimationKeyRef(1, AnimationPropertyKind.Position, 10);
    tangentSession.SelectKey(middleKey, false);
    float tangentSample(double frame)
    {
        var ks = tangentSession.GetCurveKeys(1, AnimationPropertyKind.Position)!;
        return AnimationSampler.SampleVector(ks, tangentSession.TickAtFrame(frame)).X;
    }
    VectorKeyData middleData() => tangentSession.GetCurveKeys(1, AnimationPropertyKind.Position)!.First(k => tangentSession.FrameOfTime(k.Time) == 10);
    bool modeAuto = tangentSession.SetTangentMode(new[] { middleKey }, CurveTangentMode.Auto) == 1 && tangentSession.GetTangentMode(middleKey) == CurveTangentMode.Auto;
    bool autoShape = Math.Abs(tangentSample(15) - 21.875f) < 1e-3f;
    bool modeLinear = tangentSession.SetTangentMode(new[] { middleKey }, CurveTangentMode.Linear) == 1 && tangentSession.GetTangentMode(middleKey) == CurveTangentMode.Linear && Math.Abs(tangentSample(15) - 20f) < 1e-3f;
    bool modeStep = tangentSession.SetTangentMode(new[] { middleKey }, CurveTangentMode.Step) == 1 && tangentSession.GetTangentMode(middleKey) == CurveTangentMode.Step && Math.Abs(tangentSample(15) - 10f) < 1e-3f;
    bool modeFree = tangentSession.SetTangentMode(new[] { middleKey }, CurveTangentMode.Free) == 1 && tangentSession.GetTangentMode(middleKey) == CurveTangentMode.Free;
    var freeKey = middleData();
    bool freeInit = Math.Abs(freeKey.InTangent.X - 1.5f) < 1e-3f && Math.Abs(freeKey.OutTangent.X - 1.5f) < 1e-3f;
    bool handleEdit = tangentSession.SetKeyTangent(middleKey, 0, true, 4f);
    var editedKey = middleData();
    bool handleShape = Math.Abs(editedKey.OutTangent.X - 4f) < 1e-4f && Math.Abs(editedKey.InTangent.X - 1.5f) < 1e-3f
        && Math.Abs(tangentSample(15) - 25f) < 1e-3f && tangentSession.GetTangentMode(middleKey) == CurveTangentMode.Free;
    Check("curves-tangent-modes", modeAuto && autoShape && modeLinear && modeStep && modeFree && freeInit && handleEdit && handleShape,
        $"auto={modeAuto && autoShape} linear={modeLinear} step={modeStep} free={modeFree && freeInit} handle={handleEdit && handleShape}");

    bool weightSet = tangentSession.SetKeyWeights(middleKey, 0.5f, 0.5f);
    var weightKey = middleData();
    bool weightMode = weightSet && tangentSession.GetTangentMode(middleKey) == CurveTangentMode.Weight
        && Math.Abs(weightKey.InWeight - 0.5f) < 1e-4f && Math.Abs(weightKey.OutWeight - 0.5f) < 1e-4f;
    bool weightShape = Math.Abs(tangentSample(15) - 22.5f) < 1e-3f;
    bool autoResets = tangentSession.SetTangentMode(new[] { middleKey }, CurveTangentMode.Auto) == 1;
    var resetKey = middleData();
    bool autoReset = autoResets && resetKey.AutoTangent && !resetKey.WeightedTangent && resetKey.InWeight == 1f && resetKey.OutWeight == 1f;
    Check("curves-weight", weightMode && weightShape && autoReset, $"weight={weightMode} shape={tangentSample(15):0.####} reset={autoReset}");

    bool setValue = tangentSession.SetKeyValue(middleKey, 1, 7f);
    var valueKey = middleData();
    bool valueSet = setValue && Math.Abs(valueKey.Value.Y - 7f) < 1e-4f && Math.Abs(valueKey.Value.X - 10f) < 1e-4f && Math.Abs(valueKey.Value.Z) < 1e-4f;
    bool valueUndo = tangentSession.Undo() && Math.Abs(middleData().Value.Y) < 1e-4f;
    Check("curves-value-edit", valueSet && valueUndo, $"set={valueSet} undo={valueUndo}");

    bool quatRowNoCurve = editSession.GetCurveKeys(1, AnimationPropertyKind.Rotation) == null
        && editSession.GetTangentMode(new AnimationKeyRef(1, AnimationPropertyKind.Rotation, 0)) == null;
    bool eulerRowHasCurve = editSession.GetCurveKeys(2, AnimationPropertyKind.Rotation) != null
        && editSession.GetTangentMode(new AnimationKeyRef(2, AnimationPropertyKind.Rotation, 0)) == CurveTangentMode.Linear;
    bool eulerModeChanged = editSession.SetTangentMode(new[] { new AnimationKeyRef(2, AnimationPropertyKind.Rotation, 0) }, CurveTangentMode.Auto) == 1;
    var eulerKeysAfter = editSession.Animation.Channels[1].EulerKeys;
    bool eulerChanged = eulerModeChanged && eulerKeysAfter[0].Interpolation == KeyInterpolation.Cubic && eulerKeysAfter[0].AutoTangent;
    Check("curves-euler-row", quatRowNoCurve && eulerRowHasCurve && eulerChanged,
        $"quatNull={quatRowNoCurve} eulerHas={eulerRowHasCurve} eulerChanged={eulerChanged}");

    var flagClone = AnimationCloner.CloneKey(new VectorKeyData { Time = 0, Value = Vector3.One, Interpolation = KeyInterpolation.Cubic, AutoTangent = true, WeightedTangent = true });
    bool flagCloneOk = flagClone.AutoTangent && flagClone.WeightedTangent;
    Check("curves-clone-flags", flagCloneOk, $"auto={flagClone.AutoTangent} weighted={flagClone.WeightedTangent}");

    // Fase H4: pose y Auto-key (Off/Update/Generate), huesos modificados, referencia, copiar/pegar/espejo.
    var poseSceneH4 = new ModelScene { FileName = "poseh4", FilePath = "poseh4" };
    poseSceneH4.Nodes.Add(new NodeData { Name = "Root" });
    poseSceneH4.Nodes.Add(new NodeData { Name = "Arm_Left", Parent = 0, BasePosition = new Vector3(1, 1, 0) });
    poseSceneH4.Nodes.Add(new NodeData { Name = "Arm_Right", Parent = 0, BasePosition = new Vector3(-1, 1, 0) });
    poseSceneH4.Nodes.Add(new NodeData { Name = "Leg.L", Parent = 0, BasePosition = new Vector3(0.5f, 0, 0) });
    poseSceneH4.Nodes.Add(new NodeData { Name = "Leg.R", Parent = 0, BasePosition = new Vector3(-0.5f, 0, 0) });
    poseSceneH4.Nodes.Add(new NodeData { Name = "Center", Parent = 0, BasePosition = new Vector3(0, 2, 0) });
    var poseAnimH4 = new AnimationData { Name = "poseWork", Duration = 2.0, TicksPerSecond = 10 };
    poseAnimH4.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(1, 1, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(1, 2, 0) }
        },
        RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = Quaternion.Identity } }
    });

    var genSession = new AnimationEditSession(poseSceneH4, poseAnimH4) { AutoKey = AutoKeyMode.Generate };
    genSession.SetCurrentFrame(10);
    genSession.TryGetReferenceLocal(1, out var genRefPos, out _, out _);
    bool genRefAt10 = Vector3.Distance(genRefPos, new Vector3(1, 1.5f, 0)) < 1e-3f;
    bool genRot = genSession.RotateBone(1, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f));
    var genCh1 = genSession.Animation.Channels.First(c => c.NodeIndex == 1);
    var genRotKey = genCh1.RotationKeys.FirstOrDefault(k => genSession.FrameOfTime(k.Time) == 10);
    double genRotDeg = genRotKey != null ? AngleBetweenDeg(genRotKey.Value, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)) : 999;
    bool genMove = genSession.MoveBone(2, new Vector3(0.5f, 0, 0));
    var genCh2 = genSession.Animation.Channels.FirstOrDefault(c => c.NodeIndex == 2);
    var genPosKey2 = genCh2?.PositionKeys.FirstOrDefault(k => genSession.FrameOfTime(k.Time) == 10);
    bool genNewChannel = genPosKey2 != null && Vector3.Distance(genPosKey2.Value, new Vector3(-0.5f, 1, 0)) < 1e-3f;
    bool genRedBoth = genSession.ModifiedBones.Contains(1) && genSession.ModifiedBones.Contains(2);
    genSession.SetReferencePose();
    bool genRefClears = genSession.ModifiedBones.Count == 0;
    genSession.TryGetWorkingLocal(2, out var genWork2, out _, out _);
    bool genRefKeeps = Vector3.Distance(genWork2, new Vector3(-0.5f, 1, 0)) < 1e-3f;
    genSession.ResetPose();
    genSession.TryGetWorkingLocal(2, out var genReset2, out _, out _);
    bool genResetFromKeys = Vector3.Distance(genReset2, new Vector3(-0.5f, 1, 0)) < 1e-3f && genSession.ModifiedBones.Count == 0;
    Check("pose-autokey-generate", genRefAt10 && genRot && genRotKey != null && genRotDeg < 0.05 && genMove && genNewChannel
        && genRedBoth && genRefClears && genRefKeeps && genResetFromKeys,
        $"ref10={genRefAt10} rotDeg={genRotDeg:0.###} newCh={genNewChannel} red={genRedBoth} ref={genRefClears && genRefKeeps} reset={genResetFromKeys}");

    var offSession = new AnimationEditSession(poseSceneH4, poseAnimH4) { AutoKey = AutoKeyMode.Off };
    offSession.SetCurrentFrame(10);
    bool offRot = offSession.RotateBone(1, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 4f));
    var offCh1 = offSession.Animation.Channels.First(c => c.NodeIndex == 1);
    bool offNoKey = !offCh1.RotationKeys.Any(k => offSession.FrameOfTime(k.Time) == 10) && !offSession.HasChanges;
    bool offRed = offSession.ModifiedBones.Contains(1);
    var offPreview = offSession.BuildPreviewAnimation();
    var offPrevCh = offPreview.Channels.FirstOrDefault(c => c.NodeIndex == 1);
    Quaternion offPoseRot = offPrevCh != null ? AnimationSampler.SampleRotation(offPrevCh, offSession.TickAtFrame(10)) : Quaternion.Identity;
    double offPreviewDeg = AngleBetweenDeg(offPoseRot, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 4f));
    bool offPreviewShows = !ReferenceEquals(offPreview, offSession.Animation) && offPreviewDeg < 0.05;
    var updSession = new AnimationEditSession(poseSceneH4, poseAnimH4) { AutoKey = AutoKeyMode.Update };
    updSession.SetCurrentFrame(10);
    bool updRot = updSession.RotateBone(1, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 4f));
    var updCh1 = updSession.Animation.Channels.First(c => c.NodeIndex == 1);
    bool updNoNewKey = !updCh1.RotationKeys.Any(k => updSession.FrameOfTime(k.Time) == 10) && updSession.ModifiedBones.Contains(1);
    bool updMove = updSession.MoveBone(1, new Vector3(0, 0.5f, 0));
    bool updNoNewPos = updSession.Animation.Channels.First(c => c.NodeIndex == 1).PositionKeys.Length == 2;
    bool updAddPos = updSession.AddKey(1, AnimationPropertyKind.Position, 10);
    bool updMove2 = updSession.MoveBone(1, new Vector3(0, 0.5f, 0));
    var updPosKey = updSession.Animation.Channels.First(c => c.NodeIndex == 1).PositionKeys.FirstOrDefault(k => updSession.FrameOfTime(k.Time) == 10);
    bool updUpdates = updAddPos && updMove2 && updPosKey != null && Math.Abs(updPosKey.Value.Y - 2f) < 1e-3f && updSession.HasChanges;
    Check("pose-autokey-modes", offRot && offNoKey && offRed && offPreviewShows && updRot && updNoNewKey && updMove && updNoNewPos && updUpdates,
        $"off={offNoKey && offRed && offPreviewShows} previewDeg={offPreviewDeg:0.###} upd={updNoNewKey && updUpdates} posY={(updPosKey != null ? updPosKey.Value.Y : float.NaN):0.###}");

    var mirrorSession = new AnimationEditSession(poseSceneH4, poseAnimH4) { AutoKey = AutoKeyMode.Generate };
    mirrorSession.SetCurrentFrame(5);
    mirrorSession.RotateBone(1, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f));
    mirrorSession.MoveBone(1, new Vector3(1, 0, 0));
    mirrorSession.MoveBone(5, new Vector3(0.5f, 0, 0));
    var copiedPose = mirrorSession.CapturePose();
    var mirroredPose = mirrorSession.MirrorPose(copiedPose);
    Quaternion expectedMirroredRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2f);
    bool mirrorMap = Vector3.Distance(mirroredPose.Bones[2].Position, new Vector3(-2, 1.25f, 0)) < 1e-3f
        && AngleBetweenDeg(mirroredPose.Bones[2].Rotation, expectedMirroredRot) < 0.05
        && Vector3.Distance(mirroredPose.Bones[1].Position, new Vector3(1, 1, 0)) < 1e-3f
        && AngleBetweenDeg(mirroredPose.Bones[1].Rotation, Quaternion.Identity) < 0.05
        && Vector3.Distance(mirroredPose.Bones[5].Position, new Vector3(-0.5f, 2, 0)) < 1e-3f
        && Vector3.Distance(mirroredPose.Bones[4].Position, new Vector3(-0.5f, 0, 0)) < 1e-3f;

    var copyPasteSession = new AnimationEditSession(poseSceneH4, poseAnimH4) { AutoKey = AutoKeyMode.Generate };
    copyPasteSession.SetCurrentFrame(5);
    int pasteCount = copyPasteSession.PastePose(copiedPose);
    copyPasteSession.TryGetWorkingLocal(1, out var cpPos, out var cpRot, out _);
    var cpCh1 = copyPasteSession.Animation.Channels.FirstOrDefault(c => c.NodeIndex == 1);
    var cpPosKey = cpCh1?.PositionKeys.FirstOrDefault(k => copyPasteSession.FrameOfTime(k.Time) == 5);
    var cpRotKey = cpCh1?.RotationKeys.FirstOrDefault(k => copyPasteSession.FrameOfTime(k.Time) == 5);
    bool copyPasteOk = pasteCount == 2 && Vector3.Distance(cpPos, new Vector3(2, 1.25f, 0)) < 1e-3f
        && AngleBetweenDeg(cpRot, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)) < 0.05
        && cpPosKey != null && Vector3.Distance(cpPosKey.Value, new Vector3(2, 1.25f, 0)) < 1e-3f
        && cpRotKey != null && AngleBetweenDeg(cpRotKey.Value, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)) < 0.05;

    var pasteMirrorSession = new AnimationEditSession(poseSceneH4, poseAnimH4) { AutoKey = AutoKeyMode.Generate };
    pasteMirrorSession.SetCurrentFrame(5);
    int pasteMirrorCount = pasteMirrorSession.PastePose(copiedPose, mirror: true);
    pasteMirrorSession.TryGetWorkingLocal(2, out var pmPos, out var pmRot, out _);
    pasteMirrorSession.TryGetWorkingLocal(5, out var pmCenter, out _, out _);
    var pmCh2 = pasteMirrorSession.Animation.Channels.FirstOrDefault(c => c.NodeIndex == 2);
    bool pasteMirrorKeys = pmCh2 != null
        && pmCh2.PositionKeys.Any(k => pasteMirrorSession.FrameOfTime(k.Time) == 5)
        && pmCh2.RotationKeys.Any(k => pasteMirrorSession.FrameOfTime(k.Time) == 5);
    bool pasteMirrorOk = pasteMirrorCount == 3 && Vector3.Distance(pmPos, new Vector3(-2, 1.25f, 0)) < 1e-3f
        && AngleBetweenDeg(pmRot, expectedMirroredRot) < 0.05
        && Vector3.Distance(pmCenter, new Vector3(-0.5f, 2, 0)) < 1e-3f && pasteMirrorKeys;
    Check("pose-copy-paste-mirror", mirrorMap && copyPasteOk && pasteMirrorOk,
        $"map={mirrorMap} copyPaste={copyPasteOk} pasteMirror={pasteMirrorOk} counts={pasteCount}/{pasteMirrorCount}");

    // H5: axis locks, configurable IK, IK pinning and the pose library.
    ModelScene MakeIkSceneH5()
    {
        var s = new ModelScene { FileName = "ik", FilePath = "ik" };
        s.Nodes.Add(new NodeData { Name = "Root" });
        s.Nodes.Add(new NodeData { Name = "Shoulder", Parent = 0 });
        s.Nodes.Add(new NodeData { Name = "Elbow", Parent = 1, BasePosition = new Vector3(1, 0, 0) });
        s.Nodes.Add(new NodeData { Name = "Hand", Parent = 2, BasePosition = new Vector3(1, 0, 0) });
        s.Nodes.Add(new NodeData { Name = "Pole", Parent = 0, BasePosition = new Vector3(0, 0, 1) });
        return s;
    }
    AnimationData MakeIkAnimH5() => new() { Name = "ik", Duration = 1.0, TicksPerSecond = 10 };

    var h5LockSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off };
    h5LockSession.SetAxisLock(AnimationPropertyKind.Rotation, 1, true);
    bool h5RotLockedFlag = h5LockSession.IsAxisLocked(AnimationPropertyKind.Rotation, 1) && !h5LockSession.IsAxisLocked(AnimationPropertyKind.Rotation, 0);
    bool h5RotLockEdit = h5LockSession.RotateBone(1, AnimationSampler.FromEuler(new Vector3(30f, 45f, 0f)));
    h5LockSession.TryGetWorkingLocal(1, out _, out var h5RotLockVal, out _);
    double h5RotLockDeg = AngleBetweenDeg(h5RotLockVal, AnimationSampler.FromEuler(new Vector3(30f, 0f, 0f)));
    h5LockSession.SetAxisLock(AnimationPropertyKind.Rotation, 0, true);
    h5LockSession.SetAxisLock(AnimationPropertyKind.Rotation, 2, true);
    bool h5RotAllLockedNoEdit = !h5LockSession.RotateBone(1, AnimationSampler.FromEuler(new Vector3(10f, 20f, 30f)));
    h5LockSession.SetAxisLock(AnimationPropertyKind.Position, 0, true);
    bool h5PosLockEdit = h5LockSession.MoveBone(1, new Vector3(1f, 2f, 3f));
    h5LockSession.TryGetWorkingLocal(1, out var h5PosLockVal, out _, out _);
    bool h5PosLockOk = h5PosLockEdit && Vector3.Distance(h5PosLockVal, new Vector3(0f, 2f, 3f)) < 1e-4f;
    h5LockSession.SetAxisLock(AnimationPropertyKind.Scale, 2, true);
    bool h5ScaleLockEdit = h5LockSession.ScaleBone(2, new Vector3(2f, 2f, 2f));
    h5LockSession.TryGetWorkingLocal(2, out _, out _, out var h5ScaleLockVal);
    bool h5ScaleLockOk = h5ScaleLockEdit && Vector3.Distance(h5ScaleLockVal, new Vector3(2f, 2f, 1f)) < 1e-4f;

    var h5PasteLockSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off };
    h5PasteLockSession.SetAxisLock(AnimationPropertyKind.Position, 0, true);
    h5PasteLockSession.SetAxisLock(AnimationPropertyKind.Rotation, 1, true);
    h5PasteLockSession.SetAxisLock(AnimationPropertyKind.Scale, 2, true);
    var h5LockPose = new PoseData();
    h5LockPose.Bones[1] = new BoneLocalPose
    {
        Position = new Vector3(5f, 5f, 5f),
        Rotation = AnimationSampler.FromEuler(new Vector3(30f, 45f, 0f)),
        Scale = new Vector3(3f, 3f, 3f)
    };
    int h5PasteLockCount = h5PasteLockSession.PastePose(h5LockPose);
    h5PasteLockSession.TryGetWorkingLocal(1, out var h5PLPos, out var h5PLRot, out var h5PLScale);
    bool h5PasteLocksOk = h5PasteLockCount == 1
        && Vector3.Distance(h5PLPos, new Vector3(0f, 5f, 5f)) < 1e-4f
        && AngleBetweenDeg(h5PLRot, AnimationSampler.FromEuler(new Vector3(30f, 0f, 0f))) < 0.05
        && Vector3.Distance(h5PLScale, new Vector3(3f, 3f, 1f)) < 1e-4f;
    Check("pose-axis-locks", h5RotLockedFlag && h5RotLockEdit && h5RotLockDeg < 0.05 && h5RotAllLockedNoEdit
        && h5PosLockOk && h5ScaleLockOk && h5PasteLocksOk,
        $"rot={h5RotLockDeg:0.###} all={h5RotAllLockedNoEdit} pos={h5PosLockVal} scale={h5ScaleLockVal} paste={h5PasteLockCount}");

    var h5IkXY = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY };
    bool h5IkXYSolved = h5IkXY.SolveIk(3, new Vector3(1f, 1f, 0f));
    bool h5IkXYHandOk = h5IkXY.TryGetWorkingWorldPosition(3, out var h5IkXYHand);
    bool h5IkXYElbowOk = h5IkXY.TryGetWorkingWorldPosition(2, out var h5IkXYElbow);
    bool h5IkXYReach = h5IkXYSolved && h5IkXYHandOk && Vector3.Distance(h5IkXYHand, new Vector3(1f, 1f, 0f)) < 1e-3f;
    bool h5IkXYElbowUp = h5IkXYElbowOk && Vector3.Distance(h5IkXYElbow, new Vector3(0f, 1f, 0f)) < 1e-2f;

    var h5IkXZ = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XZ };
    bool h5IkXZSolved = h5IkXZ.SolveIk(3, new Vector3(1f, 1f, 0f));
    h5IkXZ.TryGetWorkingWorldPosition(3, out var h5IkXZHand);
    h5IkXZ.TryGetWorkingWorldPosition(2, out var h5IkXZElbow);
    bool h5IkXZOk = h5IkXZSolved && Vector3.Distance(h5IkXZHand, new Vector3(1f, 1f, 0f)) < 1e-3f
        && h5IkXZElbow.Z > 0.5f && MathF.Abs(h5IkXZElbow.Y - 0.5f) < 0.05f;

    var h5IkPole = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY, IkPoleNode = 4 };
    bool h5IkPoleSolved = h5IkPole.SolveIk(3, new Vector3(1f, 1f, 0f));
    h5IkPole.TryGetWorkingWorldPosition(3, out var h5IkPoleHand);
    h5IkPole.TryGetWorkingWorldPosition(2, out var h5IkPoleElbow);
    bool h5IkPoleOk = h5IkPoleSolved && Vector3.Distance(h5IkPoleHand, new Vector3(1f, 1f, 0f)) < 1e-3f
        && h5IkPoleElbow.Z > 0.5f;

    var h5IkGen = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Generate, IkPlane = IkPlane.XY };
    bool h5IkGenSolved = h5IkGen.SolveIk(3, new Vector3(1f, 1f, 0f));
    var h5IkGenShoulder = h5IkGen.Animation.Channels.FirstOrDefault(c => c.NodeIndex == 1);
    var h5IkGenElbow = h5IkGen.Animation.Channels.FirstOrDefault(c => c.NodeIndex == 2);
    bool h5IkGenKeys = h5IkGenSolved && h5IkGenShoulder != null && h5IkGenElbow != null
        && h5IkGenShoulder.RotationKeys.Any(k => h5IkGen.FrameOfTime(k.Time) == 0)
        && h5IkGenElbow.RotationKeys.Any(k => h5IkGen.FrameOfTime(k.Time) == 0)
        && h5IkGen.HasChanges && h5IkGen.ModifiedBones.Contains(1) && h5IkGen.ModifiedBones.Contains(2);
    Check("ik-solve-plane-pole", h5IkXYReach && h5IkXYElbowUp && h5IkXZOk && h5IkPoleOk && h5IkGenKeys,
        $"xy={h5IkXYReach}/{h5IkXYElbow} xz={h5IkXZElbow} pole={h5IkPoleElbow} keys={h5IkGenKeys}");

    var h5IkChain1 = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkChainLength = 1, IkPlane = IkPlane.XY };
    bool h5Chain1Solved = h5IkChain1.SolveIk(3, new Vector3(1f, 1f, 0f));
    h5IkChain1.TryGetWorkingWorldPosition(3, out var h5Chain1Hand);
    h5IkChain1.TryGetWorkingLocal(1, out _, out var h5Chain1ShoulderRot, out _);
    bool h5Chain1Ok = h5Chain1Solved && Vector3.Distance(h5Chain1Hand, new Vector3(1f, 1f, 0f)) < 1e-3f
        && AngleBetweenDeg(h5Chain1ShoulderRot, Quaternion.Identity) < 0.05;
    var h5Chain3Scene = new ModelScene { FileName = "ikChain", FilePath = "ikChain" };
    h5Chain3Scene.Nodes.Add(new NodeData { Name = "Root" });
    h5Chain3Scene.Nodes.Add(new NodeData { Name = "Shoulder", Parent = 0, BasePosition = new Vector3(1f, 0f, 0f) });
    h5Chain3Scene.Nodes.Add(new NodeData { Name = "Elbow", Parent = 1, BasePosition = new Vector3(1f, 0f, 0f) });
    h5Chain3Scene.Nodes.Add(new NodeData { Name = "Hand", Parent = 2, BasePosition = new Vector3(1f, 0f, 0f) });
    var h5IkChain2Far = new AnimationEditSession(h5Chain3Scene, MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY };
    Vector3 h5Chain3Target = new(-2.5f, 0.4f, 0f);
    bool h5Chain2FarSolved = h5IkChain2Far.SolveIk(3, h5Chain3Target);
    h5IkChain2Far.TryGetWorkingWorldPosition(3, out var h5Chain2FarHand);
    bool h5Chain2FarShort = h5Chain2FarSolved && Vector3.Distance(h5Chain2FarHand, h5Chain3Target) > 0.5f;
    var h5IkChain3 = new AnimationEditSession(h5Chain3Scene, MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkChainLength = 3, IkPlane = IkPlane.XY };
    h5IkChain3.IkChainLength = 9;
    bool h5ChainClampHi = h5IkChain3.IkChainLength == 4;
    h5IkChain3.IkChainLength = 0;
    bool h5ChainClampLo = h5IkChain3.IkChainLength == 1;
    h5IkChain3.IkChainLength = 3;
    bool h5Chain3Solved = h5IkChain3.SolveIk(3, h5Chain3Target);
    h5IkChain3.TryGetWorkingWorldPosition(3, out var h5Chain3Hand);
    h5IkChain3.TryGetWorkingLocal(0, out _, out var h5Chain3RootRot, out _);
    // Even with a longer chain setting, the scene root is never rotated; the chain stops at the arm bones.
    bool h5Chain3Ok = h5Chain2FarShort && h5Chain3Solved && h5Chain3Hand.X < -0.9f
        && AngleBetweenDeg(h5Chain3RootRot, Quaternion.Identity) < 0.01;
    var h5IkBlend = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY, IkBlend = 0.5f };
    bool h5BlendSolved = h5IkBlend.SolveIk(3, new Vector3(1f, 1f, 0f));
    h5IkBlend.TryGetWorkingWorldPosition(3, out var h5BlendHand);
    float h5BlendToTarget = Vector3.Distance(h5BlendHand, new Vector3(1f, 1f, 0f));
    float h5BlendFromStart = Vector3.Distance(h5BlendHand, new Vector3(2f, 0f, 0f));
    bool h5BlendPartial = h5BlendSolved && h5BlendToTarget > 0.1f && h5BlendToTarget < 1f && h5BlendFromStart > 0.1f;
    var h5IkBlendZero = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY, IkBlend = 0f };
    bool h5BlendZeroNoSolve = !h5IkBlendZero.SolveIk(3, new Vector3(1f, 1f, 0f));
    h5IkBlendZero.TryGetWorkingWorldPosition(3, out var h5BlendZeroHand);
    bool h5BlendZeroOk = h5BlendZeroNoSolve && Vector3.Distance(h5BlendZeroHand, new Vector3(2f, 0f, 0f)) < 1e-4f;
    var h5IkRotLock = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY };
    h5IkRotLock.SetAxisLock(AnimationPropertyKind.Rotation, 2, true);
    bool h5IkRotLockNoSolve = !h5IkRotLock.SolveIk(3, new Vector3(1f, 1f, 0f));
    h5IkRotLock.TryGetWorkingWorldPosition(3, out var h5IkRotLockHand);
    bool h5IkRotLockOk = h5IkRotLockNoSolve && Vector3.Distance(h5IkRotLockHand, new Vector3(2f, 0f, 0f)) < 1e-4f;
    Check("ik-chain-blend-locks", h5Chain1Ok && h5ChainClampHi && h5ChainClampLo && h5Chain3Ok && h5BlendPartial
        && h5BlendZeroOk && h5IkRotLockOk,
        $"chain1={h5Chain1Hand} chain2far={h5Chain2FarHand} chain3={h5Chain3Hand} rootRot={AngleBetweenDeg(h5Chain3RootRot, Quaternion.Identity):0.###} blend={h5BlendHand} z={h5BlendZeroHand} lock={h5IkRotLockHand}");

    var h5PinSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY, IkPinning = true };
    Vector3 h5PinTarget = new(1f, 1f, 0f);
    bool h5PinFirst = h5PinSession.SolveIk(3, h5PinTarget);
    bool h5PinStored = h5PinSession.TryGetIkPin(3, out var h5PinStoredPos) && Vector3.Distance(h5PinStoredPos, h5PinTarget) < 1e-4f;
    h5PinSession.TryGetWorkingWorldPosition(3, out var h5PinHand1);
    bool h5PinFirstReach = h5PinFirst && Vector3.Distance(h5PinHand1, h5PinTarget) < 1e-3f;
    bool h5PinMoved = h5PinSession.MoveBone(0, new Vector3(0f, 0.5f, 0f));
    h5PinSession.TryGetWorkingWorldPosition(3, out var h5PinHandMoved);
    bool h5PinMovedAway = h5PinMoved && Vector3.Distance(h5PinHandMoved, h5PinTarget) > 0.2f;
    bool h5PinResolved = h5PinSession.SolveIk(3, new Vector3(-1f, 0f, 0f));
    h5PinSession.TryGetWorkingWorldPosition(3, out var h5PinHand2);
    bool h5PinKept = h5PinResolved && Vector3.Distance(h5PinHand2, h5PinTarget) < 1e-3f
        && Vector3.Distance(h5PinHand2, new Vector3(-1f, 0f, 0f)) > 0.5f;
    h5PinSession.UnpinIk(3);
    bool h5PinUnpinned = !h5PinSession.TryGetIkPin(3, out _);
    h5PinSession.PinIk(3);
    bool h5PinCaptured = h5PinSession.TryGetIkPin(3, out var h5PinCapPos) && Vector3.Distance(h5PinCapPos, h5PinHand2) < 1e-3f;
    Check("ik-pinning", h5PinStored && h5PinFirstReach && h5PinMovedAway && h5PinKept && h5PinUnpinned && h5PinCaptured,
        $"first={h5PinHand1} moved={h5PinHandMoved} kept={h5PinHand2} pin={h5PinStoredPos} unpin={h5PinUnpinned}");

    string h5LibPath = Path.Combine(Path.GetTempPath(), "chowme-h5-poses-" + Guid.NewGuid().ToString("N") + ".json");
    try
    {
        var h5Lib = new PoseLibrary(h5LibPath);
        var h5LibPose = new PoseData();
        h5LibPose.Bones[1] = new BoneLocalPose
        {
            Position = new Vector3(1.5f, 2.5f, -0.5f),
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f),
            Scale = new Vector3(1.2f, 0.8f, 1f)
        };
        h5LibPose.Bones[2] = new BoneLocalPose { Position = new Vector3(-1f, 0f, 3f), Rotation = Quaternion.Identity, Scale = Vector3.One };
        bool h5LibSave = h5Lib.SavePose("Gesto A", h5LibPose);
        bool h5LibSaveEmpty = !h5Lib.SavePose("   ", h5LibPose);
        bool h5LibFile = File.Exists(h5LibPath);
        var h5LibReload = new PoseLibrary(h5LibPath);
        var h5LibEntry = h5LibReload.Find("gesto a");
        bool h5LibReloadOk = h5LibEntry != null && h5LibEntry.Pose.Bones.Count == 2
            && h5LibEntry.Pose.Bones.TryGetValue(1, out var h5LibBone)
            && Vector3.Distance(h5LibBone.Position, new Vector3(1.5f, 2.5f, -0.5f)) < 1e-4f
            && AngleBetweenDeg(h5LibBone.Rotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)) < 0.05
            && Vector3.Distance(h5LibBone.Scale, new Vector3(1.2f, 0.8f, 1f)) < 1e-4f;
        var h5LibPose2 = new PoseData();
        h5LibPose2.Bones[1] = new BoneLocalPose { Position = new Vector3(4f, 5f, 6f), Rotation = Quaternion.Identity, Scale = Vector3.One };
        bool h5LibUpdate = h5LibReload.SavePose("GESTO A", h5LibPose2) && h5LibReload.Entries.Count == 1;
        bool h5LibAdd = h5LibReload.SavePose("Gesto B", h5LibPose);
        var h5LibReload2 = new PoseLibrary(h5LibPath);
        bool h5LibTwo = h5LibReload2.Entries.Count == 2 && h5LibReload2.Find("gesto a") != null
            && Vector3.Distance(h5LibReload2.Find("gesto a")!.Pose.Bones[1].Position, new Vector3(4f, 5f, 6f)) < 1e-4f;
        bool h5LibRemove = h5LibReload2.Remove("GESTO B") && h5LibReload2.Entries.Count == 1;
        var h5LibReload3 = new PoseLibrary(h5LibPath);
        bool h5LibRemoveSaved = h5LibReload3.Entries.Count == 1 && h5LibReload3.Find("Gesto B") == null;
        File.WriteAllText(h5LibPath, "{ broken");
        var h5LibBroken = new PoseLibrary(h5LibPath);
        bool h5LibBrokenOk = h5LibBroken.Entries.Count == 0;
        Check("pose-library-save-load", h5LibSave && h5LibSaveEmpty && h5LibFile && h5LibReloadOk && h5LibUpdate && h5LibAdd
            && h5LibTwo && h5LibRemove && h5LibRemoveSaved && h5LibBrokenOk,
            $"save={h5LibSave}/{h5LibFile} reload={h5LibReloadOk} update={h5LibUpdate} two={h5LibTwo} remove={h5LibRemoveSaved} broken={h5LibBrokenOk}");
    }
    finally
    {
        try { if (File.Exists(h5LibPath)) File.Delete(h5LibPath); } catch { }
    }

    // H6: clip FPS and loop, real tangents export (GLB CUBICSPLINE/STEP and FBX tangents) against linear bake.
    var h6ClipScene = new ModelScene { FileName = "h6clip", FilePath = "h6clip" };
    h6ClipScene.Nodes.Add(new NodeData { Name = "Root" });
    h6ClipScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0 });
    var h6ClipAnim = new AnimationData { Name = "h6clip", Duration = 2.0, TicksPerSecond = 10, Fps = 24, Loop = false };
    h6ClipAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(1, 0, 0) }
        }
    });
    var h6ClipSession = new AnimationEditSession(h6ClipScene, h6ClipAnim);
    bool h6ClipFps24 = Math.Abs(h6ClipSession.Fps - 24) < 1e-9 && h6ClipSession.LastFrame == 48
        && h6ClipSession.FrameOfTime(10) == 24 && !h6ClipSession.Loop && !h6ClipSession.HasChanges;
    h6ClipSession.SetCurrentFrame(12);
    h6ClipSession.SetClipFps(60);
    bool h6ClipFps60 = Math.Abs(h6ClipSession.Fps - 60) < 1e-9 && h6ClipSession.LastFrame == 120
        && h6ClipSession.CurrentFrame == 30 && h6ClipSession.FrameOfTime(10) == 60
        && Math.Abs(h6ClipSession.Animation.Fps - 60) < 1e-9 && h6ClipSession.HasChanges;
    h6ClipSession.Loop = true;
    bool h6ClipLoop = h6ClipSession.Loop && h6ClipSession.Animation.Loop;
    h6ClipSession.SetClipFps(30);
    bool h6ClipFps30 = Math.Abs(h6ClipSession.Fps - 30) < 1e-9 && h6ClipSession.LastFrame == 60
        && h6ClipSession.CurrentFrame == 15;
    var h6ClipClone = AnimationCloner.Clone(h6ClipSession.Animation);
    bool h6ClipCloneOk = Math.Abs(h6ClipClone.Fps - 30) < 1e-9 && h6ClipClone.Loop;
    Check("clip-fps-loop", h6ClipFps24 && h6ClipFps60 && h6ClipLoop && h6ClipFps30 && h6ClipCloneOk,
        $"fps24={h6ClipFps24} fps60={h6ClipFps60} cur={h6ClipSession.CurrentFrame} last={h6ClipSession.LastFrame} loop={h6ClipLoop} clone={h6ClipCloneOk}");

    var h6ExportScene = new ModelScene { FileName = "h6curves", FilePath = "h6curves" };
    h6ExportScene.Nodes.Add(new NodeData { Name = "Root" });
    h6ExportScene.Nodes.Add(new NodeData { Name = "Mover", Parent = 0 });
    var h6CubicAnim = new AnimationData { Name = "CubicMove", TicksPerSecond = 10, Duration = 2.0 };
    h6CubicAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Cubic, OutTangent = new Vector3(1, 0, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(10, 0, 0), Interpolation = KeyInterpolation.Cubic, InTangent = Vector3.Zero }
        }
    });

    string H6GlbJson(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int jsonLen = BitConverter.ToInt32(bytes, 12);
        return System.Text.Encoding.UTF8.GetString(bytes, 20, jsonLen);
    }
    float[] H6GlbAccessor(string path, int accessorIndex)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int jsonLen = BitConverter.ToInt32(bytes, 12);
        string json = System.Text.Encoding.UTF8.GetString(bytes, 20, jsonLen);
        using var doc = JsonDocument.Parse(json);
        int binStart = 20 + jsonLen + 8;
        var acc = doc.RootElement.GetProperty("accessors")[accessorIndex];
        int bvIndex = acc.GetProperty("bufferView").GetInt32();
        var bv = doc.RootElement.GetProperty("bufferViews")[bvIndex];
        int offset = binStart + (bv.TryGetProperty("byteOffset", out var bvo) ? bvo.GetInt32() : 0)
            + (acc.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
        int count = acc.GetProperty("count").GetInt32();
        int components = acc.GetProperty("type").GetString() switch { "VEC4" => 4, "VEC3" => 3, _ => 1 };
        var result = new float[count * components];
        for (int i = 0; i < result.Length; i++) result[i] = BitConverter.ToSingle(bytes, offset + i * 4);
        return result;
    }
    (int Count, string Interp, int InAcc, int OutAcc) H6SamplerInfo(string path, string targetPath)
    {
        using var doc = JsonDocument.Parse(H6GlbJson(path));
        var anim = doc.RootElement.GetProperty("animations")[0];
        foreach (var ch in anim.GetProperty("channels").EnumerateArray())
        {
            if (ch.GetProperty("target").GetProperty("path").GetString() != targetPath) continue;
            var sampler = anim.GetProperty("samplers")[ch.GetProperty("sampler").GetInt32()];
            int inAcc = sampler.GetProperty("input").GetInt32();
            int outAcc = sampler.GetProperty("output").GetInt32();
            int count = doc.RootElement.GetProperty("accessors")[inAcc].GetProperty("count").GetInt32();
            return (count, sampler.GetProperty("interpolation").GetString() ?? "", inAcc, outAcc);
        }
        return (0, "", -1, -1);
    }

    string h6GlbRealPath = Path.Combine(curveDir, "h6-real.glb");
    SceneExporter.Export(h6ExportScene, h6GlbRealPath, ModelExportFormat.Glb, new[] { h6CubicAnim }, null, new ExportOptions { RealTangents = true });
    string h6GlbLinearPath = Path.Combine(curveDir, "h6-linear.glb");
    SceneExporter.Export(h6ExportScene, h6GlbLinearPath, ModelExportFormat.Glb, new[] { h6CubicAnim });
    var h6RealInfo = H6SamplerInfo(h6GlbRealPath, "translation");
    float h6RealMid = float.NaN;
    float h6RealOutTan = float.NaN;
    if (h6RealInfo.Count == 2 && h6RealInfo.Interp == "CUBICSPLINE")
    {
        var times = H6GlbAccessor(h6GlbRealPath, h6RealInfo.InAcc);
        var vals = H6GlbAccessor(h6GlbRealPath, h6RealInfo.OutAcc);
        float t0 = times[0], t1 = times[1], dt = t1 - t0;
        float v0 = vals[3], v1 = vals[12];
        float m0 = vals[6], m1 = vals[9];
        h6RealOutTan = m0;
        h6RealMid = 0.5f * v0 + 0.125f * m0 * dt + 0.5f * v1 - 0.125f * m1 * dt;
    }
    var h6LinearInfo = H6SamplerInfo(h6GlbLinearPath, "translation");
    float h6LinearMid = float.NaN;
    if (h6LinearInfo.Count > 2 && h6LinearInfo.Interp == "LINEAR")
    {
        var times = H6GlbAccessor(h6GlbLinearPath, h6LinearInfo.InAcc);
        var vals = H6GlbAccessor(h6GlbLinearPath, h6LinearInfo.OutAcc);
        for (int i = 1; i < times.Length; i++)
        {
            if (times[i] < 1f) continue;
            float f = (1f - times[i - 1]) / MathF.Max(1e-6f, times[i] - times[i - 1]);
            h6LinearMid = vals[(i - 1) * 3] + (vals[i * 3] - vals[(i - 1) * 3]) * f;
            break;
        }
    }
    bool h6GlbRealOk = h6RealInfo.Interp == "CUBICSPLINE" && h6RealInfo.Count == 2
        && Math.Abs(h6RealOutTan - 10f) < 1e-3f && Math.Abs(h6RealMid - 7.5f) < 1e-3f;
    bool h6GlbLinearOk = h6LinearInfo.Interp == "LINEAR" && h6LinearInfo.Count > 2 && Math.Abs(h6LinearMid - 7.5f) < 1e-2f;
    Check("export-real-tangents-glb", h6GlbRealOk && h6GlbLinearOk,
        $"real={h6RealInfo.Interp}/{h6RealInfo.Count} tan={h6RealOutTan:0.###} mid={h6RealMid:0.###} linear={h6LinearInfo.Interp}/{h6LinearInfo.Count} midLin={h6LinearMid:0.###}");

    string h6FbxRealPath = Path.Combine(curveDir, "h6-real.fbx");
    SceneExporter.Export(h6ExportScene, h6FbxRealPath, ModelExportFormat.Fbx, new[] { h6CubicAnim }, null, new ExportOptions { RealTangents = true });
    string h6FbxLinearPath = Path.Combine(curveDir, "h6-linear.fbx");
    SceneExporter.Export(h6ExportScene, h6FbxLinearPath, ModelExportFormat.Fbx, new[] { h6CubicAnim });
    string h6FbxRealText = File.ReadAllText(h6FbxRealPath);
    string h6FbxLinearText = File.ReadAllText(h6FbxLinearPath);
    bool h6FbxRealOk = h6FbxRealText.Contains("a: 24584") && h6FbxRealText.Contains("KeyAttrDataFloat: *8")
        && h6FbxRealText.Contains("a: 10,0,1,1,0,0,1,1");
    bool h6FbxLinearOk = h6FbxLinearText.Contains("a: 24836") && !h6FbxLinearText.Contains("a: 24584");
    Check("export-real-tangents-fbx", h6FbxRealOk && h6FbxLinearOk,
        $"realCubic={h6FbxRealOk} linearFlag={h6FbxLinearOk}");

    var h6EulerAnim = new AnimationData { Name = "EulerPlusCubic", TicksPerSecond = 10, Duration = 2.0 };
    h6EulerAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Cubic, OutTangent = new Vector3(1, 0, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(10, 0, 0), Interpolation = KeyInterpolation.Cubic }
        },
        RotationMode = RotationMode.Euler,
        EulerKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero },
            new VectorKeyData { Time = 20, Value = new Vector3(0, 90, 0) }
        }
    });
    var h6FallbackPrepared = AnimationCurveExport.Prepare(new[] { h6EulerAnim }, true)![0];
    var h6FbCh = h6FallbackPrepared.Channels.First(c => c.NodeIndex == 1);
    bool h6FallbackOk = h6FbCh.RotationMode == RotationMode.Quaternion && h6FbCh.RotationKeys.Length > 2
        && h6FbCh.EulerKeys.Length == 0 && h6FbCh.PositionKeys.Length == 2
        && h6FbCh.PositionKeys.Any(k => k.Interpolation == KeyInterpolation.Cubic);
    var h6LinearPrepared = AnimationCurveExport.Prepare(new[] { h6EulerAnim }, false)![0];
    var h6LpCh = h6LinearPrepared.Channels.First(c => c.NodeIndex == 1);
    bool h6LinearBakeOk = h6LpCh.PositionKeys.Length > 2 && h6LpCh.PositionKeys.All(k => k.Interpolation == KeyInterpolation.Linear);
    string h6GlbFallbackPath = Path.Combine(curveDir, "h6-fallback.glb");
    SceneExporter.Export(h6ExportScene, h6GlbFallbackPath, ModelExportFormat.Glb, new[] { h6EulerAnim }, null, new ExportOptions { RealTangents = true });
    var h6FallbackPos = H6SamplerInfo(h6GlbFallbackPath, "translation");
    var h6FallbackRot = H6SamplerInfo(h6GlbFallbackPath, "rotation");
    bool h6FallbackGlbOk = h6FallbackPos.Interp == "CUBICSPLINE" && h6FallbackPos.Count == 2
        && h6FallbackRot.Interp == "LINEAR" && h6FallbackRot.Count > 2;
    Check("export-real-tangents-fallback", h6FallbackOk && h6LinearBakeOk && h6FallbackGlbOk,
        $"prep={h6FallbackOk} linear={h6LinearBakeOk} glbPos={h6FallbackPos.Interp}/{h6FallbackPos.Count} glbRot={h6FallbackRot.Interp}/{h6FallbackRot.Count}");

    // Real tangents with a frame range: curves are trimmed (not baked to linear) and keep their cubic shape.
    var h6RangeTrim = AnimationCurveExport.Trim(h6CubicAnim, 5, 15, 10) ?? h6CubicAnim;
    bool h6RangeFullSame = ReferenceEquals(AnimationCurveExport.Trim(h6CubicAnim, 0, 0, 10), h6CubicAnim);
    bool h6RangeDuration = Math.Abs(h6RangeTrim.Duration - 1.0) < 1e-6;
    string h6GlbRangePath = Path.Combine(curveDir, "h6-range-real.glb");
    SceneExporter.Export(h6ExportScene, h6GlbRangePath, ModelExportFormat.Glb, new[] { h6RangeTrim }, null, new ExportOptions { RealTangents = true });
    var h6RangeInfo = H6SamplerInfo(h6GlbRangePath, "translation");
    bool h6RangeCubicOk = h6RangeInfo.Interp == "CUBICSPLINE" && h6RangeInfo.Count == 2;
    bool h6RangeTimesOk = false;
    float h6RangeV0 = float.NaN, h6RangeV1 = float.NaN, h6RangeOut0 = float.NaN, h6RangeIn1 = float.NaN, h6RangeMid = float.NaN;
    if (h6RangeCubicOk)
    {
        var times = H6GlbAccessor(h6GlbRangePath, h6RangeInfo.InAcc);
        var vals = H6GlbAccessor(h6GlbRangePath, h6RangeInfo.OutAcc);
        h6RangeTimesOk = Math.Abs(times[0]) < 1e-4f && Math.Abs(times[1] - 1f) < 1e-4f;
        float dt = times[1] - times[0];
        h6RangeV0 = vals[3];
        h6RangeV1 = vals[12];
        h6RangeOut0 = vals[6];
        h6RangeIn1 = vals[9];
        h6RangeMid = 0.5f * h6RangeV0 + 0.125f * h6RangeOut0 * dt + 0.5f * h6RangeV1 - 0.125f * h6RangeIn1 * dt;
    }
    bool h6RangeValuesOk = h6RangeCubicOk && h6RangeTimesOk
        && Math.Abs(h6RangeV0 - 4.375f) < 1e-3f && Math.Abs(h6RangeV1 - 9.375f) < 1e-3f
        && Math.Abs(h6RangeOut0 - 7.5f) < 1e-3f && Math.Abs(h6RangeIn1 - 2.5f) < 1e-3f
        && Math.Abs(h6RangeMid - 7.5f) < 1e-3f;
    string h6FbxRangePath = Path.Combine(curveDir, "h6-range-real.fbx");
    SceneExporter.Export(h6ExportScene, h6FbxRangePath, ModelExportFormat.Fbx, new[] { h6RangeTrim }, null, new ExportOptions { RealTangents = true });
    string h6FbxRangeText = File.ReadAllText(h6FbxRangePath);
    bool h6FbxRangeOk = h6FbxRangeText.Contains("a: 24584")
        && h6FbxRangeText.Contains("a: 7.5,0,1,1,0,2.5,1,1");
    Check("export-real-tangents-range", h6RangeFullSame && h6RangeDuration && h6RangeValuesOk && h6FbxRangeOk,
        $"glb={h6RangeInfo.Interp}/{h6RangeInfo.Count} times={h6RangeTimesOk} v0={h6RangeV0:0.###} v1={h6RangeV1:0.###} out0={h6RangeOut0:0.###} in1={h6RangeIn1:0.###} mid={h6RangeMid:0.###} fbx={h6FbxRangeOk} dur={h6RangeTrim.Duration:0.###} full={h6RangeFullSame}");

    // H7: quality-of-life checks and wider coverage of the H1-H6 features.
    var h7UndoScene = new ModelScene { FileName = "h7undo", FilePath = "h7undo" };
    h7UndoScene.Nodes.Add(new NodeData { Name = "Root" });
    h7UndoScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0 });
    var h7UndoAnim = new AnimationData { Name = "h7undo", Duration = 2.0, TicksPerSecond = 10 };
    h7UndoAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(1, 0, 0) }
        }
    });
    var h7UndoSession = new AnimationEditSession(h7UndoScene, h7UndoAnim);
    h7UndoSession.SetCurrentFrame(5);
    h7UndoSession.SetClipFps(20);
    bool h7UndoFps = Math.Abs(h7UndoSession.Fps - 20) < 1e-9 && h7UndoSession.LastFrame == 40
        && h7UndoSession.CurrentFrame == 10 && h7UndoSession.Animation.Fps == 20 && h7UndoSession.CanUndo;
    h7UndoSession.Loop = false;
    bool h7UndoLoopEdit = !h7UndoSession.Loop && !h7UndoSession.Animation.Loop;
    bool h7Undo1 = h7UndoSession.Undo();
    bool h7UndoLoopBack = h7Undo1 && h7UndoSession.Loop && Math.Abs(h7UndoSession.Fps - 20) < 1e-9 && h7UndoSession.LastFrame == 40;
    bool h7Undo2 = h7UndoSession.Undo();
    bool h7UndoFpsBack = h7Undo2 && Math.Abs(h7UndoSession.Fps - 10) < 1e-9 && h7UndoSession.LastFrame == 20
        && h7UndoSession.Animation.Fps == 0 && h7UndoSession.Loop;
    bool h7Redo = h7UndoSession.Redo();
    bool h7RedoFps = h7Redo && Math.Abs(h7UndoSession.Fps - 20) < 1e-9 && h7UndoSession.LastFrame == 40;
    var h7ClampSession = new AnimationEditSession(h7UndoScene, h7UndoAnim);
    h7ClampSession.SetClipFps(double.NaN);
    bool h7ClampNan = Math.Abs(h7ClampSession.Fps - 10) < 1e-9;
    h7ClampSession.SetClipFps(999);
    bool h7ClampHigh = Math.Abs(h7ClampSession.Fps - 240) < 1e-9 && h7ClampSession.LastFrame == 480;
    Check("clip-fps-loop-undo", h7UndoFps && h7UndoLoopEdit && h7UndoLoopBack && h7UndoFpsBack && h7RedoFps && h7ClampNan && h7ClampHigh,
        $"fps={h7UndoFps} loopEdit={h7UndoLoopEdit} loopBack={h7UndoLoopBack} fpsBack={h7UndoFpsBack} redo={h7RedoFps} clamp={h7ClampHigh}");

    string h7LibPath = Path.Combine(Path.GetTempPath(), "chowme-h7-lib-" + Guid.NewGuid().ToString("N"), "poses.json");
    bool h7LibIsolated = false;
    bool h7LibNestedOk = false;
    bool h7LibMissing = false;
    try
    {
        var h7Lib = new PoseLibrary(h7LibPath);
        h7LibMissing = h7Lib.Entries.Count == 0 && !File.Exists(h7LibPath) && !h7Lib.Remove("Nope");
        var h7LibPose = new PoseData();
        h7LibPose.Bones[1] = new BoneLocalPose { Position = new Vector3(1, 2, 3), Rotation = Quaternion.Identity, Scale = Vector3.One };
        bool h7LibSaved = h7Lib.SavePose("Iso", h7LibPose);
        h7LibPose.Bones[1].Position = new Vector3(9, 9, 9);
        var h7LibFound = h7Lib.Find("Iso");
        h7LibIsolated = h7LibSaved && h7LibFound != null && h7LibFound.Pose != null
            && Vector3.Distance(h7LibFound.Pose.Bones[1].Position, new Vector3(1, 2, 3)) < 1e-4f;
        var h7LibNestedStore = new PoseLibrary(h7LibPath);
        h7LibNestedOk = h7LibNestedStore.SavePose("Nested", h7LibPose) && File.Exists(h7LibPath);
    }
    finally
    {
        try
        {
            if (File.Exists(h7LibPath)) File.Delete(h7LibPath);
            string? h7LibDir = Path.GetDirectoryName(h7LibPath);
            if (!string.IsNullOrEmpty(h7LibDir) && Directory.Exists(h7LibDir) && !Directory.EnumerateFileSystemEntries(h7LibDir).Any()) Directory.Delete(h7LibDir);
        }
        catch { }
    }
    Check("pose-library-isolation", h7LibIsolated && h7LibNestedOk && h7LibMissing,
        $"isolated={h7LibIsolated} nested={h7LibNestedOk} missing={h7LibMissing}");

    var h7IkClamp = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY };
    bool h7IkClampSolve = h7IkClamp.SolveIk(3, new Vector3(1f, 5f, 0f));
    h7IkClamp.TryGetWorkingWorldPosition(3, out var h7IkFarHand);
    bool h7IkClampOk = h7IkClampSolve && MathF.Abs(h7IkFarHand.Length() - 2f) < 0.02f
        && Vector3.Distance(h7IkFarHand, new Vector3(1f, 5f, 0f)) > 3f;
    var h7IkUndoSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Generate, IkPlane = IkPlane.XY };
    bool h7IkUndoSolve = h7IkUndoSession.SolveIk(3, new Vector3(1f, 1f, 0f));
    int h7IkChannels = h7IkUndoSession.Animation.Channels.Count;
    bool h7IkUndoStep = h7IkUndoSession.Undo();
    bool h7IkUndoOk = h7IkUndoSolve && h7IkChannels >= 2 && h7IkUndoStep
        && h7IkUndoSession.Animation.Channels.Count == 0 && h7IkUndoSession.ModifiedBones.Count == 0 && h7IkUndoSession.CanRedo;
    bool h7IkRedoOk = h7IkUndoSession.Redo() && h7IkUndoSession.Animation.Channels.Count == h7IkChannels;
    var h7IkPinOne = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY, IkPinning = true };
    bool h7IkPinSolve = h7IkPinOne.SolveIk(3, new Vector3(0.5f, 1.5f, 0f));
    bool h7IkPinStored = h7IkPinOne.TryGetIkPin(3, out var h7IkPinPos) && Vector3.Distance(h7IkPinPos, new Vector3(0.5f, 1.5f, 0f)) < 1e-4f;
    h7IkPinOne.UnpinIk(3);
    bool h7IkPinAgain = h7IkPinOne.SolveIk(3, new Vector3(1f, 1f, 0f)) && h7IkPinOne.TryGetIkPin(3, out var h7IkPinPos2)
        && Vector3.Distance(h7IkPinPos2, new Vector3(1f, 1f, 0f)) < 1e-4f;
    Check("ik-extra", h7IkClampOk && h7IkUndoOk && h7IkRedoOk && h7IkPinSolve && h7IkPinStored && h7IkPinAgain,
        $"clamp={h7IkFarHand} undo={h7IkUndoOk}/{h7IkRedoOk} pin={h7IkPinStored}/{h7IkPinAgain}");

    var h7AutoKeys = new[]
    {
        new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true },
        new VectorKeyData { Time = 10, Value = new Vector3(10, 20, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true, OutWeight = 0.5f },
        new VectorKeyData { Time = 20, Value = new Vector3(30, 10, 0), Interpolation = KeyInterpolation.Cubic, AutoTangent = true }
    };
    AnimationCurveExport.VectorTangents(h7AutoKeys, 10, 0, out var h7AutoIn, out var h7AutoOut);
    bool h7AutoOk = Math.Abs(h7AutoIn[0]) < 1e-6 && Math.Abs(h7AutoOut[2]) < 1e-6
        && Math.Abs(h7AutoIn[1] - 15) < 1e-4 && Math.Abs(h7AutoOut[1] - 7.5) < 1e-4;
    var h7MixedAnim = new AnimationData { Name = "Mixed", TicksPerSecond = 10, Duration = 2.0 };
    h7MixedAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Linear },
            new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0), Interpolation = KeyInterpolation.Cubic },
            new VectorKeyData { Time = 20, Value = new Vector3(20, 0, 0), Interpolation = KeyInterpolation.Linear }
        }
    });
    string h7MixedGlb = Path.Combine(curveDir, "h7-mixed.glb");
    SceneExporter.Export(h6ExportScene, h7MixedGlb, ModelExportFormat.Glb, new[] { h7MixedAnim }, null, new ExportOptions { RealTangents = true });
    var h7MixedInfo = H6SamplerInfo(h7MixedGlb, "translation");
    float h7MixedOut0 = float.NaN, h7MixedIn1 = float.NaN, h7MixedOut1 = float.NaN, h7MixedMid = float.NaN;
    if (h7MixedInfo.Count == 3 && h7MixedInfo.Interp == "CUBICSPLINE")
    {
        var h7Times = H6GlbAccessor(h7MixedGlb, h7MixedInfo.InAcc);
        var h7Vals = H6GlbAccessor(h7MixedGlb, h7MixedInfo.OutAcc);
        h7MixedOut0 = h7Vals[6];
        h7MixedIn1 = h7Vals[9];
        h7MixedOut1 = h7Vals[15];
        float dt = h7Times[1] - h7Times[0];
        float v0 = h7Vals[3], v1 = h7Vals[12];
        h7MixedMid = 0.5f * v0 + 0.125f * h7Vals[6] * dt + 0.5f * v1 - 0.125f * h7Vals[9] * dt;
    }
    bool h7MixedOk = h7MixedInfo.Interp == "CUBICSPLINE" && h7MixedInfo.Count == 3
        && Math.Abs(h7MixedOut0 - 10) < 1e-3f && Math.Abs(h7MixedIn1 - 10) < 1e-3f
        && Math.Abs(h7MixedOut1) < 1e-3f && Math.Abs(h7MixedMid - 5f) < 1e-3f;
    var h7StepAnim = new AnimationData { Name = "Step", TicksPerSecond = 10, Duration = 2.0 };
    h7StepAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Step },
            new VectorKeyData { Time = 10, Value = new Vector3(5, 0, 0), Interpolation = KeyInterpolation.Step },
            new VectorKeyData { Time = 20, Value = new Vector3(9, 0, 0), Interpolation = KeyInterpolation.Step }
        }
    });
    string h7StepGlb = Path.Combine(curveDir, "h7-step.glb");
    SceneExporter.Export(h6ExportScene, h7StepGlb, ModelExportFormat.Glb, new[] { h7StepAnim }, null, new ExportOptions { RealTangents = true });
    var h7StepInfo = H6SamplerInfo(h7StepGlb, "translation");
    float h7StepLastX = float.NaN;
    if (h7StepInfo.Count == 3 && h7StepInfo.Interp == "STEP")
    {
        var h7StepVals = H6GlbAccessor(h7StepGlb, h7StepInfo.OutAcc);
        h7StepLastX = h7StepVals[6];
    }
    string h7StepFbx = Path.Combine(curveDir, "h7-step.fbx");
    SceneExporter.Export(h6ExportScene, h7StepFbx, ModelExportFormat.Fbx, new[] { h7StepAnim }, null, new ExportOptions { RealTangents = true });
    string h7StepFbxText = File.ReadAllText(h7StepFbx);
    bool h7StepOk = h7StepInfo.Interp == "STEP" && h7StepInfo.Count == 3 && Math.Abs(h7StepLastX - 9f) < 1e-3f
        && h7StepFbxText.Contains("a: 24834") && !h7StepFbxText.Contains("a: 24584");
    var h7StepMixedAnim = new AnimationData { Name = "StepMixed", TicksPerSecond = 10, Duration = 2.0 };
    h7StepMixedAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero, Interpolation = KeyInterpolation.Step },
            new VectorKeyData { Time = 20, Value = new Vector3(4, 0, 0), Interpolation = KeyInterpolation.Linear }
        }
    });
    var h7StepMixedPrepared = AnimationCurveExport.Prepare(new[] { h7StepMixedAnim }, true)![0];
    var h7StepMixedPos = h7StepMixedPrepared.Channels.First().PositionKeys;
    bool h7StepMixedOk = h7StepMixedPos.Length > 2 && h7StepMixedPos.All(k => k.Interpolation == KeyInterpolation.Linear);
    var h7FpsBakeAnim = AnimationCloner.Clone(h6CubicAnim);
    h7FpsBakeAnim.Fps = 24;
    var h7FpsBakePrep = AnimationCurveExport.Prepare(new[] { h7FpsBakeAnim }, false)![0];
    var h7FpsBakePos = h7FpsBakePrep.Channels.First().PositionKeys;
    bool h7FpsBakeOk = h7FpsBakePos.Length == 49 && Math.Abs(h7FpsBakePrep.TicksPerSecond - 24) < 1e-9;
    Check("export-real-tangents-step-auto", h7AutoOk && h7MixedOk && h7StepOk && h7StepMixedOk && h7FpsBakeOk,
        $"auto={h7AutoOk} mixed={h7MixedMid:0.###}/{h7MixedOut0:0.##}/{h7MixedIn1:0.##}/{h7MixedOut1:0.##} step={h7StepInfo.Interp}/{h7StepInfo.Count}/{h7StepFbxText.Contains("a: 24834")} mixedStep={h7StepMixedOk} clipFpsBake={h7FpsBakePos.Length}");

    var h7WfScene = MakeIkSceneH5();
    var h7WfSession = new AnimationEditSession(h7WfScene, MakeIkAnimH5()) { AutoKey = AutoKeyMode.Generate };
    h7WfSession.SetClipFps(20);
    h7WfSession.Loop = true;
    h7WfSession.SetCurrentFrame(0);
    h7WfSession.RotateBone(2, AnimationSampler.FromEuler(new Vector3(0, 0, 45)));
    h7WfSession.SetCurrentFrame(20);
    h7WfSession.RotateBone(2, AnimationSampler.FromEuler(new Vector3(0, 0, 20)));
    bool h7WfRootMove = h7WfSession.MoveBone(0, new Vector3(0, 0.5f, 0));
    h7WfSession.SetCurrentFrame(8);
    bool h7WfIk = h7WfSession.SolveIk(3, new Vector3(1f, 1f, 0.2f));
    h7WfSession.SetAxisLock(AnimationPropertyKind.Position, 0, true);
    h7WfSession.TryGetWorkingLocal(0, out var h7WfRootBefore, out _, out _);
    bool h7WfLockedMove = h7WfSession.MoveBone(0, new Vector3(1f, 0, 0));
    h7WfSession.TryGetWorkingLocal(0, out var h7WfRootAfter, out _, out _);
    bool h7WfLockOk = !h7WfLockedMove && MathF.Abs(h7WfRootAfter.X - h7WfRootBefore.X) < 1e-6f;
    h7WfSession.SetAxisLock(AnimationPropertyKind.Position, 0, false);
    bool h7WfAddKey = h7WfSession.AddKey(0, AnimationPropertyKind.Position, 0);
    var h7WfPosRef = new AnimationKeyRef(0, AnimationPropertyKind.Position, 0);
    int h7WfAutoKeys = h7WfSession.SetTangentMode(new[] { h7WfPosRef }, CurveTangentMode.Auto);
    bool h7WfCurve = h7WfAddKey && h7WfAutoKeys == 1 && h7WfSession.GetTangentMode(h7WfPosRef) == CurveTangentMode.Auto;
    h7WfSession.TryGetWorkingLocal(2, out _, out var h7WfElbowRot, out _);
    var h7WfPose = h7WfSession.CapturePose();
    var h7WfMirror = h7WfSession.MirrorPose(h7WfPose);
    bool h7WfMirrorOk = h7WfMirror.Bones.Count == h7WfPose.Bones.Count;
    string h7WfLibPath = Path.Combine(Path.GetTempPath(), "chowme-h7-wf-" + Guid.NewGuid().ToString("N") + ".json");
    bool h7WfLibOk = false, h7WfPasteOk = false, h7WfUndoOk = false, h7WfExportOk = false;
    try
    {
        var h7WfLib = new PoseLibrary(h7WfLibPath);
        bool h7WfSaved = h7WfLib.SavePose("Workflow", h7WfPose);
        var h7WfLibReload = new PoseLibrary(h7WfLibPath);
        var h7WfEntry = h7WfLibReload.Find("Workflow");
        h7WfLibOk = h7WfSaved && h7WfEntry != null;
        h7WfSession.ResetPose();
        h7WfSession.AutoKey = AutoKeyMode.Off;
        bool h7WfNudge = h7WfSession.RotateBone(2, AnimationSampler.FromEuler(new Vector3(25f, 0, 0)));
        int h7WfPasted = h7WfEntry != null ? h7WfSession.PastePose(h7WfEntry.Pose) : 0;
        h7WfSession.TryGetWorkingLocal(2, out _, out var h7WfElbowAfter, out _);
        h7WfSession.AutoKey = AutoKeyMode.Generate;
        h7WfPasteOk = h7WfNudge && h7WfPasted > 0 && AngleBetweenDeg(h7WfElbowAfter, h7WfElbowRot) < 0.05;
        int h7WfChannels = h7WfSession.Animation.Channels.Count;
        bool h7WfRotate = h7WfSession.RotateBone(1, AnimationSampler.FromEuler(new Vector3(5f, 0, 0)));
        bool h7WfUndo1 = h7WfSession.Undo();
        bool h7WfRedo = h7WfSession.Redo();
        h7WfUndoOk = h7WfRotate && h7WfUndo1 && h7WfRedo && h7WfSession.Animation.Channels.Count == h7WfChannels;
        string h7WfGlb = Path.Combine(curveDir, "h7-workflow.glb");
        SceneExporter.Export(h7WfScene, h7WfGlb, ModelExportFormat.Glb, new[] { h7WfSession.Animation }, null, new ExportOptions { RealTangents = true });
        string h7WfFbx = Path.Combine(curveDir, "h7-workflow.fbx");
        SceneExporter.Export(h7WfScene, h7WfFbx, ModelExportFormat.Fbx, new[] { h7WfSession.Animation }, null, new ExportOptions { RealTangents = true });
        var h7WfTrans = H6SamplerInfo(h7WfGlb, "translation");
        var h7WfRot = H6SamplerInfo(h7WfGlb, "rotation");
        string h7WfFbxText = File.ReadAllText(h7WfFbx);
        h7WfExportOk = h7WfTrans.Interp == "CUBICSPLINE" && h7WfTrans.Count == 2
            && h7WfRot.Interp == "LINEAR" && h7WfRot.Count >= 2 && h7WfFbxText.Contains("a: 24584");
    }
    finally
    {
        try { if (File.Exists(h7WfLibPath)) File.Delete(h7WfLibPath); } catch { }
    }
    Check("workflow-end-to-end", h7WfRootMove && h7WfIk && h7WfLockOk && h7WfCurve && h7WfMirrorOk
        && h7WfLibOk && h7WfPasteOk && h7WfUndoOk && h7WfExportOk && h7WfSession.Loop && Math.Abs(h7WfSession.Fps - 20) < 1e-9,
        $"move={h7WfRootMove} ik={h7WfIk} lock={h7WfLockOk} curve={h7WfCurve} lib={h7WfLibOk} paste={h7WfPasteOk} undo={h7WfUndoOk} export={h7WfExportOk} fps={h7WfSession.Fps} loop={h7WfSession.Loop}");

    // Curve editing: multiple key selection, horizontal key move and tangent handles moved in X (weight) and Y.
    var h8Scene = new ModelScene { FileName = "h8edit", FilePath = "h8edit" };
    h8Scene.Nodes.Add(new NodeData { Name = "Root" });
    h8Scene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0 });
    var h8Anim = new AnimationData { Name = "h8edit", Duration = 2.0, TicksPerSecond = 10 };
    h8Anim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Cubic, OutTangent = new Vector3(1, 0, 0) },
            new VectorKeyData { Time = 10, Value = new Vector3(2, 0, 0), Interpolation = KeyInterpolation.Cubic },
            new VectorKeyData { Time = 20, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Cubic }
        },
        ScalingKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.One },
            new VectorKeyData { Time = 10, Value = new Vector3(2, 2, 2) },
            new VectorKeyData { Time = 20, Value = Vector3.One }
        }
    });
    var h8Session = new AnimationEditSession(h8Scene, h8Anim);
    var h8PosRef = new AnimationKeyRef(1, AnimationPropertyKind.Position, 0);
    var h8ScaleRef = new AnimationKeyRef(1, AnimationPropertyKind.Scale, 10);
    h8Session.SelectKey(h8PosRef, false);
    h8Session.SelectKey(h8ScaleRef, true);
    bool h8MultiSelect = h8Session.SelectedKeys.Count == 2;
    int h8MoveDelta = h8Session.MoveSelectedKeys(3);
    bool h8MoveOk = h8MoveDelta == 3
        && h8Session.KeyExists(new AnimationKeyRef(1, AnimationPropertyKind.Position, 3))
        && h8Session.KeyExists(new AnimationKeyRef(1, AnimationPropertyKind.Scale, 13))
        && !h8Session.KeyExists(h8PosRef) && !h8Session.KeyExists(h8ScaleRef);
    int h8Range = h8Session.SelectKeyRange(new AnimationKeyRef(1, AnimationPropertyKind.Position, 3),
        new AnimationKeyRef(1, AnimationPropertyKind.Position, 20), false);
    bool h8RangeOk = h8Range == 3 && h8Session.SelectedKeys.All(k => k.Kind == AnimationPropertyKind.Position);
    int h8All = h8Session.SelectAllKeys();
    bool h8AllOk = h8All == 6 && h8Session.SelectedKeys.Any(k => k.Kind == AnimationPropertyKind.Scale && k.Frame == 13);
    var h8TanRef = new AnimationKeyRef(1, AnimationPropertyKind.Position, 10);
    bool h8TanSet = h8Session.SetKeyTangentHandle(h8TanRef, 0, true, 4f, 0.5f);
    var h8TanKeys = h8Session.GetCurveKeys(1, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>();
    var h8TanKey = h8TanKeys.FirstOrDefault(k => h8Session.FrameOfTime(k.Time) == 10);
    bool h8TanFields = h8TanSet && h8TanKey != null && h8TanKey.Interpolation == KeyInterpolation.Cubic
        && !h8TanKey.AutoTangent && h8TanKey.WeightedTangent
        && MathF.Abs(h8TanKey.OutTangent.X - 4f) < 1e-5f && MathF.Abs(h8TanKey.OutWeight - 0.5f) < 1e-5f
        && MathF.Abs(h8TanKey.InWeight - 1f) < 1e-5f;
    float h8TanMid = h8TanKeys.Length > 0 ? AnimationSampler.SampleVector(h8TanKeys, 15).X : float.NaN;
    bool h8TanValue = MathF.Abs(h8TanMid - 3.5f) < 1e-3f;
    bool h8TanUndo = h8Session.Undo();
    var h8UndoKey = (h8Session.GetCurveKeys(1, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>())
        .FirstOrDefault(k => h8Session.FrameOfTime(k.Time) == 10);
    bool h8UndoOk = h8TanUndo && h8UndoKey != null && MathF.Abs(h8UndoKey.OutWeight - 1f) < 1e-5f
        && MathF.Abs(h8UndoKey.OutTangent.X) < 1e-5f;
    var h8EdgeRef = new AnimationKeyRef(1, AnimationPropertyKind.Position, 20);
    bool h8EdgeSet = h8Session.SetKeyTangentHandle(h8EdgeRef, 1, false, 3f, 0.75f);
    var h8EdgeKey = (h8Session.GetCurveKeys(1, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>())
        .FirstOrDefault(k => h8Session.FrameOfTime(k.Time) == 20);
    bool h8EdgeOk = h8EdgeSet && h8EdgeKey != null && h8EdgeKey.WeightedTangent
        && MathF.Abs(h8EdgeKey.InTangent.Y - 3f) < 1e-5f && MathF.Abs(h8EdgeKey.InWeight - 0.75f) < 1e-5f;
    Check("curve-multiselect-move", h8MultiSelect && h8MoveOk && h8RangeOk && h8AllOk,
        $"multi={h8MultiSelect} move={h8MoveDelta}/{h8MoveOk} range={h8Range} all={h8All}");
    Check("curve-tangent-handle-weight", h8TanFields && h8TanValue && h8UndoOk && h8EdgeOk,
        $"fields={h8TanFields} mid={h8TanMid:0.###} undo={h8UndoOk} edge={h8EdgeOk}");

    var h8OneAnim = new AnimationData { Name = "h8one", Duration = 1.0, TicksPerSecond = 10 };
    h8OneAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[] { new VectorKeyData { Time = 0, Value = Vector3.Zero, Interpolation = KeyInterpolation.Cubic } }
    });
    var h8OneSession = new AnimationEditSession(h8Scene, h8OneAnim);
    bool h8OneSet = h8OneSession.SetKeyTangentHandle(new AnimationKeyRef(1, AnimationPropertyKind.Position, 0), 2, true, -2f, 0.25f);
    var h8OneKey = (h8OneSession.GetCurveKeys(1, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>()).FirstOrDefault();
    bool h8OneOk = h8OneSet && h8OneKey != null && MathF.Abs(h8OneKey.OutTangent.Z + 2f) < 1e-5f
        && MathF.Abs(h8OneKey.OutWeight - 0.25f) < 1e-5f;
    Check("curve-tangent-single-key", h8OneOk,
        $"set={h8OneSet} z={(h8OneKey != null ? h8OneKey.OutTangent.Z : float.NaN):0.###} w={(h8OneKey != null ? h8OneKey.OutWeight : float.NaN):0.###}");

    // Rotation curves load for selected bones even when the channel stores quaternion keys.
    var h9Scene = new ModelScene { FileName = "h9rot", FilePath = "h9rot" };
    h9Scene.Nodes.Add(new NodeData { Name = "Root" });
    h9Scene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0, BasePosition = new Vector3(1, 0, 0) });
    var h9Anim = new AnimationData { Name = "h9rot", Duration = 1.0, TicksPerSecond = 10 };
    h9Anim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        RotationKeys = new[]
        {
            new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
            new QuaternionKeyData { Time = 10, Value = AnimationSampler.FromEuler(new Vector3(0, 90, 0)) }
        }
    });
    var h9Session = new AnimationEditSession(h9Scene, h9Anim);
    bool h9Before = h9Session.GetCurveKeys(1, AnimationPropertyKind.Rotation) == null;
    bool h9Ensure = h9Session.EnsureEditableRotationCurve(1);
    bool h9NoChange = !h9Session.HasChanges;
    var h9Keys = h9Session.GetCurveKeys(1, AnimationPropertyKind.Rotation);
    bool h9Curve = h9Ensure && h9Keys != null && h9Keys.Length == 2;
    var h9Channel = h9Session.Animation.Channels[0];
    double h9MidDeg = AngleBetweenDeg(AnimationSampler.SampleRotation(h9Channel, 5), AnimationSampler.FromEuler(new Vector3(0, 45, 0)));
    bool h9PoseOk = h9Curve && h9Channel.RotationMode == RotationMode.Euler && h9MidDeg < 0.2;
    bool h9Edit = h9Session.SetKeyValue(new AnimationKeyRef(1, AnimationPropertyKind.Rotation, 10), 1, 120f);
    var h9Edited = h9Session.GetCurveKeys(1, AnimationPropertyKind.Rotation);
    bool h9EditOk = h9Edit && h9Edited != null && h9Edited.Length == 2 && MathF.Abs(h9Edited[1].Value.Y - 120f) < 1e-3f;
    Check("curve-rotation-quaternion-load", h9Before && h9Curve && h9NoChange && h9PoseOk && h9EditOk,
        $"before={h9Before} curve={h9Curve} unchanged={h9NoChange} midDeg={h9MidDeg:0.###} edit={h9EditOk}");

    // Preview handle: axis rotate, move and scale edits on the working pose.
    var h9gScene = new ModelScene { FileName = "h9gizmo", FilePath = "h9gizmo" };
    h9gScene.Nodes.Add(new NodeData { Name = "Root" });
    h9gScene.Nodes.Add(new NodeData { Name = "Arm", Parent = 0, BasePosition = new Vector3(2, 0, 0) });
    var h9gAnim = new AnimationData { Name = "h9gizmo", Duration = 1.0, TicksPerSecond = 10 };
    h9gAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = Quaternion.Identity } },
        PositionKeys = new[] { new VectorKeyData { Time = 0, Value = new Vector3(2, 0, 0) } },
        ScalingKeys = new[] { new VectorKeyData { Time = 0, Value = Vector3.One } }
    });
    var h9gSession = new AnimationEditSession(h9gScene, h9gAnim);
    h9gSession.AutoKey = AutoKeyMode.Off;
    bool h9gRot = h9gSession.RotateBoneAlongAxis(1, 2, MathF.PI / 2f);
    h9gSession.TryGetWorkingLocal(1, out var h9gPos1, out var h9gRot1, out _);
    double h9gRotDeg = AngleBetweenDeg(h9gRot1, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f));
    bool h9gRotOk = h9gRot && h9gRotDeg < 0.05;
    bool h9gMove = h9gSession.MoveBoneAlongAxis(1, 0, 2f);
    h9gSession.TryGetWorkingLocal(1, out var h9gPos2, out _, out _);
    bool h9gMoveOk = h9gMove && Vector3.Distance(h9gPos2, new Vector3(2, 2, 0)) < 1e-3f;
    bool h9gScale = h9gSession.ScaleBone(1, new Vector3(2f, 1f, 1f));
    h9gSession.TryGetWorkingLocal(1, out _, out _, out var h9gScale1);
    bool h9gScaleOk = h9gScale && Vector3.Distance(h9gScale1, new Vector3(2f, 1f, 1f)) < 1e-4f;
    Check("preview-gizmo-axis-edit", h9gRotOk && h9gMoveOk && h9gScaleOk,
        $"rot={h9gRotDeg:0.###} pos=({h9gPos2.X:0.##},{h9gPos2.Y:0.##},{h9gPos2.Z:0.##}) scale=({h9gScale1.X:0.##},{h9gScale1.Y:0.##},{h9gScale1.Z:0.##})");

    // Editor edit groups (one undo per drag), weights above 1 and key duplication.
    var h10Scene = new ModelScene { FileName = "h10edit", FilePath = "h10edit" };
    h10Scene.Nodes.Add(new NodeData { Name = "Root" });
    h10Scene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0 });
    var h10Anim = new AnimationData { Name = "h10edit", Duration = 2.0, TicksPerSecond = 10 };
    h10Anim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero, Interpolation = KeyInterpolation.Cubic },
            new VectorKeyData { Time = 10, Value = new Vector3(2, 0, 0), Interpolation = KeyInterpolation.Cubic },
            new VectorKeyData { Time = 20, Value = Vector3.Zero, Interpolation = KeyInterpolation.Cubic }
        },
        ScalingKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.One },
            new VectorKeyData { Time = 10, Value = new Vector3(2, 2, 2) }
        }
    });
    var h10Session = new AnimationEditSession(h10Scene, h10Anim);
    var h10Pos = new AnimationKeyRef(1, AnimationPropertyKind.Position, 10);
    var h10Scale = new AnimationKeyRef(1, AnimationPropertyKind.Scale, 10);
    h10Session.SetSelection(new[] { h10Pos, h10Scale });
    bool h10SetSel = h10Session.SelectedKeys.Count == 2;
    h10Session.BeginEditGroup();
    int h10GroupMove = h10Session.MoveSelectedKeys(2);
    bool h10GroupMoveOk = h10GroupMove == 2
        && h10Session.KeyExists(new AnimationKeyRef(1, AnimationPropertyKind.Position, 12))
        && h10Session.KeyExists(new AnimationKeyRef(1, AnimationPropertyKind.Scale, 12));
    bool h10GroupEdit = h10Session.SetKeyValue(new AnimationKeyRef(1, AnimationPropertyKind.Position, 12), 0, 3f);
    bool h10GroupWeights = h10Session.SetKeyWeights(new AnimationKeyRef(1, AnimationPropertyKind.Position, 12), 2.5f, 5f);
    h10Session.EndEditGroup();
    bool h10Undo = h10Session.Undo();
    var h10PosKeys = h10Session.GetCurveKeys(1, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>();
    var h10ScaleKeys = h10Session.GetCurveKeys(1, AnimationPropertyKind.Scale) ?? Array.Empty<VectorKeyData>();
    var h10BackPos = h10PosKeys.FirstOrDefault(k => h10Session.FrameOfTime(k.Time) == 10);
    var h10BackScale = h10ScaleKeys.FirstOrDefault(k => h10Session.FrameOfTime(k.Time) == 10);
    bool h10UndoOk = h10SetSel && h10Undo && h10GroupMoveOk && h10GroupEdit && h10BackPos != null && h10BackScale != null
        && MathF.Abs(h10BackPos.Value.X - 2f) < 1e-5f && !h10Session.KeyExists(new AnimationKeyRef(1, AnimationPropertyKind.Position, 12))
        && !h10Session.KeyExists(new AnimationKeyRef(1, AnimationPropertyKind.Scale, 12)) && !h10Session.CanUndo;
    Check("editor-edit-group-undo", h10UndoOk,
        $"sel={h10SetSel} move={h10GroupMove}/{h10GroupMoveOk} edit={h10GroupEdit} undo={h10Undo} canUndo={h10Session.CanUndo}");

    bool h10WeightTwo = h10Session.SetKeyTangentHandle(h10Pos, 0, true, 1f, 2f);
    var h10WeightKey = (h10Session.GetCurveKeys(1, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>())
        .FirstOrDefault(k => h10Session.FrameOfTime(k.Time) == 10);
    bool h10WeightTwoOk = h10WeightTwo && h10WeightKey != null && h10WeightKey.WeightedTangent
        && MathF.Abs(h10WeightKey.OutWeight - 2f) < 1e-5f;
    bool h10WeightSet = h10Session.SetKeyWeights(h10Pos, 2.5f, 5f);
    var h10WeightKey2 = (h10Session.GetCurveKeys(1, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>())
        .FirstOrDefault(k => h10Session.FrameOfTime(k.Time) == 10);
    bool h10WeightClamp = h10WeightSet && h10WeightKey2 != null
        && MathF.Abs(h10WeightKey2.InWeight - 2.5f) < 1e-5f && MathF.Abs(h10WeightKey2.OutWeight - AnimationEditSession.MaxWeight) < 1e-5f;
    Check("curve-weight-over-one", h10WeightTwoOk && h10WeightClamp,
        $"two={h10WeightTwoOk} clamp={(h10WeightKey2 != null ? h10WeightKey2.OutWeight : float.NaN):0.##}");

    h10Session.SelectKey(h10Pos, false);
    int h10Dup = h10Session.DuplicateSelectedKeys();
    bool h10DupOk = h10Dup == 1 && h10Session.KeyExists(new AnimationKeyRef(1, AnimationPropertyKind.Position, 11))
        && h10Session.SelectedKeys.Count == 1 && h10Session.SelectedKeys[0].Frame == 11;
    int h10DupFar = h10Session.DuplicateSelectedKeys(5);
    bool h10DupFarOk = h10DupFar == 1 && h10Session.KeyExists(new AnimationKeyRef(1, AnimationPropertyKind.Position, 16));
    Check("editor-duplicate-keys", h10DupOk && h10DupFarOk, $"dup={h10Dup} far={h10DupFar}");

    // IK CCD bends a straight chain when the target lies on the chain axis, and a moved IK pin is used by SolveIk.
    var ccdScene = new ModelScene { FileName = "ccd", FilePath = "ccd" };
    ccdScene.Nodes.Add(new NodeData { Name = "Root" });
    ccdScene.Nodes.Add(new NodeData { Name = "Shoulder", Parent = 0, BasePosition = new Vector3(1, 0, 0) });
    ccdScene.Nodes.Add(new NodeData { Name = "Elbow", Parent = 1, BasePosition = new Vector3(1, 0, 0) });
    ccdScene.Nodes.Add(new NodeData { Name = "Hand", Parent = 2, BasePosition = new Vector3(1, 0, 0) });
    var ccdSession = new AnimationEditSession(ccdScene, new AnimationData { Name = "ccd", Duration = 1.0, TicksPerSecond = 10 })
    {
        AutoKey = AutoKeyMode.Off, IkChainLength = 3, IkPlane = IkPlane.XY
    };
    bool ccdSolved = ccdSession.SolveIk(3, new Vector3(2.5f, 0, 0));
    ccdSession.TryGetWorkingWorldPosition(3, out var ccdHand);
    ccdSession.TryGetWorkingWorldPosition(2, out var ccdElbow);
    bool ccdReach = ccdSolved && Vector3.Distance(ccdHand, new Vector3(2.5f, 0, 0)) < 0.03f;
    bool ccdBent = MathF.Abs(ccdElbow.Y) > 0.05f;
    Check("ik-ccd-bent-on-axis", ccdReach && ccdBent, $"hand={ccdHand} elbow={ccdElbow}");

    var pinSetSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5())
    {
        AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY, IkPinning = true
    };
    pinSetSession.SolveIk(3, new Vector3(1f, 1f, 0));
    Vector3 pinB = new(0f, 1.2f, 0f);
    pinSetSession.SetIkPin(3, pinB);
    bool pinSetStored = pinSetSession.TryGetIkPin(3, out var pinStored) && Vector3.Distance(pinStored, pinB) < 1e-5f;
    bool pinSetSolved = pinSetSession.SolveIk(3, new Vector3(-1f, 0, 0));
    pinSetSession.TryGetWorkingWorldPosition(3, out var pinSetHand);
    bool pinSetOk = pinSetStored && pinSetSolved && Vector3.Distance(pinSetHand, pinB) < 2e-3f;
    Check("ik-pin-set-position", pinSetOk, $"stored={pinStored} hand={pinSetHand}");

    // IK on a knee helper (FBX rotation helper between the upper leg and the lower leg) must never rotate the
    // hips or the other leg; solving the whole leg bends the knee and keeps the hips still.
    var kneeScene = new ModelScene { FileName = "ikKnee", FilePath = "ikKnee" };
    kneeScene.Nodes.Add(new NodeData { Name = "Root" });
    kneeScene.Nodes.Add(new NodeData { Name = "Hips", Parent = 0 });
    kneeScene.Nodes.Add(new NodeData { Name = "RightUpLeg", Parent = 1, BasePosition = new Vector3(0.25f, 0f, 0f) });
    kneeScene.Nodes.Add(new NodeData { Name = "RightLeg", Parent = 2, BasePosition = new Vector3(0f, -1f, 0f) });
    kneeScene.Nodes.Add(new NodeData { Name = "RightFoot", Parent = 3, BasePosition = new Vector3(0f, -1f, 0f) });
    kneeScene.Nodes.Add(new NodeData { Name = "LeftUpLeg", Parent = 1, BasePosition = new Vector3(-0.25f, 0f, 0f) });
    kneeScene.Nodes.Add(new NodeData { Name = "LeftLeg_$AssimpFbx$_Rotation", Parent = 5, BasePosition = new Vector3(0f, -1f, 0f) });
    kneeScene.Nodes.Add(new NodeData { Name = "LeftLeg", Parent = 6 });
    kneeScene.Nodes.Add(new NodeData { Name = "LeftFoot", Parent = 7, BasePosition = new Vector3(0f, -1f, 0f) });
    var kneeSession = new AnimationEditSession(kneeScene, MakeIkAnimH5())
    {
        AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY, IkPlaneAuto = true
    };
    bool kneeHelperSolved = kneeSession.SolveIk(6, new Vector3(-0.25f, -0.4f, 0.6f));
    kneeSession.TryGetWorkingLocal(1, out _, out var kneeHipsRot, out _);
    kneeSession.TryGetWorkingLocal(2, out _, out var kneeRightRot, out _);
    bool kneeHelperSafe = kneeHelperSolved
        && AngleBetweenDeg(kneeHipsRot, Quaternion.Identity) < 0.01
        && AngleBetweenDeg(kneeRightRot, Quaternion.Identity) < 0.01;

    var kneeLegSession = new AnimationEditSession(kneeScene, MakeIkAnimH5())
    {
        AutoKey = AutoKeyMode.Off, IkPlaneAuto = true
    };
    Vector3 kneeFootTarget = new(-0.25f, -1.55f, 0.5f);
    bool kneeLegSolved = kneeLegSession.SolveIk(8, kneeFootTarget);
    kneeLegSession.TryGetWorkingWorldPosition(8, out var kneeFootEnd);
    kneeLegSession.TryGetWorkingWorldPosition(7, out var kneeJoint);
    kneeLegSession.TryGetWorkingLocal(1, out _, out var kneeLegHipsRot, out _);
    kneeLegSession.TryGetWorkingLocal(2, out _, out var kneeLegRightRot, out _);
    kneeLegSession.TryGetWorkingLocal(5, out _, out var kneeLegUpperRot, out _);
    kneeLegSession.TryGetWorkingLocal(7, out _, out var kneeLegLowerRot, out _);
    bool kneeLegOk = kneeLegSolved && Vector3.Distance(kneeFootEnd, kneeFootTarget) < 0.02f
        && kneeJoint.Z > 0.1f
        && AngleBetweenDeg(kneeLegHipsRot, Quaternion.Identity) < 0.01
        && AngleBetweenDeg(kneeLegRightRot, Quaternion.Identity) < 0.01
        && AngleBetweenDeg(kneeLegUpperRot, Quaternion.Identity) > 0.5
        && AngleBetweenDeg(kneeLegLowerRot, Quaternion.Identity) > 0.5;
    Check("ik-knee-helper-guard", kneeHelperSafe && kneeLegOk,
        $"helper={kneeHelperSolved} hips={AngleBetweenDeg(kneeHipsRot, Quaternion.Identity):0.###} r={AngleBetweenDeg(kneeRightRot, Quaternion.Identity):0.###} foot={kneeFootEnd} knee={kneeJoint} legHips={AngleBetweenDeg(kneeLegHipsRot, Quaternion.Identity):0.###}");

    // Automatic IK plane keeps the current bend of a bent limb, and a free pole world position steers the knee/elbow.
    var autoIkSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY };
    autoIkSession.SolveIk(3, new Vector3(1f, 1f, 0f));
    autoIkSession.IkPlaneAuto = true;
    autoIkSession.IkPlane = IkPlane.XZ;
    autoIkSession.SolveIk(3, new Vector3(1.2f, 0.8f, 0.1f));
    autoIkSession.TryGetWorkingWorldPosition(2, out var autoElbow);
    autoIkSession.TryGetWorkingWorldPosition(3, out var autoHand);
    bool autoBendKept = Vector3.Distance(autoHand, new Vector3(1.2f, 0.8f, 0.1f)) < 0.02f
        && autoElbow.Y > 0.2f && MathF.Abs(autoElbow.Z) < 0.4f;

    var poleWorldSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY };
    poleWorldSession.IkPoleWorld = new Vector3(0f, 0f, 5f);
    poleWorldSession.SolveIk(3, new Vector3(1f, 1f, 0f));
    poleWorldSession.TryGetWorkingWorldPosition(2, out var poleWorldForward);
    poleWorldSession.IkPoleWorld = new Vector3(0f, 0f, -5f);
    poleWorldSession.SolveIk(3, new Vector3(1f, 1f, 0f));
    poleWorldSession.TryGetWorkingWorldPosition(2, out var poleWorldBack);
    bool poleWorldSteers = poleWorldForward.Z > 0.5f && poleWorldBack.Z < -0.5f;
    Check("ik-pole-world-auto", autoBendKept && poleWorldSteers,
        $"autoElbow={autoElbow} hand={autoHand} poleFwd={poleWorldForward} poleBack={poleWorldBack}");

    // IK target clamp keeps the handle inside the reach of the two-bone chain.
    var clampSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY };
    bool clampFarOk = clampSession.TryClampIkTarget(3, new Vector3(10f, 0f, 0f), out var clampFar);
    bool clampNearOk = clampSession.TryClampIkTarget(3, new Vector3(0.0001f, 0f, 0f), out var clampNear);
    bool clampInsideNoChange = !clampSession.TryClampIkTarget(3, new Vector3(1f, 1f, 0f), out _);
    bool clampFarReach = clampFarOk && Vector3.Distance(clampFar, Vector3.Zero) <= 2f + 1e-3f && clampFar.X > 1.9f;
    bool clampNearReach = clampNearOk && Vector3.Distance(clampNear, Vector3.Zero) < 0.05f;
    bool clampSolve = clampSession.SolveIk(3, clampFar);
    clampSession.TryGetWorkingWorldPosition(3, out var clampHand);
    bool clampSolveOk = clampSolve && Vector3.Distance(clampHand, clampFar) < 0.05f
        && float.IsFinite(clampHand.X) && float.IsFinite(clampHand.Y) && float.IsFinite(clampHand.Z);
    Check("ik-clamp-target-reach", clampFarReach && clampNearReach && clampInsideNoChange && clampSolveOk,
        $"far={clampFar} near={clampNear} hand={clampHand}");

    // Persistent limb IK target: the hand stays pinned when the body moves, and blend keys interpolate FK/IK.
    var rigLimbSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlaneAuto = true };
    Vector3 rigLimbTarget = new(1f, 1f, 0f);
    rigLimbSession.SetIkLimb(3, rigLimbTarget, 1f);
    rigLimbSession.SetIkLimbPole(3, new Vector3(0f, 0f, 5f));
    bool rigLimbFirst = rigLimbSession.SolveIkLimbs();
    rigLimbSession.TryGetWorkingWorldPosition(3, out var rigLimbHand1);
    bool rigLimbPinned = rigLimbFirst && Vector3.Distance(rigLimbHand1, rigLimbTarget) < 0.01f;
    bool rigLimbMoved = rigLimbSession.MoveBone(0, new Vector3(0f, 0.4f, 0f));
    bool rigLimbResolved = rigLimbSession.SolveIkLimbs();
    rigLimbSession.TryGetWorkingWorldPosition(3, out var rigLimbHand2);
    rigLimbSession.TryGetWorkingWorldPosition(1, out var rigLimbShoulder2);
    bool rigLimbHeld = rigLimbMoved && rigLimbResolved && rigLimbShoulder2.Y > 0.3f
        && Vector3.Distance(rigLimbHand2, rigLimbTarget) < 0.02f;

    var blendKeySession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlaneAuto = true };
    blendKeySession.SetIkLimb(3, new Vector3(1f, 1f, 0f), 0f);
    blendKeySession.KeyIkLimbBlend(3, 0);
    blendKeySession.SetIkLimbBlend(3, 1f);
    blendKeySession.KeyIkLimbBlend(3, 10);
    blendKeySession.TryGetIkLimb(3, out var blendSetup);
    float blendAt5 = blendKeySession.EvaluateIkLimbBlend(blendSetup, 5);
    bool blendLinear = MathF.Abs(blendAt5 - 0.5f) < 1e-3f && MathF.Abs(blendKeySession.EvaluateIkLimbBlend(blendSetup, 0)) < 1e-4f
        && MathF.Abs(blendKeySession.EvaluateIkLimbBlend(blendSetup, 10) - 1f) < 1e-4f;
    blendKeySession.SetCurrentFrame(5);
    blendKeySession.SolveIkLimbs();
    blendKeySession.TryGetWorkingWorldPosition(3, out var blendHand);
    bool blendPartial = Vector3.Distance(blendHand, new Vector3(1f, 1f, 0f)) > 0.2f
        && Vector3.Distance(blendHand, new Vector3(2f, 0f, 0f)) > 0.2f;
    Check("ik-rig-limb-pin-blend", rigLimbPinned && rigLimbHeld && blendLinear && blendPartial,
        $"hand1={rigLimbHand1} held={rigLimbHand2} shoulder={rigLimbShoulder2} blend={blendAt5:0.###} handBlend={blendHand}");

    // Joint limits, minimum IK flexion and pole stability
    var limitSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off };
    limitSession.SetJointLimit(2, new Vector3(-30f, -30f, -30f), new Vector3(30f, 30f, 30f));
    float limitDeg = MathF.PI / 180f;
    limitSession.RotateBone(2, AnimationSampler.FromEuler(new Vector3(0f, 90f * limitDeg, 0f)));
    limitSession.TryGetWorkingLocal(2, out _, out var limitRot, out _);
    Vector3 limitEuler = AnimationSampler.ToEuler(limitRot) / limitDeg;
    bool limitClamped = MathF.Abs(limitEuler.Y) <= 30.05f && MathF.Abs(limitEuler.X) <= 30.05f && MathF.Abs(limitEuler.Z) <= 30.05f;

    var flexSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY, IkMinFlexionDeg = 30f };
    bool flexSolved = flexSession.SolveIk(3, new Vector3(2.5f, 0f, 0f));
    flexSession.TryGetWorkingWorldPosition(1, out var flexShoulder);
    flexSession.TryGetWorkingWorldPosition(2, out var flexElbow);
    flexSession.TryGetWorkingWorldPosition(3, out var flexHand);
    Vector3 flexUpper = Vector3.Normalize(flexElbow - flexShoulder);
    Vector3 flexLower = Vector3.Normalize(flexHand - flexElbow);
    float flexDeg = MathF.Acos(Math.Clamp(Vector3.Dot(flexUpper, flexLower), -1f, 1f)) * 180f / MathF.PI;
    bool flexLimited = flexSolved && flexDeg >= 29f && flexDeg <= 40f;

    var stablePoleSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY };
    stablePoleSession.IkPoleWorld = new Vector3(0f, 0f, 5f);
    stablePoleSession.SolveIk(3, new Vector3(1f, 1f, 0f));
    stablePoleSession.IkPoleWorld = new Vector3(0.5f, 0.5f, 0f);
    stablePoleSession.SolveIk(3, new Vector3(1f, 1f, 0f));
    stablePoleSession.TryGetWorkingWorldPosition(2, out var stableElbow);
    bool poleStable = stableElbow.Z > 0.3f && float.IsFinite(stableElbow.Z);
    stablePoleSession.SetIkLimb(3, new Vector3(1f, 1f, 0f), 1f);
    stablePoleSession.SetIkLimbPole(3, new Vector3(0.5f, 0.5f, 0.01f));
    bool poleClampOk = stablePoleSession.TryClampIkPole(3, new Vector3(0.5f, 0.5f, 0.01f), out var poleClamped);
    Vector3 lineAxis = Vector3.Normalize(new Vector3(1f, 1f, 0f));
    float poleDist = (poleClamped - Vector3.Dot(poleClamped, lineAxis) * lineAxis).Length();
    bool poleClampValid = poleClampOk && poleDist > 0.2f && poleClamped.Z > 0.2f && float.IsFinite(poleClamped.Z);
    Check("ik-joint-limits-pole-stability", limitClamped && flexLimited && poleStable && poleClampValid,
        $"limit={limitEuler} flex={flexDeg:0.##} elbow={stableElbow} clamp={poleClamped}");

    string ikRigPath = Path.Combine(Path.GetTempPath(), "chowme-ikrig-" + Guid.NewGuid().ToString("N") + ".json");
    try
    {
        var rigStore = new IkRigStore(ikRigPath);
        var rigRecord = new IkRigRecord();
        rigRecord.Limbs.Add(new IkRigLimbRecord
        {
            Bone = "mixamorig:LeftFoot",
            Target = new[] { 1f, 2f, 3f },
            HasPole = true,
            Pole = new[] { 0f, 1f, 1f },
            Blend = 0.5f,
            BlendKeys = new Dictionary<int, float> { [0] = 0f, [12] = 1f }
        });
        rigRecord.Limits.Add(new IkJointLimitRecord
        {
            Bone = "mixamorig:LeftLeg",
            MinDegrees = new[] { -5f, -5f, -5f },
            MaxDegrees = new[] { 120f, 20f, 20f }
        });
        rigStore.SaveRecord("model.fbx|clip", rigRecord);
        var rigReload = new IkRigStore(ikRigPath);
        var rigFound = rigReload.Find("model.fbx|clip");
        bool rigStoreOk = rigFound != null && rigFound.Limbs.Count == 1 && rigFound.Limits.Count == 1
            && rigFound.Limbs[0].Bone == "mixamorig:LeftFoot"
            && rigFound.Limbs[0].BlendKeys.TryGetValue(12, out float storedBlend) && MathF.Abs(storedBlend - 1f) < 1e-5f
            && IkRigStore.TryToVector(rigFound.Limbs[0].Target, out var storedTarget) && Vector3.Distance(storedTarget, new Vector3(1f, 2f, 3f)) < 1e-5f;
        rigReload.Remove("model.fbx|clip");
        bool rigStoreRemoved = new IkRigStore(ikRigPath).Find("model.fbx|clip") == null;
        Check("ik-rig-store", rigStoreOk && rigStoreRemoved, $"saved={rigStoreOk} removed={rigStoreRemoved}");
    }
    finally
    {
        try { if (File.Exists(ikRigPath)) File.Delete(ikRigPath); } catch { }
    }

    // IK on FBX rigs with Assimp transform helper nodes: rotates the real bones (not the helpers), and moves root
    // bones (hips) toward the target in world space, with keys, position locks and one undo step.
    var helperIkScene = new ModelScene { FileName = "ikHelper", FilePath = "ikHelper" };
    helperIkScene.Nodes.Add(new NodeData { Name = "Root" });
    helperIkScene.Nodes.Add(new NodeData { Name = "LeftArm", Parent = 0, BasePosition = new Vector3(1f, 0f, 0f) });
    helperIkScene.Nodes.Add(new NodeData { Name = "LeftArm_$AssimpFbx$_PreRotation", Parent = 1, BasePosition = new Vector3(0.5f, 0f, 0f) });
    helperIkScene.Nodes.Add(new NodeData { Name = "LeftForeArm", Parent = 2, BasePosition = new Vector3(0.5f, 0f, 0f) });
    helperIkScene.Nodes.Add(new NodeData { Name = "LeftForeArm_$AssimpFbx$_Rotation", Parent = 3, BasePosition = new Vector3(1f, 0f, 0f) });
    helperIkScene.Nodes.Add(new NodeData { Name = "LeftHand", Parent = 4, BasePosition = new Vector3(1f, 0f, 0f) });
    var helperIkSession = new AnimationEditSession(helperIkScene, MakeIkAnimH5())
    {
        AutoKey = AutoKeyMode.Generate, IkPlane = IkPlane.XY
    };
    Vector3 helperTarget = new(2.2f, 1.4f, 0f);
    bool helperSolved = helperIkSession.SolveIk(5, helperTarget);
    helperIkSession.TryGetWorkingWorldPosition(5, out var helperHand);
    helperIkSession.TryGetWorkingLocal(1, out _, out var helperUpper, out _);
    helperIkSession.TryGetWorkingLocal(3, out _, out var helperLower, out _);
    helperIkSession.TryGetWorkingLocal(2, out _, out var helperNodeA, out _);
    helperIkSession.TryGetWorkingLocal(4, out _, out var helperNodeB, out _);
    var helperChannels = helperIkSession.Animation.Channels.ToList();
    bool helperIkOk = helperSolved && Vector3.Distance(helperHand, helperTarget) < 1e-3f
        && AngleBetweenDeg(helperUpper, Quaternion.Identity) > 0.5f
        && AngleBetweenDeg(helperLower, Quaternion.Identity) > 0.5f
        && AngleBetweenDeg(helperNodeA, Quaternion.Identity) < 0.01f
        && AngleBetweenDeg(helperNodeB, Quaternion.Identity) < 0.01f
        && helperChannels.Any(c => c.NodeIndex == 1 && c.RotationKeys.Length > 0)
        && helperChannels.Any(c => c.NodeIndex == 3 && c.RotationKeys.Length > 0)
        && !helperChannels.Any(c => c.NodeIndex == 2 || c.NodeIndex == 4);
    bool helperUndoOk = helperIkSession.Undo();
    helperIkSession.TryGetWorkingWorldPosition(5, out var helperHandBack);
    helperUndoOk = helperUndoOk && Vector3.Distance(helperHandBack, new Vector3(4f, 0f, 0f)) < 1e-3f && !helperIkSession.CanUndo;
    Check("ik-assimp-helper-chain", helperIkOk && helperUndoOk,
        $"hand={helperHand} upper={AngleBetweenDeg(helperUpper, Quaternion.Identity):0.##} lower={AngleBetweenDeg(helperLower, Quaternion.Identity):0.##} helperA={AngleBetweenDeg(helperNodeA, Quaternion.Identity):0.###} helperB={AngleBetweenDeg(helperNodeB, Quaternion.Identity):0.###} undo={helperUndoOk}");

    var hipsIkScene = new ModelScene { FileName = "ikHips", FilePath = "ikHips" };
    hipsIkScene.Nodes.Add(new NodeData { Name = "Root" });
    hipsIkScene.Nodes.Add(new NodeData { Name = "mixamorig:Hips_$AssimpFbx$_Translation", Parent = 0, BasePosition = new Vector3(0f, 1f, 0f) });
    hipsIkScene.Nodes.Add(new NodeData { Name = "mixamorig:Hips", Parent = 1 });
    var hipsIk = new AnimationEditSession(hipsIkScene, new AnimationData { Name = "ikHips", Duration = 1.0, TicksPerSecond = 10 })
    {
        AutoKey = AutoKeyMode.Generate
    };
    Vector3 hipsTarget = new(0.5f, 0.25f, -0.25f);
    bool hipsIkMoved = hipsIk.SolveIk(2, hipsTarget);
    hipsIk.TryGetWorkingWorldPosition(2, out var hipsIkWorld);
    var hipsIkChannel = hipsIk.Animation.Channels.FirstOrDefault(c => c.NodeIndex == 2);
    hipsIk.TryGetWorkingLocal(0, out _, out var hipsRootRot, out _);
    bool hipsIkState = hipsIkMoved && Vector3.Distance(hipsIkWorld, hipsTarget) < 1e-4f
        && hipsIkChannel != null && hipsIkChannel.PositionKeys.Any(k => hipsIk.FrameOfTime(k.Time) == 0)
        && AngleBetweenDeg(hipsRootRot, Quaternion.Identity) < 0.01f;
    bool hipsIkUndo = hipsIk.Undo();
    hipsIk.TryGetWorkingWorldPosition(2, out var hipsIkBack);
    hipsIkUndo = hipsIkUndo && Vector3.Distance(hipsIkBack, new Vector3(0f, 1f, 0f)) < 1e-4f && !hipsIk.CanUndo;
    var hipsLock = new AnimationEditSession(hipsIkScene, new AnimationData { Name = "ikHips", Duration = 1.0, TicksPerSecond = 10 })
    {
        AutoKey = AutoKeyMode.Off
    };
    hipsLock.SetAxisLock(AnimationPropertyKind.Position, 1, true);
    bool hipsLockSolved = hipsLock.SolveIk(2, hipsTarget);
    hipsLock.TryGetWorkingWorldPosition(2, out var hipsLockWorld);
    bool hipsLockOk = hipsLockSolved && Vector3.Distance(hipsLockWorld, new Vector3(0.5f, 1f, -0.25f)) < 1e-4f;
    Check("ik-root-translate", hipsIkState && hipsIkUndo && hipsLockOk,
        $"hips={hipsIkWorld} undo={hipsIkUndo} locked={hipsLockWorld}");

    // Real FBX rig (when the target has Assimp helper nodes): IK on the left foot rotates the humanoid leg bones,
    // not the helpers, and reaches a nearby target.
    if (targetMap.TryGetValue(HumanBoneId.LeftFoot, out int realFoot)
        && targetMap.TryGetValue(HumanBoneId.LeftUpperLeg, out int realUpperLeg)
        && targetMap.TryGetValue(HumanBoneId.LeftLowerLeg, out int realLowerLeg)
        && target.Nodes.Any(n => !string.IsNullOrEmpty(n.Name) && n.Name.Contains("$AssimpFbx$", StringComparison.OrdinalIgnoreCase)))
    {
        var realIk = new AnimationEditSession(target, new AnimationData { Name = "ik-real", Duration = 1.0, TicksPerSecond = 30 })
        {
            AutoKey = AutoKeyMode.Off, IkPlane = IkPlane.XY
        };
        realIk.TryGetWorkingWorldPosition(realFoot, out var realFootStart);
        float realHeight = MathF.Max(target.Bounds.Size.Y, 1e-3f);
        Vector3 realTarget = realFootStart + new Vector3(0f, realHeight * 0.04f, -realHeight * 0.08f);
        bool realSolved = realIk.SolveIk(realFoot, realTarget);
        realIk.TryGetWorkingWorldPosition(realFoot, out var realFootEnd);
        realIk.TryGetWorkingLocal(realUpperLeg, out _, out var realUpperRot, out _);
        realIk.TryGetWorkingLocal(realLowerLeg, out _, out var realLowerRot, out _);
        float realFootError = Vector3.Distance(realFootEnd, realTarget);
        bool realLegRotated = AngleBetweenDeg(realUpperRot, target.Nodes[realUpperLeg].BaseRotation) > 0.1f
            || AngleBetweenDeg(realLowerRot, target.Nodes[realLowerLeg].BaseRotation) > 0.1f;
        bool realHelpersKept = true;
        for (int i = 0; i < target.Nodes.Count && realHelpersKept; i++)
        {
            var node = target.Nodes[i];
            if (string.IsNullOrEmpty(node.Name) || !node.Name.Contains("$AssimpFbx$", StringComparison.OrdinalIgnoreCase)) continue;
            realIk.TryGetWorkingLocal(i, out var hp, out var hr, out var hs);
            realHelpersKept = Vector3.Distance(hp, node.BasePosition) < 1e-4f
                && AngleBetweenDeg(hr, node.BaseRotation) < 0.01f
                && Vector3.Distance(hs, node.BaseScale) < 1e-4f;
        }
        Check("ik-real-fbx-leg", realSolved && realFootError < realHeight * 0.005f && realLegRotated && realHelpersKept,
            $"footErr={realFootError:0.#####} rotated={realLegRotated} helpers={realHelpersKept} target={realTarget} foot={realFootEnd}");
    }

    // Mirror a pose with unnamed symmetric bones (geometric pairing) and in an offset skeleton (plane plane).
    var mirScene = new ModelScene { FileName = "mirror", FilePath = "mirror" };
    mirScene.Nodes.Add(new NodeData { Name = "Center" });
    mirScene.Nodes.Add(new NodeData { Name = "LimbA", Parent = 0, BasePosition = new Vector3(1, 1, 0) });
    mirScene.Nodes.Add(new NodeData { Name = "LimbB", Parent = 0, BasePosition = new Vector3(-1, 1, 0) });
    mirScene.Nodes.Add(new NodeData { Name = "Spine", Parent = 0, BasePosition = new Vector3(0, 2, 0) });
    var mirSession = new AnimationEditSession(mirScene, new AnimationData { Name = "mirror", Duration = 1.0, TicksPerSecond = 10 })
    {
        AutoKey = AutoKeyMode.Off
    };
    mirSession.RotateBone(1, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f));
    mirSession.MoveBone(1, new Vector3(0.5f, 0, 0));
    mirSession.MoveBone(3, new Vector3(0.25f, 0, 0));
    mirSession.TryGetWorkingWorldPosition(1, out var mirLeftWorld);
    mirSession.TryGetWorkingWorldPosition(3, out var mirCenterWorld);
    var mirPose = mirSession.MirrorPose(mirSession.CapturePose());
    int mirPaste = mirSession.PastePose(mirPose);
    mirSession.TryGetWorkingWorldPosition(2, out var mirRightWorld);
    mirSession.TryGetWorkingWorldPosition(3, out var mirCenterAfter);
    Vector3 mirExpectedRight = new(-mirLeftWorld.X, mirLeftWorld.Y, mirLeftWorld.Z);
    Vector3 mirExpectedCenter = new(-mirCenterWorld.X, mirCenterWorld.Y, mirCenterWorld.Z);
    bool mirGeoOk = mirPaste > 0 && Vector3.Distance(mirRightWorld, mirExpectedRight) < 1e-3f
        && Vector3.Distance(mirCenterAfter, mirExpectedCenter) < 1e-3f;
    Check("pose-mirror-geometric", mirGeoOk, $"right={mirRightWorld} expected={mirExpectedRight} center={mirCenterAfter}/{mirExpectedCenter}");

    var offMirrorScene = new ModelScene { FileName = "mirroroff", FilePath = "mirroroff" };
    offMirrorScene.Nodes.Add(new NodeData { Name = "Root", BasePosition = new Vector3(5, 0, 0) });
    offMirrorScene.Nodes.Add(new NodeData { Name = "UpperArm_L", Parent = 0, BasePosition = new Vector3(1, 2, 0) });
    offMirrorScene.Nodes.Add(new NodeData { Name = "UpperArm_R", Parent = 0, BasePosition = new Vector3(-1, 2, 0) });
    offMirrorScene.Nodes.Add(new NodeData { Name = "Hand_L", Parent = 1, BasePosition = new Vector3(0, 1, 0) });
    offMirrorScene.Nodes.Add(new NodeData { Name = "Hand_R", Parent = 2, BasePosition = new Vector3(0, 1, 0) });
    offMirrorScene.Nodes.Add(new NodeData { Name = "Head", Parent = 0, BasePosition = new Vector3(0, 3, 0) });
    var offMirrorSession = new AnimationEditSession(offMirrorScene, new AnimationData { Name = "mirroroff", Duration = 1.0, TicksPerSecond = 10 })
    {
        AutoKey = AutoKeyMode.Off
    };
    offMirrorSession.RotateBone(1, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4f));
    offMirrorSession.MoveBone(1, new Vector3(0.4f, 0, 0));
    offMirrorSession.MoveBone(5, new Vector3(0.3f, 0, 0));
    offMirrorSession.TryGetWorkingWorldPosition(3, out var offHandLBefore);
    offMirrorSession.TryGetWorkingWorldPosition(5, out var offHeadBefore);
    var offMirrorPose = offMirrorSession.MirrorPose(offMirrorSession.CapturePose());
    offMirrorSession.PastePose(offMirrorPose);
    offMirrorSession.TryGetWorkingWorldPosition(4, out var offHandRAfter);
    offMirrorSession.TryGetWorkingWorldPosition(5, out var offHeadAfter);
    offMirrorSession.TryGetWorkingWorldPosition(0, out var offRootAfter);
    Vector3 ReflectX5(Vector3 p) => new(10f - p.X, p.Y, p.Z);
    bool offMirrorOk = Vector3.Distance(offHandRAfter, ReflectX5(offHandLBefore)) < 1e-3f
        && Vector3.Distance(offHeadAfter, ReflectX5(offHeadBefore)) < 1e-3f
        && Vector3.Distance(offRootAfter, new Vector3(5, 0, 0)) < 1e-3f;
    Check("pose-mirror-offset-plane", offMirrorOk,
        $"handR={offHandRAfter} expectedHand={ReflectX5(offHandLBefore)} head={offHeadAfter} root={offRootAfter}");

    // Direct bone drag helper: a world delta must move the bone by that world delta even under a rotated parent.
    var dragScene = new ModelScene { FileName = "drag", FilePath = "drag" };
    dragScene.Nodes.Add(new NodeData { Name = "Root", BaseRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f) });
    dragScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0, BasePosition = new Vector3(1, 0, 0) });
    var dragSession = new AnimationEditSession(dragScene, new AnimationData { Name = "drag", Duration = 1.0, TicksPerSecond = 10 })
    {
        AutoKey = AutoKeyMode.Off
    };
    dragSession.TryGetWorkingWorldPosition(1, out var dragBefore);
    Vector3 dragDelta = new(0.5f, 0.25f, -0.4f);
    bool dragMoved = dragSession.MoveBoneWorldDelta(1, dragDelta);
    dragSession.TryGetWorkingWorldPosition(1, out var dragAfter);
    bool dragOk = dragMoved && Vector3.Distance(dragAfter - dragBefore, dragDelta) < 1e-3f;
    Check("pose-direct-drag-world", dragOk, $"before={dragBefore} after={dragAfter}");

    // Onion skin sampling: world positions of the animation at other frames without changing the working pose.
    var onionScene = new ModelScene { FileName = "onion", FilePath = "onion" };
    onionScene.Nodes.Add(new NodeData { Name = "Root" });
    onionScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0 });
    var onionAnim = new AnimationData { Name = "onion", Duration = 2.0, TicksPerSecond = 10 };
    onionAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0), Interpolation = KeyInterpolation.Linear },
            new VectorKeyData { Time = 10, Value = new Vector3(2, 0, 0), Interpolation = KeyInterpolation.Linear }
        }
    });
    var onionSession = new AnimationEditSession(onionScene, onionAnim) { AutoKey = AutoKeyMode.Off };
    var onionPositions = new Vector3[onionScene.Nodes.Count];
    bool onionMidOk = onionSession.TryGetWorldPositionsAtFrame(5, onionPositions) && MathF.Abs(onionPositions[1].X - 1f) < 1e-3f;
    bool onionEndOk = onionSession.TryGetWorldPositionsAtFrame(10, onionPositions) && MathF.Abs(onionPositions[1].X - 2f) < 1e-3f;
    bool onionNoChange = !onionSession.HasChanges && onionSession.CurrentFrame == 0;
    Check("editor-onion-ghost-positions", onionMidOk && onionEndOk && onionNoChange,
        $"mid={(onionMidOk ? 1 : 0)} end={(onionEndOk ? 2 : 0)} changed={onionSession.HasChanges}");

    // Motion path of the active bone: sampled polyline over the clip and key points at its key frames.
    var pathSession = new AnimationEditSession(onionScene, onionAnim) { AutoKey = AutoKeyMode.Off };
    bool pathOk = pathSession.TryGetMotionPath(1, 240, out var bonePath, out var bonePathKeys);
    bool pathShape = pathOk && bonePath.Length >= 3 && bonePath[0].X < 0.01f
        && MathF.Abs(bonePath[5].X - 1f) < 0.05f && MathF.Abs(bonePath[^1].X - 2f) < 1e-3f;
    bool pathKeysOk = bonePathKeys.Length == 2 && bonePathKeys[0].X < 0.01f && MathF.Abs(bonePathKeys[1].X - 2f) < 1e-3f;
    bool pathNoChange = !pathSession.HasChanges;
    Check("editor-motion-path-sampling", pathOk && pathShape && pathKeysOk && pathNoChange,
        $"points={bonePath.Length} keys={bonePathKeys.Length} mid={(bonePath.Length > 5 ? bonePath[5].X : float.NaN):0.###}");

    // Copy/paste keys across rows and bones (with rotation conversion and new channels) and mirror keys.
    var pasteScene = new ModelScene { FileName = "paste", FilePath = "paste" };
    pasteScene.Nodes.Add(new NodeData { Name = "Root" });
    pasteScene.Nodes.Add(new NodeData { Name = "BoneA", Parent = 0 });
    pasteScene.Nodes.Add(new NodeData { Name = "BoneB", Parent = 0 });
    pasteScene.Nodes.Add(new NodeData { Name = "BoneC", Parent = 0 });
    var pasteAnim = new AnimationData { Name = "paste", Duration = 4.0, TicksPerSecond = 10 };
    pasteAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(1, 0, 0), Interpolation = KeyInterpolation.Linear },
            new VectorKeyData { Time = 10, Value = new Vector3(2, 0, 0), Interpolation = KeyInterpolation.Linear }
        },
        RotationMode = RotationMode.Euler,
        EulerKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero, Interpolation = KeyInterpolation.Linear },
            new VectorKeyData { Time = 10, Value = new Vector3(0, 0, 90), Interpolation = KeyInterpolation.Linear }
        }
    });
    pasteAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 2,
        PositionKeys = new[] { new VectorKeyData { Time = 0, Value = new Vector3(-1, 0, 0) } },
        RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = Quaternion.Identity } }
    });
    var pasteSession = new AnimationEditSession(pasteScene, pasteAnim) { AutoKey = AutoKeyMode.Off };
    pasteSession.SetSelection(new[]
    {
        new AnimationKeyRef(1, AnimationPropertyKind.Position, 0),
        new AnimationKeyRef(1, AnimationPropertyKind.Position, 10),
        new AnimationKeyRef(1, AnimationPropertyKind.Rotation, 10)
    });
    pasteSession.CopySelectedKeys();
    int pasteBPos = pasteSession.PasteKeysToRow(2, AnimationPropertyKind.Position, 20);
    var pasteBKeys = pasteSession.GetCurveKeys(2, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>();
    var pasteBPos30 = pasteBKeys.FirstOrDefault(k => pasteSession.FrameOfTime(k.Time) == 30);
    bool pasteBPosOk = pasteBPos == 2 && pasteBKeys.Length == 3 && pasteBPos30 != null
        && Vector3.Distance(pasteBPos30.Value, new Vector3(2, 0, 0)) < 1e-4f
        && pasteBKeys.Any(k => pasteSession.FrameOfTime(k.Time) == 20 && Vector3.Distance(k.Value, new Vector3(1, 0, 0)) < 1e-4f);
    int pasteBRot = pasteSession.PasteKeysToRow(2, AnimationPropertyKind.Rotation, 0);
    var pasteBAnim = pasteSession.Animation.Channels.First(c => c.NodeIndex == 2);
    var pasteBRot10 = pasteBAnim.RotationKeys.FirstOrDefault(k => pasteSession.FrameOfTime(k.Time) == 10);
    bool pasteBRotOk = pasteBRot == 1 && pasteBRot10 != null
        && AngleBetweenDeg(pasteBRot10.Value, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)) < 0.1;
    int pasteCPos = pasteSession.PasteKeysToRow(3, AnimationPropertyKind.Position, 0);
    int pasteCRot = pasteSession.PasteKeysToRow(3, AnimationPropertyKind.Rotation, 0);
    var pasteCKeys = pasteSession.GetCurveKeys(3, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>();
    var pasteCRotKeys = pasteSession.GetCurveKeys(3, AnimationPropertyKind.Rotation) ?? Array.Empty<VectorKeyData>();
    var pasteCRot10 = pasteCRotKeys.FirstOrDefault(k => pasteSession.FrameOfTime(k.Time) == 10);
    bool pasteCOk = pasteCPos == 2 && pasteCKeys.Length == 2 && pasteCRot == 1 && pasteCRot10 != null
        && MathF.Abs(pasteCRot10.Value.Z - 90f) < 0.1f && pasteSession.HasClipboard;
    Check("keys-paste-across-rows", pasteBPosOk && pasteBRotOk && pasteCOk,
        $"bpos={pasteBPos} brot={pasteBRot} cpos={pasteCPos} crot={pasteCRot} rotZ={(pasteCRot10 != null ? pasteCRot10.Value.Z : float.NaN):0.##}");

    var keyMirrorScene = new ModelScene { FileName = "keymirror", FilePath = "keymirror" };
    keyMirrorScene.Nodes.Add(new NodeData { Name = "Root" });
    keyMirrorScene.Nodes.Add(new NodeData { Name = "Arm_L", Parent = 0, BasePosition = new Vector3(1, 0, 0) });
    keyMirrorScene.Nodes.Add(new NodeData { Name = "Arm_R", Parent = 0, BasePosition = new Vector3(-1, 0, 0) });
    var keyMirrorAnim = new AnimationData { Name = "keymirror", Duration = 1.0, TicksPerSecond = 10 };
    keyMirrorAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(1, 0, 0), Interpolation = KeyInterpolation.Linear },
            new VectorKeyData { Time = 10, Value = new Vector3(2, 1, 0), Interpolation = KeyInterpolation.Linear }
        },
        RotationKeys = new[]
        {
            new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
            new QuaternionKeyData { Time = 10, Value = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f) }
        }
    });
    keyMirrorAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 2,
        PositionKeys = new[] { new VectorKeyData { Time = 0, Value = new Vector3(-1, 0, 0) } },
        RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = Quaternion.Identity } }
    });
    var keyMirrorSession = new AnimationEditSession(keyMirrorScene, keyMirrorAnim) { AutoKey = AutoKeyMode.Off };
    keyMirrorSession.SetSelection(new[]
    {
        new AnimationKeyRef(1, AnimationPropertyKind.Position, 10),
        new AnimationKeyRef(1, AnimationPropertyKind.Rotation, 10)
    });
    int keyMirrorCount = keyMirrorSession.MirrorSelectedKeys();
    var keyMirrorRPos = keyMirrorSession.GetCurveKeys(2, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>();
    var keyMirrorRPos10 = keyMirrorRPos.FirstOrDefault(k => keyMirrorSession.FrameOfTime(k.Time) == 10);
    var keyMirrorRAnim = keyMirrorSession.Animation.Channels.First(c => c.NodeIndex == 2);
    var keyMirrorRRot10 = keyMirrorRAnim.RotationKeys.FirstOrDefault(k => keyMirrorSession.FrameOfTime(k.Time) == 10);
    var keyMirrorLPos = keyMirrorSession.GetCurveKeys(1, AnimationPropertyKind.Position) ?? Array.Empty<VectorKeyData>();
    var keyMirrorLPos10 = keyMirrorLPos.FirstOrDefault(k => keyMirrorSession.FrameOfTime(k.Time) == 10);
    bool keyMirrorOk = keyMirrorCount == 2 && keyMirrorRPos10 != null && Vector3.Distance(keyMirrorRPos10.Value, new Vector3(-2, 1, 0)) < 1e-3f
        && keyMirrorRRot10 != null && AngleBetweenDeg(keyMirrorRRot10.Value, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2f)) < 0.2
        && keyMirrorLPos10 != null && Vector3.Distance(keyMirrorLPos10.Value, new Vector3(2, 1, 0)) < 1e-4f
        && keyMirrorSession.SelectedKeys.Count == 2 && keyMirrorSession.SelectedKeys.All(k => k.NodeIndex == 2);
    Check("keys-mirror-across-bones", keyMirrorOk,
        $"count={keyMirrorCount} pos={(keyMirrorRPos10 != null ? keyMirrorRPos10.Value : default)} rot={(keyMirrorRRot10 != null ? keyMirrorRRot10.Value : default)}");

    // Playback range: cursor, preview frame and playback stay inside the in/out marks.
    var rangeAnim = new AnimationData { Name = "range", Duration = 2.0, TicksPerSecond = 10 };
    var rangeSession = new AnimationEditSession(null, rangeAnim) { AutoKey = AutoKeyMode.Off };
    rangeSession.SetPlaybackRange(5, 10);
    rangeSession.PlaybackRangeEnabled = true;
    rangeSession.SetCurrentFrame(0);
    bool rangeStartClamped = rangeSession.CurrentFrame == 5;
    rangeSession.SetCurrentFrame(99);
    bool rangeEndClamped = rangeSession.CurrentFrame == 10;
    rangeSession.SetCurrentFrame(5);
    var rangeSteps = new List<int>();
    for (int i = 0; i < 12; i++)
    {
        bool continuing = rangeSession.AdvancePlaybackFrame(false);
        rangeSteps.Add(rangeSession.CurrentFrame);
        if (!continuing) break;
    }
    bool rangeStopOk = rangeSteps.Count == 6 && rangeSteps[^1] == 10 && rangeSteps[0] == 6 && rangeSession.CurrentFrame == 10;
    bool rangeLoopOk = rangeSession.AdvancePlaybackFrame(true) && rangeSession.CurrentFrame == 5;
    rangeSession.SetPlaybackRange(18, 3);
    bool rangeSwapOk = rangeSession.PlaybackRangeStart == 3 && rangeSession.PlaybackRangeEnd == 18;
    rangeSession.SetPlaybackRange(-4, 50);
    bool rangeClampOk = rangeSession.PlaybackRangeStart == 0 && rangeSession.PlaybackRangeEnd == rangeSession.LastFrame;
    rangeSession.PlaybackRangeEnabled = false;
    rangeSession.SetCurrentFrame(19);
    bool rangeDisabledOk = rangeSession.CurrentFrame == 19;
    Check("editor-playback-range", rangeStartClamped && rangeEndClamped && rangeStopOk && rangeLoopOk && rangeSwapOk && rangeClampOk && rangeDisabledOk,
        $"start={rangeStartClamped} end={rangeEndClamped} stop={rangeStopOk} loop={rangeLoopOk} swap={rangeSwapOk} clamp={rangeClampOk} off={rangeDisabledOk}");

    // Tangent weights: Weight mode starts at 0.5, low weights stay stable, and master keys move all rows.
    var tuneScene = new ModelScene { FileName = "tune", FilePath = "tune" };
    tuneScene.Nodes.Add(new NodeData { Name = "Root" });
    tuneScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0 });
    var tuneAnim = new AnimationData { Name = "tune", Duration = 2.0, TicksPerSecond = 10 };
    tuneAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0) },
            new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0) },
            new VectorKeyData { Time = 20, Value = new Vector3(0, 0, 0) }
        },
        ScalingKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.One },
            new VectorKeyData { Time = 10, Value = new Vector3(2, 2, 2) },
            new VectorKeyData { Time = 20, Value = Vector3.One }
        }
    });
    var tuneSession = new AnimationEditSession(tuneScene, tuneAnim) { AutoKey = AutoKeyMode.Off };
    var tuneMiddle = new AnimationKeyRef(1, AnimationPropertyKind.Position, 10);
    tuneSession.SelectKey(tuneMiddle, false);
    bool tuneWeightMode = tuneSession.SetTangentMode(new[] { tuneMiddle }, CurveTangentMode.Weight) == 1;
    VectorKeyData TuneMiddleData() => tuneSession.GetCurveKeys(1, AnimationPropertyKind.Position)!.First(k => tuneSession.FrameOfTime(k.Time) == 10);
    var tuneWeightKey = TuneMiddleData();
    bool tuneDefaultWeight = tuneWeightMode && tuneSession.GetTangentMode(tuneMiddle) == CurveTangentMode.Weight
        && MathF.Abs(tuneWeightKey.InWeight - 0.5f) < 1e-4f && MathF.Abs(tuneWeightKey.OutWeight - 0.5f) < 1e-4f;
    bool tuneLowWeights = tuneSession.SetKeyWeights(tuneMiddle, 0.1f, 0.1f);
    bool tuneHandle = tuneSession.SetKeyTangentHandle(tuneMiddle, 0, true, 120f, 0.1f);
    var tuneLowKey = TuneMiddleData();
    float tuneSample = AnimationSampler.SampleVector(tuneSession.GetCurveKeys(1, AnimationPropertyKind.Position)!, tuneSession.TickAtFrame(15)).X;
    bool tuneStable = tuneLowWeights && tuneHandle && float.IsFinite(tuneSample) && MathF.Abs(tuneSample) < 1000f
        && float.IsFinite(tuneLowKey.OutTangent.X) && tuneLowKey.OutWeight >= AnimationEditSession.MinWeight - 1e-6f;
    Check("curve-tangent-default-weight", tuneDefaultWeight && tuneStable,
        $"mode={tuneWeightMode} weights={(tuneWeightKey.InWeight):0.###}/{(tuneWeightKey.OutWeight):0.###} sample={tuneSample:0.###} low={tuneStable}");

    int masterCount = tuneSession.SelectKeysAtFrame(10, false);
    bool masterSelected = masterCount == 2 && tuneSession.SelectedKeys.Count == 2
        && tuneSession.SelectedKeys.Any(k => k.Kind == AnimationPropertyKind.Position && k.Frame == 10)
        && tuneSession.SelectedKeys.Any(k => k.Kind == AnimationPropertyKind.Scale && k.Frame == 10);
    int masterMoved = tuneSession.MoveSelectedKeys(2);
    var tuneRows = tuneSession.Rows();
    bool masterMoveOk = masterMoved == 2
        && tuneRows.First(r => r.Kind == AnimationPropertyKind.Position).Frames.SequenceEqual(new[] { 0, 12, 20 })
        && tuneRows.First(r => r.Kind == AnimationPropertyKind.Scale).Frames.SequenceEqual(new[] { 0, 12, 20 });
    Check("editor-master-key-all-rows", masterSelected && masterMoveOk,
        $"count={masterCount} moved={masterMoved} pos={string.Join(",", tuneRows.First(r => r.Kind == AnimationPropertyKind.Position).Frames)} scale={string.Join(",", tuneRows.First(r => r.Kind == AnimationPropertyKind.Scale).Frames)}");

    // Dragging keys keeps the keys passed over; a key is overwritten only when the drag ends on top of it.
    var kdScene = new ModelScene { FileName = "drag", FilePath = "drag" };
    kdScene.Nodes.Add(new NodeData { Name = "Root" });
    kdScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0 });
    var dragAnim = new AnimationData { Name = "drag", Duration = 2.0, TicksPerSecond = 10 };
    dragAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0) },
            new VectorKeyData { Time = 5, Value = new Vector3(5, 0, 0) },
            new VectorKeyData { Time = 10, Value = new Vector3(10, 0, 0) }
        }
    });
    var kdSession = new AnimationEditSession(kdScene, dragAnim) { AutoKey = AutoKeyMode.Off };
    int[] DragFrames() => kdSession.Rows().First(r => r.Kind == AnimationPropertyKind.Position).Frames;
    kdSession.SelectKey(new AnimationKeyRef(1, AnimationPropertyKind.Position, 5), false);
    kdSession.BeginEditGroup();
    kdSession.BeginKeyMove();
    kdSession.PreviewMoveSelectedKeys(6);
    bool dragPassedOver = DragFrames().SequenceEqual(new[] { 0, 10, 11 });
    kdSession.PreviewMoveSelectedKeys(-1);
    bool dragReturned = DragFrames().SequenceEqual(new[] { 0, 4, 10 });
    kdSession.PreviewMoveSelectedKeys(5);
    bool dragDropOverwrites = DragFrames().SequenceEqual(new[] { 0, 10 });
    kdSession.EndKeyMove();
    kdSession.EndEditGroup();
    bool dragKeptDrop = DragFrames().SequenceEqual(new[] { 0, 10 });
    bool dragUndoRestores = kdSession.Undo() && DragFrames().SequenceEqual(new[] { 0, 5, 10 });
    kdSession.Redo();
    kdSession.SelectKey(new AnimationKeyRef(1, AnimationPropertyKind.Position, 10), false);
    kdSession.BeginKeyMove();
    kdSession.PreviewMoveSelectedKeys(-3);
    kdSession.CancelKeyMove();
    bool dragCancelRestores = DragFrames().SequenceEqual(new[] { 0, 10 });
    Check("editor-key-drag-keeps-passed-keys",
        dragPassedOver && dragReturned && dragDropOverwrites && dragKeptDrop && dragUndoRestores && dragCancelRestores,
        $"passed={dragPassedOver} back={dragReturned} drop={dragDropOverwrites} kept={dragKeptDrop} undo={dragUndoRestores} cancel={dragCancelRestores}");

    // IK blend keys move between frames; the pole can follow the body; a mirrored limb copies target, pole, blend and keys.
    var blendMoveSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off };
    blendMoveSession.SetIkLimb(3, new Vector3(1f, 1f, 0f), 0.5f);
    blendMoveSession.KeyIkLimbBlend(3, 0);
    blendMoveSession.SetIkLimbBlend(3, 1f);
    blendMoveSession.KeyIkLimbBlend(3, 10);
    bool blendMoved = blendMoveSession.MoveIkLimbBlendKey(3, 10, 8) && blendMoveSession.MoveIkLimbBlendKey(3, 0, 8);
    blendMoveSession.TryGetIkLimb(3, out var blendMoveSetup);
    bool blendMoveOk = blendMoved && blendMoveSetup != null && blendMoveSetup.BlendKeys.Count == 1
        && blendMoveSetup.BlendKeys.TryGetValue(8, out float movedBlend) && MathF.Abs(movedBlend - 0.5f) < 1e-4f
        && blendMoveSession.IkBlendRowNodes().SequenceEqual(new[] { 3 });

    var followSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off };
    followSession.SetIkLimb(3, new Vector3(1f, 1f, 0f));
    followSession.SetIkLimbPole(3, new Vector3(0f, 0f, 5f));
    followSession.SetIkLimbPoleFollowsBody(3, true);
    followSession.TryGetIkLimbPoleWorld(3, out var poleBefore);
    followSession.RotateBone(0, AnimationSampler.FromEuler(new Vector3(0f, 90f, 0f)));
    followSession.TryGetIkLimbPoleWorld(3, out var poleAfter);
    bool poleFollowOk = Vector3.Distance(poleBefore, new Vector3(0f, 0f, 5f)) < 0.01f
        && MathF.Abs(poleAfter.X) > 4f && Vector3.Distance(poleAfter, poleBefore) > 4f;

    var ikMirScene = new ModelScene { FileName = "mirror", FilePath = "mirror" };
    ikMirScene.Nodes.Add(new NodeData { Name = "Root" });
    ikMirScene.Nodes.Add(new NodeData { Name = "LeftArm", Parent = 0 });
    ikMirScene.Nodes.Add(new NodeData { Name = "LeftElbow", Parent = 1, BasePosition = new Vector3(1f, 0f, 0f) });
    ikMirScene.Nodes.Add(new NodeData { Name = "LeftHand", Parent = 2, BasePosition = new Vector3(1f, 0f, 0f) });
    ikMirScene.Nodes.Add(new NodeData { Name = "RightArm", Parent = 0 });
    ikMirScene.Nodes.Add(new NodeData { Name = "RightElbow", Parent = 4, BasePosition = new Vector3(-1f, 0f, 0f) });
    ikMirScene.Nodes.Add(new NodeData { Name = "RightHand", Parent = 5, BasePosition = new Vector3(-1f, 0f, 0f) });
    var ikMirSession = new AnimationEditSession(ikMirScene, MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off };
    ikMirSession.SetIkLimb(3, new Vector3(0.4f, 1.2f, 0.3f), 0.75f);
    ikMirSession.SetIkLimbPole(3, new Vector3(0.2f, 0.5f, 4f));
    ikMirSession.KeyIkLimbBlend(3, 4);
    bool mirrored = ikMirSession.MirrorIkLimb(3);
    bool mirrorOk = mirrored && ikMirSession.TryGetIkLimb(6, out var rightSetup) && rightSetup != null
        && Vector3.Distance(rightSetup.Target, new Vector3(-0.4f, 1.2f, 0.3f)) < 1e-4f
        && rightSetup.HasPole && Vector3.Distance(rightSetup.Pole, new Vector3(-0.2f, 0.5f, 4f)) < 1e-4f
        && MathF.Abs(rightSetup.Blend - 0.75f) < 1e-4f && rightSetup.BlendKeys.TryGetValue(4, out float mirrorBlend) && MathF.Abs(mirrorBlend - 0.75f) < 1e-4f;
    Check("ik-blend-row-pole-follow-mirror", blendMoveOk && poleFollowOk && mirrorOk,
        $"blend={blendMoveOk} pole={poleBefore}->{poleAfter} mirror={mirrorOk}");

    // Simplify preview reports the removed keys without touching the clip; the real simplify removes the same keys.
    var simpAnim = new AnimationData { Name = "simp", Duration = 1.0, TicksPerSecond = 10 };
    var simpKeys = new List<VectorKeyData>();
    for (int i = 0; i <= 10; i++) simpKeys.Add(new VectorKeyData { Time = i, Value = new Vector3(i, 0, 0) });
    simpAnim.Channels.Add(new AnimationChannelData { NodeIndex = 1, PositionKeys = simpKeys.ToArray() });
    var simpSession = new AnimationEditSession(kdScene, simpAnim) { AutoKey = AutoKeyMode.Off };
    int simpPreview = simpSession.PreviewSimplifyCurves(0.01f);
    int simpBefore = simpSession.Animation.Channels[0].PositionKeys.Length;
    int simpRemoved = simpSession.SimplifyCurves(0.01f);
    int simpAfter = simpSession.Animation.Channels[0].PositionKeys.Length;
    Check("editor-simplify-preview", simpPreview > 0 && simpBefore == 11 && simpRemoved == simpPreview && simpAfter == simpBefore - simpPreview,
        $"preview={simpPreview} before={simpBefore} removed={simpRemoved} after={simpAfter}");

    // Bake IK rigs into keys: the result stays in the clip without the rig.
    var bakeSession = new AnimationEditSession(MakeIkSceneH5(), MakeIkAnimH5()) { AutoKey = AutoKeyMode.Off, IkPlaneAuto = true };
    bakeSession.SetIkLimb(3, new Vector3(1f, 1f, 0f), 1f);
    bakeSession.SetIkLimbPole(3, new Vector3(0f, 0f, 5f));
    int bakedSolutions = bakeSession.BakeIkLimbs();
    var bakedAnim = AnimationCloner.Clone(bakeSession.Animation);
    int bakedRotKeys = bakedAnim.Channels.FirstOrDefault(c => c.NodeIndex == 2)?.RotationKeys.Length ?? 0;
    var bakedVerify = new AnimationEditSession(MakeIkSceneH5(), bakedAnim) { AutoKey = AutoKeyMode.Off };
    bakedVerify.SetCurrentFrame(5);
    bakedVerify.TryGetWorkingWorldPosition(3, out var bakedHand);
    bool bakeOk = bakedSolutions > 0 && bakedRotKeys >= 1 && Vector3.Distance(bakedHand, new Vector3(1f, 1f, 0f)) < 0.05f;
    Check("ik-bake-limbs", bakeOk, $"solutions={bakedSolutions} keys={bakedRotKeys} hand={bakedHand}");

    // Studio tools: layers, constraints, events, clips, root motion and curve cleanup.
    var studioScene = new ModelScene { FileName = "studio", FilePath = "studio" };
    studioScene.Nodes.Add(new NodeData { Name = "Root" });
    studioScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0, BasePosition = Vector3.Zero, BaseRotation = Quaternion.Identity, BaseLocal = Matrix4x4.Identity });
    studioScene.Nodes.Add(new NodeData { Name = "Target", Parent = 0, BasePosition = new Vector3(1, 0, 0), BaseLocal = Matrix4x4.CreateTranslation(1, 0, 0) });
    AnimationData MakeStudioAnim(string name)
    {
        var anim = new AnimationData { Name = name, Duration = 1.0, TicksPerSecond = 10, Fps = 10 };
        anim.Channels.Add(new AnimationChannelData
        {
            NodeIndex = 0,
            PositionKeys = new[]
            {
                new VectorKeyData { Time = 0, Value = Vector3.Zero, Interpolation = KeyInterpolation.Linear },
                new VectorKeyData { Time = 10, Value = new Vector3(2, 0, 0), Interpolation = KeyInterpolation.Linear }
            }
        });
        anim.Channels.Add(new AnimationChannelData
        {
            NodeIndex = 1,
            PositionKeys = new[]
            {
                new VectorKeyData { Time = 0, Value = Vector3.Zero, Interpolation = KeyInterpolation.Linear },
                new VectorKeyData { Time = 10, Value = new Vector3(1, 0, 0), Interpolation = KeyInterpolation.Linear }
            }
        });
        return anim;
    }
    var studioAnim = MakeStudioAnim("base");
    var layerAnim = new AnimationData { Name = "base", Duration = 1.0, TicksPerSecond = 10, Fps = 10 };
    layerAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 1,
        PositionKeys = new[]
        {
            new VectorKeyData { Time = 0, Value = Vector3.Zero },
            new VectorKeyData { Time = 10, Value = new Vector3(0.5f, 0, 0) }
        }
    });
    studioAnim.Layers.Add(new AnimationLayerData { Name = "Add", Weight = 0.5f, Blend = AnimationLayerBlend.Additive, Animation = layerAnim });
    var layerPos = new Vector3[3]; var layerRot = new Quaternion[3]; var layerScale = new Vector3[3];
    AnimationStudio.SampleLocals(studioScene, studioAnim, 1.0, layerPos, layerRot, layerScale);
    var bakedStudio = AnimationStudio.Bake(studioScene, studioAnim, 10);
    var bakedBone = bakedStudio.Channels.FirstOrDefault(c => c.NodeIndex == 1);
    bool layerOk = bakedStudio.Layers.Count == 0 && bakedBone != null
        && MathF.Abs(layerPos[1].X - 1.25f) < 1e-3f
        && bakedBone!.PositionKeys.Length == 11 && MathF.Abs(bakedBone.PositionKeys[^1].Value.X - 1.25f) < 1e-3f;
    Check("studio-layers-bake", layerOk, $"sample={layerPos[1].X:0.###} baked={(bakedBone != null ? bakedBone.PositionKeys[^1].Value.X : float.NaN):0.###}");

    var constraintScene = new ModelScene { FileName = "constraint", FilePath = "constraint" };
    constraintScene.Nodes.Add(new NodeData { Name = "Bone", Parent = -1, BaseRotation = Quaternion.Identity, BaseLocal = Matrix4x4.Identity });
    constraintScene.Nodes.Add(new NodeData { Name = "Target", Parent = -1, BasePosition = new Vector3(1, 0, 0), BaseLocal = Matrix4x4.CreateTranslation(1, 0, 0) });
    var constraintAnim = new AnimationData { Name = "look", Duration = 1, TicksPerSecond = 10 };
    constraintAnim.Constraints.Add(new AnimationConstraintData { Kind = AnimationConstraintKind.LookAt, NodeIndex = 0, TargetNode = 1, Weight = 1f });
    var conPos = new Vector3[2]; var conRot = new Quaternion[2]; var conScale = new Vector3[2];
    AnimationStudio.SampleLocals(constraintScene, constraintAnim, 0, conPos, conRot, conScale);
    Vector3 forward = Vector3.Transform(Vector3.UnitZ, conRot[0]);
    bool constraintOk = forward.X > 0.99f && MathF.Abs(forward.Y) < 0.05f;
    Check("studio-constraints", constraintOk, $"forward=({forward.X:0.###},{forward.Y:0.###},{forward.Z:0.###})");

    var toolSession = new AnimationEditSession(studioScene, MakeStudioAnim("tools"));
    toolSession.AddClip("extra", true);
    bool clipAdded = toolSession.Clips.Count == 2 && toolSession.ActiveClipIndex == 1 && toolSession.RenameClip(1, "renamed");
    toolSession.SelectClip(0);
    bool clipSwitch = toolSession.ActiveClipIndex == 0 && toolSession.Animation.Name == "tools";
    bool clipDelete = toolSession.DeleteClip(1) && toolSession.Clips.Count == 1;
    toolSession.AddEvent("hit", 0.5, "dmg=3");
    toolSession.AddMarker("loop", 0.25, "note");
    bool eventMarkerOk = toolSession.Events.Count == 1 && toolSession.Events[0].Name == "hit" && toolSession.Markers.Count == 1;
    int simplify = toolSession.SimplifyCurves(0.001f);
    var rootExtracted = toolSession.ExtractRootMotion(0);
    var inPlaceChannel = toolSession.Animation.Channels.FirstOrDefault(c => c.NodeIndex == 0);
    var rootChannel = rootExtracted?.Channels.FirstOrDefault(c => c.NodeIndex == 0);
    bool rootOk = rootExtracted != null && toolSession.GeneratedClips.Count == 1
        && inPlaceChannel != null && inPlaceChannel.PositionKeys.All(k => MathF.Abs(k.Value.X) < 1e-4f)
        && rootChannel != null && MathF.Abs(rootChannel.PositionKeys[^1].Value.X - 2f) < 1e-3f;
    Check("studio-clips-events-root", clipAdded && clipSwitch && clipDelete && eventMarkerOk && rootOk,
        $"clips={clipAdded}/{clipSwitch}/{clipDelete} events={eventMarkerOk} root={rootOk} simplify={simplify}");

    // FBX events and markers: stack properties plus the portable JSON sidecar.
    string eventFbx = Path.Combine(curveDir, "studio-events.fbx");
    var eventAnim = MakeStudioAnim("hit_take");
    eventAnim.Events.Add(new AnimationEventData { Name = "hit", Time = 0.5, Data = "dmg=3" });
    eventAnim.Markers.Add(new AnimationMarkerData { Name = "loop", Time = 0.25, Note = "note" });
    FbxExporter.Export(studioScene, eventFbx, new[] { eventAnim });
    string eventFbxText = File.ReadAllText(eventFbx);
    string eventSidecar = AnimationEventsExport.SidecarPath(eventFbx);
    JsonNode? eventSideJson = File.Exists(eventSidecar) ? JsonNode.Parse(File.ReadAllText(eventSidecar)) : null;
    var eventTake = eventSideJson?["takes"]?.AsArray().FirstOrDefault();
    var sideEvent = eventTake?["events"]?.AsArray().FirstOrDefault();
    var sideMarker = eventTake?["markers"]?.AsArray().FirstOrDefault();
    bool sidecarOk = eventSidecar.EndsWith("studio-events_events.json", StringComparison.OrdinalIgnoreCase)
        && eventTake != null && eventTake["name"]!.GetValue<string>() == "hit_take"
        && sideEvent != null && Math.Abs(sideEvent["time"]!.GetValue<double>() - 0.5) < 1e-6
        && sideEvent["frame"]!.GetValue<double>() == 5 && sideEvent["name"]!.GetValue<string>() == "hit"
        && sideEvent["data"]!.GetValue<string>() == "dmg=3"
        && sideMarker != null && Math.Abs(sideMarker["time"]!.GetValue<double>() - 0.25) < 1e-6
        && sideMarker["name"]!.GetValue<string>() == "loop" && sideMarker["note"]!.GetValue<string>() == "note";
    bool stackPropsOk = eventFbxText.Contains("\"ChowmeEvent0\"", StringComparison.Ordinal)
        && eventFbxText.Contains("0.5|hit|dmg=3", StringComparison.Ordinal)
        && eventFbxText.Contains("\"ChowmeMarker0\"", StringComparison.Ordinal)
        && eventFbxText.Contains("0.25|loop|note", StringComparison.Ordinal);
    Check("fbx-events-sidecar", sidecarOk && stackPropsOk, $"sidecar={sidecarOk} props={stackPropsOk} path={eventSidecar}");

    // Unity events script option: written into an Editor folder beside an FBX export, not for GLB.
    string unityEventsDir = Path.Combine(curveDir, "unity-events");
    Directory.CreateDirectory(unityEventsDir);
    string unityFbx = Path.Combine(unityEventsDir, "hero.fbx");
    SceneExporter.Export(studioScene, unityFbx, ModelExportFormat.Fbx, new[] { eventAnim }, null,
        new ExportOptions { UnityEventsScript = true });
    string unityScriptPath = Path.Combine(unityEventsDir, "Editor", UnityEventsScript.ScriptFileName);
    string unityScript = File.Exists(unityScriptPath) ? File.ReadAllText(unityScriptPath) : "";
    bool unityScriptOk = unityScript.Contains("AssetPostprocessor", StringComparison.Ordinal)
        && unityScript.Contains("OnPreprocessAnimation", StringComparison.Ordinal)
        && unityScript.Contains("clipAnimations", StringComparison.Ordinal)
        && unityScript.Contains("_events.json", StringComparison.Ordinal)
        && unityScript.Contains("AnimationEvent", StringComparison.Ordinal);
    bool unitySidecarOk = File.Exists(AnimationEventsExport.SidecarPath(unityFbx));
    string unityGlbDir = Path.Combine(curveDir, "unity-events-glb");
    Directory.CreateDirectory(unityGlbDir);
    SceneExporter.Export(studioScene, Path.Combine(unityGlbDir, "hero.glb"), ModelExportFormat.Glb, new[] { eventAnim }, null,
        new ExportOptions { UnityEventsScript = true });
    bool glbNoScript = !Directory.Exists(Path.Combine(unityGlbDir, "Editor"));
    var defaultOptions = new ExportOptions();
    var unityProfile = ExportProfile.BuiltIn().First(p => p.Name == "Unity");
    bool unityScriptFlag = defaultOptions.IsDefault && !defaultOptions.UnityEventsScript && unityProfile.Options.UnityEventsScript;
    Check("fbx-unity-events-script", unityScriptOk && unitySidecarOk && glbNoScript && unityScriptFlag,
        $"script={unityScriptOk} sidecar={unitySidecarOk} glbNoScript={glbNoScript} flag={unityScriptFlag}");

    // Transform mode: FK and IK pose editing baked into the animation keys.
    var poseScene = new ModelScene { FileName = "pose", FilePath = "pose" };
    int AddPoseNode(string name, int parent, Vector3 localPos)
    {
        int idx = poseScene.Nodes.Count;
        poseScene.Nodes.Add(new NodeData
        {
            Name = name,
            Parent = parent,
            BasePosition = localPos,
            BaseRotation = Quaternion.Identity,
            BaseScale = Vector3.One,
            BaseLocal = Matrix4x4.CreateTranslation(localPos)
        });
        return idx;
    }
    int poseRoot = AddPoseNode("Root", -1, Vector3.Zero);
    int poseHips = AddPoseNode("Hips", poseRoot, new Vector3(0, 1, 0));
    int poseSpine = AddPoseNode("Spine", poseHips, new Vector3(0, 0.2f, 0));
    int poseUpperArm = AddPoseNode("LeftUpperArm", poseSpine, new Vector3(0.2f, 0, 0));
    int poseLowerArm = AddPoseNode("LeftLowerArm", poseUpperArm, new Vector3(0.3f, 0, 0));
    int poseHand = AddPoseNode("LeftHand", poseLowerArm, new Vector3(0.3f, 0, 0));
    var poseMap = new Dictionary<HumanBoneId, int>
    {
        [HumanBoneId.Hips] = poseHips,
        [HumanBoneId.Spine] = poseSpine,
        [HumanBoneId.LeftUpperArm] = poseUpperArm,
        [HumanBoneId.LeftLowerArm] = poseLowerArm,
        [HumanBoneId.LeftHand] = poseHand
    };
    AnimationData MakePoseAnim()
    {
        var anim = new AnimationData { Name = "wave", Duration = 1.0, TicksPerSecond = 30 };
        anim.Channels.Add(new AnimationChannelData
        {
            NodeIndex = poseHips,
            PositionKeys = new[]
            {
                new VectorKeyData { Time = 0, Value = new Vector3(0, 1, 0) },
                new VectorKeyData { Time = 30, Value = new Vector3(0, 1.2f, 0) }
            }
        });
        anim.Channels.Add(new AnimationChannelData
        {
            NodeIndex = poseSpine,
            RotationKeys = new[]
            {
                new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
                new QuaternionKeyData { Time = 30, Value = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f) }
            }
        });
        anim.Channels.Add(new AnimationChannelData
        {
            NodeIndex = poseUpperArm,
            RotationKeys = new[]
            {
                new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
                new QuaternionKeyData { Time = 30, Value = Quaternion.Identity }
            }
        });
        return anim;
    }
    Vector3 PoseBoneWorld(AnimationData anim, double time, int node)
    {
        poseScene.Animations.Clear();
        poseScene.Animations.Add(anim);
        var animator = new SceneAnimator(poseScene);
        animator.Apply(0, time);
        animator.TryGetNodeWorldPosition(node, out var pos);
        return pos;
    }
    // FK: rotates only the grabbed bone so the limb points at the target.
    var fkAnim = MakePoseAnim();
    var fkSession = new PoseEditSession(poseScene, fkAnim, 0, poseMap, poseUpperArm);
    Vector3 fkShoulder = fkSession.NodeWorldPosition;
    Vector3 fkTarget = new(0.2f, 1.7f, 0f);
    fkSession.ApplyFk(fkTarget);
    fkSession.ApplyFk(fkTarget); // applying the same drag again must not accumulate
    Vector3 fkElbow = PoseBoneWorld(fkAnim, 0, poseLowerArm);
    float fkDot = Vector3.Dot(Vector3.Normalize(fkElbow - fkShoulder), Vector3.Normalize(fkTarget - fkShoulder));
    var fkSpineChannel = fkAnim.Channels.FirstOrDefault(c => c.NodeIndex == poseSpine);
    var fkHipsChannel = fkAnim.Channels.FirstOrDefault(c => c.NodeIndex == poseHips);
    Check("pose-fk", Math.Abs((fkElbow - fkShoulder).Length() - 0.3f) < 0.01f && fkDot > 0.999f
        && fkSpineChannel?.RotationKeys.Length == 2 && fkHipsChannel?.PositionKeys.Length == 2,
        $"elbow={fkElbow} dot={fkDot:0.####}");

    // IK: the chain bends so the dragged hand reaches the target.
    var ikAnim = MakePoseAnim();
    var ikSession = new PoseEditSession(poseScene, ikAnim, 0, poseMap, poseHand);
    Vector3 ikTarget = new(0.35f, 1.5f, 0.1f);
    ikSession.ApplyIk(ikTarget);
    Vector3 ikHand = PoseBoneWorld(ikAnim, 0, poseHand);
    Vector3 ikElbow = PoseBoneWorld(ikAnim, 0, poseLowerArm);
    Vector3 ikShoulder = PoseBoneWorld(ikAnim, 0, poseUpperArm);
    Check("pose-ik", ikSession.IkChain.Length == 2 && ikSession.IkChain[0] == poseLowerArm && ikSession.IkChain[1] == poseUpperArm
        && Vector3.Distance(ikHand, ikTarget) < 0.01f
        && Math.Abs(Vector3.Distance(ikShoulder, ikElbow) - 0.3f) < 0.01f
        && Math.Abs(Vector3.Distance(ikElbow, ikHand) - 0.3f) < 0.01f,
        $"chain={ikSession.IkChain.Length} hand={ikHand} err={Vector3.Distance(ikHand, ikTarget):0.####}");

    // IK sampled at half of the clip as the reference pose (hips moved and spine turned there).
    var ikLateAnim = MakePoseAnim();
    var ikLate = new PoseEditSession(poseScene, ikLateAnim, 0.5, poseMap, poseHand);
    Vector3 lateRef = ikLate.NodeWorldPosition;
    Vector3 lateTarget = lateRef + new Vector3(-0.05f, 0.12f, 0.08f);
    ikLate.ApplyIk(lateTarget);
    Vector3 lateHand = PoseBoneWorld(ikLateAnim, 0.5, poseHand);
    Check("pose-ik-ref-time", Vector3.Distance(lateHand, lateTarget) < 0.01f, $"ref={lateRef} got={lateHand} want={lateTarget}");

    // IK on a bone without a rotatable chain (hips) moves it, keeping the arm channels.
    var hipsAnim = MakePoseAnim();
    var hipsSession = new PoseEditSession(poseScene, hipsAnim, 0, poseMap, poseHips);
    Check("pose-ik-chain-empty", hipsSession.IkChain.Length == 0 && hipsSession.IkMovesNodeOnly, $"chain={hipsSession.IkChain.Length}");
    hipsSession.ApplyIk(hipsSession.NodeWorldPosition + new Vector3(0.2f, 0.1f, 0f));
    Vector3 hipsStart = PoseBoneWorld(hipsAnim, 0, poseHips);
    Vector3 hipsEnd = PoseBoneWorld(hipsAnim, 1.0, poseHips);
    Check("pose-ik-translate", Math.Abs(hipsStart.X - 0.2f) < 0.01f && Math.Abs(hipsStart.Y - 1.1f) < 0.01f
        && Math.Abs(hipsEnd.X - 0.2f) < 0.01f && Math.Abs(hipsEnd.Y - 1.3f) < 0.01f,
        $"start={hipsStart} end={hipsEnd}");

    // Move: translates only the dragged bone in world space.
    var moveAnim = MakePoseAnim();
    var moveSession = new PoseEditSession(poseScene, moveAnim, 0, poseMap, poseHand);
    Vector3 moveRef = moveSession.NodeWorldPosition;
    moveSession.ApplyMove(moveRef + new Vector3(0.1f, 0.2f, 0f));
    Vector3 moveStart = PoseBoneWorld(moveAnim, 0, poseHand);
    var moveSpine = moveAnim.Channels.FirstOrDefault(c => c.NodeIndex == poseSpine);
    Check("pose-move", Vector3.Distance(moveStart, new Vector3(0.9f, 1.4f, 0f)) < 0.01f
        && moveSpine?.RotationKeys.Length == 2
        && moveAnim.Channels.FirstOrDefault(c => c.NodeIndex == poseUpperArm)?.RotationKeys.All(k => k.Value == Quaternion.Identity) == true,
        $"hand={moveStart}");

    // Scale: stretches the dragged bone by the distance ratio from the joint.
    var scaleAnim = MakePoseAnim();
    var scaleSession = new PoseEditSession(poseScene, scaleAnim, 0, poseMap, poseUpperArm);
    Vector3 scaleJoint = scaleSession.NodeWorldPosition;
    scaleSession.ApplyScale(scaleJoint + new Vector3(0.6f, 0f, 0f));
    Vector3 scaleElbow = PoseBoneWorld(scaleAnim, 0, poseLowerArm);
    Vector3 scaleHand2 = PoseBoneWorld(scaleAnim, 0, poseHand);
    Check("pose-scale", Math.Abs(Vector3.Distance(scaleJoint, scaleElbow) - 0.6f) < 0.01f
        && Math.Abs(Vector3.Distance(scaleJoint, scaleHand2) - 1.2f) < 0.01f,
        $"joint={scaleJoint} elbow={scaleElbow} hand={scaleHand2}");

    // Animation deep copy used by pose undo.
    var cloneSource = MakePoseAnim();
    var cloneCopy = AnimationCloner.Clone(cloneSource);
    cloneCopy.Channels[0].PositionKeys[0].Value = new Vector3(9, 9, 9);
    Check("animation-clone", cloneSource.Channels[0].PositionKeys[0].Value == new Vector3(0, 1, 0)
        && cloneCopy.Channels[0].PositionKeys[0].Value == new Vector3(9, 9, 9)
        && cloneCopy.Channels.Count == cloneSource.Channels.Count
        && cloneCopy.Channels[1].RotationKeys.Length == 2,
        $"source={cloneSource.Channels[0].PositionKeys[0].Value} copy={cloneCopy.Channels[0].PositionKeys[0].Value}");

    // Fase A (8): shape mapping with random names.
    var shapeScene = new ModelScene { FileName = "shape", FilePath = "shape" };
    shapeScene.Nodes.Add(new NodeData { Name = "Root", BaseLocal = Matrix4x4.Identity });
    void AddAbs(string name, int parent, float x, float y, float z)
    {
        int idx = shapeScene.Nodes.Count;
        var parentPos = shapeScene.Nodes[parent].BasePosition;
        var local = new Vector3(x, y, z) - parentPos;
        shapeScene.Nodes.Add(new NodeData { Name = name, Parent = parent, BasePosition = new Vector3(x, y, z), BaseLocal = Matrix4x4.CreateTranslation(local) });
        shapeScene.Nodes[parent].Children.Add(idx);
    }
    AddAbs("A1", 0, 0f, 1.0f, 0f);
    AddAbs("A2", 1, 0f, 1.1f, 0f);
    AddAbs("A3", 2, 0f, 1.2f, 0f);
    AddAbs("A4", 3, 0f, 1.3f, 0f);
    AddAbs("A5", 4, 0f, 1.5f, 0f);
    AddAbs("A6", 5, 0f, 1.7f, 0f);
    AddAbs("A7", 4, 0.15f, 1.45f, 0f);
    AddAbs("A8", 7, 0.25f, 1.44f, 0f);
    AddAbs("A9", 8, 0.40f, 1.44f, 0f);
    AddAbs("A10", 9, 0.55f, 1.44f, 0f);
    AddAbs("A11", 4, -0.15f, 1.45f, 0f);
    AddAbs("A12", 11, -0.25f, 1.44f, 0f);
    AddAbs("A13", 12, -0.40f, 1.44f, 0f);
    AddAbs("A14", 13, -0.55f, 1.44f, 0f);
    AddAbs("A15", 1, 0.08f, 0.95f, 0f);
    AddAbs("A16", 15, 0.08f, 0.60f, 0f);
    AddAbs("A17", 16, 0.08f, 0.10f, 0f);
    AddAbs("A18", 17, 0.08f, 0.05f, 0.08f);
    AddAbs("A19", 1, -0.08f, 0.95f, 0f);
    AddAbs("A20", 19, -0.08f, 0.60f, 0f);
    AddAbs("A21", 20, -0.08f, 0.10f, 0f);
    AddAbs("A22", 21, -0.08f, 0.05f, 0.08f);
    var shapeMap = new Dictionary<HumanBoneId, int>();
    int shapeAssigned = RigShapeMapper.Assign(shapeScene, shapeMap);
    bool shapeOk = shapeMap.TryGetValue(HumanBoneId.Hips, out int sHips) && shapeScene.Nodes[sHips].Name == "A1"
        && shapeMap.TryGetValue(HumanBoneId.Head, out int sHead) && shapeScene.Nodes[sHead].Name == "A6"
        && shapeMap.TryGetValue(HumanBoneId.LeftUpperArm, out int sLArm) && shapeScene.Nodes[sLArm].Name == "A8"
        && shapeMap.TryGetValue(HumanBoneId.RightLowerArm, out int sRArm) && shapeScene.Nodes[sRArm].Name == "A13"
        && shapeMap.TryGetValue(HumanBoneId.RightFoot, out int sRFoot) && shapeScene.Nodes[sRFoot].Name == "A21"
        && shapeMap.TryGetValue(HumanBoneId.LeftToes, out int sLToes) && shapeScene.Nodes[sLToes].Name == "A18";
    Check("shape-mapping", shapeOk && shapeAssigned >= 22, $"assigned={shapeAssigned} mapped={shapeMap.Count}/22");
    int shapeNoop = RigShapeMapper.Assign(spanishRig, HumanoidRigDetector.Detect(spanishRig));
    Check("shape-no-change", shapeNoop == 0, $"added={shapeNoop}");

    var srcAnim = source.Animations.First(a => a.Playable);
    var retargeted = AnimationRetargeter.Retarget(target, source, srcAnim, targetMap, sourceMap, 30);
    Check("retarget-animation", retargeted != null, retargeted == null ? "null" : $"channels={retargeted.Channels.Count} dur={retargeted.Duration:0.###}");
    if (retargeted == null) return 1;
    Check("retarget-duration", Math.Abs(retargeted.Duration - srcAnim.Duration) < 0.05, $"{retargeted.Duration:0.###} vs {srcAnim.Duration:0.###}");
    int mappedPairs = Enum.GetValues<HumanBoneId>().Count(id => targetMap.ContainsKey(id) && sourceMap.ContainsKey(id));
    int expectedChannels = Enum.GetValues<HumanBoneId>()
        .Where(id => targetMap.ContainsKey(id) && sourceMap.ContainsKey(id))
        .Select(id => targetMap[id])
        .Distinct()
        .Count();
    Check("retarget-channels", retargeted.Channels.Count == expectedChannels, $"{retargeted.Channels.Count} channels, {expectedChannels} target nodes ({mappedPairs} mapped)");

    // Mapping profile: save, reload and apply to fresh maps; node names must resolve to the same bones.
    var profile = YoinkProfile.FromMapping(target, source, targetMap, sourceMap);
    profile.Name = "mapping";
    string profilePath = Path.Combine(Path.GetTempPath(), "chowme-retarget-test", "mapping.yoink.json");
    profile.Save(profilePath);
    var loadedProfile = YoinkProfile.Load(profilePath);
    var testTargetMap = new Dictionary<HumanBoneId, int>();
    var testSourceMap = new Dictionary<HumanBoneId, int>();
    int profilePairs = loadedProfile?.Apply(target, source, testTargetMap, testSourceMap) ?? -1;
    bool sameMapping = loadedProfile != null
        && targetMap.Count == testTargetMap.Count && sourceMap.Count == testSourceMap.Count
        && targetMap.All(kv => testTargetMap.TryGetValue(kv.Key, out int v) && v == kv.Value)
        && sourceMap.All(kv => testSourceMap.TryGetValue(kv.Key, out int v) && v == kv.Value);
    Check("profile-roundtrip", sameMapping && profilePairs == mappedPairs, $"pairs={profilePairs}, bones={profile.Bones.Count}");

    // Fase C (14): profile version, optional bones and difference report.
    profile.Bones.TryGetValue(nameof(HumanBoneId.LeftIndexProximal), out var fingerProfileBone);
    profile.Bones.TryGetValue(nameof(HumanBoneId.Hips), out var hipsProfileBone);
    Check("profile-version-optional", profile.Version == YoinkProfile.CurrentVersion && loadedProfile != null
        && loadedProfile.Version == YoinkProfile.CurrentVersion && !loadedProfile.VersionTooNew
        && fingerProfileBone != null && fingerProfileBone.Optional
        && hipsProfileBone != null && !hipsProfileBone.Optional,
        $"version={profile.Version} fingerOptional={fingerProfileBone?.Optional} hipsOptional={hipsProfileBone?.Optional}");
    string legacyPath = Path.Combine(Path.GetTempPath(), "chowme-retarget-test", "legacy.yoink.json");
    var legacyNode = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(profile))!.AsObject();
    legacyNode.Remove("Version");
    File.WriteAllText(legacyPath, legacyNode.ToJsonString());
    var legacyLoaded = YoinkProfile.Load(legacyPath);
    int legacyPairs = legacyLoaded?.Apply(target, source, new Dictionary<HumanBoneId, int>(), new Dictionary<HumanBoneId, int>()) ?? -1;
    Check("profile-legacy-no-version", legacyLoaded != null && legacyLoaded.Version == 1 && !legacyLoaded.VersionTooNew && legacyPairs == mappedPairs,
        legacyLoaded == null ? "null" : $"version={legacyLoaded.Version} pairs={legacyPairs}/{mappedPairs}");
    var futureProfile = YoinkProfile.FromMapping(target, source, targetMap, sourceMap);
    futureProfile.Version = YoinkProfile.CurrentVersion + 5;
    string futurePath = Path.Combine(Path.GetTempPath(), "chowme-retarget-test", "future.yoink.json");
    futureProfile.Save(futurePath);
    var futureLoaded = YoinkProfile.Load(futurePath);
    Check("profile-too-new", futureLoaded != null && futureLoaded.VersionTooNew && futureLoaded.Version == YoinkProfile.CurrentVersion + 5,
        futureLoaded == null ? "null" : $"version={futureLoaded.Version} tooNew={futureLoaded.VersionTooNew}");
    var partialProfile = YoinkProfile.FromMapping(target, source, targetMap, sourceMap);
    partialProfile.Bones[nameof(HumanBoneId.Hips)].Target = "NoSuchHipsBone";
    partialProfile.Bones[nameof(HumanBoneId.Head)].Optional = true;
    partialProfile.Bones[nameof(HumanBoneId.Head)].Target = "NoSuchHeadBone";
    var partialTargetMap = new Dictionary<HumanBoneId, int>();
    var partialSourceMap = new Dictionary<HumanBoneId, int>();
    var partialResult = partialProfile.ApplyWithReport(target, source, partialTargetMap, partialSourceMap);
    bool partialOk = partialResult.MissingTarget.Contains("NoSuchHipsBone")
        && !partialResult.MissingTarget.Contains("NoSuchHeadBone")
        && partialResult.MissingOptionalTarget.Contains("NoSuchHeadBone")
        && partialResult.Pairs == mappedPairs - 2
        && partialTargetMap.ContainsKey(HumanBoneId.Spine) && partialSourceMap.ContainsKey(HumanBoneId.Head);
    Check("profile-missing-bone", partialOk,
        $"pairs={partialResult.Pairs}/{mappedPairs} missing={string.Join("|", partialResult.MissingTarget)} optional={string.Join("|", partialResult.MissingOptionalTarget)}");
    var sparseProfile = YoinkProfile.FromMapping(target, source, targetMap, sourceMap);
    sparseProfile.Bones.Remove(nameof(HumanBoneId.LeftHand));
    var sparseResult = sparseProfile.ApplyWithReport(target, source, new Dictionary<HumanBoneId, int>(), new Dictionary<HumanBoneId, int>());
    string leftHandTargetName = target.Nodes[targetMap[HumanBoneId.LeftHand]].Name;
    string leftHandSourceName = source.Nodes[sourceMap[HumanBoneId.LeftHand]].Name;
    Check("profile-extra-bone", sparseResult.ExtraTarget.Contains(leftHandTargetName) && sparseResult.ExtraSource.Contains(leftHandSourceName)
        && sparseResult.Pairs == mappedPairs - 1,
        $"extraT={string.Join("|", sparseResult.ExtraTarget)} extraS={string.Join("|", sparseResult.ExtraSource)} pairs={sparseResult.Pairs}/{mappedPairs}");

    // Fase C (13): recent profiles and automatic matching by model file name.
    string storeDir = Path.Combine(Path.GetTempPath(), "chowme-retarget-test", "profiles");
    if (Directory.Exists(storeDir)) Directory.Delete(storeDir, true);
    Directory.CreateDirectory(storeDir);
    string indexFilePath = Path.Combine(Path.GetTempPath(), "chowme-retarget-test", "profiles.index.json");
    if (File.Exists(indexFilePath)) File.Delete(indexFilePath);
    string storeProfilePath = Path.Combine(storeDir, "Robot_to_Samba.yoink.json");
    profile.Name = "Robot_to_Samba";
    profile.Save(storeProfilePath);
    YoinkProfileStore.Remember(indexFilePath, storeProfilePath, profile);
    var storeRecents = YoinkProfileStore.Recent(indexFilePath);
    Check("profile-store-recent", storeRecents.Count == 1 && storeRecents[0].Name == "Robot_to_Samba"
        && YoinkProfileStore.MatchesModel(storeRecents[0].TargetModel, "RobotExpressive.glb")
        && YoinkProfileStore.MatchesModel(storeRecents[0].SourceModel, "SambaDancing.fbx"),
        storeRecents.Count == 0 ? "empty" : $"{storeRecents[0].Name} target={storeRecents[0].TargetModel} source={storeRecents[0].SourceModel}");
    var autoMatch = YoinkProfileStore.FindForRig(indexFilePath, "RobotExpressive.glb", "SambaDancing.fbx");
    var autoSingle = YoinkProfileStore.FindForRig(indexFilePath, "RobotExpressive.glb", null);
    var autoNone = YoinkProfileStore.FindForRig(indexFilePath, "UnknownModel.glb", null);
    Check("profile-store-auto", autoMatch != null && autoMatch.Name == "Robot_to_Samba" && autoSingle != null && autoNone == null,
        $"pair={(autoMatch != null)} targetOnly={(autoSingle != null)} unknown={(autoNone != null)}");
    string secondProfilePath = Path.Combine(storeDir, "Robot_extras.yoink.json");
    var secondProfile = YoinkProfile.FromMapping(target, null, targetMap, new Dictionary<HumanBoneId, int>());
    secondProfile.Name = "Robot_extras";
    secondProfile.Save(secondProfilePath);
    YoinkProfileStore.Remember(indexFilePath, secondProfilePath, secondProfile);
    var recentsAfter = YoinkProfileStore.Recent(indexFilePath);
    Check("profile-store-order", recentsAfter.Count == 2 && recentsAfter[0].Name == "Robot_extras" && recentsAfter[1].Name == "Robot_to_Samba",
        string.Join(",", recentsAfter.Select(r => r.Name)));
    // A profile that only maps the target side must not touch the source mapping when applied automatically.
    var targetOnlyLoaded = YoinkProfile.Load(secondProfilePath);
    var autoTargetMap = new Dictionary<HumanBoneId, int>();
    var autoSourceMap = new Dictionary<HumanBoneId, int> { [HumanBoneId.Hips] = 0 };
    var targetOnlyResult = targetOnlyLoaded?.ApplyToTarget(target, autoTargetMap);
    Check("profile-auto-single-side", targetOnlyLoaded != null && targetOnlyResult != null && targetOnlyResult.TargetMapped == targetMap.Count
        && autoSourceMap.Count == 1 && autoSourceMap.ContainsKey(HumanBoneId.Hips) && autoTargetMap.ContainsKey(HumanBoneId.Hips),
        targetOnlyResult == null ? "null" : $"targetMapped={targetOnlyResult.TargetMapped}/{targetMap.Count} sourcePairs={autoSourceMap.Count}");

    // Apply the retargeted take to the target scene and check that it visibly moves.
    target.Animations.Add(retargeted);
    int animIdx = target.Animations.Count - 1;
    var animator = new SceneAnimator(target);
    Vector3[][] Capture(ModelScene scene, SceneAnimator anim, int index, double time)
    {
        anim.Apply(index, time);
        return scene.Meshes.Select(m => m.WorldVertices.Select(v => v.Position).ToArray()).ToArray();
    }
    static double SetDiff(Vector3[] a, Vector3[] b)
    {
        if (a.Length != b.Length) return float.MaxValue;
        double worst = 0;
        foreach (var p in a)
        {
            float best = float.MaxValue;
            foreach (var q in b)
            {
                float d = Vector3.DistanceSquared(p, q);
                if (d < best) best = d;
            }
            worst = Math.Max(worst, Math.Sqrt(best));
        }
        return worst;
    }

    var rest = Capture(target, animator, -1, 0);
    var pos05 = Capture(target, animator, animIdx, 0.5);
    double moved = 0; bool finite = true;
    foreach (var mesh in pos05)
        foreach (var p in mesh)
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) finite = false;
    for (int m = 0; m < rest.Length; m++)
        for (int i = 0; i < rest[m].Length; i++)
            moved = Math.Max(moved, Vector3.Distance(rest[m][i], pos05[m][i]));
    Check("preview-moves", finite && moved > target.Bounds.Radius * 0.05, $"max move {moved:0.####} radius {target.Bounds.Radius:0.###}");

    // Export FBX and reload it.
    string outDir = Path.Combine(Path.GetTempPath(), "chowme-retarget-test");
    if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
    Directory.CreateDirectory(outDir);
    string outPath = Path.Combine(outDir, "retargeted.fbx");
    FbxExporter.Export(target, outPath, new[] { retargeted });
    Console.WriteLine($"exported {new FileInfo(outPath).Length} bytes -> {outPath}");
    var reloaded = ModelLoader.Load(outPath);
    Console.WriteLine($"reloaded: nodes={reloaded.Nodes.Count} meshes={reloaded.Meshes.Count} anims={reloaded.Animations.Count} skinned={reloaded.Meshes.Count(m => m.IsSkinned)} bounds={reloaded.Bounds.Size} warnings={reloaded.Warnings.Count}");
    foreach (var w in reloaded.Warnings.Take(5)) Console.WriteLine("  warning: " + w);
    Check("fbx-meshes", reloaded.Meshes.Count == target.Meshes.Count, $"{reloaded.Meshes.Count} vs {target.Meshes.Count}");
    int skinnedOrig = target.Meshes.Count(m => m.IsSkinned), skinnedNew = reloaded.Meshes.Count(m => m.IsSkinned);
    Check("fbx-skinned", skinnedNew == skinnedOrig, $"{skinnedNew} vs {skinnedOrig}");
    Check("fbx-animations", reloaded.Animations.Count == 1, $"{reloaded.Animations.Count}");
    if (reloaded.Animations.Count == 1)
    {
        var ra = reloaded.Animations[0];
        Check("fbx-duration", Math.Abs(ra.Duration - retargeted.Duration) < 0.05, $"{ra.Duration:0.###} vs {retargeted.Duration:0.###}");
        Check("fbx-channels", ra.Channels.Count == retargeted.Channels.Count, $"{ra.Channels.Count} vs {retargeted.Channels.Count}");

        // Match meshes by name and vertex count (vertex order can change on import).
        var meshMap = new int[target.Meshes.Count];
        var used = new bool[reloaded.Meshes.Count];
        Array.Fill(meshMap, -1);
        for (int m = 0; m < target.Meshes.Count; m++)
        {
            for (int r = 0; r < reloaded.Meshes.Count; r++)
            {
                if (used[r] || reloaded.Meshes[r].Name != target.Meshes[m].Name) continue;
                if (reloaded.Meshes[r].Vertices.Length != target.Meshes[m].Vertices.Length) continue;
                meshMap[m] = r; used[r] = true; break;
            }
        }
        int matched = meshMap.Count(x => x >= 0);
        Check("fbx-mesh-names", matched == target.Meshes.Count, $"{matched}/{target.Meshes.Count} matched by name");

        var reloadedAnimator = new SceneAnimator(reloaded);
        var expRest = Capture(target, animator, -1, 0);
        var actRest = Capture(reloaded, reloadedAnimator, -1, 0);
        double restDiffMax = 0;
        for (int m = 0; m < target.Meshes.Count; m++)
        {
            int r = meshMap[m];
            if (r < 0) continue;
            double md = SetDiff(expRest[m], actRest[r]);
            restDiffMax = Math.Max(restDiffMax, md);
            if (md > 0.001) Console.WriteLine($"  rest mesh '{target.Meshes[m].Name}' skinned={target.Meshes[m].IsSkinned} diff={md:0.####}");
        }
        Check("fbx-rest-pose", restDiffMax < 0.02, $"max rest vertex diff {restDiffMax:0.#####}");

        double maxPoseDiff = 0;
        foreach (double t in new[] { 0.0, 0.5, 2.0, 5.0 })
        {
            var expected = Capture(target, animator, animIdx, t);
            var actual = Capture(reloaded, reloadedAnimator, 0, t);
            double frameDiff = 0;
            for (int m = 0; m < target.Meshes.Count; m++)
            {
                int r = meshMap[m];
                if (r < 0) continue;
                frameDiff = Math.Max(frameDiff, SetDiff(expected[m], actual[r]));
            }
            Console.WriteLine($"  t={t:0.###} max vertex diff={frameDiff:0.#####}");
            maxPoseDiff = Math.Max(maxPoseDiff, frameDiff);
        }
        Check("fbx-pose-roundtrip", maxPoseDiff < Math.Max(0.02, target.Bounds.Radius * 0.01), $"max diff {maxPoseDiff:0.#####} radius {target.Bounds.Radius:0.###}");
    }

    // Fase B (10): FBX morph targets as BlendShape deformers and channels.
    var morphScene = new ModelScene { FileName = "morph", FilePath = "morph" };
    morphScene.Nodes.Add(new NodeData { Name = "Root" });
    morphScene.Materials.Add(new MaterialData { Name = "Mat" });
    var morphMesh = new MeshData { Name = "Face", NodeIndex = 0, MaterialIndex = 0 };
    morphMesh.Vertices = new[]
    {
        new VertexData(new Vector3(0, 0, 0), Vector3.UnitZ, new Vector2(0, 0)),
        new VertexData(new Vector3(1, 0, 0), Vector3.UnitZ, new Vector2(1, 0)),
        new VertexData(new Vector3(0, 1, 0), Vector3.UnitZ, new Vector2(0, 1))
    };
    morphMesh.Indices = new uint[] { 0, 1, 2 };
    morphMesh.WorldVertices = new VertexData[3];
    MorphTargetData MakeShape(string shapeName, int vertex, Vector3 delta)
    {
        var shape = new MorphTargetData { Name = shapeName, Vertices = new VertexData[3] };
        for (int i = 0; i < 3; i++)
        {
            var v = morphMesh.Vertices[i];
            shape.Vertices[i] = new VertexData(v.Position + (i == vertex ? delta : Vector3.Zero), v.Normal, v.TexCoord);
        }
        return shape;
    }
    morphMesh.MorphTargets.Add(MakeShape("Smile", 0, new Vector3(0, 0.2f, 0)));
    morphMesh.MorphTargets.Add(MakeShape("Frown", 1, new Vector3(0.3f, 0, 0)));
    morphMesh.MorphWeights = new float[] { 0f, 0f };
    morphScene.Meshes.Add(morphMesh);
    string morphPath = Path.Combine(outDir, "morph.fbx");
    FbxExporter.Export(morphScene, morphPath, Array.Empty<AnimationData>());
    string morphText = File.ReadAllText(morphPath);
    int shapeGeoms = System.Text.RegularExpressions.Regex.Matches(morphText, "\"Shape\" \\{").Count;
    int shapeChannels = System.Text.RegularExpressions.Regex.Matches(morphText, "\"BlendShapeChannel\" \\{").Count;
    Check("fbx-morph-shapes", shapeGeoms == 2 && shapeChannels == 2
        && morphText.Contains("\"BlendShape\" {", StringComparison.Ordinal)
        && morphText.Contains("Smile", StringComparison.Ordinal) && morphText.Contains("Frown", StringComparison.Ordinal),
        $"shapes={shapeGeoms} channels={shapeChannels}");
    var morphReload = ModelLoader.Load(morphPath);
    Console.WriteLine($"morph FBX reloaded: meshes={morphReload.Meshes.Count} morphs={morphReload.Meshes.Sum(m => m.MorphTargets.Count)}");
    var plainScene = new ModelScene { FileName = "plain", FilePath = "plain" };
    plainScene.Nodes.Add(new NodeData { Name = "Root" });
    plainScene.Materials.Add(new MaterialData { Name = "Mat" });
    plainScene.Meshes.Add(new MeshData
    {
        Name = "Tri", NodeIndex = 0, MaterialIndex = 0,
        Vertices = morphMesh.Vertices, Indices = morphMesh.Indices, WorldVertices = new VertexData[3]
    });
    string plainPath = Path.Combine(outDir, "plain.fbx");
    FbxExporter.Export(plainScene, plainPath, Array.Empty<AnimationData>());
    string plainText = File.ReadAllText(plainPath);
    Check("fbx-no-blendshape-without-morphs", !plainText.Contains("BlendShape", StringComparison.Ordinal),
        plainText.Contains("BlendShape", StringComparison.Ordinal) ? "found BlendShape" : "clean");

    // Fase B (9): GLB export and reload round-trip.
    string glbPath = Path.Combine(outDir, "retargeted.glb");
    SceneExporter.Export(target, glbPath, ModelExportFormat.Glb, new[] { retargeted });
    byte[] glbBytes = File.ReadAllBytes(glbPath);
    bool glbHeader = glbBytes.Length > 20 && glbBytes[0] == (byte)'g' && glbBytes[1] == (byte)'l' && glbBytes[2] == (byte)'T' && glbBytes[3] == (byte)'F';
    var glbScene = ModelLoader.Load(glbPath);
    Console.WriteLine($"GLB exported {glbBytes.Length} bytes: nodes={glbScene.Nodes.Count} meshes={glbScene.Meshes.Count} anims={glbScene.Animations.Count} skinned={glbScene.Meshes.Count(m => m.IsSkinned)} bounds={glbScene.Bounds.Size}");
    foreach (var w in glbScene.Warnings.Take(5)) Console.WriteLine("  glb warning: " + w);
    Check("glb-meshes", glbHeader && glbScene.Meshes.Count == target.Meshes.Count, $"{glbScene.Meshes.Count} vs {target.Meshes.Count}");
    Check("glb-skinned", glbScene.Meshes.Count(m => m.IsSkinned) == target.Meshes.Count(m => m.IsSkinned), $"{glbScene.Meshes.Count(m => m.IsSkinned)} vs {target.Meshes.Count(m => m.IsSkinned)}");
    Check("glb-animations", glbScene.Animations.Count == 1, $"{glbScene.Animations.Count}");
    // Node 0 is the loader's synthetic root named after the file, so compare the real scene nodes (1..).
    var glbNames = new HashSet<string>(glbScene.Nodes.Select(n => n.Name), StringComparer.OrdinalIgnoreCase);
    int expectedSceneNodes = target.Nodes.Count - 1;
    int namesFound = target.Nodes.Skip(1).Count(n => glbNames.Contains(n.Name));
    var missingGlbNames = target.Nodes.Skip(1).Select(n => n.Name).Where(n => !glbNames.Contains(n)).ToArray();
    Check("glb-nodes", namesFound == expectedSceneNodes, $"{namesFound}/{expectedSceneNodes} node names"
        + (missingGlbNames.Length > 0 ? " missing: " + string.Join("|", missingGlbNames.Take(5)) : ""));
    if (glbScene.Animations.Count == 1)
    {
        var ga = glbScene.Animations[0];
        Check("glb-duration", Math.Abs(ga.Duration - retargeted.Duration) < 0.05, $"{ga.Duration:0.###} vs {retargeted.Duration:0.###}");
        Check("glb-channels", ga.Channels.Count == retargeted.Channels.Count, $"{ga.Channels.Count} vs {retargeted.Channels.Count}");
    }
    var glbMeshMap = new int[target.Meshes.Count];
    Array.Fill(glbMeshMap, -1);
    for (int m = 0; m < target.Meshes.Count; m++)
    {
        for (int r = 0; r < glbScene.Meshes.Count; r++)
        {
            if (glbMeshMap.Contains(r)) continue;
            if (glbScene.Meshes[r].Name == target.Meshes[m].Name && glbScene.Meshes[r].Vertices.Length == target.Meshes[m].Vertices.Length)
            {
                glbMeshMap[m] = r;
                break;
            }
        }
    }
    int glbMatched = glbMeshMap.Count(x => x >= 0);
    Check("glb-mesh-names", glbMatched == target.Meshes.Count, $"{glbMatched}/{target.Meshes.Count} matched");
    var glbAnimator = new SceneAnimator(glbScene);
    var expGlbRest = Capture(target, animator, -1, 0);
    var actGlbRest = Capture(glbScene, glbAnimator, -1, 0);
    double glbRestDiff = 0;
    for (int m = 0; m < target.Meshes.Count; m++)
    {
        int r = glbMeshMap[m];
        if (r < 0) continue;
        glbRestDiff = Math.Max(glbRestDiff, SetDiff(expGlbRest[m], actGlbRest[r]));
    }
    Check("glb-rest-pose", glbRestDiff < 0.02, $"max rest vertex diff {glbRestDiff:0.#####}");
    double glbPoseDiff = 0;
    foreach (double t in new[] { 0.0, 0.5, 2.0 })
    {
        var expected = Capture(target, animator, animIdx, t);
        var actual = Capture(glbScene, glbAnimator, 0, t);
        for (int m = 0; m < target.Meshes.Count; m++)
        {
            int r = glbMeshMap[m];
            if (r < 0) continue;
            glbPoseDiff = Math.Max(glbPoseDiff, SetDiff(expected[m], actual[r]));
        }
    }
    Check("glb-pose-roundtrip", glbPoseDiff < Math.Max(0.02, target.Bounds.Radius * 0.01), $"max diff {glbPoseDiff:0.#####}");

    // Fase B (9): VRM 1.0 extension with the mapped humanoid bones.
    string vrmPath = Path.Combine(outDir, "retargeted.vrm");
    SceneExporter.Export(target, vrmPath, ModelExportFormat.Vrm, new[] { retargeted }, targetMap);
    var vrmScene = ModelLoader.Load(vrmPath);
    int expectedHumanoid = targetMap.Count(kv => kv.Value >= 0 && kv.Value < target.Nodes.Count);
    Check("vrm-extension", vrmScene.Vrm != null && vrmScene.Vrm!.SpecVersion == "1.0" && vrmScene.Vrm.HumanoidBones == expectedHumanoid,
        vrmScene.Vrm == null ? "no VRM metadata" : $"spec={vrmScene.Vrm.SpecVersion} bones={vrmScene.Vrm.HumanoidBones}/{expectedHumanoid}");
    bool vrmRejected = false;
    try
    {
        SceneExporter.Export(target, Path.Combine(outDir, "bad.vrm"), ModelExportFormat.Vrm, new[] { retargeted }, new Dictionary<HumanBoneId, int>());
    }
    catch (InvalidOperationException)
    {
        vrmRejected = true;
    }
    Check("vrm-needs-humanoid", vrmRejected, vrmRejected ? "rejected empty humanoid" : "accepted empty humanoid");

    // Fase B (12): batch export, one file per animation with unique names.
    string batchDir = Path.Combine(outDir, "batch");
    var batchAnims = new List<AnimationData>();
    foreach (string nm in new[] { "Dance A", "Dance B", "Dance A" })
    {
        var copy = AnimationRetargeter.Resample(retargeted, 0, 30, 30);
        if (copy == null) continue;
        copy.Name = nm;
        batchAnims.Add(copy);
    }
    var batchPaths = SceneExporter.ExportBatch(target, batchDir, "RobotExpressive.glb", batchAnims, ModelExportFormat.Glb);
    var batchNames = batchPaths.Select(Path.GetFileName).ToArray();
    bool batchOk = batchPaths.Count == 3 && batchPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3
        && batchPaths.All(File.Exists)
        && batchNames[0] == "RobotExpressive_Dance A.glb" && batchNames[1] == "RobotExpressive_Dance B.glb" && batchNames[2] == "RobotExpressive_Dance A (2).glb";
    Check("batch-export", batchOk, string.Join(", ", batchNames));
    string nameOnly = SceneExporter.BatchFileName("RobotExpressive.glb", "Dance/One:Two", ModelExportFormat.Fbx);
    Check("batch-name-sanitize", nameOnly == "RobotExpressive_Dance_One_Two.fbx", nameOnly);

    // Fase D (17): bone suggestions by approximate name matching (edit distance against the rig aliases).
    var handNames = new[] { "Spine", "mixamorig:RightHand", "Head", "mixamorig:LeftHand", "LeftFoot" };
    var handOrder = BoneNameSuggestion.OrderBySuggestion(HumanBoneId.LeftHand, handNames, n => n);
    int headSpineDistance = BoneNameSuggestion.NameDistance(HumanBoneId.Head, "Spine");
    bool handsFirst = (handOrder[0] == "mixamorig:LeftHand" && handOrder[1] == "mixamorig:RightHand")
        || (handOrder[0] == "mixamorig:RightHand" && handOrder[1] == "mixamorig:LeftHand");
    bool suggestionOk = handOrder.Count == handNames.Length && handsFirst
        && BoneNameSuggestion.NameDistance(HumanBoneId.LeftHand, "mixamorig:LeftHand") == 0
        && BoneNameSuggestion.NameDistance(HumanBoneId.LeftHand, "DEF-hand.L") == 0
        && BoneNameSuggestion.NameDistance(HumanBoneId.Hips, "pelvis") == 0
        && headSpineDistance == int.MaxValue;
    Check("bone-suggestion-order", suggestionOk, string.Join(",", handOrder) + $" head/spine={headSpineDistance}");
    var completeNames = new[] { "BoneA", "BoneB", "BoneC" };
    var completeOrder = BoneNameSuggestion.OrderBySuggestion(HumanBoneId.Hips, completeNames, n => n);
    Check("bone-suggestion-neutral", completeOrder.SequenceEqual(completeNames), string.Join(",", completeOrder));

    // Customizable shortcuts: defaults, JSON overrides, invalid entries, conflicts and the configuration file.
    var shortcutDefaults = YoinkShortcuts.Default();
    bool shortcutDefaultsOk = shortcutDefaults.TextFor(YoinkShortcutAction.Undo) == "Ctrl+Z"
        && shortcutDefaults.TextFor(YoinkShortcutAction.SaveProfile) == "Ctrl+S"
        && shortcutDefaults.TextFor(YoinkShortcutAction.Duplicate) == "Ctrl+D"
        && shortcutDefaults.TextFor(YoinkShortcutAction.Rename) == "F2"
        && shortcutDefaults.TextFor(YoinkShortcutAction.MoveUp) == "Alt+Up"
        && shortcutDefaults.TextFor(YoinkShortcutAction.MoveDown) == "Alt+Down"
        && shortcutDefaults.TextFor(YoinkShortcutAction.Remove) == "Delete"
        && shortcutDefaults.TextFor(YoinkShortcutAction.Help) == "F1"
        && shortcutDefaults.TextFor(YoinkShortcutAction.Close) == "Escape";
    Check("shortcuts-defaults", shortcutDefaultsOk,
        string.Join(",", Enum.GetValues<YoinkShortcutAction>().Select(a => $"{a}={shortcutDefaults.TextFor(a)}")));
    var shortcutCustom = YoinkShortcuts.FromJson("{\"Version\":1,\"Shortcuts\":{\"undo\":\"control+shift+z\",\"Duplicate\":\"\",\"remove\":\"Del\",\"Rename\":\"F3\",\"Help\":\"1\"}}", out var shortcutCustomWarnings);
    bool shortcutCustomOk = shortcutCustom.TextFor(YoinkShortcutAction.Undo) == "Ctrl+Shift+Z"
        && shortcutCustom.TextFor(YoinkShortcutAction.Duplicate) == ""
        && shortcutCustom.TextFor(YoinkShortcutAction.Remove) == "Delete"
        && shortcutCustom.TextFor(YoinkShortcutAction.Rename) == "F3"
        && shortcutCustom.TextFor(YoinkShortcutAction.MoveUp) == "Alt+Up"
        && shortcutCustom.TextFor(YoinkShortcutAction.Help) == "D1"
        && shortcutCustomWarnings.Count == 0;
    Check("shortcuts-json", shortcutCustomOk,
        $"{shortcutCustom.TextFor(YoinkShortcutAction.Undo)}|{shortcutCustom.TextFor(YoinkShortcutAction.Duplicate)}|{shortcutCustom.TextFor(YoinkShortcutAction.Remove)}|{shortcutCustom.TextFor(YoinkShortcutAction.Help)} warnings={shortcutCustomWarnings.Count}");
    var shortcutReloaded = YoinkShortcuts.FromJson(shortcutCustom.ToJson(), out var shortcutReloadWarnings);
    Check("shortcuts-roundtrip", shortcutReloadWarnings.Count == 0
        && shortcutReloaded.TextFor(YoinkShortcutAction.Undo) == "Ctrl+Shift+Z"
        && shortcutReloaded.TextFor(YoinkShortcutAction.Duplicate) == ""
        && shortcutReloaded.TextFor(YoinkShortcutAction.Rename) == "F3"
        && shortcutReloaded.TextFor(YoinkShortcutAction.Remove) == "Delete",
        shortcutReloadWarnings.Count == 0 ? "roundtrip ok" : string.Join("; ", shortcutReloadWarnings));
    var shortcutInvalid = YoinkShortcuts.FromJson("{\"Shortcuts\":{\"Undo\":\"Ctrl+Banana\",\"Unknown\":\"Ctrl+K\"}}", out var shortcutInvalidWarnings);
    Check("shortcuts-invalid", shortcutInvalid.TextFor(YoinkShortcutAction.Undo) == "Ctrl+Z" && shortcutInvalidWarnings.Count == 2,
        $"undo={shortcutInvalid.TextFor(YoinkShortcutAction.Undo)} warnings={shortcutInvalidWarnings.Count}");
    var shortcutConflict = YoinkShortcuts.FromJson("{\"Shortcuts\":{\"MoveUp\":\"F2\"}}", out var shortcutConflictWarnings);
    Check("shortcuts-conflict", shortcutConflict.TextFor(YoinkShortcutAction.MoveUp) == "F2"
        && shortcutConflict.TextFor(YoinkShortcutAction.Rename) == ""
        && shortcutConflict.TextFor(YoinkShortcutAction.Undo) == "Ctrl+Z" && shortcutConflictWarnings.Count == 1,
        $"moveUp={shortcutConflict.TextFor(YoinkShortcutAction.MoveUp)} rename='{shortcutConflict.TextFor(YoinkShortcutAction.Rename)}' warnings={shortcutConflictWarnings.Count}");
    var shortcutDuplicateKey = YoinkShortcuts.FromJson("{\"Shortcuts\":{\"Duplicate\":\"Ctrl+K\",\"Remove\":\"Ctrl+K\"}}", out var shortcutDuplicateWarnings);
    Check("shortcuts-duplicate-key", shortcutDuplicateKey.TextFor(YoinkShortcutAction.Duplicate) == "Ctrl+K"
        && shortcutDuplicateKey.TextFor(YoinkShortcutAction.Remove) == "Delete" && shortcutDuplicateWarnings.Count == 1,
        $"duplicate={shortcutDuplicateKey.TextFor(YoinkShortcutAction.Duplicate)} remove={shortcutDuplicateKey.TextFor(YoinkShortcutAction.Remove)} warnings={shortcutDuplicateWarnings.Count}");
    string shortcutsPath = Path.Combine(Path.GetTempPath(), "chowme-retarget-test", "shortcuts", "yoink-shortcuts.json");
    if (File.Exists(shortcutsPath)) File.Delete(shortcutsPath);
    var shortcutCreated = YoinkShortcuts.LoadOrCreate(shortcutsPath, out _);
    bool shortcutFileCreated = File.Exists(shortcutsPath) && shortcutCreated.TextFor(YoinkShortcutAction.Undo) == "Ctrl+Z";
    File.WriteAllText(shortcutsPath, "{\"Shortcuts\":{\"Help\":\"Ctrl+F1\"}}");
    var shortcutLoaded = YoinkShortcuts.LoadOrCreate(shortcutsPath, out var shortcutFileWarnings);
    Check("shortcuts-file", shortcutFileCreated && shortcutFileWarnings.Count == 0
        && shortcutLoaded.TextFor(YoinkShortcutAction.Help) == "Ctrl+F1"
        && shortcutLoaded.TextFor(YoinkShortcutAction.Undo) == "Ctrl+Z",
        $"created={shortcutFileCreated} help={shortcutLoaded.TextFor(YoinkShortcutAction.Help)} undo={shortcutLoaded.TextFor(YoinkShortcutAction.Undo)}");

    // Game dev Fase 1: export profiles, engine export options, cleanup, texture pack, LOD, colliders.
    string GlbJson(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int len = BitConverter.ToInt32(bytes, 12);
        return System.Text.Encoding.UTF8.GetString(bytes, 20, len);
    }
    var builtIns = ExportProfile.BuiltIn();
    Check("export-profiles-builtin", builtIns.Count == 4
        && builtIns.Any(p => p.Name == "Unity" && p.Options.Naming == ExportNaming.Unity)
        && builtIns.Any(p => p.Name == "Unreal" && p.Options.Axis == ExportAxis.ZUp && p.Options.TexturePack == TexturePackMode.Orm)
        && builtIns.Any(p => p.Name == "Godot" && p.Format == "glb"), string.Join(",", builtIns.Select(p => p.Name)));
    var customProfiles = new List<ExportProfile>();
    ExportProfiles.Upsert(customProfiles, new ExportProfile
    {
        Name = "Mine", Format = "glb", Fps = "60",
        Options = new ExportOptions { Axis = ExportAxis.ZUp, Scale = 0.01f, LodLevels = 9 }
    });
    string profilesPath = Path.Combine(outDir, "profiles", "export-profiles.json");
    ExportProfiles.Save(profilesPath, customProfiles);
    var loadedProfiles = ExportProfiles.Load(profilesPath);
    Check("export-profiles-json", loadedProfiles.Count == 1 && loadedProfiles[0].Name == "Mine"
        && loadedProfiles[0].Format == "glb" && loadedProfiles[0].Fps == "60"
        && loadedProfiles[0].Options.Axis == ExportAxis.ZUp
        && Math.Abs(loadedProfiles[0].Options.Scale - 0.01f) < 1e-6f
        && loadedProfiles[0].Options.LodLevels == 2,
        loadedProfiles.Count == 0 ? "none" : $"{loadedProfiles[0].Name} {loadedProfiles[0].Options.Axis} {loadedProfiles[0].Options.Scale} lod={loadedProfiles[0].Options.LodLevels}");
    var combined = ExportProfiles.Combine(loadedProfiles);
    Check("export-profiles-combine", combined.Count == 5 && ExportProfiles.Remove(customProfiles, "Mine") && customProfiles.Count == 0, $"{combined.Count} profiles");

    // Profiles on disk through the catalog used by the UI, and settings value round trip.
    string catalogPath = Path.Combine(outDir, "profiles", "catalog.json");
    if (File.Exists(catalogPath)) File.Delete(catalogPath);
    var catalog = new ExportProfileCatalog(catalogPath, "Unity");
    var savedCatalogProfile = catalog.Save("Studio", "fbx", "60",
        new ExportOptions { Axis = ExportAxis.ZUp, ExportTextures = true, TexturePack = TexturePackMode.Orm, LodLevels = 1 });
    catalog.Select("Studio");
    bool catalogPersisted = new ExportProfileCatalog(catalogPath, "Studio").Find("Studio")?.Options.TexturePack == TexturePackMode.Orm;
    bool catalogDelete = catalog.Delete("Studio") && !catalog.SelectedIsCustom && catalog.Find("Studio") == null && catalog.All().Count == 4;
    Check("export-profile-catalog", savedCatalogProfile.Name == "Studio" && catalogPersisted && catalogDelete
        && catalog.SuggestName() == "MyEngine" && !catalog.Delete("Default"), $"custom={catalog.CustomProfiles.Count}");
    var textureOptions = new ExportOptions { TexturePack = TexturePackMode.MetallicSmoothness };
    ExportOptionCodec.ApplyTextureMode(textureOptions, ExportOptionCodec.TextureModePng);
    bool pngMode = textureOptions.ExportTextures && textureOptions.TexturePack == TexturePackMode.None
        && ExportOptionCodec.TextureModeCode(textureOptions) == "png";
    ExportOptionCodec.ApplyTextureMode(textureOptions, ExportOptionCodec.TextureModeOrm);
    bool ormMode = !textureOptions.ExportTextures && textureOptions.TexturePack == TexturePackMode.Orm
        && ExportOptionCodec.TextureModeCode(textureOptions) == "orm";
    var optionValues = new ExportOptionValues
    {
        Profile = "Unreal", Axis = "zup", Forward = "posx", Scale = 0.01, Naming = "unity",
        StripBonePrefixes = true, PruneWeights = true, FlipNormalGreen = true, Lods = 7,
        ExportTextures = true, TexturePack = "orm", Colliders = true, SeparateRootMotion = true
    }.ToOptions();
    var roundTrip = ExportOptionValues.FromOptions(optionValues, "Unreal");
    bool valuesOk = optionValues.Axis == ExportAxis.ZUp && optionValues.Forward == ExportForward.PosX && optionValues.Naming == ExportNaming.Unity
        && optionValues.LodLevels == 2 && Math.Abs(optionValues.Scale - 0.01f) < 1e-6f && optionValues.StripBonePrefixes && optionValues.PruneWeights
        && optionValues.FlipNormalGreen && optionValues.Colliders && optionValues.SeparateRootMotion
        && roundTrip.Axis == "zup" && roundTrip.Forward == "posx" && roundTrip.Naming == "unity" && roundTrip.Lods == 2
        && roundTrip.TexturePack == "orm" && ExportOptionCodec.TextureModeCode(optionValues) == "orm";
    Check("export-option-values", pngMode && ormMode && valuesOk, $"{roundTrip.Axis} {roundTrip.Forward} {roundTrip.Naming} lod={roundTrip.Lods}");

    // Rig cleanup: strip bone prefixes, prune tiny/unused weights and remove unweighted skin bones.
    var cleanScene = new ModelScene { FileName = "clean", FilePath = "clean" };
    cleanScene.Nodes.Add(new NodeData { Name = "mixamorig:Hips" });
    cleanScene.Nodes.Add(new NodeData { Name = "mixamorig:Spine", Parent = 0 });
    cleanScene.Nodes.Add(new NodeData { Name = "mixamorig:Unused", Parent = 0 });
    cleanScene.Materials.Add(new MaterialData { Name = "Mat" });
    var cleanMesh = new MeshData { Name = "Skin", NodeIndex = 0, MaterialIndex = 0, IsSkinned = true };
    cleanMesh.Vertices = new[]
    {
        new VertexData(new Vector3(0, 0, 0), Vector3.UnitZ, new Vector2(0, 0)),
        new VertexData(new Vector3(1, 0, 0), Vector3.UnitZ, new Vector2(1, 0)),
        new VertexData(new Vector3(0, 1, 0), Vector3.UnitZ, new Vector2(0, 1))
    };
    cleanMesh.WorldVertices = new VertexData[3];
    cleanMesh.Indices = new uint[] { 0, 1, 2 };
    cleanMesh.Skin = new SkinData
    {
        BoneNodes = new[] { 0, 1, 2 },
        BoneOffsets = new[] { Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity },
        VertexBoneSlots = new[] { 0, 1, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0 },
        VertexBoneWeights = new[] { 0.9996f, 0.0004f, 0f, 0f, 0.7f, 0.3f, 0f, 0f, 0.5f, 0.5f, 0f, 0f }
    };
    cleanScene.Meshes.Add(cleanMesh);
    string cleanPath = Path.Combine(outDir, "clean.glb");
    SceneExporter.Export(cleanScene, cleanPath, ModelExportFormat.Glb, Array.Empty<AnimationData>(), null,
        new ExportOptions { StripBonePrefixes = true, PruneWeights = true });
    string cleanJson = GlbJson(cleanPath);
    var jointsMatch = System.Text.RegularExpressions.Regex.Match(cleanJson, "\"joints\":\\[([^\\]]*)\\]");
    int jointCount = jointsMatch.Success ? jointsMatch.Groups[1].Value.Split(',').Length : 0;
    Check("export-rig-cleanup", jointCount == 2 && cleanJson.Contains("\"name\":\"Hips\"") && cleanJson.Contains("\"name\":\"Spine\"")
        && !cleanJson.Contains("mixamorig:"), $"joints={jointCount}");

    // Texture export: BaseColor, Normal (green flipped) and Unreal ORM map.
    var texScene = new ModelScene { FileName = "tex", FilePath = "tex" };
    texScene.Nodes.Add(new NodeData { Name = "Root" });
    texScene.Materials.Add(new MaterialData
    {
        Name = "SkinMat", Roughness = 0.5f, Metallic = 0.5f,
        BaseColorTexture = new TextureData { Name = "Base", Width = 2, Height = 2, Rgba = FillTexture(2, 2, 10, 20, 30, 255) },
        NormalTexture = new TextureData { Name = "Normal", Width = 2, Height = 2, Rgba = FillTexture(2, 2, 128, 100, 255, 255) },
        MetalRoughTexture = new TextureData { Name = "MR", Width = 2, Height = 2, Rgba = FillTexture(2, 2, 0, 100, 200, 255) },
        OcclusionTexture = new TextureData { Name = "AO", Width = 2, Height = 2, Rgba = FillTexture(2, 2, 50, 0, 0, 255) }
    });
    texScene.Meshes.Add(new MeshData
    {
        Name = "Tri", NodeIndex = 0, MaterialIndex = 0,
        Vertices = morphMesh.Vertices, Indices = morphMesh.Indices, WorldVertices = new VertexData[3]
    });
    string texOut = Path.Combine(outDir, "texpack", "hero.glb");
    SceneExporter.Export(texScene, texOut, ModelExportFormat.Glb, Array.Empty<AnimationData>(), null,
        new ExportOptions { ExportTextures = true, TexturePack = TexturePackMode.Orm, FlipNormalGreen = true });
    string texDir = Path.Combine(Path.GetDirectoryName(texOut)!, "hero_Textures");
    bool texFiles = File.Exists(Path.Combine(texDir, "hero_SkinMat_BaseColor.png"))
        && File.Exists(Path.Combine(texDir, "hero_SkinMat_Normal.png"))
        && File.Exists(Path.Combine(texDir, "hero_SkinMat_ORM.png"));
    bool texValues = false;
    if (texFiles)
    {
        using var normImg = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(Path.Combine(texDir, "hero_SkinMat_Normal.png"));
        using var ormImg = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(Path.Combine(texDir, "hero_SkinMat_ORM.png"));
        var np = normImg[0, 0];
        var op = ormImg[0, 0];
        texValues = np.G == 155 && op.R == 50 && op.G == 100 && op.B == 200;
    }
    Check("texture-pack", texFiles && texValues, $"files={texFiles} values={texValues}");
    byte[] FillTexture(int w, int h, byte r, byte g, byte b, byte a)
    {
        var data = new byte[w * h * 4];
        for (int i = 0; i < data.Length; i += 4) { data[i] = r; data[i + 1] = g; data[i + 2] = b; data[i + 3] = a; }
        return data;
    }

    // LOD generator and export with LOD1/LOD2 meshes.
    var lodScene = new ModelScene { FileName = "lod", FilePath = "lod" };
    lodScene.Nodes.Add(new NodeData { Name = "Root" });
    lodScene.Materials.Add(new MaterialData { Name = "Mat" });
    var grid = new MeshData { Name = "Plane", NodeIndex = 0, MaterialIndex = 0 };
    int gn = 12;
    var gridVerts = new List<VertexData>();
    var gridIdx = new List<uint>();
    for (int y = 0; y <= gn; y++)
        for (int x = 0; x <= gn; x++)
            gridVerts.Add(new VertexData(new Vector3(x, 0, y), Vector3.UnitY, new Vector2((float)x / gn, (float)y / gn)));
    for (int y = 0; y < gn; y++)
        for (int x = 0; x < gn; x++)
        {
            uint a = (uint)(y * (gn + 1) + x), b = a + 1, c = a + (uint)(gn + 1), d = c + 1;
            gridIdx.AddRange(new[] { a, c, b, b, c, d });
        }
    grid.Vertices = gridVerts.ToArray();
    grid.WorldVertices = (VertexData[])grid.Vertices.Clone();
    grid.Indices = gridIdx.ToArray();
    lodScene.Meshes.Add(grid);
    // Axis (Y-up to Z-up) + scale 0.5: the exported rigid model is rotated and scaled; source stays untouched.
    string axisPath = Path.Combine(outDir, "axis_scale.glb");
    var axisOptions = new ExportOptions { Axis = ExportAxis.ZUp, Scale = 0.5f };
    SceneExporter.Export(lodScene, axisPath, ModelExportFormat.Glb, Array.Empty<AnimationData>(), null, axisOptions);
    string axisJson = GlbJson(axisPath);
    var axisPrepared = ExportProcessor.Prepare(lodScene, axisOptions, null, null);
    _ = new SceneAnimator(axisPrepared.Scene);
    var axisWorld = axisPrepared.Scene.Meshes[0].WorldVertices;
    bool axisMoved = axisWorld.Length == grid.Vertices.Length
        && axisWorld.All(v => MathF.Abs(v.Position.Z) < 0.01f && v.Position.X >= -0.01f && v.Position.X <= 6.01f
                              && v.Position.Y >= -6.01f && v.Position.Y <= 0.01f)
        && MathF.Abs(axisWorld.Max(v => v.Position.X) - 6f) < 0.05f
        && MathF.Abs(axisWorld.Min(v => v.Position.Y) + 6f) < 0.05f;
    Check("export-axis-scale", axisMoved && axisJson.Contains("\"name\":\"ChowmeExportRoot\"")
        && axisJson.Contains("\"scale\":[0.5,0.5,0.5]")
        && MathF.Abs(grid.Vertices[^1].Position.Z - 12f) < 1e-4f,
        axisMoved ? "rotated and scaled" : $"x={axisWorld.Max(v => v.Position.X)} yMin={axisWorld.Min(v => v.Position.Y)}");
    var lod1 = MeshLodGenerator.Simplify(grid, 0.5f, "_LOD1");
    Check("lod-simplify", lod1 != null && lod1.Indices.Length / 3 > 0 && lod1.Indices.Length / 3 < grid.Indices.Length / 3,
        lod1 == null ? "null" : $"{lod1.Indices.Length / 3}/{grid.Indices.Length / 3}");
    string lodOut = Path.Combine(outDir, "lod_out", "grid.glb");
    SceneExporter.Export(lodScene, lodOut, ModelExportFormat.Glb, Array.Empty<AnimationData>(), null, new ExportOptions { LodLevels = 2 });
    var lodOutScene = ModelLoader.Load(lodOut);
    Check("lod-export", lodOutScene.Meshes.Any(m => m.Name.Contains("_LOD1")) && lodOutScene.Meshes.Any(m => m.Name.Contains("_LOD2")),
        string.Join(",", lodOutScene.Meshes.Select(m => m.Name)));

    // Colliders from the humanoid rig, exported as COL_ nodes plus JSON.
    var colShapes = ColliderGenerator.Generate(target, targetMap);
    Check("colliders-generate", colShapes.Count >= 4 && (colShapes.Any(c => c.Name == "COL_Head") || colShapes.Any(c => c.Name == "COL_Body")),
        string.Join(",", colShapes.Select(c => c.Name)));
    string colOut = Path.Combine(outDir, "colliders", "robot.glb");
    SceneExporter.Export(target, colOut, ModelExportFormat.Glb, new[] { retargeted }, targetMap, new ExportOptions { Colliders = true });
    string colJsonPath = Path.Combine(Path.GetDirectoryName(colOut)!, "robot_colliders.json");
    var colScene = ModelLoader.Load(colOut);
    Check("colliders-export", File.Exists(colJsonPath) && File.ReadAllText(colJsonPath).Contains("COL_")
        && colScene.Nodes.Any(n => n.Name.StartsWith("COL_", StringComparison.Ordinal)), $"shapes={colShapes.Count}");

    // Root motion: split into in-place + root clip, and export both.
    var rmAnim = new AnimationData { Name = "Run", Duration = 1.0, TicksPerSecond = 30 };
    rmAnim.Channels.Add(new AnimationChannelData
    {
        NodeIndex = 0,
        PositionKeys = new[] { new VectorKeyData { Time = 0, Value = new Vector3(0, 0, 0) }, new VectorKeyData { Time = 30, Value = new Vector3(2, 0.1f, 1) } },
        RotationKeys = new[] { new QuaternionKeyData { Time = 0, Value = Quaternion.Identity }, new QuaternionKeyData { Time = 30, Value = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f) } }
    });
    var (rmInPlace, rmRoot) = RootMotion.Split(rmAnim, 0);
    var ipc = rmInPlace.Channels.First(c => c.NodeIndex == 0);
    var rrc = rmRoot.Channels.First(c => c.NodeIndex == 0);
    Check("root-motion-split", Math.Abs(ipc.PositionKeys[^1].Value.X) < 1e-3f && Math.Abs(ipc.PositionKeys[^1].Value.Z) < 1e-3f
        && Math.Abs(ipc.PositionKeys[^1].Value.Y - 0.1f) < 1e-4f
        && Math.Abs(rrc.PositionKeys[^1].Value.X - 2f) < 1e-4f && Math.Abs(rrc.PositionKeys[^1].Value.Z - 1f) < 1e-4f
        && rrc.RotationKeys.Length == 0 && ipc.RotationKeys.Length == 2 && rmAnim.Channels[0].PositionKeys[^1].Value.X == 2f,
        $"inPlace={ipc.PositionKeys[^1].Value} root={rrc.PositionKeys[^1].Value}");
    string rmOut = Path.Combine(outDir, "rootmotion", "robot.glb");
    SceneExporter.Export(target, rmOut, ModelExportFormat.Glb, new[] { retargeted }, targetMap, new ExportOptions { SeparateRootMotion = true });
    var rmScene = ModelLoader.Load(rmOut);
    Check("root-motion-export", rmScene.Animations.Count == 2
        && rmScene.Animations.Any(a => a.Name.EndsWith("_InPlace", StringComparison.Ordinal))
        && rmScene.Animations.Any(a => a.Name.EndsWith("_RootMotion", StringComparison.Ordinal)),
        string.Join(",", rmScene.Animations.Select(a => a.Name)));

    // Morph target animation curves: evaluated by the animator and written to FBX and GLB.
    var faceAnim = new AnimationData { Name = "Face", Duration = 1.0, TicksPerSecond = 30 };
    faceAnim.MorphChannels.Add(new MorphChannelData
    {
        MeshIndex = 0, TargetIndex = 0,
        Keys = new[] { new MorphKeyData { Time = 0, Value = 0f }, new MorphKeyData { Time = 30, Value = 1f } }
    });
    morphScene.Animations.Add(faceAnim);
    var morphAnimated = new SceneAnimator(morphScene);
    morphAnimated.Apply(0, 0.5);
    bool morphMid = Math.Abs(morphMesh.MorphWeights[0] - 0.5f) < 0.01f;
    morphAnimated.Apply(-1, 0);
    bool morphRestored = Math.Abs(morphMesh.MorphWeights[0]) < 1e-5f;
    string faceFbx = Path.Combine(outDir, "morph_anim.fbx");
    FbxExporter.Export(morphScene, faceFbx, new[] { faceAnim });
    string faceGlb = Path.Combine(outDir, "morph_anim.glb");
    GlbExporter.Export(morphScene, faceGlb, new[] { faceAnim });
    string faceJson = GlbJson(faceGlb);
    Check("morph-curves", morphMid && morphRestored && File.ReadAllText(faceFbx).Contains("DeformPercent")
        && faceJson.Contains("\"weights\""), $"mid={morphMid} restored={morphRestored}");
    morphScene.Animations.Clear();

    // Animation comparer.
    var cmpSame = AnimationComparer.Compare(retargeted, SceneCloner.CloneAnimation(retargeted));
    var movedAnim = SceneCloner.CloneAnimation(retargeted);
    var rotChannel = movedAnim.Channels.FirstOrDefault(c => c.RotationKeys.Length > 0);
    if (rotChannel != null)
        for (int i = 0; i < rotChannel.RotationKeys.Length; i++)
            rotChannel.RotationKeys[i].Value = Quaternion.Normalize(rotChannel.RotationKeys[i].Value * Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.2f));
    var cmpDiff = AnimationComparer.Compare(retargeted, movedAnim);
    Check("animation-compare", cmpSame.Identical && cmpDiff.MaxRotationDeg > 1.0,
        $"same={cmpSame.MaxRotationDeg:0.####} diff={cmpDiff.MaxRotationDeg:0.##}");

    // Asset QA review and LOD preview.
    var qa = AssetQa.Analyze(target);
    Check("asset-qa", qa.Checks.Count >= 12 && qa.Triangles == target.TotalTriangles
        && qa.Checks.Any(c => c.Id == "lods" && c.Value.Contains("LOD1")) && qa.ToJson().Contains("\"checks\""),
        $"tris={qa.Triangles} checks={qa.Checks.Count} warnings={qa.Checks.Count(c => c.Status == QaStatus.Warn)}");
    var potScene = new ModelScene { FileName = "pot", FilePath = "pot" };
    potScene.Nodes.Add(new NodeData { Name = "Root" });
    potScene.Materials.Add(new MaterialData { Name = "M", BaseColorTexture = new TextureData { Width = 3, Height = 4, Rgba = new byte[3 * 4 * 4] } });
    potScene.Meshes.Add(new MeshData
    {
        Name = "T", NodeIndex = 0, MaterialIndex = 0,
        Vertices = morphMesh.Vertices, Indices = morphMesh.Indices, WorldVertices = new VertexData[3]
    });
    var potQa = AssetQa.Analyze(potScene);
    Check("asset-qa-warn", potQa.Checks.First(c => c.Id == "texturesPot").Status == QaStatus.Warn && potQa.HasWarnings,
        string.Join(",", potQa.Checks.Where(c => c.Status == QaStatus.Warn).Select(c => c.Id)));

    // Presentation: transparent PNG capture and 360° turntable GIF.
    string shotDir = Path.Combine(outDir, "presentation");
    Directory.CreateDirectory(shotDir);
    string pngPath = Path.Combine(shotDir, "hero_transparent.png");
    string gifPath = Path.Combine(shotDir, "hero_turntable.gif");
    bool pngOk = false, gifOk = false, orientOk = false;
    try
    {
        using var renderer = new Renderer(320, 320, new SceneSettings());
        renderer.SetScene(ModelLoader.Load(Path.Combine(assetsDir, "DamagedHelmet.glb")));
        renderer.SaveScreenshot(pngPath, transparent: true);
        using (var png = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(pngPath))
        {
            int opaque = 0;
            for (int y = 0; y < png.Height; y += 8)
                for (int x = 0; x < png.Width; x += 8)
                    if (png[x, y].A > 200) opaque++;
            pngOk = png.Width == 320 && png.Height == 320 && png[0, 0].A == 0 && opaque > 50;
        }

        // Orientation: a right triangle whose mass sits below and right of its bounds center
        // must land in the lower half of the transparent capture (top rows come first).
        string orientPath = Path.Combine(shotDir, "orient_transparent.png");
        var orientScene = new ModelScene { FileName = "orient", FilePath = "orient" };
        orientScene.Nodes.Add(new NodeData { Name = "Root" });
        orientScene.Materials.Add(new MaterialData { Name = "M", DoubleSided = true });
        var orientVerts = new[]
        {
            new VertexData(new Vector3(-1f, -1f, 0f), Vector3.UnitZ, new Vector2(0, 0)),
            new VertexData(new Vector3(1f, -1f, 0f), Vector3.UnitZ, new Vector2(1, 0)),
            new VertexData(new Vector3(1f, 1f, 0f), Vector3.UnitZ, new Vector2(1, 1)),
        };
        orientScene.Meshes.Add(new MeshData
        {
            Name = "Tri", NodeIndex = 0, MaterialIndex = 0, Vertices = orientVerts, WorldVertices = orientVerts,
            Indices = new uint[] { 0, 1, 2 }
        });
        renderer.SetScene(orientScene);
        renderer.SaveScreenshot(orientPath, transparent: true);
        using (var shot = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(orientPath))
        {
            long weight = 0, sumY = 0;
            for (int y = 0; y < shot.Height; y++)
                for (int x = 0; x < shot.Width; x++)
                    if (shot[x, y].A > 200) { weight++; sumY += y; }
            orientOk = weight > 200 && sumY > weight * shot.Height * 0.55;
        }

        renderer.SetScene(ModelLoader.Load(Path.Combine(assetsDir, "DamagedHelmet.glb")));
        renderer.SaveTurntableGif(gifPath, 8, 10, 160, 160, transparent: true);
        using (var gif = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(gifPath))
        {
            var firstFrame = gif.Frames.RootFrame;
            bool hardAlpha = true;
            int opaque = 0;
            for (int y = 0; y < firstFrame.Height && hardAlpha; y++)
                for (int x = 0; x < firstFrame.Width; x++)
                {
                    byte a = firstFrame[x, y].A;
                    if (a != 0 && a != 255) { hardAlpha = false; break; }
                    if (a == 255) opaque++;
                }
            gifOk = gif.Frames.Count == 8 && new FileInfo(gifPath).Length > 1000
                && firstFrame[0, 0].A == 0 && opaque > 50 && hardAlpha;
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine("presentation render failed: " + ex.Message);
    }
    Check("presentation-transparent-png", pngOk, pngOk ? "alpha ok" : "no transparent capture");
    Check("presentation-orientation", orientOk, orientOk ? "upright" : "transparent capture is upside down or empty");
    Check("presentation-turntable-gif", gifOk, gifOk ? "8 frames" : "no gif");

    // Sprite sheet: 12 frames in 4x3 cells, transparent corners, opaque model in every cell.
    string sheetPath = Path.Combine(shotDir, "hero_sheet.png");
    string mp4Path = Path.Combine(shotDir, "hero_turntable.mp4");
    bool sheetOk = false, videoOk = false, animVideoOk = false;
    try
    {
        using var renderer = new Renderer(160, 160, new SceneSettings());
        renderer.SetScene(ModelLoader.Load(Path.Combine(assetsDir, "DamagedHelmet.glb")));
        renderer.SaveTurntableSheet(sheetPath, 12, 4, 96, transparent: true);
        using (var sheet = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(sheetPath))
        {
            bool cells = sheet.Width == 384 && sheet.Height == 288 && sheet[0, 0].A == 0;
            for (int cy = 0; cy < 3 && cells; cy++)
                for (int cx = 0; cx < 4 && cells; cx++)
                {
                    int opaque = 0;
                    for (int y = 0; y < 96; y++)
                        for (int x = 0; x < 96; x++)
                            if (sheet[cx * 96 + x, cy * 96 + y].A > 200) opaque++;
                    if (opaque < 40) cells = false;
                }
            bool differs = false;
            for (int y = 0; y < 96 && !differs; y++)
                for (int x = 0; x < 96; x++)
                    if (sheet[x, y] != sheet[96 + x, y]) { differs = true; break; }
            sheetOk = cells && differs;
        }
        renderer.SaveTurntableVideo(mp4Path, 12, 12, 160, 160);
        var mp4 = File.ReadAllBytes(mp4Path);
        videoOk = mp4.Length > 2000 && System.Text.Encoding.ASCII.GetString(mp4, 4, 4) == "ftyp";
    }
    catch (Exception ex)
    {
        Console.WriteLine("presentation media failed: " + ex.Message);
    }
    try
    {
        // Animation video: a synthetic scene with one mesh and one clip.
        using var renderer = new Renderer(160, 160, new SceneSettings());
        var animScene = new ModelScene { FileName = "animvideo", FilePath = "animvideo" };
        animScene.Nodes.Add(new NodeData { Name = "Root" });
        animScene.Nodes.Add(new NodeData { Name = "Bone", Parent = 0, BasePosition = new Vector3(0, 1, 0), BaseLocal = Matrix4x4.CreateTranslation(0, 1, 0) });
        animScene.Materials.Add(new MaterialData { Name = "M", DoubleSided = true });
        var av = new[]
        {
            new VertexData(new Vector3(-0.6f, 0f, 0f), Vector3.UnitZ, new Vector2(0, 0)),
            new VertexData(new Vector3(0.6f, 0f, 0f), Vector3.UnitZ, new Vector2(1, 0)),
            new VertexData(new Vector3(0.6f, 1.2f, 0f), Vector3.UnitZ, new Vector2(1, 1))
        };
        animScene.Meshes.Add(new MeshData { Name = "Tri", NodeIndex = 0, MaterialIndex = 0, Vertices = av, WorldVertices = av, Indices = new uint[] { 0, 1, 2 } });
        animScene.Animations.Add(AnimationRetargeter.AdjustTime(spin, 1.0, 0, 0, 1, 0)!);
        renderer.SetScene(animScene);
        renderer.RefreshAnimations(0, false);
        string animMp4 = Path.Combine(shotDir, "anim.mp4");
        renderer.SaveAnimationVideo(animMp4, 160, 160, 12);
        var avBytes = File.ReadAllBytes(animMp4);
        animVideoOk = avBytes.Length > 2000 && System.Text.Encoding.ASCII.GetString(avBytes, 4, 4) == "ftyp" && renderer.AnimationIndex == 0;
    }
    catch (Exception ex)
    {
        Console.WriteLine("presentation animation video failed: " + ex.Message);
    }
    Check("presentation-sheet", sheetOk, sheetOk ? "12 cells" : "bad sheet");
    Check("presentation-video", videoOk, videoOk ? "mp4 turntable" : "no turntable mp4");
    Check("presentation-anim-video", animVideoOk, animVideoOk ? "mp4 animation" : "no animation mp4");

    // PMX regression (Rossweisse_MMD_Character.pmx): skin weights, deform bones follow their main bones and the mesh moves without tearing.
    // Optional model path: --retarget-test <target> <source> <pmx>, or environment variable CHOWME_PMX_MODEL.
    {
        string? pmxEnv = Environment.GetEnvironmentVariable("CHOWME_PMX_MODEL");
        var pmxCandidates = new List<string>();
        if (args.Length > 3) pmxCandidates.Add(args[3]);
        if (!string.IsNullOrWhiteSpace(pmxEnv)) pmxCandidates.Add(pmxEnv);
        pmxCandidates.Add(Path.Combine(assetsDir, "Rossweisse_MMD_Character.pmx"));
        pmxCandidates.Add(@"E:\3dModels\ross\Rossweisse_MMD_Character.pmx");
        string? foundPmx = pmxCandidates.FirstOrDefault(File.Exists);
        if (foundPmx == null)
        {
            Console.WriteLine("[SKIP] pmx-rossweisse (Rossweisse_MMD_Character.pmx not found; set CHOWME_PMX_MODEL or pass it as the third argument)");
        }
        else
        {
            var pmxScene = ModelLoader.Load(foundPmx);
            var pmxMap = HumanoidRigDetector.Detect(pmxScene);
            bool pmxAllSkinned = pmxScene.Meshes.Count > 0
                && pmxScene.Meshes.All(m => m.IsSkinned && m.Skin != null && m.Skin.BoneNodes.Length > 0);
            Check("pmx-rossweisse-skinned", pmxAllSkinned && pmxMap.Count >= 40 && pmxMap.ContainsKey(HumanBoneId.Hips),
                $"skinned={pmxScene.Meshes.Count(m => m.IsSkinned)}/{pmxScene.Meshes.Count} humanoid={pmxMap.Count}");

            int PmxNode(string name) => pmxScene.Nodes.FindIndex(n => n.Name == name);
            var pmxDeformPairs = new (string Main, string Deform)[]
            {
                ("左足", "左足D"), ("左ひざ", "左ひざD"), ("左足首", "左足首D"),
                ("右足", "右足D"), ("右ひざ", "右ひざD"), ("右足首", "右足首D")
            };
            bool pmxDeformParented = true;
            foreach (var pair in pmxDeformPairs)
            {
                int mainNode = PmxNode(pair.Main);
                int deformNode = PmxNode(pair.Deform);
                if (mainNode < 0 || deformNode < 0 || pmxScene.Nodes[deformNode].Parent != mainNode
                    || pmxScene.Nodes[deformNode].BasePosition.LengthSquared() > 1e-8f)
                    pmxDeformParented = false;
            }
            Check("pmx-rossweisse-deform-parented", pmxDeformParented, "D bones are children of their main bones with zero offset");

            var pmxRest = pmxScene.Meshes.Select(m => m.WorldVertices.Select(v => v.Position).ToArray()).ToArray();
            var pmxAnim = new AnimationData { Name = "PMX regression", TicksPerSecond = 30, Duration = 1 };
            var pmxPose = new (HumanBoneId Id, Vector3 Axis, float Angle)[]
            {
                (HumanBoneId.LeftUpperLeg, Vector3.UnitX, 0.8f), (HumanBoneId.LeftLowerLeg, Vector3.UnitX, -0.9f),
                (HumanBoneId.RightUpperLeg, Vector3.UnitX, -0.5f), (HumanBoneId.RightLowerLeg, Vector3.UnitX, 0.7f),
                (HumanBoneId.LeftUpperArm, Vector3.UnitZ, 0.7f), (HumanBoneId.RightUpperArm, Vector3.UnitZ, -0.7f),
                (HumanBoneId.Spine, Vector3.UnitX, 0.3f), (HumanBoneId.Head, Vector3.UnitY, 0.4f)
            };
            foreach (var bone in pmxPose)
            {
                if (!pmxMap.TryGetValue(bone.Id, out int node)) continue;
                var q = Quaternion.CreateFromAxisAngle(bone.Axis, bone.Angle);
                pmxAnim.Channels.Add(new AnimationChannelData
                {
                    NodeIndex = node,
                    RotationKeys = new[]
                    {
                        new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
                        new QuaternionKeyData { Time = 30, Value = q }
                    }
                });
            }
            pmxScene.Animations.Add(pmxAnim);
            var pmxAnimator = new SceneAnimator(pmxScene);
            pmxAnimator.Apply(pmxScene.Animations.Count - 1, 0.5);

            bool pmxFollow = true;
            foreach (var pair in pmxDeformPairs)
            {
                int mainNode = PmxNode(pair.Main);
                int deformNode = PmxNode(pair.Deform);
                if (!pmxAnimator.TryGetNodeWorldPosition(mainNode, out var pm) || !pmxAnimator.TryGetNodeWorldPosition(deformNode, out var pd)
                    || !pmxAnimator.TryGetNodeWorldRotation(mainNode, out var qm) || !pmxAnimator.TryGetNodeWorldRotation(deformNode, out var qd)
                    || Vector3.Distance(pm, pd) > 1e-3f
                    || 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(qm, qd)), 0f, 1f)) > 0.01f)
                    pmxFollow = false;
            }
            Check("pmx-rossweisse-deform-follows-main", pmxFollow, "world pose of every D bone matches its main bone");

            int pmxMoved = 0, pmxNonFinite = 0;
            float pmxMaxMove = 0f;
            double pmxMaxStretch = 0;
            for (int mi = 0; mi < pmxScene.Meshes.Count; mi++)
            {
                var mesh = pmxScene.Meshes[mi];
                var pmxRestPos = pmxRest[mi];
                var posed = mesh.WorldVertices;
                for (int vi = 0; vi < posed.Length && vi < pmxRestPos.Length; vi++)
                {
                    var p = posed[vi].Position;
                    if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) { pmxNonFinite++; continue; }
                    float d = Vector3.Distance(p, pmxRestPos[vi]);
                    if (d > pmxMaxMove) pmxMaxMove = d;
                    if (d > 0.05f) pmxMoved++;
                }
                var indices = mesh.Indices;
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    for (int e = 0; e < 3; e++)
                    {
                        int va = (int)indices[i + e];
                        int vb = (int)indices[i + (e + 1) % 3];
                        if ((uint)va >= (uint)pmxRestPos.Length || (uint)vb >= (uint)pmxRestPos.Length || va >= posed.Length || vb >= posed.Length) continue;
                        float restLen = Vector3.Distance(pmxRestPos[va], pmxRestPos[vb]);
                        if (restLen < 1e-4f) continue;
                        double ratio = Vector3.Distance(posed[va].Position, posed[vb].Position) / restLen;
                        if (ratio > pmxMaxStretch) pmxMaxStretch = ratio;
                    }
                }
            }
            float pmxHeight = MathF.Max(1e-3f, pmxScene.Bounds.Size.Y);
            Check("pmx-rossweisse-mesh-moves", pmxNonFinite == 0 && pmxMoved > 5000 && pmxMaxMove > 1f && pmxMaxMove < pmxHeight,
                $"moved={pmxMoved} maxMove={pmxMaxMove:F2} height={pmxHeight:F2} nonFinite={pmxNonFinite}");
            Check("pmx-rossweisse-mesh-no-break", pmxNonFinite == 0 && pmxMaxStretch < 4.0,
                $"maxEdgeStretch={pmxMaxStretch:F2}x (need < 4)");

            // Hips translation must move the whole body: in this MMD rig 上半身 (Spine) and 下半身 are siblings
            // under 腰, so Hips must map to 腰 (the common ancestor), not to 下半身.
            var pmxSrc = new ModelScene { FileName = "pmx-src", FilePath = "pmx-src" };
            pmxSrc.Nodes.Add(new NodeData { Name = "Root" });
            void AddPmxSrc(string name, int parent, Vector3 pos)
            {
                pmxSrc.Nodes.Add(new NodeData
                {
                    Name = name, Parent = parent, BasePosition = pos, BaseLocal = Matrix4x4.CreateTranslation(pos)
                });
            }
            AddPmxSrc("Hips", 0, new Vector3(0, 1, 0));
            AddPmxSrc("Spine", 1, new Vector3(0, 0.2f, 0));
            AddPmxSrc("Chest", 2, new Vector3(0, 0.2f, 0));
            AddPmxSrc("Head", 3, new Vector3(0, 0.3f, 0));
            var pmxSrcAnim = new AnimationData { Name = "hips move", TicksPerSecond = 30, Duration = 1 };
            pmxSrcAnim.Channels.Add(new AnimationChannelData
            {
                NodeIndex = 1,
                PositionKeys = new[]
                {
                    new VectorKeyData { Time = 0, Value = new Vector3(0, 1, 0) },
                    new VectorKeyData { Time = 30, Value = new Vector3(2, 1, 0.5f) }
                }
            });
            pmxSrc.Animations.Add(pmxSrcAnim);
            var pmxSrcMap = HumanoidRigDetector.Detect(pmxSrc);
            int pmxHipsNode = pmxMap.TryGetValue(HumanBoneId.Hips, out int pmxHips) ? pmxHips : -1;
            int pmxSpineNode = pmxMap.TryGetValue(HumanBoneId.Spine, out int pmxSpine) ? pmxSpine : -1;
            int pmxHeadNode = pmxMap.TryGetValue(HumanBoneId.Head, out int pmxHead) ? pmxHead : -1;
            var pmxFollowAnim = pmxSrcMap.Count >= 4 && pmxHipsNode >= 0 && pmxSpineNode >= 0
                ? AnimationRetargeter.Retarget(pmxScene, pmxSrc, pmxSrcAnim, pmxMap, pmxSrcMap, 30)
                : null;
            bool pmxSpineFollows = false;
            string pmxSpineDetail = "no retarget";
            if (pmxFollowAnim != null)
            {
                pmxScene.Animations.Add(pmxFollowAnim);
                int followIndex = pmxScene.Animations.Count - 1;
                var pmxFollowAnimator = new SceneAnimator(pmxScene);
                Vector3 WorldAt(int node, double time)
                {
                    pmxFollowAnimator.Apply(followIndex, time);
                    return pmxFollowAnimator.TryGetNodeWorldPosition(node, out var wp) ? wp : Vector3.Zero;
                }
                Vector3 hips0 = WorldAt(pmxHipsNode, 0), hips1 = WorldAt(pmxHipsNode, 0.5);
                Vector3 spine0 = WorldAt(pmxSpineNode, 0), spine1 = WorldAt(pmxSpineNode, 0.5);
                Vector3 head0 = WorldAt(pmxHeadNode, 0), head1 = WorldAt(pmxHeadNode, 0.5);
                Vector3 hipsDelta = hips1 - hips0, spineDelta = spine1 - spine0, headDelta = head1 - head0;
                pmxSpineFollows = hipsDelta.Length() > 0.3f
                    && Vector3.Distance(spineDelta, hipsDelta) < 0.05f
                    && Vector3.Distance(headDelta, hipsDelta) < 0.05f;
                pmxSpineDetail = $"hips={hipsDelta.Length():F2} spineDiff={Vector3.Distance(spineDelta, hipsDelta):F3} headDiff={Vector3.Distance(headDelta, hipsDelta):F3} hipsBone={pmxScene.Nodes[pmxHipsNode].Name}";
            }
            Check("pmx-rossweisse-spine-follows-hips", pmxSpineFollows, pmxSpineDetail);

            // Arms, hands and fingers: T-pose synthetic source against the PMX A-pose rest pose.
            // After retargeting, target arm/hand/finger directions must match the source directions.
            {
                var armSrc = new ModelScene { FileName = "pmx-arm-src", FilePath = "pmx-arm-src" };
                armSrc.Nodes.Add(new NodeData { Name = "Root" });
                int AddArmNode(string name, int parent, Vector3 localPos)
                {
                    armSrc.Nodes.Add(new NodeData
                    {
                        Name = name, Parent = parent, BasePosition = localPos, BaseLocal = Matrix4x4.CreateTranslation(localPos)
                    });
                    return armSrc.Nodes.Count - 1;
                }
                int aHips = AddArmNode("Hips", 0, new Vector3(0, 1, 0));
                int aSpine = AddArmNode("Spine", aHips, new Vector3(0, 0.2f, 0));
                int aChest = AddArmNode("Chest", aSpine, new Vector3(0, 0.2f, 0));
                int aNeck = AddArmNode("Neck", aChest, new Vector3(0, 0.3f, 0));
                AddArmNode("Head", aNeck, new Vector3(0, 0.2f, 0));
                int aRShoulder = AddArmNode("RightShoulder", aChest, new Vector3(-0.2f, 0.15f, 0));
                int aRUpper = AddArmNode("RightUpperArm", aRShoulder, new Vector3(-0.1f, 0, 0));
                int aRLower = AddArmNode("RightLowerArm", aRUpper, new Vector3(-0.5f, 0, 0));
                int aRHand = AddArmNode("RightHand", aRLower, new Vector3(-0.5f, 0, 0));
                int aRMiddle1 = AddArmNode("RightMiddleProximal", aRHand, new Vector3(-0.1f, 0, 0));
                int aRMiddle2 = AddArmNode("RightMiddleIntermediate", aRMiddle1, new Vector3(-0.1f, 0, 0));
                AddArmNode("RightMiddleDistal", aRMiddle2, new Vector3(-0.1f, 0, 0));
                int aLShoulder = AddArmNode("LeftShoulder", aChest, new Vector3(0.2f, 0.15f, 0));
                int aLUpper = AddArmNode("LeftUpperArm", aLShoulder, new Vector3(0.1f, 0, 0));
                int aLLower = AddArmNode("LeftLowerArm", aLUpper, new Vector3(0.5f, 0, 0));
                int aLHand = AddArmNode("LeftHand", aLLower, new Vector3(0.5f, 0, 0));
                int aLMiddle1 = AddArmNode("LeftMiddleProximal", aLHand, new Vector3(0.1f, 0, 0));
                int aLMiddle2 = AddArmNode("LeftMiddleIntermediate", aLMiddle1, new Vector3(0.1f, 0, 0));
                AddArmNode("LeftMiddleDistal", aLMiddle2, new Vector3(0.1f, 0, 0));
                var armSrcAnim = new AnimationData { Name = "arm pose", TicksPerSecond = 30, Duration = 1 };
                void AddArmRotation(int node, Vector3 axis, float angle)
                {
                    var q = Quaternion.CreateFromAxisAngle(axis, angle);
                    armSrcAnim.Channels.Add(new AnimationChannelData
                    {
                        NodeIndex = node,
                        RotationKeys = new[]
                        {
                            new QuaternionKeyData { Time = 0, Value = Quaternion.Identity },
                            new QuaternionKeyData { Time = 15, Value = q }
                        }
                    });
                }
                AddArmRotation(aRUpper, Vector3.UnitZ, 0.9f);
                AddArmRotation(aLUpper, Vector3.UnitZ, -0.9f);
                AddArmRotation(aRLower, Vector3.UnitZ, 0.7f);
                AddArmRotation(aLLower, Vector3.UnitZ, -0.7f);
                AddArmRotation(aRHand, Vector3.UnitX, 0.5f);
                AddArmRotation(aLHand, Vector3.UnitX, 0.5f);
                AddArmRotation(aRMiddle1, Vector3.UnitY, 0.4f);
                AddArmRotation(aRMiddle2, Vector3.UnitY, 0.4f);
                AddArmRotation(aLMiddle1, Vector3.UnitY, 0.4f);
                AddArmRotation(aLMiddle2, Vector3.UnitY, 0.4f);
                armSrc.Animations.Add(armSrcAnim);
                var armSrcMap = HumanoidRigDetector.Detect(armSrc);
                var armRet = armSrcMap.Count >= 19
                    ? AnimationRetargeter.Retarget(pmxScene, armSrc, armSrcAnim, pmxMap, armSrcMap, 30)
                    : null;
                bool armOk = false;
                string armDetail = "no retarget";
                if (armRet != null)
                {
                    pmxScene.Animations.Add(armRet);
                    int armIndex = pmxScene.Animations.Count - 1;
                    var armAnimator = new SceneAnimator(pmxScene);
                    armAnimator.Apply(armIndex, 0.5);
                    var armPosition = new Vector3[armSrc.Nodes.Count];
                    var armRotation = new Quaternion[armSrc.Nodes.Count];
                    var armScale = new Vector3[armSrc.Nodes.Count];
                    AnimationStudio.SampleLocals(armSrc, armSrcAnim, 0.5, armPosition, armRotation, armScale);
                    var armWorld = new Matrix4x4[armSrc.Nodes.Count];
                    foreach (int i in AnimationRetargeter.TopologicalOrder(armSrc))
                    {
                        var local = Matrix4x4.CreateScale(armScale[i]) * Matrix4x4.CreateFromQuaternion(armRotation[i])
                            * Matrix4x4.CreateTranslation(armPosition[i]);
                        int parent = armSrc.Nodes[i].Parent;
                        armWorld[i] = parent >= 0 && parent < armSrc.Nodes.Count ? local * armWorld[parent] : local;
                    }
                    Vector3 ArmTargetPos(int node) => armAnimator.TryGetNodeWorldPosition(node, out var wp) ? wp : Vector3.Zero;
                    double maxArmAngle = 0;
                    void CompareArmDirection(HumanBoneId from, HumanBoneId to)
                    {
                        if (!pmxMap.TryGetValue(from, out int tf) || !pmxMap.TryGetValue(to, out int tt)
                            || !armSrcMap.TryGetValue(from, out int sf) || !armSrcMap.TryGetValue(to, out int st))
                        {
                            maxArmAngle = 180;
                            return;
                        }
                        Vector3 td = ArmTargetPos(tt) - ArmTargetPos(tf);
                        Vector3 sd = armWorld[st].Translation - armWorld[sf].Translation;
                        if (td.LengthSquared() < 1e-10f || sd.LengthSquared() < 1e-10f) { maxArmAngle = 180; return; }
                        double ang = Math.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(td), Vector3.Normalize(sd)), -1.0, 1.0)) * 180.0 / Math.PI;
                        if (ang > maxArmAngle) maxArmAngle = ang;
                    }
                    CompareArmDirection(HumanBoneId.RightUpperArm, HumanBoneId.RightLowerArm);
                    CompareArmDirection(HumanBoneId.RightLowerArm, HumanBoneId.RightHand);
                    CompareArmDirection(HumanBoneId.RightHand, HumanBoneId.RightMiddleProximal);
                    CompareArmDirection(HumanBoneId.RightMiddleProximal, HumanBoneId.RightMiddleIntermediate);
                    CompareArmDirection(HumanBoneId.RightMiddleIntermediate, HumanBoneId.RightMiddleDistal);
                    CompareArmDirection(HumanBoneId.LeftUpperArm, HumanBoneId.LeftLowerArm);
                    CompareArmDirection(HumanBoneId.LeftLowerArm, HumanBoneId.LeftHand);
                    CompareArmDirection(HumanBoneId.LeftHand, HumanBoneId.LeftMiddleProximal);
                    CompareArmDirection(HumanBoneId.LeftMiddleProximal, HumanBoneId.LeftMiddleIntermediate);
                    CompareArmDirection(HumanBoneId.LeftMiddleIntermediate, HumanBoneId.LeftMiddleDistal);
                    armOk = armSrcMap.Count >= 19 && maxArmAngle < 2.0;
                    armDetail = $"srcBones={armSrcMap.Count} maxAngle={maxArmAngle:F2}deg";
                }
                Check("pmx-rossweisse-arms-hands-fingers-follow-source", armOk, armDetail);
            }
        }
    }

    Console.WriteLine(retargetFailures == 0 ? "retarget-test: all passed" : $"retarget-test: {retargetFailures} failed");
    return retargetFailures == 0 ? 0 : 1;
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
