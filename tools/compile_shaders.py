#!/usr/bin/env python3
"""Compile the HLSL shaders in src/Chowme.Rendering/Shaders.cs to SPIR-V.

Also writes shader_manifest.json next to the SPIR-V files. The manifest is the
single description of every compiled entry point: bindings (read back from the
SPIR-V binary, not from this script), byte hashes and UBO sizes. The C# side
validates it at startup so a desynchronised shader fails with a clear error
instead of breaking the pipeline silently.

Usage:
    python tools/compile_shaders.py

Requires DXC. The script uses the DXC executable from the Microsoft.Direct3D.DXC
NuGet package when it is present in the NuGet cache, or the path in the DXC
environment variable, or dxc from PATH.
"""
import hashlib
import json
import os
import pathlib
import re
import shutil
import struct
import subprocess
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
SHADERS_CS = ROOT / "src/Chowme.Rendering/Shaders.cs"
OUT_DIR = ROOT / "src/Chowme.Rendering/Shaders/Spirv"
MANIFEST_PATH = OUT_DIR / "shader_manifest.json"


def find_dxc():
    env = os.environ.get("DXC")
    if env and pathlib.Path(env).is_file():
        return pathlib.Path(env)
    nuget = pathlib.Path.home() / ".nuget/packages/microsoft.direct3d.dxc"
    candidates = sorted(nuget.glob("*/build/native/bin/x64/dxc.exe"))
    if not candidates:
        candidates = sorted(nuget.glob("*/build/native/bin/x64/dxc"))
    if candidates:
        return candidates[-1]
    found = shutil.which("dxc")
    if found:
        return pathlib.Path(found)
    raise SystemExit(
        "DXC not found. Restore the Microsoft.Direct3D.DXC NuGet package or set DXC=/path/to/dxc."
    )


def extract_shaders():
    source = SHADERS_CS.read_text(encoding="utf-8-sig")
    bodies = {}
    for match in re.finditer(r"public const string (\w+) =", source):
        name = match.group(1)
        start = source.index('"""', match.end()) + 3
        end = source.index('"""', start)
        bodies[name] = source[start:end]
    return bodies


# (binding, descriptor set) for every resource, matching the Veldrid ResourceLayouts.
PBR_MAP = {
    "SceneCB": (0, 0),
    "MaterialCB": (0, 1),
    "BaseColorTex": (1, 1), "NormalTex": (2, 1), "MetalRoughTex": (3, 1),
    "OcclusionTex": (4, 1), "EmissiveTex": (5, 1), "ShadowMap": (6, 1),
    "MatCapTex": (7, 1), "FaceTex": (8, 1),
    "PatternTex": (9, 1), "HeightTex": (10, 1),
    "EnvTex": (0, 2), "EnvSampler": (1, 2),
    "MatSampler": (11, 1), "ShadowSampler": (12, 1),
}
BG_MAP = {
    "SceneCB": (0, 0), "EnvTex": (0, 1), "EnvSampler": (1, 1),
    "BgImageTex": (0, 2), "BgImageSampler": (1, 2),
}
POST_MAP = {"SceneCB": (0, 0), "PostTex": (0, 1), "PostSampler": (1, 1), "FlareTex": (2, 1)}
SIMPLE_MAP = {"SceneCB": (0, 0)}
OUTLINE_MAP = {"SceneCB": (0, 0), "MaterialCB": (0, 1)}

MAPPINGS = {
    "PbrHlsl": PBR_MAP,
    "BackgroundHlsl": BG_MAP,
    "PostHlsl": POST_MAP,
    "OutlineHlsl": OUTLINE_MAP,
    "FaceOrientationHlsl": SIMPLE_MAP,
    "ShadowHlsl": SIMPLE_MAP,
    "OverlayHlsl": SIMPLE_MAP,
}


def inject_bindings(body, mapping):
    def repl_cbuffer(match):
        name = match.group(1)
        if name not in mapping:
            return match.group(0)
        binding, descriptor_set = mapping[name]
        return f"[[vk::binding({binding}, {descriptor_set})]] cbuffer {name} :"

    body = re.sub(r"cbuffer (\w+) :", repl_cbuffer, body)

    def repl_resource(match):
        head, name = match.group(1), match.group(2)
        if name not in mapping:
            return match.group(0)
        binding, descriptor_set = mapping[name]
        return f"[[vk::binding({binding}, {descriptor_set})]] {head} {name} :"

    return re.sub(
        r"^(\s*(?:Texture2D|Texture2DMS|SamplerState|StructuredBuffer(?:<\w+>)?|RWTexture2D(?:<\w+>)?)\s+)(\w+)\s*:",
        repl_resource,
        body,
        flags=re.M,
    )


