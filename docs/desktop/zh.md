# SkyWiggle 桌面控制版

连续请求下，同一画面换目标的桌面视觉推理中位数为 **66 微秒**（英特尔酷睿 i5-14600KF）和 **83 微秒**（Apple M5）。计时从内存中的像素到动作提议。[查看间隔约 200 毫秒的测试](results.md#paced-replay)。

一个输入栏就能开始。支持直接输入中文或英文指令，界面固定为英文。视觉策略采用 Looped Transformer，在本地 CPU 上运行，无需独立显卡或模型服务。Windows 窗口采集仍使用 Direct3D 11。项目独立开发，交互参考 [OpenAI Skydive](https://openai.com/index/meet-skydive/)。

![Windows 版初始输入栏](command-bar.png)

Windows 解压整个便携包并打开 `SkyWiggle.exe`，输入 `practice` 打开练习窗口。Mac 版面向 Apple silicon，支持 macOS 14 及以上系统。两版能发送真实桌面输入，建议在隔离环境中试用。Windows 包未签名，Mac 仅作本地签名，未公证。

| 任务 | Windows | macOS |
|---|---|---|
| 选择窗口 | Ctrl+L | ⌘L |
| 进入目录 | 打开 D 盘里的资料 | 打开访达，然后打开下载 |
| 在目标窗口操作 | 向下滚动、点击6键 | 向下滚动、点击6键 |
| 停止并收起 | 输入栏按 Esc | 输入栏按 Esc |
| 恢复 | 点击任务栏图标 | 点击程序坞图标 |
| 可选听写 | 本地普通话 | macOS 26 及以上，按系统偏好使用已安装的英语或普通话资源 |

听写只生成草稿。静音约 700 毫秒可手动定稿，自动收尾约需 1.6 秒。请核对识别文字、目标和落点。已经发出的操作不能保证撤销。

[性能实测](results.md) · [返回首页](../../README.md)

## [v0.3.3 更新](https://github.com/twu3202/SkyWiggle/releases/tag/v0.3.3)

- Windows 和 Mac 都在定位完成后并行保存画面。再次请求时，只有逐字节核对一致才复用视觉特征。
- Windows 只为 SkyWiggle 自己的进程请求高性能调度，保留已有的显式节能策略，不修改整机电源计划。
- 两端每轮与 v0.3.2 对照 10,800 次，动作输出逐字节一致。
