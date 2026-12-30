# 只读翻译版本建议

基线 d4ee30e。使用当前身份的 LocalLibrary.Editions() 和已完成下载的 Api.Book 快照。模块不连接网站、不打开文件、不写书库。调用方在用户主动检查时取快照，切换身份后丢弃过期结果。

```csharp
var token = session.Token;
var groups = library.Editions();
var completed = manager.Jobs
    .Where(j => j.State == Phase.Completed && j.Metadata != null && j.File != null)
    .Select(j => (Path: j.File, Metadata: j.Metadata)).ToArray();
var suggestions = await Task.Run(() => Shelf.Library.EditionSuggestions.Find(groups, completed), token);
if (token.IsCancellationRequested) return;
```

展示每组 OriginalTitle、Candidates 中的 Entry 及 Language。交给现有手动版本选择流程复核，确认前重新核对当前身份、原分组和文件。不要自动调用 GroupEditions。

- 只接受未分组、路径对应唯一下载、站点编号与页数一致的条目。实际 LibraryEntry 没有语言或翻译来源字段。Related 表示相似作品，不能用作翻译关系。
- 对照完整日文原题、英文标题、Pretty 标题、作者标签 ID 集合和页数。仅做 Unicode 兼容规范化、边缘空格处理、去除与实际语言一致的末尾方括号语言标签。保留卷号、章节、番外说明和标点。原题至少四个字母或文字字符，过短和部分通用标题跳过。
- 依据站点 language 标签及现有 PublicationLanguage 规则，每本须有唯一明确语种，整组语种不得重复。仅 translated、无文字、多语、同语种多个候选或同站点编号均不建议。
- 优先避免误配。没有已完成下载元数据、手动导入、标题翻译差异大、额外译者页或不同译本署名时可能漏报。既有数据完全缺失卷别差异时无法从元数据保证身份，仍须人工确认。不会重新打开归档核验磁盘变化。
- PowerShell 7 运行 `./StudioWin/Library/CheckEditionSuggestions.ps1 -CoreDll <可信的nhshelf_core.dll路径>`。只在临时目录创建合成 CBZ 和书库，使用现有书库导入及分组接口验证。
