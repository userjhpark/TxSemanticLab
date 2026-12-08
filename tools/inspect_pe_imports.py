"""Read ordinary/delay-load DLL imports from a local PE image without loading it."""
import argparse
import json
from pathlib import Path
import struct


def imports(path):
    data = Path(path).read_bytes()
    u16 = lambda offset: struct.unpack_from("<H", data, offset)[0]
    u32 = lambda offset: struct.unpack_from("<I", data, offset)[0]
    pe = u32(0x3C)
    if data[pe:pe + 4] != b"PE\0\0":
        raise ValueError("Not a PE image")
    optional = pe + 24
    plus = u16(optional) == 0x20B
    directories = optional + (112 if plus else 96)
    sections = optional + u16(pe + 20)
    image_base = struct.unpack_from("<Q" if plus else "<I", data, optional + (24 if plus else 28))[0]

    def file_offset(rva):
        for index in range(u16(pe + 6)):
            section = sections + 40 * index
            size, start, raw_size, raw = struct.unpack_from("<IIII", data, section + 8)
            if start <= rva < start + max(size, raw_size):
                return raw + rva - start
        raise ValueError(f"Unmapped RVA: {rva}")

    def name(rva):
        offset = file_offset(rva)
        return data[offset:data.index(b"\0", offset)].decode("ascii")

    result = {}
    for kind, entry, stride, name_field in [("imports", 1, 20, 12), ("delay_imports", 13, 32, 4)]:
        rva = u32(directories + entry * 8)
        names = []
        if rva:
            offset = file_offset(rva)
            while any(data[offset:offset + stride]):
                name_rva = u32(offset + name_field)
                if kind == "delay_imports" and not u32(offset) & 1:
                    name_rva -= image_base
                names.append(name(name_rva))
                offset += stride
        result[kind] = names
    return {"file": str(path), **result}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("images", nargs="+", type=Path)
    args = parser.parse_args()
    print(json.dumps([imports(path) for path in args.images], indent=2))
