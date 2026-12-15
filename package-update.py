#!/usr/bin/env python3
"""Build a signed, base-specific launcher-only update package for offline or GitHub use."""
import argparse
import hashlib
import json
import mmap
import os
from pathlib import Path
import re
import struct
import subprocess
import tempfile
import zipfile

MAX_BYTES = 768 * 1024 * 1024
BLOCK = 65536
MAX_OP = 4 * 1024 * 1024
NAME = 'EldenRingLauncher'
ALLOWED = {NAME + '.exe', NAME + '_Setup.exe'}


def version(value):
    if not re.fullmatch(r'(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)', value):
        raise argparse.ArgumentTypeError('Expected the four-part AssemblyVersion (e.g. 264.0.0.0).')
    result = tuple(map(int, value.split('.')))
    if any(n > 65534 for n in result):
        raise argparse.ArgumentTypeError('Assembly version field out of range.')
    return result


def metadata(path):
    if path.name not in ALLOWED or path.is_symlink() or not (256 <= path.stat().st_size <= MAX_BYTES):
        raise ValueError(f'Expected a named launcher executable: {path}')
    with path.open('rb') as exe:
        image = exe.read(64)
        if image[:2] != b'MZ':
            raise ValueError(f'Not a PE launcher: {path}')
        pe_offset, = struct.unpack_from('<I', image, 60)
        if not (64 <= pe_offset <= path.stat().st_size - 64):
            raise ValueError(f'Invalid PE offset: {path}')
        exe.seek(pe_offset)
        pe = exe.read(26)
        machine, = struct.unpack_from('<H', pe, 4)
        flags, magic = struct.unpack_from('<2H', pe, 22)
        if pe[:4] != b'PE\x00\x00' or machine != 0x8664 or flags & 0x2002 != 2 or magic != 0x20b:
            raise ValueError(f'Not a Windows x64 EXE: {path}')
        exe.seek(0)
        return path.stat().st_size, hashlib.file_digest(exe, 'sha256').hexdigest()


def common_prefix(old, new):
    limit = min(len(old), len(new))
    at = 0
    while at < limit:
        end = min(limit, at + BLOCK)
        a, b = old[at:end], new[at:end]
        if a != b:
            return at + next(i for i, (x, y) in enumerate(zip(a, b)) if x != y)
        at = end
    return at


def common_suffix(old, new, prefix):
    limit = min(len(old), len(new)) - prefix
    at = 0
    while at < limit:
        end = min(limit, at + BLOCK)
        a, b = old[len(old)-end:len(old)-at], new[len(new)-end:len(new)-at]
        if a != b:
            return at + next(i for i, (x, y) in enumerate(zip(reversed(a), reversed(b))) if x != y)
        at = end
    return at


def net_bundle_ranges(image):
    """Read ranges from the authenticated input apphost's .NET 8 bundle index."""
    marker = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
    try:
        index = image.find(marker)
        header, = struct.unpack_from("<Q", image, index - 8)
        if not 8 <= index < header < len(image) - 53:
            return {}
        major, minor, count = struct.unpack_from("<III", image, header)
        if major != 6 or not 1 <= count <= 4000:
            return {}
        pos = header + 12

        def string():
            nonlocal pos
            length = 0
            for shift in range(0, 29, 7):
                b = image[pos]
                pos += 1
                length |= (b & 127) << shift
                if b < 128:
                    break
            if length > 4096 or pos + length > len(image):
                raise ValueError("Invalid bundle string")
            start = pos
            pos += length
            return image[start:pos].decode("utf-8")

        string()  # Bundle id
        pos += 40
        result = {}
        for _ in range(count):
            at, size, compressed, kind = struct.unpack_from("<QQQB", image, pos)
            pos += 25
            name = string()
            stored = compressed or size
            if name in result or at >= header or at + stored > header:
                return {}
            result[name] = (at, stored)
        return result
    except (ValueError, IndexError, struct.error):
        return {}


def paired_ranges(old, new, lower, upper):
    original = net_bundle_ranges(old)
    target = net_bundle_ranges(new)
    pairs = []
    for name, (dst, length) in target.items():
        src, old_length = original.get(name, (0, 0))
        if length < 128 or length != old_length or dst < lower or dst+length > upper:
            continue
        if new[dst:dst+length] == old[src:src+length]:
            pairs.append((dst, src, length))
    return sorted(pairs)


