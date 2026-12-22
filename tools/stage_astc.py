# /// script
# requires-python = ">=3.10"
# dependencies = ["UnityPy==1.25.4", "astc-encoder-py==0.1.12", "texture2ddecoder==1.0.6"]
# ///
"""Convert BC7 to ASTC RGBA 4x4 only in assemble_apk's disposable staging copy."""
from concurrent.futures import ProcessPoolExecutor
from functools import lru_cache
from pathlib import Path
import struct

import astc_encoder as astc
from PIL import Image
import texture2ddecoder
import UnityPy
from UnityPy.enums import TextureFormat as TF

DATA = Path(__file__).resolve().parents[1] / 'work/apk/stage/assets/bin/Data'


@lru_cache(maxsize=1)
def encoder():
    # Encode the stored channel values directly. Unity retains the original color space.
    return astc.ASTCContext(astc.ASTCConfig(astc.ASTCProfile.LDR, 4, 4, block_z=1,
                            quality=astc.ASTCQualityPreset.FAST, flags=astc.ASTCConfigFlags.USE_DECODE_UNORM8))


def encode(job):
    width, height, levels, source = job
    output = bytearray()
    # Both formats use 16 bytes per 4x4 block, including partial edge blocks.
    for _ in range(levels):
        size = ((width + 3) // 4) * ((height + 3) // 4) * 16
        block = source[len(output):len(output) + size]
        if len(block) != size:
            raise ValueError('Truncated BC7 mip level')
        pixels = texture2ddecoder.decode_bc7(block, width, height)
        rgba = Image.frombytes('RGBA', (width, height), pixels, 'raw', 'BGRA').tobytes()
        image = astc.ASTCImage(astc.ASTCType.U8, width, height, 1, rgba)
        encoded = encoder().compress(image, astc.ASTCSwizzle.from_str('RGBA'))
        if len(encoded) != size:
            raise ValueError('Unexpected ASTC mip size')
        output.extend(encoded)
        width, height = max(1, width // 2), max(1, height // 2)
    if len(output) != len(source):
        raise ValueError('Unexpected BC7 mip chain size')
    return output


def convert(path, pool):
    assets = bytearray(path.read_bytes())
    stream = path.with_suffix('.assets.resS')
    jobs, offsets = [], []
    with stream.open('r+b') as data:
        for obj in UnityPy.load(bytes(assets)).objects:
            if obj.type.name != 'Texture2D':
                continue
            t = obj.read()
            if t.m_TextureFormat != TF.BC7:
                continue
            s = t.m_StreamData
            if s.path != stream.name or t.m_ImageCount != 1 or s.size != t.m_CompleteImageSize:
                raise ValueError(f'Unsupported texture layout: {obj.path_id}')
            # Locate the serialized format field without rewriting other Unity objects.
            header = struct.pack('<5i', t.m_Width, t.m_Height, s.size, TF.BC7, t.m_MipCount)
            raw = obj.get_raw_data()
            if raw.count(header) != 1:
                raise ValueError(f'Unexpected texture header: {obj.path_id}')
            struct.pack_into('<i', assets, obj.byte_start + raw.index(header) + 12, TF.ASTC_RGBA_4x4)
            offsets.append(s.offset)
            data.seek(s.offset)
            jobs.append((t.m_Width, t.m_Height, t.m_MipCount, data.read(s.size)))
        if not jobs or len(set(offsets)) != len(jobs):
            raise ValueError('Expected distinct BC7 texture streams')
        for offset, result in zip(offsets, pool.map(encode, jobs, chunksize=8)):
            data.seek(offset)
            data.write(result)
    path.write_bytes(assets)
    print(f'{path.name}: converted {len(jobs)} BC7 textures to ASTC 4x4')


if __name__ == '__main__':
    # A non-square mip chain catches channel swaps, alpha loss and partial block errors.
    sample = bytes.fromhex('c0ffeeffdeadbeef0011223344556677') * 3
    test = encode((3, 7, 2, sample))
    decoded = texture2ddecoder.decode_astc(bytes(test[32:]), 1, 3, 4, 4)
    assert max(abs(a - b) for a, b in zip(decoded, texture2ddecoder.decode_bc7(sample[32:], 1, 3))) < 8
    with ProcessPoolExecutor(max_workers=8) as pool:
        for name in ('resources.assets', 'sharedassets0.assets'):
            convert(DATA / name, pool)
