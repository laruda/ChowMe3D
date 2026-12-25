<p align="center">
  <img src="src/Chowme/Assets/logo-512.png" width="160" alt="Chowme 3D logo">
</p>

<h1 align="center">Chowme 3D</h1>

<p align="center"><strong>Your 3D models, instantly.</strong><br>
A fast, native, offline 3D model viewer for Windows — built for anime characters, game assets and everyday 3D files.</p>

<p align="center">
  <a href="https://x.com/CruelBoxDevs">Follow on X</a> · Made by <strong>Richard A. Nuñez V.</strong>
</p>

---

![Chowme 3D showing a Fox model with the native interface](tests/captures/readme-hero.png)

## What is Chowme 3D?

Chowme 3D is a lightweight, native Windows application that opens 3D models and shows them the way they were meant to look — without game engines, browser tabs, project setup or shader compilation.

Drop a file on the window and it opens. Orbit with the mouse. Switch between PBR, Toon and Anime shading. Play animations, inspect shape keys, check face orientation, measure distances, compare two models side by side, change the view to Front, Back, Top or orthographic with one click, and take a screenshot. Everything runs locally on your computer, offline, with GPU acceleration through Direct3D 11.

It supports 21 formats, including **FBX, GLB/glTF, VRM, PMX (MikuMikuDance), OBJ, STL, PLY, DAE, 3DS, 3MF, USD/USDZ, MD2/MD3/MD5, VRML and DirectX X**.

### The pitch

You bought a 3D asset, downloaded a VRM avatar, or exported a character from Blender. You just want to see it — properly, quickly, now. Chowme 3D opens it in a clean space built for looking at models: native speed, faithful materials, anime-friendly shading, clear inspection tools, and zero ceremony.

No browser. No Electron. No account. No upload. No project file. No waiting for shaders to compile. Just your model, on your screen, as it should look.

## Why Chowme 3D exists

I searched the internet for a 3D viewer that could do what I actually wanted and needed — and I never found one.

I wanted to open anime models without jumping through hoops, extra settings or awkward workflows. I wanted to preview animations from assets I had bought without importing them into Unity, setting up shaders and waiting for compilations. I also wanted a clear, trustworthy look at a model to know how it would really appear, and to catch whether it was built correctly.

Many tools either did not guarantee how my models would look, buried everything under engine setup, or were not made for the kind of files I use every day. So I built the tool I always needed. Chowme 3D is that viewer — and now it is here.

## What Chowme 3D offers

### Open and inspect

- **21 model formats** in one viewer: `.fbx`, `.glb`, `.gltf`, `.vrm`, `.pmx`, `.obj`, `.stl`, `.ply`, `.dae`, `.3ds`, `.3mf`, `.usd`, `.usda`, `.usdc`, `.usdz`, `.md2`, `.md3`, `.md5mesh`, `.wrl`, `.vrml` and `.x`.
- **Drag and drop** files or whole folders; a folder browser lets you pick models inside a dropped folder.
- **Recent files** list for quick access.
- **Stats window** with model information and VRM-specific metadata (version, authors, license, allowed usage, humanoid bones, MToon materials).
- **Shape keys / morph targets**: sliders deform the model live.
- **Animations**: play, pause, scrub and step frame by frame, with an adjustable FPS cap and looping.
- **Hierarchy panel**: browse nodes and hide or show objects.

### Look and render

- **Three shading modes**: physically based **PBR**, stylized **Toon**, and **Anime** with outlines.
- **VRM MToon** support for anime avatars, plus double-sided rendering for models with flipped normals.
- **Shader tweaks**: toon cutoff, softness, shadow multiplier, rim light, anime highlight band, outline width and color, shade tint, emissive boost, PBR shadow strength, normal strength and specular scale.
- **Lighting**: Studio, Sunset, Ocean and Night presets; Unity, Unreal and Godot look presets; editable key, fill and rim lights.
- **HDR/EXR environments**: load Radiance `.hdr` or OpenEXR `.exr` images for lighting and reflections, with rotation and intensity controls.
- **Modern tone mapping**: ACES (Hill RRT+ODT), extended Reinhard, Khronos Neutral and **AgX**, with true sRGB input/output and exposure, contrast and saturation controls.
- **Post-processing**: bloom, vignette, chromatic aberration, film grain and sharpening.
- **Shadows** and a clean customizable background gradient.

### View and measure

- **Blender-style viewport gizmo**: click the X, Y or Z balls (positive or negative) to snap to an axis view; balls glow on hover.
- **View presets**: Front, Back, Left, Right, Top and Bottom, compatible with the **orthographic** camera.
- **Face Orientation overlay**: blue for front faces, red for back faces — spot flipped normals immediately.
- **Wireframe** with adjustable color and opacity.
- **Measurement tool** with a ruler in cm or ft, selectable ruler styles (plain line, ticks, dashed) and adjustable color.
- **Grid and shadows toggles**, presentation mode (full screen), and PNG screenshot capture.
- **Compare mode**: two models side by side, with optional synchronized cameras.

### Make it yours

- **13 color themes**: Default, Light, Darkness, Ocean, Sakura, Forest, Sunset, Nord, Dracula, Matrix, Mocha, Lavender and Cyberpunk.
- **Custom interface background** image behind the panels and toolbar.
- **Remappable keyboard shortcuts**, grouped by category in one place.
- **English and Spanish UI**, switchable instantly from the title bar.

## Rendering technologies

Chowme 3D is built as a native desktop application, not a wrapped web app.

