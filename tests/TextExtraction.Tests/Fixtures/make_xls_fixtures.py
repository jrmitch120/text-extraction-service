"""Builds the legacy Excel (.xls, BIFF8) fixtures with xlwt.

xlwt cannot store cached formula results or encrypt, so this script rewrites the workbook
stream itself: it fills in the cached results and applies the standard BIFF8 RC4 encryption
(MS-XLS 2.2.10). Every file is read back with xlrd, the encrypted ones after decrypting them
with msoffcrypto-tool.

    pip install xlwt xlrd msoffcrypto-tool
    python make_xls_fixtures.py <output directory>
"""
import datetime, hashlib, io, struct, sys

import msoffcrypto, xlrd, xlwt
from xlwt import CompoundDoc

NON_ASCII = 'Café déjà vu 日本語 \U0001F600'
BOF, FILEPASS, BOUNDSHEET, FORMULA, STRING, EXTSST = 0x0809, 0x002F, 0x0085, 0x0006, 0x0207, 0x00FF
# Records that stay in the clear in an encrypted stream.
PLAIN_RECORDS = {BOF, FILEPASS, 0x0194, 0x0195, 0x00E1, 0x0196, 0x0138}
ERROR_CODES = {'#DIV/0!': 0x07, '#N/A': 0x2A}


def records(stream):
    at = 0
    while at < len(stream):
        rec_id, size = struct.unpack_from('<HH', stream, at)
        yield at, rec_id, stream[at + 4:at + 4 + size]
        at += 4 + size


def rebuild(stream, transform):
    """Passes each record to transform(sheet_index, id, body) -> [(id, body), ...] and repairs the absolute offsets."""
    moved, out, sheet = {}, bytearray(), -1
    for at, rec_id, body in records(stream):
        if rec_id == BOF:
            sheet += 1  # the workbook globals are -1, the first sheet is 0
        moved[at] = len(out)
        for new_id, new_body in transform(sheet - 1, rec_id, body):
            out += struct.pack('<HH', new_id, len(new_body)) + new_body
    for at, rec_id, body in list(records(bytes(out))):
        if rec_id == BOUNDSHEET:
            old, = struct.unpack_from('<I', body)
            struct.pack_into('<I', out, at + 4, moved[old])
    return bytes(out)


def with_cached_results(stream, results):
    """results maps (sheet, row, column) to the number, string or error a formula last evaluated to."""
    def transform(sheet, rec_id, body):
        if rec_id != FORMULA:
            return [(rec_id, body)]
        row, col = struct.unpack_from('<HH', body)
        value = results[(sheet, row, col)]
        if isinstance(value, str) and value in ERROR_CODES:
            cached = struct.pack('<BBBBHH', 2, 0, ERROR_CODES[value], 0, 0, 0xFFFF)
        elif isinstance(value, str):
            cached = struct.pack('<BBBBHH', 0, 0, 0, 0, 0, 0xFFFF)
        else:
            cached = struct.pack('<d', value)
        patched = [(FORMULA, body[:6] + cached + body[14:])]
        if isinstance(value, str) and value not in ERROR_CODES:
            patched.append((STRING, struct.pack('<HB', len(value), 0) + value.encode('latin1')))
        return patched
    return rebuild(stream, transform)


def rc4(key, data):
    s, j, out = list(range(256)), 0, bytearray()
    for i in range(256):
        j = (j + s[i] + key[i % len(key)]) & 0xFF
        s[i], s[j] = s[j], s[i]
    i = j = 0
    for byte in data:
        i = (i + 1) & 0xFF
        j = (j + s[i]) & 0xFF
        s[i], s[j] = s[j], s[i]
        out.append(byte ^ s[(s[i] + s[j]) & 0xFF])
    return bytes(out)


