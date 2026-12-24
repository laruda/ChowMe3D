"""Chowme USD bridge.

Reads a USD stage with Pixar's OpenUSD Python API and writes a small JSON scene that
Chowme's native C# loader can consume. It is frozen into tools/chowme-usd.exe so the
installed application does not need Python.

Usage: chowme-usd.exe <input.usd|.usda|.usdc> <output.json>
"""
from __future__ import annotations

import json
import math
import os
import sys
from typing import Any

from pxr import Gf, Sdf, Usd, UsdGeom, UsdShade

TIME = Usd.TimeCode.Default()


def attr_value(attr):
    if not attr:
        return None
    value = attr.Get(TIME)
    if value is None:
        try:
            value = attr.Get(Usd.TimeCode(0))
        except Exception:
            value = None
    return value


def get_array(prim, names):
    for name in names:
        pv = UsdGeom.PrimvarsAPI(prim).GetPrimvar(name)
        if pv and pv.HasValue():
            vals = pv.Get()
            if vals is not None and len(vals) > 0:
                return vals, pv.GetInterpolation()
    return None, None


def flatten_matrix(m):
    """Gf.Matrix4d is row-major; row vectors are multiplied on the left in Chowme."""
    return [float(m[i][j]) for i in range(4) for j in range(4)]


def transform_point(m, p):
    x, y, z = float(p[0]), float(p[1]), float(p[2])
    return [
        x * m[0][0] + y * m[1][0] + z * m[2][0] + m[3][0],
        x * m[0][1] + y * m[1][1] + z * m[2][1] + m[3][1],
        x * m[0][2] + y * m[1][2] + z * m[2][2] + m[3][2],
    ]


def inverse_transpose_3x3(m):
    a, b, c = m[0][0], m[0][1], m[0][2]
    d, e, f = m[1][0], m[1][1], m[1][2]
    g, h, i = m[2][0], m[2][1], m[2][2]
    det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g)
    if abs(det) < 1e-20:
        return [[1, 0, 0], [0, 1, 0], [0, 0, 1]]
    inv = [
        [(e * i - f * h) / det, (c * h - b * i) / det, (b * f - c * e) / det],
        [(f * g - d * i) / det, (a * i - c * g) / det, (c * d - a * f) / det],
        [(d * h - e * g) / det, (b * g - a * h) / det, (a * e - b * d) / det],
    ]
    # inverse transpose
    return [[inv[0][0], inv[1][0], inv[2][0]],
            [inv[0][1], inv[1][1], inv[2][1]],
            [inv[0][2], inv[1][2], inv[2][2]]]


def transform_normal(nit, n):
    x, y, z = float(n[0]), float(n[1]), float(n[2])
    nx = x * nit[0][0] + y * nit[1][0] + z * nit[2][0]
    ny = x * nit[0][1] + y * nit[1][1] + z * nit[2][1]
    nz = x * nit[0][2] + y * nit[1][2] + z * nit[2][2]
    length = math.sqrt(nx * nx + ny * ny + nz * nz)
    if length < 1e-12 or not math.isfinite(length):
        return [0.0, 1.0, 0.0]
    return [nx / length, ny / length, nz / length]


def vec3(value, default):
    if value is None:
        return list(default)
    try:
        return [float(value[0]), float(value[1]), float(value[2])]
    except Exception:
        return list(default)


def scalar(value, default):
    if value is None:
        return float(default)
    try:
        v = float(value)
        return v if math.isfinite(v) else float(default)
    except Exception:
        return float(default)


def resolve_asset(asset, stage_dir):
    if asset is None:
        return None
    if isinstance(asset, Sdf.AssetPath):
        raw = asset.path or ""
        resolved = getattr(asset, "resolvedPath", "") or ""
    else:
        raw = str(asset)
        resolved = ""
    candidates = []
    for item in (resolved, raw):
        if not item:
            continue
        if os.path.isabs(item):
            candidates.append(item)
        else:
            candidates.append(os.path.join(stage_dir, item))
        candidates.append(os.path.join(stage_dir, os.path.basename(item)))
    for c in candidates:
        if c and os.path.isfile(c):
            return os.path.abspath(c)
    return None


