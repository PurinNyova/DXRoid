"""Add OpenGL ES 3.0 programs (platform 9, GpuProgramType 4) to the Shader objects of retargeted data copies.

Derived from maimai-linux tools/patch_game.py (LGPL-2.1, see THIRD_PARTY_NOTICES.md): same DXBC -> SPIR-V ->
GLSL pipeline and constant-buffer flattening, retargeted from desktop GLSL 330 to GLSL ES 3.00.

usage: uv run --with UnityPy --with lz4 python tools/inject_gles3_shaders.py <Data dir> [tools dir]
Edits <Data dir> in place (run tools/retarget_data.py first; never point it at the game folder).
Needs dxbc2spv.exe, spirv-cross.exe and glslangValidator.exe in [tools dir] (default work/tools).
"""
import os, pathlib, re, struct, subprocess, sys, tempfile
from concurrent.futures import ThreadPoolExecutor

import lz4.block
import UnityPy

D3D11, GLES3PLUS, GPU_GLES3 = 4, 9, 4
FILES = ["Resources/unity_builtin_extra", "globalgamemanagers.assets", "resources.assets"]
HEADER = "#version 300 es\n"
PRECISION = "precision highp float;\nprecision highp int;\n"  # same precision in both stages avoids uniform link errors
TMP = pathlib.Path(tempfile.gettempdir()) / "maimai-port-shaders"


def parse_isgn(dxbc: bytes) -> dict:
    pos = dxbc.find(b"ISGN")
    if pos < 0:
        return {}
    n = struct.unpack_from("<I", dxbc, pos + 8)[0]
    out = {}
    for i in range(n):
        name_off, sem_idx, _, _, reg = struct.unpack_from("<IIIII", dxbc, pos + 16 + i * 24)
        s = pos + 8 + name_off
        out[reg] = f"in_{dxbc[s:dxbc.index(b'\0', s)].decode()}{sem_idx}"
    return out


def run(cmd):
    p = subprocess.run(cmd, capture_output=True, text=True)
    return p.returncode, p.stdout, (p.stderr or p.stdout)


def to_glsl(tools, key, dxbc):
    d, s = TMP / f"{key}.dxbc", TMP / f"{key}.spv"
    d.write_bytes(dxbc)
    if run([str(tools / "dxbc2spv.exe"), str(d), str(s)])[0]:
        return None
    rc, out, _ = run([str(tools / "spirv-cross.exe"), str(s), "--es", "--version", "300", "--glsl-emit-ubo-as-plain-uniforms"])
    return None if rc else out


