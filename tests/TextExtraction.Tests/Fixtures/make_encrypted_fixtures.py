"""Builds the password-protected Office fixtures (ECMA-376 agile encryption) with msoffcrypto-tool."""
import io, sys, zipfile, msoffcrypto
from msoffcrypto.format.ooxml import OOXMLFile

CT = '<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>%s</Types>'
RELS = '<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/%s" Target="%s"/></Relationships>'

def package(files):
    b = io.BytesIO()
    with zipfile.ZipFile(b, 'w', zipfile.ZIP_STORED) as f:
        for n, c in files.items():
            f.writestr(n, c)
    return b.getvalue()

docx = package({
    '[Content_Types].xml': CT % '<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>',
    '_rels/.rels': RELS % ('officeDocument', 'word/document.xml'),
    'word/document.xml': '<?xml version="1.0" encoding="UTF-8"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Encrypted fixture text</w:t></w:r></w:p>' + '<w:p><w:r><w:t>Padding paragraph so the package is larger than one compound-file mini stream.</w:t></w:r></w:p>' * 80 + '</w:body></w:document>',
})
xlsx = package({
    '[Content_Types].xml': CT % '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>',
    '_rels/.rels': RELS % ('officeDocument', 'xl/workbook.xml'),
    'xl/_rels/workbook.xml.rels': RELS % ('worksheet', 'worksheets/sheet1.xml'),
    'xl/workbook.xml': '<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets></workbook>',
    'xl/worksheets/sheet1.xml': '<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>Encrypted fixture text</t></is></c></row>' + ''.join('<row r="%d"><c r="A%d" t="inlineStr"><is><t>Padding row so the package is larger than one compound-file mini stream.</t></is></c></row>' % (i, i) for i in range(2, 80)) + '</sheetData></worksheet>',
})
pptx = package({
    '[Content_Types].xml': CT % '<Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/><Override PartName="/ppt/slides/slide1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slide+xml"/>',
    '_rels/.rels': RELS % ('officeDocument', 'ppt/presentation.xml'),
    'ppt/_rels/presentation.xml.rels': RELS % ('slide', 'slides/slide1.xml'),
    'ppt/presentation.xml': '<?xml version="1.0" encoding="UTF-8"?><p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><p:sldIdLst><p:sldId id="256" r:id="rId1"/></p:sldIdLst></p:presentation>',
    'ppt/slides/slide1.xml': '<?xml version="1.0" encoding="UTF-8"?><p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/><p:sp><p:nvSpPr><p:cNvPr id="2" name="Text"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/><a:p><a:r><a:t>secret slide ' + 'padding ' * 600 + '</a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld></p:sld>',
})

out_dir = sys.argv[1]
for name, plain in (('encrypted.docx', docx), ('encrypted.xlsx', xlsx), ('encrypted.pptx', pptx)):
    src = io.BytesIO(plain)
    office = OOXMLFile(src)
    src.seek(0)
    with open(f'{out_dir}/{name}', 'wb') as out:
        office.encrypt('fixture-password', out)
    check = msoffcrypto.OfficeFile(open(f'{out_dir}/{name}', 'rb'))
    check.load_key(password='fixture-password')
    plain_again = io.BytesIO()
    check.decrypt(plain_again, verify_integrity=True)
    assert plain_again.getvalue() == plain, name
    print(name, 'ok', open(f'{out_dir}/{name}', 'rb').read(8).hex())