def connected_texture(inp, stage_dir):
    """Returns (asset path or None, output name, source shader id) for a surface input."""
    try:
        if not inp or not inp.HasConnectedSource():
            return None, None, None
        cs = inp.GetConnectedSource()
        src_prim = cs[0].GetPrim() if hasattr(cs[0], "GetPrim") else None
        if not src_prim:
            return None, None, None
        shader = UsdShade.Shader(src_prim)
        shader_id = shader.GetIdAttr().Get()
        if shader_id == "UsdUVTexture":
            file_input = shader.GetInput("file")
            if file_input:
                val = file_input.Get(TIME)
                if val is None:
                    val = file_input.Get(Usd.TimeCode(0))
                return resolve_asset(val, stage_dir), cs[1], shader_id
        if shader_id == "UsdTransform2d":
            # Trace through a 2D transform node to the actual texture.
            src_in = shader.GetInput("in")
            if src_in and src_in.HasConnectedSource():
                cs2 = src_in.GetConnectedSource()
                p2 = cs2[0].GetPrim() if hasattr(cs2[0], "GetPrim") else None
                sh2 = UsdShade.Shader(p2) if p2 else None
                if sh2 and sh2.GetIdAttr().Get() == "UsdUVTexture":
                    fi = sh2.GetInput("file")
                    val = fi.Get(TIME) if fi else None
                    if val is None and fi:
                        val = fi.Get(Usd.TimeCode(0))
                    return resolve_asset(val, stage_dir), cs[1], "UsdUVTexture"
        return None, cs[1], shader_id
    except Exception:
        return None, None, None


def read_material(mat, stage_dir):
    result = {
        "name": mat.GetPrim().GetName(),
        "baseColor": [0.8, 0.8, 0.8, 1.0],
        "metallic": 0.0,
        "roughness": 0.5,
        "emissive": [0.0, 0.0, 0.0],
        "opacity": 1.0,
        "alphaMode": "OPAQUE",
        "alphaCutoff": 0.5,
        "doubleSided": False,
        "textures": {},
    }
    try:
        src = mat.ComputeSurfaceSource()
        shader = src[0] if isinstance(src, tuple) else src
        if not shader or not shader.GetPrim().IsValid():
            return result
        shader_id = shader.GetIdAttr().Get() or ""
        if shader_id and shader_id != "UsdPreviewSurface":
            # Still try: many exporters use UsdPreviewSurface; other networks fall back to defaults.
            pass
        inputs = {inp.GetBaseName(): inp for inp in shader.GetInputs()}
        tex: dict[str, str] = {}

        def texture_for(name):
            if name not in inputs:
                return None
            path, _out, shader_kind = connected_texture(inputs[name], stage_dir)
            return path if shader_kind else None

        base_tex = texture_for("diffuseColor")
        if base_tex:
            tex["baseColor"] = base_tex
            result["baseColor"] = [1.0, 1.0, 1.0, 1.0]
        else:
            result["baseColor"] = vec3(inputs["diffuseColor"].Get(TIME) if "diffuseColor" in inputs else None, (0.8, 0.8, 0.8)) + [1.0]

        result["metallic"] = max(0.0, min(1.0, scalar(inputs["metallic"].Get(TIME) if "metallic" in inputs else None, 0.0)))
        if texture_for("metallic"):
            tex["metallic"] = texture_for("metallic")
        result["roughness"] = max(0.03, min(1.0, scalar(inputs["roughness"].Get(TIME) if "roughness" in inputs else None, 0.5)))
        rough_tex = texture_for("roughness")
        if rough_tex:
            tex["roughness"] = rough_tex
        if "metallic" in tex and "roughness" in tex and tex["metallic"] == tex["roughness"]:
            tex["metalRough"] = tex["metallic"]
            tex.pop("metallic", None)
            tex.pop("roughness", None)

        result["emissive"] = vec3(inputs["emissiveColor"].Get(TIME) if "emissiveColor" in inputs else None, (0.0, 0.0, 0.0))
        emis_tex = texture_for("emissiveColor")
        if emis_tex:
            tex["emissive"] = emis_tex
        result["opacity"] = max(0.0, min(1.0, scalar(inputs["opacity"].Get(TIME) if "opacity" in inputs else None, 1.0)))
        if "opacityThreshold" in inputs:
            cutoff = scalar(inputs["opacityThreshold"].Get(TIME), 0.0)
            if cutoff > 0.0001:
                result["alphaMode"] = "MASK"
                result["alphaCutoff"] = max(0.001, min(1.0, cutoff))
        elif result["opacity"] < 0.999:
            result["alphaMode"] = "BLEND"
        normal_tex = texture_for("normal")
        if normal_tex:
            tex["normal"] = normal_tex
        occ_tex = texture_for("occlusion")
        if occ_tex:
            tex["occlusion"] = occ_tex
        result["textures"] = tex
    except Exception as exc:  # keep the geometry even when a material is unusual
        result["warning"] = str(exc)
    return result


