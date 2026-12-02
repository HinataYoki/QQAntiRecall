#!/usr/bin/env python3
"""Add an LC_LOAD_DYLIB command to an Intel macOS Mach-O bundle."""

from __future__ import annotations

import argparse
import struct
import sys
from pathlib import Path


MH_MAGIC_64 = 0xFEEDFACF
LC_SEGMENT_64 = 0x19
LC_LOAD_DYLIB = 0x0C
CPU_TYPE_X86_64 = 0x01000007
HEADER_SIZE = 32


def align(value: int, alignment: int = 8) -> int:
    return (value + alignment - 1) & ~(alignment - 1)


def read_u32(data: bytes, offset: int) -> int:
    return struct.unpack_from("<I", data, offset)[0]


def read_load_commands(data: bytes) -> tuple[int, int, int]:
    if len(data) < HEADER_SIZE:
        raise ValueError("file is too small to be a Mach-O image")

    magic, cpu_type = struct.unpack_from("<II", data, 0)
    if magic != MH_MAGIC_64:
        raise ValueError(f"expected a 64-bit Mach-O image, found magic 0x{magic:08x}")
    if cpu_type != CPU_TYPE_X86_64:
        raise ValueError(f"expected x86_64, found CPU type 0x{cpu_type:08x}")

    command_count, command_bytes = struct.unpack_from("<II", data, 16)
    command_end = HEADER_SIZE + command_bytes
    if command_end > len(data):
        raise ValueError("load commands extend past the end of the file")
    return command_count, command_bytes, command_end


def find_first_section_offset(data: bytes, command_end: int) -> int:
    command_count, _, _ = read_load_commands(data)
    offset = HEADER_SIZE
    first_section_offset = None
    for _ in range(command_count):
        command, command_size = struct.unpack_from("<II", data, offset)
        if command_size < 8 or offset + command_size > command_end:
            raise ValueError("invalid load command size")

        if command == LC_SEGMENT_64:
            section_count = read_u32(data, offset + 64)
            section_offset = offset + 72
            for _ in range(section_count):
                file_offset = read_u32(data, section_offset + 48)
                file_size = struct.unpack_from("<Q", data, section_offset + 40)[0]
                if file_offset != 0 and file_size != 0:
                    if first_section_offset is None or file_offset < first_section_offset:
                        first_section_offset = file_offset
                section_offset += 80

        offset += command_size

    if offset != command_end:
        raise ValueError("load command table does not match its declared size")
    if first_section_offset is None:
        raise ValueError("could not find a file-backed section")
    return first_section_offset


def existing_dylibs(data: bytes) -> set[str]:
    command_count, _, _ = read_load_commands(data)
    offset = HEADER_SIZE
    values = set()
    for _ in range(command_count):
        command, command_size = struct.unpack_from("<II", data, offset)
        if command in (0x0C, 0x18, 0x1F, 0x20, 0x8000001F, 0x80000023):
            name_offset = read_u32(data, offset + 8)
            name_start = offset + name_offset
            name_end = data.index(b"\0", name_start, offset + command_size)
            values.add(data[name_start:name_end].decode("utf-8", "replace"))
        offset += command_size
    return values


def build_load_command(install_name: str) -> bytes:
    encoded = install_name.encode("utf-8") + b"\0"
    command_size = align(24 + len(encoded))
    command = bytearray(command_size)
    struct.pack_into("<IIIIII", command, 0, LC_LOAD_DYLIB, command_size, 24, 2, 0, 0)
    command[24 : 24 + len(encoded)] = encoded
    return bytes(command)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("binary", type=Path)
    parser.add_argument(
        "--install-name",
        default="@loader_path/QQARHook.dylib",
        help="dylib path stored in LC_LOAD_DYLIB",
    )
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()

    data = bytearray(args.binary.read_bytes())
    command_count, command_bytes, command_end = read_load_commands(data)
    first_section_offset = find_first_section_offset(data, command_end)
    command = build_load_command(args.install_name)

    if args.install_name in existing_dylibs(data):
        print(f"already present: {args.install_name}")
        return 0

    if command_end + len(command) > first_section_offset:
        raise ValueError("Mach-O header padding is too small for another load command")

    print(
        f"load_commands={command_count} bytes=0x{command_bytes:x} "
        f"end=0x{command_end:x} first_section=0x{first_section_offset:x}"
    )
    if args.check:
        print(f"would add {len(command)} bytes: {args.install_name}")
        return 0

    data[command_end : command_end + len(command)] = command
    struct.pack_into("<I", data, 16, command_count + 1)
    struct.pack_into("<I", data, 20, command_bytes + len(command))
    args.binary.write_bytes(data)
    print(f"added {args.install_name} to {args.binary}")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as error:
        print(f"error: {error}", file=sys.stderr)
        raise SystemExit(1)
