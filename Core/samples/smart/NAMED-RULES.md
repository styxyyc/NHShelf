# 命名智能书架交换 v1

[通用输入](named-rules.json) 包含 3 条移动端可用规则和 1 条仅多版本规则。[Windows 实际导出](windows-rules.json) 来自 d6985aa 的合成预览。Android 与鸿蒙在“智能筛选 → 更多”手动选择 JSON。导入先预览，确认后仅添加新名称。隐私或无痕模式不显示交换入口。文件明文保存名称和查询文字，分享前请自行检查。

## 交换范围

UTF-8 JSON 顶层只包含 version（数字 1）和 rules 数组。每条仅有以下六个必填字段。没有作品清单、文件路径、账号、凭据或勾选状态。不要直接序列化应用的持久化对象。

| 字段 | v1 可互通范围 |
| --- | --- |
| name | 非空，最长 28 个 UTF-16 代码单元 |
| state | all、unread、reading、finished |
| query | 标题或作者查询，最长 120 个 UTF-16 代码单元 |
| language | 空字符串、zh、ja、en、ko、multi、und |
| minPages | 0 至 20000 的整数 |
| multiOnly | 布尔值。移动端跳过 true，不放宽成 false |

文件不超过 4 MiB。名称和查询不含控制字符。名称去除首尾空白，忽略大小写。当前账号已有名称优先，文件内首条有效规则优先。Windows 也保留内置书架名称。移动端跳过超出范围、未知条件和不支持的条目，导出时反馈跳过数量。Windows 对格式错误的整个文件拒绝导入。语言 multi 表示多语种，和 multiOnly 无关。

## 定向复核

1. 用空书库导入 windows-rules.json，预览应显示 1 条新增、1 条不支持。English 对应 unread、空查询、en、至少 1 页、multiOnly 为 false。长篇在读仅适用于多版本。
2. 取消后应无新增。确认导入后再导入同一文件，或预先建立带首尾空格、大小写不同的 English，均应跳过重名。
3. Android 执行 :app:testDebugUnitTest --tests "*RuleExchangeTest"。鸿蒙在 HarmonyOS 目录使用 SDK Node 24 执行 node --import ./tests/loader.mjs ./tests/rule-exchange.mjs。两者直接读取这两份样本。
4. 将移动端导出的 English 文件交给 Windows 智能书架导入预览，应保留同样条件。验证时使用空白隔离账号。