def build_mesh_data(mesh, prim, xform, stage_dir, material_index, warnings, up_axis):
    points_attr = mesh.GetPointsAttr()
    counts_attr = mesh.GetFaceVertexCountsAttr()
    indices_attr = mesh.GetFaceVertexIndicesAttr()
    points = attr_value(points_attr)
    counts = attr_value(counts_attr)
    indices = attr_value(indices_attr)
    if points is None or counts is None or indices is None or len(points) == 0 or len(indices) == 0:
        return None

    points = list(points)
    counts = [int(c) for c in counts]
    indices = [int(i) for i in indices]
    if sum(counts) != len(indices):
        warnings.append(f"USD mesh {prim.GetPath()}: invalid faceVertexCounts, skipped.")
        return None

    normals = attr_value(mesh.GetNormalsAttr())
    normals = list(normals) if normals is not None else None
    normals_interp = mesh.GetNormalsInterpolation()
    uvs, uv_interp = get_array(prim, ("st", "UVMap", "uv", "Texture_Coords"))
    uvs = list(uvs) if uvs is not None else None

    orientation = (attr_value(mesh.GetOrientationAttr()) or "rightHanded")
    left_handed = str(orientation).lower() == "leftHanded"

    m = Gf.Matrix4d(xform)
    nit = inverse_transpose_3x3(m)
    world_points = [transform_point(m, p) for p in points]

    normals_local = normals

    def normal_at(interp, slot_index, point_index, face_index, corner_index):
        if not normals_local or len(normals_local) == 0:
            return None
        interp = str(interp or "vertex")
        if interp == "faceVarying" and slot_index < len(normals_local):
            n = normals_local[slot_index]
        elif interp in ("vertex", "varying") and point_index < len(normals_local):
            n = normals_local[point_index]
        elif interp == "uniform" and face_index < len(normals_local):
            n = normals_local[face_index]
        elif interp == "constant":
            n = normals_local[0]
        else:
            return None
        return transform_normal(nit, n)

    def uv_at(interp, slot_index, point_index, face_index, corner_index):
        if not uvs or len(uvs) == 0:
            return None
        interp = str(interp or "faceVarying")
        try:
            if interp == "faceVarying" and slot_index < len(uvs):
                u = uvs[slot_index]
            elif interp in ("vertex", "varying") and point_index < len(uvs):
                u = uvs[point_index]
            elif interp == "uniform" and face_index < len(uvs):
                u = uvs[face_index]
            elif interp == "constant":
                u = uvs[0]
            else:
                return None
            return [float(u[0]), 1.0 - float(u[1])]
        except Exception:
            return None

    verts: list[list[float]] = []
    vnormals: list[list[float]] = []
    vuvs: list[list[float]] = []
    has_any_normal = normals_local is not None and len(normals_local) > 0
    has_any_uv = uvs is not None and len(uvs) > 0
    vert_map: dict[tuple[int, int], int] = {}
    tris: list[int] = []

    slot = 0
    for face_index, count in enumerate(counts):
        if count < 3:
            slot += count
            continue
        face_slots = list(range(slot, slot + count))
        slot += count
        # Fan triangulation. Reverse winding for left-handed data.
        for k in range(1, count - 1):
            corner_slots = [face_slots[0], face_slots[k], face_slots[k + 1]]
            if left_handed:
                corner_slots = [corner_slots[0], corner_slots[2], corner_slots[1]]
            out_ids = []
            for corner_i, s in enumerate(corner_slots):
                pidx = indices[s]
                if pidx < 0 or pidx >= len(world_points):
                    out_ids = []
                    break
                key = (pidx, s)
                vid = vert_map.get(key)
                if vid is None:
                    vid = len(verts)
                    vert_map[key] = vid
                    verts.append(world_points[pidx])
                    n = normal_at(normals_interp, s, pidx, face_index, corner_i)
                    vnormals.append(n if n is not None else [0.0, 0.0, 0.0])
                    uv = uv_at(uv_interp, s, pidx, face_index, corner_i)
                    vuvs.append(uv if uv is not None else [0.0, 0.0])
                out_ids.append(vid)
            if len(out_ids) == 3 and len(set(out_ids)) == 3:
                tris.extend(out_ids)
        # Suppress unused variable warnings for has_any_* (kept for readability).
        _ = has_any_normal, has_any_uv

    if not tris:
        return None

    normals_out = []
    for n in vnormals:
        normals_out.extend(n) if any(abs(x) > 1e-12 for x in n) else normals_out.extend([0.0, 0.0, 0.0])
    # If no normals were authored, send null and let the C# loader compute smooth normals.
    normal_payload = normals_out if vnormals and all(any(abs(x) > 1e-12 for x in n) for n in vnormals) else None

    return {
        "name": str(prim.GetName() or "Mesh"),
        "path": str(prim.GetPath()),
        "positions": [float(c) for p in verts for c in p],
        "normals": normal_payload,
        "uvs": [float(c) for uv in vuvs for c in uv],
        "indices": tris,
        "material": material_index,
    }


