from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
src = root / 'ApprovedWeb'
target = root / 'Source' / 'ApprovedUi.zip'
with ZipFile(target, 'w', ZIP_DEFLATED, compresslevel=6) as archive:
    for resource in sorted(src.iterdir()):
        if resource.suffix in {'.html', '.css', '.js', '.webp', '.svg', '.jpg', '.png'}:
            archive.write(resource, resource.name)
with ZipFile(target) as archive:
    assert archive.testzip() is None
