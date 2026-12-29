"""Run python3 docs/check_gallery.py with Pillow installed. No network."""
from pathlib import Path
import re
from urllib.parse import unquote
from PIL import Image

docs = Path(__file__).resolve().parent
root = docs.parent
pages = [root / name for name in ('README.md', 'README.en.md', 'iOS/README.md',
                                   'iOS/README.en.md', 'docs/Gallery.md')]
images = set()
for page in pages:
    source = page.read_text(encoding='utf-8')
    assert not re.search(r'/Users/|file://|localhost|gh[pousr]_|github_pat_|TODO', source), page
    if page.name.startswith("README"):
        assert not re.search(r"(?:Screens/|images/(?:themes|dark|catalog|overview|cover-sizes))", source), page
    if page.parent == root:
        for key in ('18+', 'ios-v1.5.0-6', 'v5.6.2', 'SHA256SUMS.txt',
                    'docs/Gallery.md', 'mark-light.png', 'mark-dark.png'):
            assert key in source, (page, key)
    if page.name.startswith("README"):
        alternate = "README.md" if page.name == "README.en.md" else "README.en.md"
        assert f'href="{alternate}"' in source, page
    for url in re.findall(r'(?:\]\(|(?:href|src|srcset)=")([^")]+)', source):
        url = url.removeprefix('https://github.com/styxyyc/NHShelf/blob/main/')
        if url.startswith('https://'):
            continue
        path, _, anchor = unquote(url).partition('#')
        target = (page.parent / path).resolve() if path else page
        assert root in target.parents and target.exists(), (page, url)
        for part in (target, *target.parents):
            if part == root:
                break
            assert part.name in {x.name for x in part.parent.iterdir()}, part
        if anchor:
            text = target.read_text(encoding='utf-8')
            ids = [re.sub(r'[^\w -]', '', h.lower()).replace(' ', '-')
                   for h in re.findall(r'^#+ (.+)$', text, re.M)]
            assert anchor in ids or f'id="{anchor}"' in text, (page, url)
        if target.suffix in {'.png', '.webp', '.jpg'}:
            images.add(target)

html = (docs / 'gallery.html').read_text(encoding='utf-8')
scenes = re.findall(r'<option value="(.*?)">', html)
assert len(set(scenes)) == len(scenes) >= 5
assert set(scenes) == {image.name for image in images
                       if image.name.startswith(('guest-', 'showcase-')) and image.name not in {'guest-devices.webp', 'showcase-devices.png'}}
assert all(path in images for path in (docs / 'images').glob('guest-*.webp'))
assert all(docs / 'images' / scene in images for scene in scenes)
assert not re.search('https?:|file:', html)
for path in images:
    with Image.open(path) as image:
        image.load()
        assert min(image.size) > 0
        if path.name == 'showcase-devices.png':
            assert image.size == (2560, 1170) and image.mode == 'RGBA'
        if path.suffix == '.webp':
            assert path.stat().st_size < 2_000_000
            assert not {'exif', 'xmp', 'comment'} & image.info.keys()
            assert path.name in scenes or path.name == 'guest-devices.webp'
            if path.name == 'guest-devices.webp':
                assert image.size == (2400, 1160) and image.getpixel((0, 0))[-1] == 0
            else:
                assert image.size in {(1320, 2868), (1640, 2360)}
print(f'OK: {len(pages)} pages, {len(images)} images, {len(scenes)} scenes')
