# SkyWiggle 桌面控制版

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

## [v0.3.1 更新](https://github.com/twu3202/SkyWiggle/releases/tag/v0.3.1)

- 两端的数字按键定位更稳。每端 1,920 个合成样例中，1,712 次定位正确，208 次转手选，未出现错误落点。
- Windows 可以在一条指令里给两个窗口分别输入不同内容，混用引号也能正确区分。
- Mac 能合并分段听写的数字指令，点击后会先检查插入点再恢复输入栏。
