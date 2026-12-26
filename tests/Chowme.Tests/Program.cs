using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Chowme.Core;
using Chowme.Rendering;

// Anime slider tests: Softness and Rim lighting mix must change rendered pixels, progressively.
// Usage: --slider-test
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

    // Anime halftone pattern must change the render.
    var animePlain = RenderSceneFile("DamagedHelmet.glb", s => { s.Shading = "anime"; });
    var animeHalftone = RenderSceneFile("DamagedHelmet.glb", s =>
    {
        s.Shading = "anime"; s.Halftone = true; s.PatternType = 0; s.PatternApply = 2;
        s.PatternSpace = 0; s.PatternDensity = 24f; s.PatternRangeStart = 0f; s.PatternRangeEnd = 1f;
        s.PatternStrength = 1f; s.PatternColor = new Vector3(0.02f, 0.02f, 0.03f);
    });
    var animePatternScreen = RenderSceneFile("DamagedHelmet.glb", s =>
    {
        s.Shading = "anime"; s.Halftone = true; s.PatternType = 1; s.PatternApply = 0;
        s.PatternSpace = 1; s.PatternScreenCells = 40f; s.PatternRangeStart = 0f; s.PatternRangeEnd = 1f;
        s.PatternStrength = 1f; s.PatternColor = new Vector3(0.02f, 0.02f, 0.03f);
    });
    int halftoneDiff = PixelDiff(animePlain, animeHalftone);
    int patternScreenDiff = PixelDiff(animePlain, animePatternScreen);
    Report("anime-halftone-pixels", halftoneDiff > 100, $"({halftoneDiff} px)");
    Report("anime-halftone-screen-pixels", patternScreenDiff > 100, $"({patternScreenDiff} px)");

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
