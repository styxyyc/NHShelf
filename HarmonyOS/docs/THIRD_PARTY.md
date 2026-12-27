# Build 8 本地依赖和复建依据

[构建说明](../BUILD.md) 中的常规构建和原生库重编不需要联网下载下列源码、字典或 OCR 权重。归档的 `SOURCE_SHA256SUMS.txt` 列出每个工程文件的 SHA-256。安装包内的开源许可位于 [rawfile/notice](../entry/src/main/resources/rawfile/notice/)。独立模型的来源和导入方式见 [离线模型](MODEL.md)。

## 随应用提供

| 名称 | 使用范围、代码来源 | 许可文本 |
|---|---|---|
| llama.cpp 和 ggml | [b94959a6](https://github.com/ggml-org/llama.cpp/tree/b94959a64d011915d77a5381c7d4846dcda99530)，仅编译本地文本推理所需的 CPU 库。无服务器、联网推理或模型下载服务 | [MIT](../entry/src/main/resources/rawfile/notice/llama.txt) · [JSON for Modern C++ 的 MIT 许可](../entry/src/main/resources/rawfile/notice/jsonhpp.txt) |
| ncnn | [Tencent/ncnn 20261020](https://github.com/Tencent/ncnn/tree/7e36d25cb153092ba87a60530455c7376fedf452)，按 PP-OCRv5 计算图裁剪 CPU 算子，另保留主机测试所需的 x86 代码 | [BSD 3-Clause 及所列组件](../entry/src/main/resources/rawfile/notice/ncnn.txt) |
| PP-OCRv5 | [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR) 移动端检测、通用和韩文识别。使用下述转换后的权重和字表，推理、坐标处理和 ArkTS 接口位于 [native/ocr](../native/ocr/) | [Apache 2.0](../entry/src/main/resources/rawfile/notice/paddleocr.txt) |
| OpenCC | [1.1.9 字词表](https://github.com/BYVoid/OpenCC/tree/556ed22496d650bd0b13b6c163be9814637970ae/data/dictionary) 中的 STCharacters、STPhrases、TSCharacters、TSPhrases，使用 [ArkTS 词组匹配](../entry/src/main/ets/vision/Language.ets)。未引入 OpenCC 动态库 | [Apache 2.0](../entry/src/main/resources/rawfile/notice/opencc.txt) |

### 依赖源码快照

- [llama.cpp 上游 tar.gz](https://codeload.github.com/ggml-org/llama.cpp/tar.gz/b94959a64d011915d77a5381c7d4846dcda99530) 的 SHA-256 为 `95236643ee80c2e3a9bcad89ba91b4c1701a153fe0311e8d9913936f14882586`。运行 `python -B tools/pack_engine.py <上游文件>` 保留 CPU、头文件、构建文件和许可证，略去不参与文本推理的 vendor 子项目。随包 `native/vendor/llama-b94959a6.tar.gz` 的 SHA-256 为 `8187bbdfefdde123f1e9ed1c8a4be4e16c13a306cfa5f3d42a0024973f3cad91`。
- [ncnn 上游 tar.gz](https://codeload.github.com/Tencent/ncnn/tar.gz/7e36d25cb153092ba87a60530455c7376fedf452) 的 SHA-256 为 `5197a2ea772c97e8bc74547fe37f833d494476603a30bd5216371ea0c1751ba1`。运行 `python -B tools/pack_ocr.py <上游文件>` 保留构建所需文件和原许可。随包 `native/vendor/ncnn-20261020.tar.gz` 的 SHA-256 为 `fa4410cdeec9894624ade47b68871d6cb188f59134850f06aa8d0bc04bba83cd`。
- 工程用 [翻译构建文件](../native/CMakeLists.txt) 和 [识别构建文件](../native/ocr/CMakeLists.txt) 控制目标架构、CPU 能力、符号导出和链接选项。ggml 的 CPU 调度单元使用可移植分支，避免依赖 OHOS 未提供的 Linux 绑核接口。打包脚本会校验归档，升级版本时应核对原始文件及变更，并同步更新固定摘要。

### 识别权重和字表

- `det.bin`、`det.param`、`rec.bin` 和 `rec.param` 对应 [nihui 的 ncnn 转换版本](https://github.com/nihui/ncnn-android-ppocrv5/tree/458269b48a434a4301070f83f7ce90e8fd11180f/app/src/main/assets) 中 `PP_OCRv5_mobile_det.ncnn.*`、`PP_OCRv5_mobile_rec.ncnn.*`。保留内容只缩短文件名。通用字表为 [腾讯 ncnn 的 ppocrv5_dict.h](https://github.com/Tencent/ncnn/blob/7e36d25cb153092ba87a60530455c7376fedf452/examples/ppocrv5_dict.h)，摘要 `bb1f547301014b93bd1182af8f472b7df75330e46a392ebdf5c57a8ebcf57c91`。
- 韩文识别由以下文件在本机转换。上游 master 可能变化，重新生成前检查摘要。

| 输入文件 | SHA-256 |
|---|---|
| [pnnx 20261020 Windows 工具](https://github.com/pnnx/pnnx/releases/download/20261020/pnnx-20261020-windows.zip) | `e4f91348a399a0060a6e7dd323d40427e1cbdcab67469cf1904b5d09b23606c5` |
| [RapidAI 提供的韩文识别 ONNX](https://modelscope.cn/models/RapidAI/RapidOCR/resolve/master/onnx/PP-OCRv5/rec/korean_PP-OCRv5_rec_mobile.onnx) | `cd6e2ea50f6943ca7271eb8c56a877a5a90720b7047fe9c41a2e541a25773c9b` |
| [对应的韩文字表](https://modelscope.cn/models/RapidAI/RapidOCR/resolve/master/paddle/PP-OCRv5/rec/korean_PP-OCRv5_rec_mobile/ppocrv5_korean_dict.txt) | `a88071c68c01707489baa79ebe0405b7beb5cca229f4fc94cc3ef992328802d7` |

将后两项命名为 `ko.onnx`、`ko.txt`，在工作区临时目录运行 `pnnx.exe ko.onnx 'inputshape=[1,3,48,160]' 'inputshape2=[1,3,48,256]' 'fp16=1'`。将 `ko.ncnn.bin` 和 `ko.ncnn.param` 分别以 `ko.bin`、`ko.param` 放入 [OCR 资源目录](../entry/src/main/resources/rawfile/ocr/)，在工程根目录用 `python -B tools/korean_vocab.py <ko.txt 的路径>` 生成 `native/ocr/kodict.h`。ONNX、转换工具与中间文件不进入 HAP。

## 独立模型及测试工具

- [IndexTeam/Index-Translate-2B-GGUF](https://huggingface.co/IndexTeam/Index-Translate-2B-GGUF/tree/3a0eca6ce931d88d00614d427ab3ed8ff0743902) 的官方 Q4_K_M 量化文件，Apache 2.0，SHA-256 为 `044b313d29342bd3b2c77cbb64023ca0d209bd9b3247763f9d162767ef2d746a`。请按[模型说明](MODEL.md)另行获取，并遵循上游许可。模型不进入源码 ZIP、HAP 或用户备份。
- Windows 主机集成测试选用 [llvm-mingw 20261215](https://github.com/mstorsjo/llvm-mingw/releases/tag/20261215) 的 `llvm-mingw-20261215-ucrt-x86_64.zip`，摘要 `3a8a99a53ba23f48e8f9c41214e3170a97aeb1b0b7d9dd2eb4e2c514669a2797`。主机工具和测试二进制均未打包。
- 设备功能以项目所用鸿蒙 SDK 的实际声明为准。可查阅华为的 [Core Vision Kit 文字识别](https://developer.huawei.com/consumer/cn/doc/harmonyOS-references/core-vision-text-recognition-api/)、[ArkTS 动态导入](https://developer.huawei.com/consumer/cn/doc/harmonyos-guides/arkts-dynamic-import/)和[文件哈希](https://developer.huawei.com/consumer/cn/doc/harmonyOS-references/js-apis-file-hash/)。
