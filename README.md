<p align="center">
  <img src="src/Chowme/Assets/logo-512.png" width="160" alt="Chowme 3D logo">
</p>

<h1 align="center">Chowme 3D</h1>

<p align="center"><strong>Your 3D models, instantly.</strong><br>
A fast, native, offline 3D model viewer for Windows and Linux — built for anime characters, game assets and everyday 3D files.</p>

<p align="center"><strong>English</strong> · <a href="README.es.md">Español</a> · <a href="README.ja.md">日本語</a></p>

<p align="center">
  <a href="https://x.com/CruelBoxDevs">Follow on X</a> · Made by <strong>Richard A. Nuñez V.</strong>
</p>

[![Chowme 3D — Your 3d Models instantly](docs/assets/social.png)](https://github.com/laruda/ChowMe3D)

---

## What is Chowme 3D?

Chowme 3D is a lightweight, native desktop application that opens 3D models and shows them the way they were meant to look — without game engines, browser tabs, project setup or shader compilation.

Drop a file on the window and it opens. Orbit with the mouse. Switch between PBR, Toon and Anime shading. Play animations, inspect shape keys, check face orientation, measure distances, compare two models side by side, change the view to Front, Back, Top or orthographic with one click, and take a screenshot. Everything runs locally on your computer, offline, with GPU acceleration through Direct3D 11 on Windows and Vulkan on Linux.

It supports 21 formats, including **FBX, GLB/glTF, VRM, PMX (MikuMikuDance), OBJ, STL, PLY, DAE, 3DS, 3MF, USD/USDZ, MD2/MD3/MD5, VRML and DirectX X**.

### The pitch

You bought a 3D asset, downloaded a VRM avatar, or exported a character from Blender. You just want to see it — properly, quickly, now. Chowme 3D opens it in a clean space built for looking at models: native speed, faithful materials, anime-friendly shading, clear inspection tools, and zero ceremony.

No browser. No Electron. No account. No upload. No project file. No waiting for shaders to compile. Just your model, on your screen, as it should look.

## Why Chowme 3D exists

I searched the internet for a 3D viewer that could do what I actually wanted and needed — and I never found one.

I wanted to open anime models without jumping through hoops, extra settings or awkward workflows. I wanted to preview animations from assets I had bought without importing them into Unity, setting up shaders and waiting for compilations. I also wanted a clear, trustworthy look at a model to know how it would really appear, and to catch whether it was built correctly.

Many tools either did not guarantee how my models would look, buried everything under engine setup, or were not made for the kind of files I use every day. So I built the tool I always needed. Chowme 3D is that viewer — and now it is here.

## What's new in 1.2

- **Animation transfer (Yoink)**: copy humanoid animations from one model to another. Map bones by name or by skeleton shape, save and reuse mapping profiles, and compare source and target side by side with synchronized playback.
- **Preview**: play, pause and test each source animation on the target before adding it. Show source and target side by side, or hide the source, with both previews playing at the same time. Rename, remove, duplicate and reorder the added animations.
- **Export**: FBX, GLB and VRM with shape keys kept, frame range and 30/60 fps resampling, one file per animation, root motion split, LODs, colliders, packed textures and engine profiles for Unity, Unreal and Godot.
- **PMX models deform and move**: PMX skin weights (BDEF, SDEF and QDEF) are applied, so MikuMikuDance models follow retargeted humanoid animations, including A-pose arms, hands and fingers.
- **Presentation (Windows)**: transparent PNG screenshots, 360° GIF, 360° sprite sheet and MP4 video (turntable or current animation).
- **Model QA**: the Stats window checks bones, weights, normals, degenerate triangles and texture sizes, previews LOD1/LOD2 and exports a QA report as text or JSON.

## What Chowme 3D offers

### Onion skin for animation

<p align="center">
  <img src="docs/assets/onion-skin.webp" width="900" alt="Chowme 3D showing previous and next animation frames as coloured onion-skin ghosts">
</p>

<p align="center"><em>Onion skin in action: the current animation frame stays solid while previous and next frames appear as coloured ghost silhouettes.</em></p>

### Open and inspect

- **21 model formats** in one viewer: `.fbx`, `.glb`, `.gltf`, `.vrm`, `.pmx`, `.obj`, `.stl`, `.ply`, `.dae`, `.3ds`, `.3mf`, `.usd`, `.usda`, `.usdc`, `.usdz`, `.md2`, `.md3`, `.md5mesh`, `.wrl`, `.vrml` and `.x`.
- **Drag and drop** files or whole folders; a folder browser lets you pick models inside a dropped folder.
- **Recent files** list for quick access, plus **automatic reload when the model file changes**.
- **Hierarchy panel**: browse nodes and hide or show objects, with collapsible material groups and collapse/expand all controls.
- **Mesh selection**: select meshes from the hierarchy or by clicking them in the viewport, with a wireframe highlight.
- **Stats window** with model information and VRM-specific metadata (version, authors, license, allowed usage, humanoid bones, MToon materials).
- **Shape keys / morph targets**: sliders deform the model live.
- **Animations**: play, pause, scrub and step frame by frame, with an adjustable FPS cap and looping.
- **Onion skin**: show previous and next animation frames as coloured ghost silhouettes. Configure ghosts per side, time spacing (frames or seconds, up to 20 frames / 5 seconds), depth spacing, silhouette-only mode, a pinned reference pose, and whether ghosts appear only when paused or hide while looping.
- **History**: undo and redo material and shader edits for the current model.

### Look and render

- **Three shading modes**: physically based **PBR**, stylized **Toon**, and **Anime** with outlines.
- **VRM MToon** support for anime avatars, plus double-sided rendering for models with flipped normals.
- **Shader tweaks panel** (Model tab) with collapsible groups for **Common**, **Toon / Anime**, **Anime details**, **Halftone**, **Face shadow**, **PBR**, and a one-click **Reset tweaks**:
  - Toon cutoff, softness, shadow multiplier, rim light, highlight band, shade tint, rim colour, rim falloff and light mix, emissive boost.
  - Anime texture brightness, shadow softness, receive shadow, shadow edge (intensity, width, colour), three-shade second shadow (threshold, colour, smoothness), soft gradient (colour, intensity, range), hair highlight and hair colour, anime emissive colour and intensity, soft light, rim using light colour, alpha value.
  - Anime face shadow: face mode, UV scale, UV offsets and flip UV.
  - Halftone/pattern tinting: dots, lines or cross patterns, applied to shadow, second shadow or all; surface or screen space; maths or texture source; density, angle, size, range, softness, colour and strength.
  - MatCap: built-in **Neutral, Warm, Metal and Toon** spheres, or a custom MatCap map, with intensity, hue, rotation, multiply and shadow fade controls.
  - Anime effects: fresnel indicator and upgrade glow, each with colour and strength controls.
  - PBR tweaks: shadow strength, normal strength, specular scale, **Parallax** mapping (depth, min/max layers) and **Tessellation** (level and height).
- **Per-material and per-object shader overrides** through the Materials window, with copy/paste settings between materials, custom texture maps (base colour, normal, metal/rough, occlusion, emissive, MatCap, face shadow, pattern and height), and texture scale/tint controls.
- **Lighting**: Studio, Sunset, Ocean and Night presets; Unity, Unreal and Godot look presets; editable key, fill and rim lights.
- **HDR/EXR environments**: load Radiance `.hdr` or OpenEXR `.exr` images for lighting and reflections, with rotation, intensity and background controls.
- **Modern tone mapping**: ACES (Hill RRT+ODT), extended Reinhard, Khronos Neutral and **AgX**, with true sRGB input/output and exposure, contrast and saturation controls.
- **Post-processing**: bloom, vignette, chromatic aberration, film grain and sharpening.
- **Shadows**, **grid**, and a clean customizable background gradient.
- **Quality profiles**: Fast, Balanced, High and Custom, controlling shadows, tessellation level and texture compression (RGBA, BC7, BC7 HQ).

### View and measure

- **Blender-style viewport gizmo**: click the X, Y or Z balls (positive or negative) to snap to an axis view; balls glow on hover.
- **View presets**: Front, Back, Left, Right, Top and Bottom, compatible with the **orthographic** camera.
- **Face Orientation overlay**: blue for front faces, red for back faces — spot flipped normals immediately.
- **Wireframe** with adjustable color and opacity.
- **Measurement tool** with a ruler in cm or ft, selectable ruler styles (plain line, ticks, dashed) and adjustable color.
- **Grid and shadows toggles**, presentation mode (full screen), and PNG screenshot capture.
- **Compare A/B**: two models side by side, with optional synchronized cameras and animation playback. Switch between:
  - **A | B** side-by-side view.
  - **Curtain** overlay with a draggable divider.
  - **Difference** view that highlights differing pixels and shows the percentage that changed.
  - Export the current comparison as a PNG.

### Compare A/B with the curtain view

<p align="center">
  <img src="docs/assets/compare-curtain.png" width="800" alt="Chowme 3D compare A/B curtain view showing two models split by a draggable vertical divider">
</p>

<p align="center"><em>Compare A/B curtain view: drag the divider to reveal one model over the other.</em></p>

### Make it yours

- **13 color themes**: Default, Light, Darkness, Ocean, Sakura, Forest, Sunset, Nord, Dracula, Matrix, Mocha, Lavender and Cyberpunk.
- **Custom interface background** image behind the panels and toolbar.
- **Remappable keyboard shortcuts**, grouped by category in one place.
- **English, Spanish and Japanese UI**, switchable instantly from the title bar.
- **Collapsible inspector sections** so you can keep only the controls you need on screen.

## Rendering technologies

Chowme 3D is built as a native desktop application, not a wrapped web app.

| Layer | Technology |
|---|---|
| Application UI | **C# / .NET 10 / WPF** on Windows x64; **Avalonia 11.3** frontend for Linux x64 |
| Graphics API | **Veldrid 4.9** with **Direct3D 11** (current engine, default) or **Vulkan** — selectable in Settings on Windows; the Linux frontend uses Vulkan |
| Shaders | Custom shaders for PBR metallic-roughness, toon/anime shading with outlines, shadow mapping, HDR environment lighting, post-processing, face-orientation, wireframe, ruler and viewport gizmo overlays: **HLSL** compiled at runtime on Direct3D 11 and precompiled **SPIR-V** on Vulkan |
| Model loading | **AssimpNetter 6.0.6** (Assimp) plus custom loaders for **VRM**, **PMX**, **VRML**, **OpenUSD** (via the bundled `chowme-usd.exe` converter) and glTF content |
| Image and texture decoding | **SixLabors.ImageSharp 3.1.12** plus custom **Radiance HDR** and **OpenEXR** decoders |
| Packaging | Self-contained Windows x64 publish + **Inno Setup** installer (no administrator rights required); self-contained Linux x64 folder + per-user install script |

The renderer is a shared cross-platform pipeline: a real-time scene pass (Direct3D 11 or Vulkan) with shadow maps, environment lighting and material textures, followed by a full-screen post-processing pass (tone mapping, exposure, contrast, saturation, bloom, vignette, chromatic aberration, grain and sharpening). Overlays such as the ruler, axes and face-orientation view share the same GPU pipeline.

The Windows and Linux builds use the same shader source (`src/Chowme.Rendering/Shaders.cs`). The Vulkan SPIR-V files are generated from that source with a reproducible script, including the Y-flipped overlay variant used by the viewport gizmo:

```powershell
python tools/compile_shaders.py
```

## Supported operating systems

- **Windows 10 x64** (version 1809 / build 17763 or later) and **Windows 11 x64**
- **Linux x64 (preview, work in progress)**: Avalonia frontend with the Vulkan renderer. The interface now follows the Windows layout, with collapsible inspector sections, Scene/Model tabs, Materials, Effects, Stats and Shortcuts windows, the expanded Anime/Toon shader tweaks (including Halftone controls), Compare A/B, onion skin, quality profiles, mesh selection, the clickable viewport gizmo, face orientation and Anime outlines.

> **Linux still has pending fixes.** The Linux version is usable for testing, but some features are still missing, incomplete or have bugs compared to Windows. See [Known issues and pending Linux work](#known-issues-and-pending-linux-work).

On Windows, choose **Settings → Graphics backend → Current (Direct3D 11)** or **Vulkan** and restart the app to switch. macOS is not supported.

## Known issues and pending Linux work

The Linux build is an active preview and still needs work before it matches Windows. Known areas that are still being fixed or ported:

- The Linux interface is in Spanish, English and Japanese. Use the ES / EN / JA button in the title bar to switch; the app restarts and reopens the current model. Some dialog and edge-case texts may still be aligned with the Windows version.
- The Linux release tarball must be rebuilt after source changes. Use the commands in [For building from source](#for-building-from-source).
- The Linux release includes a `.deb` package built with `installer/linux/build-deb.sh` and a per-user `installer/linux/install.sh`. AppImage is not available yet.
- Some rendering and shader behaviours may differ from Windows, especially on WSLg / Mesa Dozen (Vulkan over Direct3D 12).
- Performance and compatibility can vary between Vulkan drivers and desktop environments.

If you find a problem on Linux, please report it with a screenshot, the model or file format, your distribution, your Vulkan driver/GPU and the steps to reproduce it.

## Hardware requirements

Chowme 3D is lightweight, but large models, 4K textures and high-resolution viewports benefit from a dedicated GPU.

| | Minimum | Recommended | High-end / heavy scenes |
|---|---|---|---|
| **OS** | Windows 10 1809+ or 11, x64; or Linux x64 with Vulkan | Windows 10 22H2 / 11, x64; or Linux x64 | Windows 11 x64; or Linux x64 |
| **CPU** | 64-bit dual-core (x64) | 4-core x64 | 6-core or better |
| **RAM** | 4 GB | 8 GB | 16 GB or more |
| **GPU** | DirectX 11 capable GPU / Vulkan-capable GPU, Shader Model 5.0, 1 GB VRAM | Dedicated DirectX 11 or Vulkan GPU, 2 GB+ VRAM | Dedicated GPU, 4 GB+ VRAM |
| **Storage** | ~200 MB free | SSD, ~250 MB free | SSD, room for large model libraries |
| **Display** | 1280 × 720 | 1920 × 1080 | 1440p or 4K |

**There is no hard maximum requirement.** Performance depends mainly on model complexity, texture resolution, environment maps and the number of animated objects. The Animation FPS limit (1–240, default 60) helps keep performance predictable on slower systems.

## Software requirements

### For end users

**Nothing extra needs to be installed.**

- The release is **self-contained** and includes the .NET runtime, on Windows and on Linux.
- DirectX 11 and the required system libraries ship with Windows 10/11; install your GPU vendor's current graphics driver.
- The Linux package does not need .NET 10 installed separately. It needs glibc 2.38+, an X11 desktop and a working Vulkan driver (`libvulkan1` plus your GPU driver, for example `mesa-vulkan-drivers`). WSLg works too.
- The Windows installer installs per user and does **not** require administrator rights.
- No web browser, Electron, Node.js, Python, Unity or Unreal is needed.
- No internet connection is required to view models.

### For building from source

- Windows 10/11 x64 or Linux x64
- **.NET 10 SDK**
- On Linux: glibc 2.38 or newer (for example Ubuntu 24.04+) and a working Vulkan loader and GPU driver (`libvulkan1` + your GPU driver, for example `mesa-vulkan-drivers`)
- **Inno Setup 6** (only to compile the `.exe` installer)
- Optional: Python 3 with Pillow (only to regenerate logo assets from `tools/logo-source.png`)
- Optional: Python 3 and DXC (Microsoft.Direct3D.DXC NuGet package) to regenerate the Vulkan SPIR-V shaders with `tools/compile_shaders.py`

```powershell
# Build and publish the self-contained Windows app
dotnet publish src/Chowme/Chowme.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false -o build/publish

# Compile the installer
ISCC.exe installer\Chowme.iss
```

```bash
# Publish the self-contained Linux frontend (no .NET 10 runtime needed)
dotnet publish src/Chowme.Linux/Chowme.Linux.csproj -c Release -r linux-x64 --self-contained true \
  -p:DebugType=none -p:DebugSymbols=false -o build/linux/Chowme-3D-linux-x64

# Run it (or launch chowme-3d.desktop from the package folder)
chmod +x build/linux/Chowme-3D-linux-x64/Chowme build/linux/Chowme-3D-linux-x64/chowme-3d.desktop
./build/linux/Chowme-3D-linux-x64/Chowme model.glb

# Install for the current user (applications menu entry and file types)
sh installer/linux/install.sh build/linux/Chowme-3D-linux-x64

# Remove the per-user installation
sh installer/linux/install.sh --uninstall

# Build a Debian package (.deb) from the published folder (needs dpkg-deb)
sh installer/linux/build-deb.sh build/linux/Chowme-3D-linux-x64 build/Chowme-3D-linux-x64.deb
```

The package includes `Chowme`, `chowme-3d.desktop`, `chowme.png` and the .NET runtime.

The output is `build\publish\` and `build\Chowme-Setup-1.2.0.exe`.

```powershell
# Optional: regenerate the Vulkan SPIR-V shaders from Shaders.cs
python tools/compile_shaders.py

# Run the test suite and golden-image render tests on Windows
dotnet run --project tests/Chowme.Tests -c Release -- --all-tests
dotnet run --project tests/Chowme.Tests -c Release -- --golden
```

## Languages

- **Interface:** English, Spanish and Japanese (switch with ES / EN / JA in the title bar). Every label, dialog, settings tab and shortcut description is localized.
- **README:** English, Spanish and Japanese (`README.md`, `README.es.md`, `README.ja.md`).

## Positioning vs. the competition

Chowme 3D is not trying to replace a full 3D creation suite. It is a dedicated, fast viewer for people who want to look at models, not build scenes in them.

| Tool | Best for | Where Chowme 3D differs |
|---|---|---|
| **Blender** | Full modeling, sculpting, animation, rendering and export | Blender is a complete DCC with a large install and many settings. Chowme 3D opens a model instantly, shows it faithfully, and offers focused inspection tools without project setup. |
| **MeshLab** | Mesh processing, cleanup, analysis and 3D printing workflows | MeshLab is technical and geometry-focused. Chowme 3D focuses on how a model looks, with PBR/toon/anime shading, VRM/PMX support and clean presentation. |
| **Windows 3D Viewer / Photos** | Basic built-in previews | Windows viewers have limited format coverage and limited control over anime materials, HDR environments, tone mapping and inspection overlays. |
| **Web 3D viewers** (glTF viewers, online viewers) | Quick sharing and embedding in browsers | Web viewers usually require uploading files or running a browser and have limited local workflows. Chowme 3D is native, offline, private and supports many formats beyond glTF. |
| **Unity / Unreal Engine** | Authoring, gameplay, engine-accurate previews | Engines are the right tool to build games, but they are heavy for a quick look and may require imports, materials and shader compilation. Chowme 3D gives anime avatars and purchased assets a direct path to the screen. |
| **VRoid Studio** | Creating VRM avatars | VRoid is an avatar creator, not a general model viewer. Chowme 3D inspects exported VRM files alongside FBX, PMX, glTF and many other formats. |

In short: **Blender for making, Chowme 3D for seeing.**

## Who is Chowme 3D for?

- **Anime and VRM creators** who want to preview avatars, MToon materials and shape keys without opening Unity.
- **MikuMikuDance (PMX) users** who need a fast, modern way to inspect models and motions.
- **Game developers, modders and technical artists** checking models, normals, face orientation, materials, animations and shader tweaks.
- **Buyers of 3D assets** who want to verify what they purchased before importing it into a project.
- **3D printing and CAD hobbyists** opening STL, OBJ, 3MF, PLY and other mesh files and measuring them.
- **Students, educators and hobbyists** who need a simple, dependable local 3D viewer.
- **Anyone** who has ever double-clicked a 3D file and wished it simply opened, looked right and let them look around.

## Updates and quality

Chowme 3D is actively developed, and I have many ideas that I want to implement in this software. More updates are coming soon, with improvements to every area: stability, performance, format support, rendering quality, shading, lighting, tools, interface and overall polish. Every section of the application will continue to receive improvements. Version 1.2.0 is the starting point, not the finish line.

Feedback, bug reports and feature requests are welcome. The goal is simple: a viewer that is fast, beautiful, dependable, and respectful of your time.

## Ambitions

I am ambitious about this project. Chowme 3D started because no existing viewer gave me the experience I wanted — and I intend to keep making it better: more formats, more rendering capabilities, better performance, deeper inspection tools, a Linux release that matches Windows, and eventually broader platform support. Every star, share, report and suggestion helps move it forward.

## Support the project

Chowme 3D is a passion project. If it saves you time or makes your 3D workflow better, you can support it by:

- **Starring the repository** on GitHub.
- **Sponsoring the project** to support ongoing development.
- **Sharing it** with artists, modders and developers who work with 3D assets.
- **Reporting bugs and suggesting features** — real use cases shape the roadmap.
- **Following [@CruelBoxDevs on X](https://x.com/CruelBoxDevs)** for updates.

### Crypto donations (Polygon PoS / POL)

If you would like to support development with crypto, you can send **USDC** or **USDT** on the **Polygon PoS (POL)** network:

| USDC (Polygon PoS / POL) | USDT (Polygon PoS / POL) |
|:---:|:---:|
| <img src="docs/assets/donate-usdc.png" width="220" alt="USDC Polygon PoS QR code"> | <img src="docs/assets/donate-usdt.png" width="220" alt="USDT Polygon PoS QR code"> |
| `0x1b68057e561b096b2e2d7b3786b0681e8808d525` | `0x78d2716eee6113dbd8426fb8b36381d06b2b153e` |

- **USDC — Polygon PoS (POL):** `0x1b68057e561b096b2e2d7b3786b0681e8808d525`
- **USDT — Polygon PoS (POL):** `0x78d2716eee6113dbd8426fb8b36381d06b2b153e`

> **Important:** send only on the **Polygon PoS (POL)** network. Transfers sent on another network or token may be lost. Always double-check the address and network in your wallet before sending.

### Found a bug or a problem?

Please report it! Open an issue on the GitHub Issues page and **include images or screenshots** that show the problem. If you can, also add the steps to reproduce it, the model or file format involved, your Windows or Linux version, and your GPU model. For Linux, please also mention your Vulkan driver and desktop environment (for example WSLg, X11, Mesa or NVIDIA). Clear reports with pictures help me fix problems faster and improve the next updates.

Thank you for using Chowme 3D.

## License

Chowme 3D is released under the MIT License. See [LICENSE](LICENSE).

---

**Chowme 3D** · Version 1.2.0 · Project made by **Richard A. Nuñez V.** · [https://x.com/CruelBoxDevs](https://x.com/CruelBoxDevs)

<p align="center">Vibe coded with the heart ❤️</p>