def main():
    if len(sys.argv) < 3:
        print("usage: chowme-usd <input.usd|.usda|.usdc> <output.json>", file=sys.stderr)
        return 2
    input_path = os.path.abspath(sys.argv[1])
    output_path = os.path.abspath(sys.argv[2])
    if not os.path.isfile(input_path):
        print(f"USD input not found: {input_path}", file=sys.stderr)
        return 3

    stage = Usd.Stage.Open(input_path)
    if not stage:
        print(f"Could not open USD stage: {input_path}", file=sys.stderr)
        return 4

    stage_dir = os.path.dirname(input_path)
    up_axis = str(UsdGeom.GetStageUpAxis(stage) or "Y")
    warnings: list[str] = []
    materials: list[dict[str, Any]] = []
    material_map: dict[str, int] = {}
    meshes: list[dict[str, Any]] = []

    prims = []
    try:
        prims = list(stage.Traverse())
    except Exception:
        prims = [p for p in stage.Traverse()]

    for prim in prims:
        if not prim.IsA(UsdGeom.Mesh):
            continue
        mesh = UsdGeom.Mesh(prim)
        try:
            xform = UsdGeom.Xformable(prim).ComputeLocalToWorldTransform(TIME)
        except Exception:
            xform = Gf.Matrix4d(1.0)

        material_index = -1
        try:
            bound, _rel = UsdShade.MaterialBindingAPI(prim).ComputeBoundMaterial()
            umat = UsdShade.Material(bound) if bound else None
            if umat and umat.GetPrim().IsValid():
                key = str(umat.GetPath())
                if key not in material_map:
                    data = read_material(umat, stage_dir)
                    data["doubleSided"] = bool(attr_value(mesh.GetDoubleSidedAttr()) or False)
                    if data.get("warning"):
                        warnings.append(f"USD material {umat.GetPath()}: {data.pop('warning')}")
                    material_map[key] = len(materials)
                    materials.append(data)
                material_index = material_map[key]
        except Exception as exc:
            warnings.append(f"USD material binding on {prim.GetPath()}: {exc}")

        try:
            mesh_data = build_mesh_data(mesh, prim, xform, stage_dir, material_index, warnings, up_axis)
        except Exception as exc:
            warnings.append(f"USD mesh {prim.GetPath()} skipped: {exc}")
            mesh_data = None
        if mesh_data:
            meshes.append(mesh_data)

    if not meshes:
        print("The USD stage contains no renderable polygon meshes.", file=sys.stderr)
        return 5

    payload = {
        "generator": "chowme-usd 1.0",
        "upAxis": up_axis,
        "meshes": meshes,
        "materials": materials,
        "warnings": warnings,
    }
    os.makedirs(os.path.dirname(output_path), exist_ok=True)
    with open(output_path, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, separators=(",", ":"), allow_nan=False)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as exc:  # pragma: no cover
        print(f"Unexpected USD conversion error: {exc}", file=sys.stderr)
        sys.exit(1)