# (HLSL group, output name, DXC profile, entry point, preprocessor definitions)
JOBS = [
    ("PbrHlsl", "pbr.VSMain", "vs_6_0", "VSMain", []),
    # The fragment entry is compiled three times from the same shared include;
    # each define keeps only its own shading code in the SPIR-V binary.
    ("PbrVariant", "pbr.PSMain", "ps_6_0", "PSMain", []),
    ("ToonVariant", "toon.PSMain", "ps_6_0", "PSMain", []),
    ("AnimeVariant", "anime.PSMain", "ps_6_0", "PSMain", []),
    ("PbrHlsl", "pbr.WirePS", "ps_6_0", "WirePS", []),
    ("PbrHlsl", "pbr.EmissivePS", "ps_6_0", "EmissivePS", []),
    ("PbrHlsl", "pbr.OnionPS", "ps_6_0", "OnionPS", []),
    ("FaceOrientationHlsl", "face.VS", "vs_6_0", "VS", []),
    ("FaceOrientationHlsl", "face.PS", "ps_6_0", "PS", []),
    ("OutlineHlsl", "outline.OutlineVS", "vs_6_0", "OutlineVS", []),
    ("OutlineHlsl", "outline.OutlinePS", "ps_6_0", "OutlinePS", []),
    ("ShadowHlsl", "shadow.ShadowVS", "vs_6_0", "ShadowVS", []),
    ("ShadowHlsl", "shadow.ShadowPS", "ps_6_0", "ShadowPS", []),
    ("BackgroundHlsl", "background.VS", "vs_6_0", "VS", []),
    ("BackgroundHlsl", "background.PS", "ps_6_0", "PS", []),
    ("PostHlsl", "post.VS", "vs_6_0", "VS", []),
    ("PostHlsl", "post.PS", "ps_6_0", "PS", []),
    ("OverlayHlsl", "overlay.VS", "vs_6_0", "VS", []),
    ("OverlayHlsl", "overlay.PS", "ps_6_0", "PS", []),
    # View-gizmo variant: same overlay HLSL, with the clip-space Y flip compiled in.
    ("OverlayHlsl", "overlay_flip.VS", "vs_6_0", "VS", ["CHOWME_FLIP_CLIP_Y=1"]),
]


def parse_cbuffer_sizes(bodies):
    """Returns {cbuffer name: byte size} for every cbuffer declared in the shaders.

    Only float4x4 and float4 members are used today; the size is computed from
    the declaration so changing the HLSL without updating the C# struct fails
    the startup contract check.
    """
    sizes = {}
    for body in bodies.values():
        for match in re.finditer(r"cbuffer (\w+)\s*:\s*register\([^)]*\)\s*\{(.*?)\};", body, re.S):
            name = match.group(1)
            total = 0
            for line in match.group(2).splitlines():
                line = line.split("//")[0].strip()
                if line.startswith("row_major "):
                    line = line[len("row_major "):].strip()
                if not line:
                    continue
                if line.startswith("float4x4"):
                    total += 64
                elif line.startswith("float4"):
                    total += 16
                elif line.startswith("float3"):
                    total += 16
                elif line.startswith("float2"):
                    total += 8
                elif line.startswith("float "):
                    total += 4
                elif line.startswith("int "):
                    total += 4
            # Some shaders (outline) declare a smaller subset of MaterialCB. The
            # full C# struct must cover the largest declaration; Vulkan/D3D allow
            # binding a larger buffer to a shorter cbuffer.
            sizes[name] = max(sizes.get(name, 0), total)
    return sizes


def binding_kind(name):
    if name.endswith("Sampler"):
        return "sampler"
    if name.endswith("CB"):
        return "uniformBuffer"
    return "texture"


