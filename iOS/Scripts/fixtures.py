from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

build = Path(".build")
build.mkdir(exist_ok=True)
art = Path("NHShelf/Resources")
with ZipFile(build / "deflate.cbz", "w", ZIP_DEFLATED) as archive:
    archive.write(art / "Tide-2.png", "10.png")
    archive.write(art / "Tide-1.png", "2.png")
    archive.writestr("ComicInfo.xml", '''<?xml version="1.0" encoding="utf-8"?>
<ComicInfo><Title>潮汐来信</Title><Writer>月海，麦子</Writer><Penciller>月海</Penciller>
<Genre>短篇</Genre><Series>海岸记事</Series><Publisher>潮汐社</Publisher><LanguageISO>zh</LanguageISO>
<Tags>风景,旅行</Tags></ComicInfo>''')
    archive.writestr("__MACOSX/.DS_Store", b"")
with ZipFile(build / "unsafe.zip", "w") as archive:
    archive.writestr("../outside.jpg", b"")
