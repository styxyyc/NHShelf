# 给 Mac 会话的智能书架接入说明

- 从提交 `2a2975b` 取 `Core/samples/smart/`。先确认 Apple 目标真正链接含 `op = smart` 的 Rust 静态库。ABI 1 不能单独证明支持。使用现有 `AppleCore.discovery(request, as: [String].self)`，返回 nil 应显示不可用，空数组才表示没有匹配内容。
- 将 `SmartCheck.swift` 放进与 AppleCore 同模块的测试目标，调用 `try SmartCheck.verify(request: requestData, cases: casesData)`，传入 `request.json` 和 `cases.json` 的原始 Data。基准输出为 `["007","本地🌙"]`。Windows 对这 16 例做了验证，Apple 编译和设备测试仍需在 Mac 完成。
- 按阅读版本传一项，id 用稳定版本键原文，保留前导零。多版本组内每项的 multi 都为 true。先按当前搜索条件限制候选，再交给 Rust 进行组合筛选。最后按原书库顺序折回版本组，默认版命中时优先展示，否则显示首个命中版本，不改默认版本。不能用一个版本的语言搭配另一个版本的进度。
- 语言用书库代码 zh、ja、en、ko、multi、und，空规则不限。multi 语言与多版本开关 multiOnly 无关。不要直接传本地化名称或地区代码。state 用 all、unread、reading、finished。finished 布尔值由宿主按当前版进度给出，Windows 用有效总页数且最远页达到总页数。否则 current 或 furthest 大于零算在读。query 在标题或作者内匹配，minPages 含边界。
- 建议沿用 iPad 书库标题菜单与现有搜索、点封面阅读、返回原位的手势。增加预设和自定义规则编辑，不新增顶层导航。按账号保存规则和选中项，阅读返回时刷新。删除书架只删规则，不动文件、版本组或进度。
