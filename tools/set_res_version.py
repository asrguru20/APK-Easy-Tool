"""Rewrite the version block (RT_VERSION) of APKEasyTool/Resource.res from Properties/AssemblyInfo.cs.

Resource.res comes from the original IconRes project (icons used by Windows Explorer); it also carried a
version block saying "IconRes.exe 1.6.0.0", which is what Windows shows in the exe properties. Every other
resource (the icons) is copied byte for byte.

Usage: python tools/set_res_version.py APKEasyTool/Resource.res APKEasyTool/Properties/AssemblyInfo.cs
"""
import re
import struct
import sys

RT_VERSION = 16


def assembly_attr(text, name, default=''):
    m = re.search(r'\[assembly:\s*' + name + r'\("([^"]*)"\)\]', text)
    return m.group(1) if m else default


def pad4(b):
    return b + b'\0' * (-len(b) % 4)


def block(key, value=b'', value_len=0, wtype=0, children=b''):
    """One VS_VERSIONINFO node: wLength, wValueLength, wType, szKey, padding, Value, padding, Children."""
    raw = pad4(struct.pack('<HHH', 0, value_len, wtype) + key.encode('utf-16-le') + b'\0\0')
    if value:
        raw = pad4(raw + value)
    raw += children
    return struct.pack('<H', len(raw)) + raw[2:]


def string_entry(key, value):
    v = value.encode('utf-16-le') + b'\0\0'
    return pad4(block(key, v, len(value) + 1, 1))


def version_info(version, strings):
    parts = [int(x) for x in (version.split('.') + ['0', '0', '0', '0'])[:4]]
    ms = (parts[0] << 16) | parts[1]
    ls = (parts[2] << 16) | parts[3]
    fixed = struct.pack('<13I', 0xFEEF04BD, 0x00010000, ms, ls, ms, ls, 0x3F, 0, 0x00040004, 1, 0, 0, 0)
    table = block('040904b0', wtype=1, children=b''.join(string_entry(k, v) for k, v in strings))
    sfi = block('StringFileInfo', wtype=1, children=pad4(table))
    var = block('Translation', struct.pack('<HH', 0x0409, 0x04B0), 4, 0)
    vfi = block('VarFileInfo', wtype=1, children=pad4(var))
    return block('VS_VERSION_INFO', fixed, len(fixed), 0, pad4(sfi) + vfi)


def read_id(data, p):
    if struct.unpack_from('<H', data, p)[0] == 0xFFFF:
        return struct.unpack_from('<H', data, p + 2)[0], p + 4
    e = p
    while struct.unpack_from('<H', data, e)[0] != 0:
        e += 2
    return data[p:e].decode('utf-16-le'), e + 2


def main(res_path, info_path):
    info = open(info_path, encoding='utf-8-sig').read()
    version = assembly_attr(info, 'AssemblyFileVersion', '1.0.0.0')
    strings = [
        ('CompanyName', assembly_attr(info, 'AssemblyCompany')),
        ('FileDescription', assembly_attr(info, 'AssemblyTitle', 'APK Easy Tool')),
        ('FileVersion', version),
        ('InternalName', 'apkeasytool.exe'),
        ('LegalCopyright', assembly_attr(info, 'AssemblyCopyright')),
        ('OriginalFilename', 'apkeasytool.exe'),
        ('ProductName', assembly_attr(info, 'AssemblyProduct', 'APK Easy Tool')),
        ('ProductVersion', version),
    ]
    data = open(res_path, 'rb').read()
    out = bytearray()
    i = 0
    replaced = 0
    while i < len(data):
        size, hsize = struct.unpack_from('<II', data, i)
        rtype, _ = read_id(data, i + 8)
        header = bytearray(data[i:i + hsize])
        body = data[i + hsize:i + hsize + size]
        if rtype == RT_VERSION:
            body = version_info(version, strings)
            struct.pack_into('<I', header, 0, len(body))
            replaced += 1
        out += header + body
        out += b'\0' * (-len(out) % 4)
        i += hsize + size
        i += -i % 4
    if replaced != 1:
        sys.exit('expected one RT_VERSION entry, found %d' % replaced)
    open(res_path, 'wb').write(bytes(out))
    print('Resource.res version set to', version)


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