def reflect_spirv(path):
    """Reads [[vk::binding]] / DescriptorSet decorations from a SPIR-V 1.0 binary.

    Reflecting the compiled bytecode instead of trusting the Python maps means a
    mismatch between the injected HLSL bindings and the C# ResourceLayouts is
    caught from the real artifact.
    """
    data = path.read_bytes()
    if len(data) < 20 or struct.unpack_from("<I", data, 0)[0] != 0x07230203:
        raise SystemExit(f"Invalid SPIR-V header: {path}")
    words = struct.unpack("<%dI" % (len(data) // 4), data)
    names = {}
    decorations = {}
    i = 5
    while i < len(words):
        word_count = words[i] >> 16
        opcode = words[i] & 0xFFFF
        if word_count == 0:
            break
        if opcode == 5:  # OpName
            target = words[i + 1]
            raw = data[(i + 2) * 4:(i + word_count) * 4]
            names[target] = raw.split(b"\0")[0].decode("utf-8", "replace")
        elif opcode == 71:  # OpDecorate
            target = words[i + 1]
            decoration = words[i + 2]
            if decoration in (33, 34, 29):  # Binding, DescriptorSet, BuiltIn
                decorations.setdefault(target, {})[decoration] = words[i + 3]
        i += word_count
    bindings = []
    for target, dec in decorations.items():
        if 33 not in dec or 34 not in dec:
            continue
        name = names.get(target, f"id_{target}")
        bindings.append({
            "set": dec[34],
            "binding": dec[33],
            "name": name,
            "kind": binding_kind(name),
        })
    bindings.sort(key=lambda b: (b["set"], b["binding"], b["name"]))
    return bindings


def main():
    dxc = find_dxc()
    bodies = extract_shaders()
    scene = bodies["SceneUniformHlsl"]
    OUT_DIR.mkdir(parents=True, exist_ok=True)

    # PbrHlsl is now composed from the shared material include and the shared passes;
    # there is no monolithic PBR/Toon/Anime fragment source in C# anymore.
    bodies["PbrHlsl"] = scene + bodies["MaterialCommonHlsl"] + bodies["PostPassesHlsl"]

    with tempfile.TemporaryDirectory(prefix="chowme-shaders-") as temp:
        temp_dir = pathlib.Path(temp)
        hlsl_paths = {}
        for group, mapping in MAPPINGS.items():
            body = bodies[group]
            if "cbuffer SceneCB" not in body:
                body = scene + body
            body = inject_bindings(body, mapping)
            path = temp_dir / f"{group}.hlsl"
            path.write_text(body, encoding="utf-8")
            hlsl_paths[group] = path

        # Common include for the three shading variants: bindings are injected once here,
        # and each variant file only defines its mode and includes this file.
        common_body = inject_bindings(scene + bodies["MaterialCommonHlsl"], PBR_MAP)
        common_path = temp_dir / "pbr_common.hlsl"
        common_path.write_text(common_body, encoding="utf-8")
        for group, define in (
            ("PbrVariant", "CHOWME_PBR"),
            ("ToonVariant", "CHOWME_TOON"),
            ("AnimeVariant", "CHOWME_ANIME"),
        ):
            variant_path = temp_dir / f"{group}.hlsl"
            variant_path.write_text(
                f"#define {define}\n#include \"pbr_common.hlsl\"\n" + bodies["PSHlsl"],
                encoding="utf-8",
            )
            hlsl_paths[group] = variant_path

        failed = 0
        for group, out_name, profile, entry, defines in JOBS:
            hlsl = hlsl_paths[group]
            if defines:
                variant = temp_dir / f"{out_name}.hlsl"
                prefix = "".join(f"#define {d}\n" for d in defines)
                variant.write_text(prefix + hlsl.read_text(encoding="utf-8"), encoding="utf-8")
                hlsl = variant
            out_path = OUT_DIR / f"{out_name}.spv"
            cmd = [
                str(dxc), "-spirv", "-fspv-target-env=vulkan1.0",
                "-I", str(temp_dir),
                "-T", profile, "-E", entry,
                "-Fo", str(out_path), str(hlsl),
            ]
            result = subprocess.run(cmd, capture_output=True, text=True)
            if result.returncode != 0:
                failed += 1
                print(f"FAIL {out_name}\n{result.stderr[:2000]}", file=sys.stderr)
            else:
                print(f"OK {out_name} ({out_path.stat().st_size} bytes)")
        if failed:
            raise SystemExit(f"{failed} shader(s) failed to compile")

    # Manifest: generated after a clean compile so a failed run never replaces it.
    variants = []
    for group, out_name, profile, entry, _ in JOBS:
        out_path = OUT_DIR / f"{out_name}.spv"
        data = out_path.read_bytes()
        variants.append({
            "id": out_name,
            "group": group,
            "stage": "vertex" if profile.startswith("vs_") else "fragment",
            "entry": entry,
            "profile": profile,
            "file": out_path.name,
            "sha256": hashlib.sha256(data).hexdigest(),
            "size": len(data),
            "bindings": reflect_spirv(out_path),
        })

    manifest = {
        "schemaVersion": 1,
        "target": {"vulkan": "1.0", "spirv": "1.0", "shaderModel": "6.0"},
        "sourceHash": hashlib.sha256(SHADERS_CS.read_bytes()).hexdigest(),
        "buffers": parse_cbuffer_sizes(bodies),
        "variants": variants,
    }
    MANIFEST_PATH.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Manifest: {MANIFEST_PATH.name} ({len(variants)} variants, buffers={manifest['buffers']})")
    print(f"Compiled {len(JOBS)} shaders into {OUT_DIR}")


if __name__ == "__main__":
    main()