| Layer | Technology |
|---|---|
| Application UI | **C# / .NET 10 / WPF** on Windows x64; **Avalonia 11.3** frontend for Linux x64 |
| Graphics API | **Veldrid 4.9** with **Direct3D 11** (current engine, default) or **Vulkan** — selectable in Settings on Windows; the Linux frontend uses Vulkan |
| Shaders | Custom shaders for PBR metallic-roughness, toon/anime shading with outlines, shadow mapping, HDR environment lighting, post-processing, face-orientation, wireframe, ruler and viewport gizmo overlays: **HLSL** compiled at runtime on Direct3D 11 and precompiled **SPIR-V** on Vulkan |
| Model loading | **AssimpNetter 6.0.6** (Assimp) plus custom loaders for **VRM**, **PMX**, **VRML**, **OpenUSD** (via the bundled `chowme-usd.exe` converter) and glTF content |
| Image and texture decoding | **SixLabors.ImageSharp 3.1.12** plus custom **Radiance HDR** and **OpenEXR** decoders |
| Packaging | Self-contained Windows x64 publish + **Inno Setup** installer (no administrator rights required) |

The renderer is a shared cross-platform pipeline: a real-time scene pass (Direct3D 11 or Vulkan) with shadow maps, environment lighting and material textures, followed by a full-screen post-processing pass (tone mapping, exposure, contrast, saturation, bloom, vignette, chromatic aberration, grain and sharpening). Overlays such as the ruler, axes and face-orientation view share the same GPU pipeline.

## Supported operating systems

- **Windows 10 x64** (version 1809 / build 17763 or later) and **Windows 11 x64**
- **Linux x64** (preview): Avalonia frontend with the Vulkan renderer. Open models, orbit/pan/zoom, animation playback, a collapsible scene hierarchy, mesh selection (from the hierarchy or by clicking the viewport, with a wireframe highlight), lighting, shading modes, environment presets, basic post-processing (bloom, vignette, chromatic aberration, grain, sharpen and lens flare) and PNG capture are available.

On Windows, choose **Settings → Graphics backend → Current (Direct3D 11)** or **Vulkan** and restart the app to switch. macOS is not supported.

## Hardware requirements

Chowme 3D is lightweight, but large models, 4K textures and high-resolution viewports benefit from a dedicated GPU.

| | Minimum | Recommended | High-end / heavy scenes |
|---|---|---|---|
| **OS** | Windows 10 1809+ or 11, x64 | Windows 10 22H2 / 11, x64 | Windows 11 x64 |
| **CPU** | 64-bit dual-core (x64) | 4-core x64 | 6-core or better |
| **RAM** | 4 GB | 8 GB | 16 GB or more |
| **GPU** | DirectX 11 capable GPU, Shader Model 5.0, 1 GB VRAM | Dedicated DirectX 11 GPU, 2 GB+ VRAM | Dedicated DX11 GPU, 4 GB+ VRAM |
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
```

The package includes `Chowme`, `chowme-3d.desktop`, `chowme.png` and the .NET runtime.

The output is `build\publish\` and `build\Chowme-Setup-1.0.0.exe`.

## Languages

- **Interface:** English and Spanish (switch with ES / EN in the title bar). Every label, dialog, settings tab and shortcut description is localized.
- **README:** English.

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
- **Game developers, modders and technical artists** checking models, normals, face orientation, materials and animations.
- **Buyers of 3D assets** who want to verify what they purchased before importing it into a project.
- **3D printing and CAD hobbyists** opening STL, OBJ, 3MF, PLY and other mesh files and measuring them.
- **Students, educators and hobbyists** who need a simple, dependable local 3D viewer.
- **Anyone** who has ever double-clicked a 3D file and wished it simply opened, looked right and let them look around.

## Updates and quality

Chowme 3D is actively developed, and I have many ideas that I want to implement in this software. More updates are coming soon, with improvements to every area: stability, performance, format support, rendering quality, shading, lighting, tools, interface and overall polish. Every section of the application will continue to receive improvements. Version 1.0.0 is the starting point, not the finish line.

Feedback, bug reports and feature requests are welcome. The goal is simple: a viewer that is fast, beautiful, dependable, and respectful of your time.

## Ambitions

I am ambitious about this project. Chowme 3D started because no existing viewer gave me the experience I wanted — and I intend to keep making it better: more formats, more rendering capabilities, better performance, deeper inspection tools, and eventually broader platform support. Every star, share, report and suggestion helps move it forward.

## Support the project

Chowme 3D is a passion project. If it saves you time or makes your 3D workflow better, you can support it by:

- **Starring the repository** on GitHub.
- **Sponsoring the project** to support ongoing development.
- **Sharing it** with artists, modders and developers who work with 3D assets.
- **Reporting bugs and suggesting features** — real use cases shape the roadmap.
- **Following [@CruelBoxDevs on X](https://x.com/CruelBoxDevs)** for updates.

### Found a bug or a problem?

Please report it! Open an issue on the GitHub Issues page and **include images or screenshots** that show the problem. If you can, also add the steps to reproduce it, the model or file format involved, your Windows version and your GPU model. Clear reports with pictures help me fix problems faster and improve the next updates.

Thank you for using Chowme 3D.

## License

Chowme 3D is released under the MIT License. See [LICENSE](LICENSE).

---

**Chowme 3D** · Version 1.0.0 · Project made by **Richard A. Nuñez V.** · [https://x.com/CruelBoxDevs](https://x.com/CruelBoxDevs)
