# 开发状态

**1.4.0（8）· 2026-12-28 · HarmonyOS 7.0.0.130**

| 项目 | 本版结果 |
|---|---|
| 工程 | ArkTS、ArkUI、Stage，保留 `com.nhshelf.reader` 和书库格式 1 |
| 本轮范围 | 启动恢复、跨版本读档、在线失败重试、发现、书架、详情和阅读交互 |
| 发行包 | [未签名 Release HAP](https://github.com/styxyyc/NHShelf/releases/tag/harmonyos-v1.4.0-8)，26,818,168 字节，arm64-v8a |
| 自动回归 | 133 组主机测试、6 个独立进程的升级验证、8 组 SDK 阅读与导航、10 组 SDK 文字操作 |
| 签名、安装、模拟器、真机 | 均未执行。HDC 未发现可用设备，没有启动可用的系统模拟器 |
| 已知风险 | 旧版 SCA-AL00 白屏退出原因未确认。系统权限、窗口避让、冷启动、平台网络和实况窗需签名后验证 |

**下一步**　在 SCA-AL00 与 MRDI-W10 各执行一次[最短复测](docs/RETEST.md)，先检查离线冷启动，再做覆盖升级和断网重开。保留原签名、书库及上一个版本的安装包。

[变更记录](CHANGELOG.md) · [逐项验收](ACCEPTANCE.md) · [测试证据与边界](TEST_REPORT.md) · [构建指南](BUILD.md)