def postprocess(code, sp, name_map, is_vert, dxbc, shader_name):
    exts = [l for l in code.splitlines() if l.startswith("#extension")]
    code = "\n".join(l for l in code.splitlines() if not l.startswith(("#version", "#extension", "precision ")))

    if sp is not None:
        for t in sp.m_TextureParams:
            code = re.sub(rf"\bSPIRV_Cross_Combinedt{t.m_Index}s[0-9]+\b", name_map.get(t.m_NameIndex, f"_Tex{t.m_Index}"), code)
    code = re.sub(r"\bSPIRV_Cross_Combinedt0s[0-9]+\b", "_MainTex", code)

    if not is_vert and ("TextMesh" in shader_name or "Distance" in shader_name):
        code = re.sub(r"texture\(_FaceTex,\s*[^)]+\)", "vec4(1.0)", code)
        code = re.sub(r"texture\(_OutlineTex,\s*[^)]+\)", "vec4(1.0)", code)
    if is_vert:
        code = re.sub(r"inversesqrt\((r[0-9]+\.w)\)", r"inversesqrt(max(\1, 0.00001))", code)
        code = code.replace("vec3(0.5, 0.5, -0.5)", "vec3(0.5, 0.5, 0.5)")  # D3D ComputeScreenPos y-flip

    # Flatten cbuffers: spirv-cross plain-uniform structs -> local vec4 arrays filled from Unity's named uniforms.
    q = r"(?:(?:highp|mediump|lowp)\s+)?"
    cb_sizes = {}
    for m in re.finditer(rf"struct\s+cb([0-9]+)_struct(?:_[0-9]+)?\s*\{{\s*{q}vec4\s+_m0\[([0-9]+)\];\s*\}};\s*uniform\s+cb\1_struct(?:_[0-9]+)?\s+cb\1_[0-9]+;", code):
        cb_sizes[int(m.group(1))] = max(cb_sizes.get(int(m.group(1)), 0), int(m.group(2)))
    code = re.sub(r"struct\s+cb[0-9]+_struct(?:_[0-9]+)?\s*\{[^}]*\};", "", code)
    code = re.sub(r"uniform\s+cb[0-9]+_struct(?:_[0-9]+)?\s+cb[0-9]+_[0-9]+;", "", code)
    code = re.sub(r"\bcb([0-9]+)_([0-9]+)\._m0\b", r"cb\1_\2_m0", code)

    decls, declared, pack = [], set(), []
    if sp is not None:
        for i, cb in enumerate(sp.m_ConstantBuffers):
            var = f"cb{i}_{i}_m0"
            cb_sizes[i] = max(cb_sizes.get(i, 0), cb.m_Size // 16)
            for m in cb.m_MatrixParams:
                full = f"hlslcc_mtx{m.m_RowCount}x4{name_map.get(m.m_NameIndex, f'mtx_{m.m_NameIndex}')}"
                if full not in declared:
                    decls.append(f"uniform highp vec4 {full}[{m.m_RowCount}];"); declared.add(full)
                for r in range(m.m_RowCount):
                    pack.append(f"    {var}[{m.m_Index // 16 + r}] = {full}[{r}];")
            for v in cb.m_VectorParams:
                name, dim = name_map.get(v.m_NameIndex, f"vec_{v.m_NameIndex}"), getattr(v, "m_Dim", 4)
                is_int = getattr(v, "m_Type", 0) == 1
                ty = ("int" if dim == 1 else f"ivec{dim}") if is_int else ("float" if dim == 1 else f"vec{dim}")
                if name not in declared:
                    decls.append(f"uniform highp {ty} {name};"); declared.add(name)
                val = f"intBitsToFloat({name})" if is_int else name
                vec, comp = v.m_Index // 16, (v.m_Index % 16) // 4
                swz = "xyzw"[comp:comp + dim]
                pack.append(f"    {var}[{vec}].{swz} = {val};" if dim < 4 else f"    {var}[{vec}] = {val};")
    arrays = [f"highp vec4 cb{n}_{n}_m0[{s}];" for n, s in cb_sizes.items()]
    code = "void init_cb() {\n" + "\n".join(pack) + "\n}\n" + code
    code = re.sub(r"\bvoid\s+main\s*\(\s*\)\s*\{", "void main() {\n    init_cb();", code)

    # Unity binds attributes by hlslcc names (in_POSITION0...) and links varyings by name.
    if is_vert:
        for reg, name in parse_isgn(dxbc).items():
            code = re.sub(rf"\bv{reg}\b", name, code)
        code = re.sub(r"\bv([0-9]+)\b", r"in_ATTR\1", code)
        code = re.sub(r"layout\(location\s*=\s*[0-9]+\)\s*in\b", "in", code)
        code = re.sub(r"\bo([0-9]+)\b", r"vary_\1", code)
    else:
        code = re.sub(r"\bv([0-9]+)\b", r"vary_\1", code)
        code = re.sub(r"\bo([0-9]+)\b", r"SV_Target\1", code)  # keep layout(location): ES needs it with MRT

    body = "\n".join(decls) + "\n" + "\n".join(arrays) + "\n" + code
    return HEADER + "".join(e + "\n" for e in exts) + PRECISION + body.strip() + "\n"


def validate(tools, key, src, is_vert):
    f = TMP / f"{key}.{'vert' if is_vert else 'frag'}"
    f.write_text(src, encoding="utf-8")
    rc, _, err = run([str(tools / "glslangValidator.exe"), str(f)])
    return None if rc == 0 else (err.strip().splitlines() or ["?"])[-2:]


def pack_subprogram(glsl):
    if not glsl:
        return struct.pack("<8I", 201802150, GPU_GLES3, 0, 0, 0, 0, 0, 0) + struct.pack("<4I", 0, 0, 0, 0)
    b = glsl.encode("utf-8")
    return struct.pack("<8I", 201802150, GPU_GLES3, 0, 0, 0, 0, 0, len(b)) + b + b"\0" * (-len(b) % 4) + struct.pack("<4I", 0, 0, 0, 0)


def convert_shader(tools, tag, data, pool, stats):
    plats = [getattr(p, "value", p) for p in data.platforms]
    assert GLES3PLUS not in plats, f"{tag}: already has GLES3 programs; rerun tools/retarget_data.py first"
    i = plats.index(D3D11)
    blob = bytes(data.compressedBlob)
    decomp = lz4.block.decompress(blob[data.offsets[i]:data.offsets[i] + data.compressedLengths[i]],
                                  uncompressed_size=data.decompressedLengths[i])
    pf = data.m_ParsedForm
    name = pf.m_Name
    vert, info, variants = set(), {}, []
    for sub in pf.m_SubShaders:
        for p in sub.m_Passes:
            nm = {idx: n for n, idx in p.m_NameIndices}
            vs = p.progVertex.m_SubPrograms if p.progVertex else []
            fs = p.progFragment.m_SubPrograms if p.progFragment else []
            for s in vs: vert.add(s.m_BlobIndex); info[s.m_BlobIndex] = (nm, s)
            for s in fs: info[s.m_BlobIndex] = (nm, s)
            for k, v in enumerate(vs):
                kw = set(v.m_KeywordIndices)
                m = next((f.m_BlobIndex for f in fs if set(f.m_KeywordIndices) == kw), None)
                if m is None: m = next((f.m_BlobIndex for f in fs if set(f.m_KeywordIndices) <= kw), None)
                if m is None and fs: m = fs[k % len(fs)].m_BlobIndex
                variants.append((v, v.m_BlobIndex, m))

    n = struct.unpack_from("<I", decomp, 0)[0]
    dxbc = {}
    for s in range(n):
        off, ln = struct.unpack_from("<II", decomp, 4 + s * 8)
        e = decomp[off:off + ln]
        p = e.find(b"DXBC")
        if p >= 0:
            dxbc[s] = e[p:p + struct.unpack_from("<I", e, p + 24)[0]]

    def job(s):
        key = f"{re.sub(r'[^A-Za-z0-9]+', '_', tag)}_{s}"
        is_vert = s in vert
        nm, sp = info.get(s, ({}, None))
        g = to_glsl(tools, key, dxbc[s])
        if g is None:
            return s, None, "convert"
        g = postprocess(g, sp, nm, is_vert, dxbc[s], name)
        err = validate(tools, key, g, is_vert)
        return s, g, err

    glsl = {}
    for s, g, err in pool.map(job, sorted(dxbc)):
        if err is None:
            glsl[s] = g; stats["ok"] += 1
        else:
            stats["fail"].append(f"{name} blob {s}: {err}")

    # GLES stores both stages together. D3D variants can share just the vertex stage.
    empty = pack_subprogram(None)
    entries = [empty] * n
    pairs = {}
    for variant, vs, fs in variants:
        if (vs, fs) not in pairs:
            v, f = glsl.get(vs, ""), glsl.get(fs, "")
            entry = pack_subprogram(f"#ifdef VERTEX\n{v}#endif\n#ifdef FRAGMENT\n{f}#endif\n")
            if entries[vs] is empty:
                index = vs
                entries[index] = entry
            else:
                index = len(entries)
                entries.append(entry)
            pairs[vs, fs] = index
        variant.m_BlobIndex = pairs[vs, fs]
    assert len(set(pairs.values())) == len(pairs)
    assert all(v.m_BlobIndex == pairs[vs, fs] for v, vs, fs in variants)
    table = bytearray(struct.pack("<I", len(entries)))
    cur = 4 + 8 * len(entries)
    for e in entries:
        table += struct.pack("<II", cur, len(e)); cur += len(e)
    raw = bytes(table + b"".join(entries))
    comp = lz4.block.compress(raw, mode="high_compression", store_size=False)

    data.platforms.append(GLES3PLUS)
    data.offsets.append(len(data.compressedBlob))
    data.compressedLengths.append(len(comp))
    data.decompressedLengths.append(len(raw))
    data.compressedBlob.extend(comp)
    for sub in pf.m_SubShaders:
        for p in sub.m_Passes:
            for prog in (p.progVertex, p.progFragment):
                for s in (prog.m_SubPrograms if prog else []):
                    s.m_GpuProgramType = GPU_GLES3
    data.save()


def main():
    out = pathlib.Path(sys.argv[1]).resolve()
    tools = pathlib.Path(sys.argv[2] if len(sys.argv) > 2 else pathlib.Path(__file__).parent.parent / "work" / "tools").resolve()
    assert "Package" not in out.parts, "refusing to edit the game folder"
    TMP.mkdir(parents=True, exist_ok=True)
    stats = {"ok": 0, "fail": []}
    with ThreadPoolExecutor(os.cpu_count()) as pool:
        for rel in FILES:
            path = out / rel
            env = UnityPy.load(path.read_bytes())
            sf = next(iter(env.files.values()))
            assert sf.target_platform == 13, f"{rel}: not retargeted to Android"
            count = 0
            for obj in env.objects:
                if obj.type.name != "Shader":
                    continue
                data = obj.read()
                if D3D11 not in [getattr(p, "value", p) for p in data.platforms]:
                    continue
                convert_shader(tools, f"{rel}_{obj.path_id}", data, pool, stats)
                count += 1
            path.write_bytes(sf.save())
            check = UnityPy.load(str(path))
            n9 = sum(1 for o in check.objects if o.type.name == "Shader" and GLES3PLUS in [getattr(p, "value", p) for p in o.read().platforms])
            assert n9 == count, f"{rel}: wrote {count} shaders, re-read {n9} with GLES3"
            print(f"{rel}: {count} shaders injected", flush=True)
    print(f"subprograms ok: {stats['ok']}, failed: {len(stats['fail'])}")
    for f in stats["fail"]:
        print("  FAIL", f)


if __name__ == "__main__":
    main()
