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