def encrypted(stream, password):
    salt = hashlib.md5(b'fixture salt').digest()
    verifier = hashlib.md5(b'fixture verifier').digest()
    truncated = hashlib.md5(password.encode('utf-16-le')).digest()[:5]
    base = hashlib.md5((truncated + salt) * 16).digest()[:5]
    block_key = lambda block: hashlib.md5(base + struct.pack('<I', block)).digest()
    file_pass = struct.pack('<HHH', 1, 1, 1) + salt + rc4(block_key(0), verifier + hashlib.md5(verifier).digest())

    first = [True]

    def insert_file_pass(sheet, rec_id, body):
        if rec_id == BOF and first[0]:
            first[0] = False
            return [(rec_id, body), (FILEPASS, file_pass)]
        if rec_id == EXTSST:  # holds absolute offsets into the shared strings, which have moved
            body = bytearray(body)
            for at in range(2, len(body), 8):
                struct.pack_into('<I', body, at, struct.unpack_from('<I', body, at)[0] + 4 + len(file_pass))
        return [(rec_id, bytes(body))]

    plain = rebuild(stream, insert_file_pass)

    # The key stream runs over the whole stream and restarts every 1024 bytes. Record headers, a
    # few record types and the offset in BOUNDSHEET consume key stream but are left unencrypted.
    cipher = bytearray(len(plain))
    for block in range(0, len(plain), 1024):
        cipher[block:block + 1024] = rc4(block_key(block // 1024), plain[block:block + 1024])
    for at, rec_id, body in records(plain):
        clear = 4 + (len(body) if rec_id in PLAIN_RECORDS else 4 if rec_id == BOUNDSHEET else 0)
        cipher[at:at + clear] = plain[at:at + clear]

    # xlwt pads the stream with zeros to a 4096-byte boundary. Cover that distance with one filler
    # record so the padding still parses as records (msoffcrypto-tool walks the whole stream).
    gap = -len(cipher) % 4096
    gap += 4096 if gap < 4 else 0
    return bytes(cipher) + struct.pack('<HH', 0, gap - 4) + bytes(gap - 4)


def save(path, stream):
    CompoundDoc.XlsDoc().save(path, stream)


def sales_workbook():
    book = xlwt.Workbook(encoding='utf-8')
    date = xlwt.easyxf(num_format_str='yyyy-mm-dd')
    date_time = xlwt.easyxf(num_format_str='yyyy-mm-dd hh:mm:ss')
    sales = book.add_sheet('Sales')
    for col, header in enumerate(['Region', 'Date', 'Units', 'Revenue', 'Shipped']):
        sales.write(0, col, header)
    sales.write(1, 0, 'North'); sales.write(1, 1, datetime.datetime(2026, 3, 2), date)
    sales.write(1, 2, 1234567); sales.write(1, 3, 1234.5); sales.write(1, 4, True)
    sales.write(2, 0, 'South'); sales.write(2, 1, datetime.datetime(2026, 3, 4, 14, 30, 0), date_time)
    sales.write(2, 2, 12); sales.write(2, 3, 0.125); sales.write(2, 4, False)
    sales.write(4, 0, 'Total')
    sales.write(4, 2, xlwt.Formula('SUM(C2:C3)'))
    sales.write(4, 3, xlwt.Formula('C2/0'))
    sales.write(4, 4, xlwt.Formula('UPPER("done")'))
    sales.write(5, 0, 'Broken'); sales.row(5).set_cell_error(1, '#N/A!')
    notes = book.add_sheet('Notes')
    notes.write(0, 0, 'Second sheet note'); notes.write(1, 0, NON_ASCII)
    hidden = book.add_sheet('Hidden data')
    hidden.write(0, 0, 'hidden sheet value')
    hidden.visibility = 1
    return with_cached_results(book.get_biff_data(), {(0, 4, 2): 1234579.0, (0, 4, 3): '#DIV/0!', (0, 4, 4): 'DONE'})


def small_workbook(text):
    book = xlwt.Workbook(encoding='utf-8')
    sheet = book.add_sheet('Sheet1')
    if text:
        sheet.write(0, 0, text)
        sheet.write(1, 0, NON_ASCII)
    return book.get_biff_data()


def read_back(path, password=None):
    data = open(path, 'rb').read()
    if password:
        office = msoffcrypto.OfficeFile(io.BytesIO(data))
        office.load_key(password=password)
        decrypted = io.BytesIO()
        office.decrypt(decrypted)
        data = decrypted.getvalue()
    book = xlrd.open_workbook(file_contents=data)
    return [(s.name, s.visibility, [s.row_values(r) for r in range(s.nrows)]) for s in book.sheets()]


out_dir = sys.argv[1]
save(f'{out_dir}/sales.xls', sales_workbook())
save(f'{out_dir}/empty.xls', small_workbook(None))
save(f'{out_dir}/encrypted.xls', encrypted(small_workbook('secret cell'), 'fixture-password'))
# Excel encrypts a workbook whose structure is protected with this fixed, publicly documented password.
save(f'{out_dir}/default-password.xls', encrypted(small_workbook('structure protected cell'), 'VelvetSweatshop'))

sales = read_back(f'{out_dir}/sales.xls')
assert [(name, visibility) for name, visibility, _ in sales] == [('Sales', 0), ('Notes', 0), ('Hidden data', 1)], sales
assert sales[0][2][4] == ['Total', '', 1234579.0, 0x07, 'DONE'], sales[0][2][4]
assert sales[1][2] == [['Second sheet note'], [NON_ASCII]], sales[1][2]
assert read_back(f'{out_dir}/empty.xls') == [('Sheet1', 0, [])]
assert read_back(f'{out_dir}/encrypted.xls', 'fixture-password')[0][2] == [['secret cell'], [NON_ASCII]]
assert read_back(f'{out_dir}/default-password.xls', 'VelvetSweatshop')[0][2] == [['structure protected cell'], [NON_ASCII]]
print('ok')
