# 第三方组件 · Third-party notices

NHShelf 5.7.0 LAN 使用以下项目。Windows 压缩包的 `licenses/` 文件夹保留运行时与图像库的许可及随附声明。重新分发时请一并保留并核对适用条款。

NHShelf 5.7.0 LAN uses the following projects. The Windows package contains license and notice files for the runtime and image library in `licenses/`. Preserve these files and review the applicable terms before redistribution.

| 组件 / Component | 用途 / Role | 来源 / Notices |
| --- | --- | --- |
| .NET 10, Windows Desktop, ASP.NET Core | 桌面运行时与局域网服务 / Desktop runtime and LAN server | [Runtime](https://github.com/dotnet/runtime), [WPF](https://github.com/dotnet/wpf), [ASP.NET Core](https://github.com/dotnet/aspnetcore), `licenses/microsoft.*` |
| SixLabors.ImageSharp 3.1.12 | 图片处理 / Image processing | [ImageSharp](https://github.com/SixLabors/ImageSharp), `licenses/sixlabors.imagesharp-LICENSE.txt` |
| NHShelf Core 0.1.0 | 归档、元数据与交换 / Archives, metadata and exchange | `licenses/NHShelf-Core.txt` |
| Rust / png 0.18.1 | 部分原尺寸彩色 PNG 解码 / Selected full-resolution RGB PNG pages | [png](https://docs.rs/png/0.18.1/png/), `licenses/NHShelf-Pixels.txt` |
| libwebp 1.6.0 / libwebp-sys 0.14.5 | 静态 WebP 解码 / Static WebP decoding | [WebP](https://developers.google.com/speed/webp), [bindings](https://github.com/NoXF/libwebp-sys), `licenses/NHShelf-Pixels.txt` |
| Windows Imaging Component | JPEG 与部分 PNG / JPEG and selected PNG formats | [WIC](https://learn.microsoft.com/windows/win32/wic/) |
| Windows SQLite | 本机书库 / Local database | [SQLite](https://www.sqlite.org/), Windows `winsqlite3.dll` |
| Go, esbuild | 构建网页资源 / Build-time web bundling | [Go](https://go.dev/), [esbuild](https://github.com/evanw/esbuild), `WebBuild/go.mod` |

## 主题照片 · Theme photographs

程序包含四张原始 JPEG。程序按窗口比例取景，并在界面中叠加明暗遮罩或局部玻璃效果。照片和预览中相应的取景部分保留各自的署名与许可。应用不会上传个人替换的图片。

The following photographs are included as unmodified JPEGs. The interface and previews use crops, overlays and local refraction. Each photograph and its adapted image portions remain under the license indicated below. User-supplied replacements are local only.

| 文件 | 取景与来源 / Image and credit | 许可 / License |
| --- | --- | --- |
| `day.jpg` | [Mount Fuji from Lake Yamanaka](https://commons.wikimedia.org/wiki/File:Mount_Fuji_from_Lake_Yamanaka.JPG) · Alpsdake · 5184 × 3456 | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) |
| `night.jpg` | [Lake Kawaguchiko and Mount Fuji at sunset during the Momijigari period](https://commons.wikimedia.org/wiki/File:Lake_Kawaguchiko_and_Mount_Fuji_at_sunset_during_the_Momijigari_period.jpg) · Moyan Brenn · 3840 × 2343 | [CC BY 2.0](https://creativecommons.org/licenses/by/2.0/) |
| `sea.jpg` | [Lake Kawaguchiko Ohashi Bridge](https://commons.wikimedia.org/wiki/File:Lake_Kawaguchiko_Ohashi_Bridge_%2816031531337%29.jpg) · [redlegsfan21](https://www.flickr.com/photos/42603028@N05/16031531337) · 4000 × 3000 | [CC BY-SA 2.0](https://creativecommons.org/licenses/by-sa/2.0/) |
| `cove.jpg` | [Rocky coast drone view](https://commons.wikimedia.org/wiki/File:Rocky_coast_drone_view_%28Unsplash%29.jpg) · Derek Liang · 2750 × 2061 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |

安装程序使用 [Inno Setup](https://jrsoftware.org/isinfo.php) 构建。Installer built with Inno Setup. Copyright © 1997–2026 Jordan Russell. Portions copyright © 2000–2026 Martijn Laan.

主题卡片来自离线示例书库的 WPF 窗口截图。示例封面由本程序使用文字和矢量图形绘制。在线作品和真实用户书库均未打入本包。

Settings previews show the WPF app with sample artwork drawn from local text and vector shapes. Online works and personal library contents are excluded.

## 交互参考 · Design references

原生 WPF 控件参考 [Liquid Glass Design 的 Glass HQ 示例](https://liquidglassdesign.com/resources/glass-hq-liquid-glass)、[界面材质提示词](https://liquidglassdesign.com/prompts)及 React Bits 的 [Dock](https://reactbits.dev/components/dock)、[Magic Bento](https://reactbits.dev/components/magic-bento) 与 [Glare Hover](https://reactbits.dev/animations/glare-hover)。折射层在本机对照片进行采样，界面没有嵌入这些网站或它们的浏览器运行时。

The native WPF controls use these examples for interaction and material design. They run locally without a React or browser runtime. The Glass HQ reference package was `@glass-hq/liquid-glass` 0.1.2. Its notice follows.

Third-party projects and trademarks belong to their respective owners.
MIT License

Copyright (c) 2026 Glass HQ

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
