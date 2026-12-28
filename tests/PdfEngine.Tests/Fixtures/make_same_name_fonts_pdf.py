"""Builds the fixtures for fonts PDFium mixes up when it rewrites a page (python make_same_name_fonts_pdf.py).

Like a file macOS (Quartz) writes: the same typeface embedded as two subsets, each with its own codes handed out from 0x21 in order
of first use, no /Encoding, only a /ToUnicode map. Code 0x21 is "C" in one font and "S" in the other.
  same-name-subsets.pdf         fonts "ABCDEF+PDF26Sans" and "GHIJKL+PDF26Sans", in plain objects
  same-name-subsets-objstm.pdf  the same, the font dictionaries being in a compressed object stream
  same-name-no-tag.pdf          both fonts named plainly "PDF26Sans"
"""
import io
import os
import struct
import zlib

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables._c_m_a_p import CmapSubtable

HERE = os.path.dirname(os.path.abspath(__file__))
FONT = os.path.join(HERE, '..', '..', '..', 'src', 'PdfEngine', 'Fonts', 'PDF26Sans-Regular.ttf')
LINES = [(1, 'Comune di prova', 700), (2, 'Seconda riga', 660), (1, 'nove province', 620), (2, 'cena aridi sci', 580)]


def make_font(number):
    chars = []
    for font, text, _ in LINES:
        if font == number:
            chars += [c for c in text if c not in chars]
    codes = {c: 0x21 + i for i, c in enumerate(dict.fromkeys(chars))}
    font = TTFont(FONT)
    options = subset.Options()
    options.layout_features = []
    options.notdef_outline = True
    options.hinting = False
    cutter = subset.Subsetter(options)
    cutter.populate(text=''.join(codes))
    cutter.subset(font)
    names = font.getBestCmap()
    table = CmapSubtable.newSubtable(0)
    table.platformID, table.platEncID, table.language = 1, 0, 0
    table.cmap = {code: names[ord(c)] for c, code in codes.items()}
    widths = [round(font['hmtx'][names[ord(c)]][0] * 1000 / font['head'].unitsPerEm) for c in codes]
    font['cmap'].tables = [table]
    out = io.BytesIO()
    font.save(out)
    return codes, widths, out.getvalue()


def stream(entries, data):
    data = zlib.compress(data)
    return ('<< %s /Filter /FlateDecode /Length %d >>\nstream\n' % (entries, len(data))).encode() + data + b'\nendstream'


def build(name, tags, compressed):
    objs = {1: b'<< /Type /Catalog /Pages 2 0 R >>', 2: b'<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
            3: b'<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R /F2 9 0 R >> >> >>'}
    fonts = {1: make_font(1), 2: make_font(2)}
    content = ''.join('BT /F%d 20 Tf 72 %d Td <%s> Tj ET\n' % (f, y, ''.join('%02x' % fonts[f][0][c] for c in text)) for f, text, y in LINES)
    objs[4] = stream('', content.encode())
    for number, first in ((1, 5), (2, 9)):
        codes, widths, data = fonts[number]
        full = tags[number - 1] + 'PDF26Sans'
        last = 0x20 + len(codes)
        objs[first] = ('<< /Type /Font /Subtype /TrueType /BaseFont /%s /FontDescriptor %d 0 R /ToUnicode %d 0 R /FirstChar 33 /LastChar %d /Widths [%s] >>'
                       % (full, first + 1, first + 2, last, ' '.join(map(str, widths)))).encode()
        objs[first + 1] = ('<< /Type /FontDescriptor /FontName /%s /Flags 4 /FontBBox [-200 -250 1200 950] /ItalicAngle 0 /Ascent 905 '
                           '/Descent -212 /CapHeight 700 /StemV 80 /FontFile2 %d 0 R >>' % (full, first + 3)).encode()
        cmap = ('/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n'
                '1 begincodespacerange\n<00><FF>\nendcodespacerange\n%d beginbfrange\n%sendbfrange\nendcmap\nend\nend\n'
                % (len(codes), ''.join('<%02x><%02x><%04x>\n' % (v, v, ord(c)) for c, v in codes.items())))
        objs[first + 2] = stream('', cmap.encode())
        objs[first + 3] = stream('/Length1 %d' % len(data), data)

    out = bytearray(b'%PDF-1.5\n%\xe2\xe3\xcf\xd3\n')
    entries = {0: (0, 0, 65535)}
    packed = [n for n in objs if compressed and b'stream' not in objs[n]]
    if packed:
        index, body = [], b''
        for position, n in enumerate(packed):
            index.append('%d %d' % (n, len(body)))
            body += objs.pop(n) + b'\n'
            entries[n] = (2, 13, position)
        head = (' '.join(index) + '\n').encode()
        objs[13] = stream('/Type /ObjStm /N %d /First %d' % (len(packed), len(head)), head + body)
    for n in sorted(objs):
        entries[n] = (1, len(out), 0)
        out += b'%d 0 obj\n' % n + objs[n] + b'\nendobj\n'
    start = len(out)
    if packed:
        entries[14] = (1, start, 0)
        rows = b''.join(struct.pack('>BIH', *entries[n]) for n in range(15))
        out += b'14 0 obj\n' + stream('/Type /XRef /Size 15 /W [1 4 2] /Root 1 0 R', rows) + b'\nendobj\n'
    else:
        out += b'xref\n0 13\n0000000000 65535 f \n' + b''.join(b'%010d 00000 n \n' % entries[n][1] for n in range(1, 13))
        out += b'trailer\n<< /Size 13 /Root 1 0 R >>\n'
    out += b'startxref\n%d\n%%%%EOF\n' % start
    with open(os.path.join(HERE, name), 'wb') as f:
        f.write(out)
    print(name, len(out), 'bytes')


build('same-name-subsets.pdf', ('ABCDEF+', 'GHIJKL+'), False)
build('same-name-subsets-objstm.pdf', ('ABCDEF+', 'GHIJKL+'), True)
build('same-name-no-tag.pdf', ('', ''), False)
