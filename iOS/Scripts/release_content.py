def check_release_content(app, info):
    for path in app.rglob("*"):
        if path.name == "Shelf.png" or path.match("Tide-*.png"):
            raise SystemExit(f"正式版含演示图片 {path.name}")
    binary = (app / info["CFBundleExecutable"]).read_bytes()
    for marker in ("DemoCatalog", "演示书库", "海岸编辑部"):
        if marker.encode() in binary:
            raise SystemExit(f"正式版含演示内容 {marker}")
