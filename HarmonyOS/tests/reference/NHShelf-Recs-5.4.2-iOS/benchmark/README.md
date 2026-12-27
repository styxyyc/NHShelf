# 在 Mac 上对比推荐排序

本目录可单独用于离线测试。只需 Python 3 标准库即可复算桌面结果。iOS 侧只需将相同输入交给自己的排序器，通过测试导出 ID。不要把这批数据、答案或脚本打进正式应用。

## 先确认参照值

在解压后的 `benchmark` 目录运行以下命令。

```sh
python3 evaluate.py
```

预期 `new.daily.chart` 为 1.0000，`new.favorites.affinity` 为 0.9045，`new.reading.unfamiliarSeed` 为 0.9306。脚本会打印 16 行结果，对照 原评测 challenge.txt 中的 `new.*`。表头中的 `n` 是参与该项均值计算的样本数。

## 输入和输出约定

数据由 Windows 5.4.2 的 MixedInterests 生成，调用原测试的 `Top` 方法取得桌面结果。没有账号内容、书库记录、真实书名或图片。

| 文件 | 用法 |
| --- | --- |
| [cases.json](cases.json) | **排序器唯一的样本输入**。48 组独立的合成读者，`caseId` 为 0–47。每组有从新到旧的 `favorites`、两个 `seeds` 和 300 个 `candidates`。同一编号在不同组代表不同样本，每组重置缓存和历史。 |
| [desktop.json](desktop.json) | 桌面端四组 Top 12，兼作移动端结果文件的结构示例。只在评估阶段读取。 |
| [labels.json](labels.json) | 每组候选 ID 对应的隐藏题材编号，只供评估脚本使用。 |
| [evaluate.py](evaluate.py) | 检查结果格式、样本完整性、重复和池外 ID，再计算指标。没有网络请求，无需安装第三方包。 |

- 书目字段为整数 `id`、`pages`、`likes`，布尔值 `hasVoteCount`，以及 `tags` 字典。字典的每个值是字符串数组，可能缺少某些维度。这里 `pages=0` 表示未知，`likes` 是公开收藏量，和用户点的喜欢分开。正数可直接用，零且 `hasVoteCount=false` 表示未知。
- 候选另有整数 `today/week/total`，分别表示日榜、周榜、总榜名次，1 为榜首，0 表示没有该名次。布尔值 `related` 复现原模拟器的固定标记。**原测试换起点时仍复用这一个标记**，实际应用应按起点分别请求与缓存相关性，不能跨起点复用。
- 输入固定为本地日 2026-12-14，原测试时刻为 `2026-12-14T00:00:00Z`，在 UTC+8 运行。轮次 0，探索 20%，自动语言，未投票、无阅读历史、无其他队列。四次运行相互独立，同一组共享候选。生产排序有随机因素时，测试注入固定种子并记录。
- 独立评估排序和重排。直接把 300 本视为已进入排序的集合，**测试中**跳过网络召回、跨模式曝光、跟读入池判定和版本过滤，保持与 原测试入口 一致。生产路径仍应严格执行这些规则，另用集成测试验证。
- 每组输出一个对象，字段 `caseId`、`daily`、`favorites`、`similarA`、`similarB`。后四项均为 12 个按推荐顺序排列的不同候选整数 ID。A 使用 `seeds[0]`，B 使用 `seeds[1]`。整个结果文件是 48 个对象组成的 UTF-8 JSON 数组。请用排序器实际输出，跨列表允许重合。

### 建议的测试过程

```text
对每个 case 建立独立的收藏快照
  用同一份候选分别跑每日、收藏、跟读 A、跟读 B
  每次取前 12 个 ID 并检查理由非空
  按 caseId 保存四份结果
写出单个结果数组
```

将优化前后结果保存为 `before.json` 和 `after.json`，路径可替换成实际文件路径。

```sh
python3 evaluate.py before.json after.json --split dev
python3 evaluate.py before.json after.json --split holdout
python3 evaluate.py before.json after.json
```

脚本总会列出桌面结果，可只提供一个额外文件。分组只影响汇总，各文件都要有完整 48 组。开发组为 0–31，保留组为 32–47，每组都覆盖 1、5、24、160 本收藏的读者。先用开发组定位问题，确定方案后再看保留组。题库、桌面结果和生成规则都公开，保留组不能充当独立盲测。杜绝根据 caseId、书目编号、合成标签中的数字或题材答案推断偏好。

## 怎么读结果

| 指标（省略 new.） | 口径 |
| --- | --- |
| daily.chart | 每日 Top 12 中有日榜或周榜名次的比例。 |
| favorites.affinity、favorites.1 / 5 / 24 / 160 | 收藏 Top 12 中属于预设三类主要兴趣的比例，以及按收藏量分组的均值。 |
| reading.overlappingSeed、reading.unfamiliarSeed | 跟读 A、B 分别命中起点题材的比例。A 与收藏兴趣有交集，B 是陌生题材。 |
| reading.crossSeed、overlap.* | 两个列表相同 ID 数除以 12。跨模式比较取跟读 A。低重合要结合各模式目标命中一起看。 |
| artists.favorites、artists.reading | 收藏与跟读 A 的不同非空署名数，按每本书署名拼接后去重。 |
| adjacent | 每个列表的 11 对相邻项中，相同非空署名所占的比例，再对每日、收藏、跟读 A 取平均。 |
| maxTopic | 收藏榜单中出现最多的同一题材的本数，越高越集中。 |

这些指标取样本均值。它们大多考察入选集合，无法单独衡量首位好坏。可另报首三位目标命中、带位置折扣的 nDCG@12 和每组最差变化。手机端应增加错位返回、真实曝光、网络成本、同作误判和响应延迟测试。若新算法只在这批规则化样本上变好，请保留旧方案并更换生成规则复测。