def build_delta(oldfile, newfile, output):
    # Reuse unchanged prefix/suffix at byte granularity, and index fixed-size original blocks
    # to recover reusable interior blocks without including their bytes in the update ZIP.
    with oldfile.open('rb') as a, newfile.open('rb') as b, output.open('wb') as fp:
        with mmap.mmap(a.fileno(), 0, access=mmap.ACCESS_READ) as old, mmap.mmap(b.fileno(), 0, access=mmap.ACCESS_READ) as new:
            prefix = common_prefix(old, new)
            suffix = common_suffix(old, new, prefix)
            idx = {}
            for at in range(0, len(old) - BLOCK + 1, BLOCK):
                idx.setdefault(hashlib.sha256(old[at:at+BLOCK]).digest(), at)
            stats = {'copied': 0, 'literal': 0}
            fp.write(b'ELD1')

            def copy(pos, length):
                while length:
                    n = min(length, MAX_OP)
                    fp.write(struct.pack('<BQI', 0, pos, n))
                    pos += n
                    length -= n
                    stats['copied'] += n

            def literal(start, stop):
                while start < stop:
                    n = min(stop - start, MAX_OP)
                    fp.write(struct.pack('<BI', 1, n))
                    fp.write(new[start:start+n])
                    start += n
                    stats['literal'] += n

            copy(0, prefix)
            at = pending = prefix
            end = len(new) - suffix
            pairs = iter(paired_ranges(old, new, prefix, end))
            upcoming = next(pairs, None)
            while at + BLOCK <= end or upcoming is not None:
                if upcoming is not None and upcoming[0] < at + BLOCK:
                    dst, src, length = upcoming
                    upcoming = next(pairs, None)
                    if dst >= pending:
                        literal(pending, dst)
                        copy(src, length)
                        at = pending = dst + length
                    continue
                chunk = new[at:at+BLOCK]
                found = idx.get(hashlib.sha256(chunk).digest())
                if found is None or old[found:found+BLOCK] != chunk:
                    # Probe 4 KiB resynchronization points, with exact suffix reuse above.
                    at += 4096
                    continue
                literal(pending, at)
                matched = BLOCK
                while at + matched + BLOCK <= end and found + matched + BLOCK <= len(old):
                    if new[at+matched:at+matched+BLOCK] != old[found+matched:found+matched+BLOCK]:
                        break
                    matched += BLOCK
                copy(found, matched)
                at += matched
                pending = at
            literal(pending, end)
            copy(len(old) - suffix, suffix)
            fp.write(b'\xff')
            return stats


def openssl(*args, input=None):
    return subprocess.run(['openssl', *map(str, args)], input=input, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, check=True).stdout


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base', required=True, type=Path)
    parser.add_argument('--target', required=True, type=Path)
    parser.add_argument('--base-version', required=True, type=version)
    parser.add_argument('--target-version', required=True, type=version)
    parser.add_argument('--private-key', required=True, type=Path,
                        help='PEM signing key external to the checkout; never included in the output.')
    parser.add_argument('--public-key', required=True, type=Path,
                        help='Exact ECDSA P-256 public PEM pinned into both launcher builds.')
    parser.add_argument('--output', type=Path)
    parser.add_argument('--allow-full', action='store_true',
                        help='Allow a full signed EXE only if delta is not smaller. Default is delta-only.')
    args = parser.parse_args()
    base, target, private_key, public_key = args.base, args.target, args.private_key, args.public_key
    if args.target_version <= args.base_version:
        parser.error('Target version must be newer than the base version.')
    if args.target_version[3] != 0:
        parser.error('Release tag vX.Y.Z requires AssemblyVersion X.Y.Z.0.')
    output = args.output or Path(f'Launcher_Update_R{args.target_version[0]}.zip')
    if output.suffix not in {'.zip', '.elp'} or output.exists() or output.is_symlink() or not output.parent.is_dir():
        parser.error('Output must be an unused .zip/.elp path in an existing folder.')
    base_size, base_hash = metadata(base)
    target_size, target_hash = metadata(target)
    if base_hash == target_hash:
        parser.error('Base and target executables are identical.')
    expected = openssl('pkey', '-pubin', '-in', public_key, '-pubout', '-outform', 'DER')
    actual = openssl('pkey', '-in', private_key, '-pubout', '-outform', 'DER')
    if actual != expected or not b'\x06\x08\x2a\x86\x48\xce\x3d\x03\x01\x07' in expected:
        parser.error('Signing key does not match the pinned ECDSA P-256 public key.')
    with tempfile.TemporaryDirectory(prefix='.launcher-update-build-', dir=output.parent) as temp:
        temp = Path(temp)
        delta = temp / 'delta.dat'
        stats = build_delta(base, target, delta)
        kind, payload, archive_payload = 'delta', delta, 'launcher.delta'
        if delta.stat().st_size >= target_size:
            if not args.allow_full:
                parser.error('No smaller binary delta exists with this block layout. --allow-full explicitly enables full EXE.')
            kind, payload, archive_payload = 'full', target, 'launcher.exe'
        with payload.open('rb') as fp:
            payload_hash = hashlib.file_digest(fp, 'sha256').hexdigest()
        manifest = json.dumps({
            'format': 1, 'baseVersion': '.'.join(map(str, args.base_version)),
            'targetVersion': '.'.join(map(str, args.target_version)), 'baseSha256': base_hash,
            'targetSha256': target_hash, 'targetSize': target_size, 'kind': kind,
            'payloadSha256': payload_hash, 'payloadSize': payload.stat().st_size,
        }, separators=(',', ':'), sort_keys=True).encode()
        signature = openssl('dgst', '-sha256', '-sign', private_key, input=manifest)
        zip_path = temp / 'package.zip'
        with zipfile.ZipFile(zip_path, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=3, allowZip64=False) as archive:
            archive.writestr('manifest.json', manifest)
            archive.writestr('manifest.sig', signature)
            archive.write(payload, archive_payload)
        if zip_path.stat().st_size > MAX_BYTES:
            parser.error('Update ZIP exceeds the updater limit.')
        # Hard-link publication is atomic and refuses to overwrite a file created concurrently.
        os.link(zip_path, output)
    print(f'{output} — {kind}, {output.stat().st_size:,} bytes ZIP; target {target_size:,};'
          f' unchanged {stats["copied"]:,} bytes; new {stats["literal"]:,} bytes')
    print(f'Base {base_size:,} bytes SHA-256 {base_hash}')
    print(f'Target SHA-256 {target_hash}')


if __name__ == '__main__':
    main()
