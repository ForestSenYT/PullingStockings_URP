# GitHub Issues

在 ForestSenYT/PullingStockings_URP 中用 GitHub Issues 管理工单和规格。
首次写入前用 `gh repo view --json nameWithOwner` 核对目标仓库。

- 用 `gh issue list` 和 `gh issue view` 检索工单，读取正文、标签和评论。
- 用 `gh issue create` 发布工单，长正文用 `--body-file`。
- 用 `--parent` 建立父子关系，用 `--blocked-by` 记录前置任务。
  若不可用，在正文中用 `Part of #编号` 和 `Blocked by #编号` 记录。
- 用 `gh issue edit` 调整标签。关闭前先用 `gh issue comment` 说明原因，
  再用 `gh issue close` 关闭。

PRs as a request surface: no

使用 wayfinder 时，以 `wayfinder:map` 工单组织子任务。
按顺序选择尚未指派且没有未完成前置任务的开放工单。
领取后指派给自己，完成后将结论和链接写回主工单。
