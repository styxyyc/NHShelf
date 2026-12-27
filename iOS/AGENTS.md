# NHshelf 开发与测试空间管理

- 开始前用 `df -k .`、`du -sk .build`、`xcrun simctl list devices -j` 检查空间与设备。核对 xcodebuild、XCTest 和打开文件。其他任务占用的设备、结果目录及缓存一律跳过，禁止终止其他任务。
- 日常使用 `Scripts/xcode.sh test`、`iphone` 或 `ipad`，串行复用 iPhone 17 Pro Max 和 iPad Air 11 英寸（M4）。避开正在使用的设备，可用 NHSHELF_IPHONE_UDID 和 NHSHELF_IPAD_UDID 选定空闲设备。缺设备时停止，禁止自动复制、全局 erase、shutdown all 或 delete unavailable。
- 仅在必须隔离安装数据时，先 build，再用 `Scripts/smoke-isolated.sh` 验证启动。其他临时设备也须记录本轮 create 返回的 UDID，在退出、失败或中断时通过 trap 或 finally 关闭并删除该 UDID。禁止按名称批删。强制中止后逐一核对归属再处理。
- 测试列表通过内存传递。临时截图、录像、解压及调试文件用 TemporaryDirectory 或 mktemp 加退出清理，只删除本轮目录。需交付的资料另存。每轮结束检查遗留设备、目录和空间变化。
- 只轮换 .build/TestRuns 中本脚本已写 .done 的报告，每个设备系列最多 3 份，保留最近一次完整通过的报告。用同名 .keep 替换扩展名作为旁置标记以豁免对应报告。中断未标记的结果和历史审计资料须人工核实。
- 构建缓存按用途各复用一套 .build/DerivedData（测试）、AppDerivedData（运行）、ArchiveDerivedData（归档）和 modules（本地 Swift），禁止按设备、版本或日期累积副本。特殊隔离构建放在本轮临时目录并在退出时清除。只在无占用时清理本项目可重建缓存。
- 保护源码、Git、配置、签名、Builds、正式归档及审计引用。禁止清空整个 .build、共享 Xcode 缓存或其他项目。用途不明的内容保留，可能丢失数据时先列清单，取得明确确认再操作。
- 保留 1.0.0、当前版和上一版的回滚资料、正式验收报告及 .build/revision-baseline。1.0.0 原始结果为 phone-final、phone17e-final、mini-final、large-pro-13 四份 xcresult。不要因机型退出适配而删除版本证据。
