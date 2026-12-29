# MaxTool

**简体中文** · [English](README.en.md)

MaxTool 是一款 Windows 游戏与掌机管理工具。主窗口用来配置和检查状态；游戏内快捷侧栏只提供当前设备和游戏支持的常用控制。

## 从哪里开始

| 要做的事 | 在 MaxTool 里找 |
| --- | --- |
| 查看功耗、温度、风扇或浮窗状态 | **快捷总控**。设备不支持或没有读回时，不视为设置已生效。 |
| 找游戏、查看存档或管理画质组件 | **游戏中心**。移出游戏列表不是卸载游戏。画质兼容提示来自本机登记和检查，不是逐游戏实测结论。 |
| 为单个游戏设置处理器范围和优先级 | **CPU 调度 → 核心调度 → 深度调优**。保存方案与本局读回分开显示。 |
| 查看或调整 Windows 偏好 | **系统设置**。原生项目先预览再应用；标为 Windows 设置入口的项目只会打开对应页面。已验证的本工具更改可申请还原。 |
| 查找版本、数据位置和旧版偏好迁移 | **关于 → 版本与数据位置**。先核对差异，确认后才迁入受支持的显示偏好。 |

硬件控制、手柄、热键及第三方组件的可用性取决于设备、驱动和 Windows 版本。此仓库是源码，不包含所有用户可选组件，也不是安装包。

## 构建

Windows 构建需要 .NET 8 SDK 和 Windows 桌面构建工具；桌面界面使用 WebView2。参考[构建与验证说明](docs/build-053.md)，在副本中编译与测试。不要用源码增量直接覆盖正在使用的安装目录或用户设置。

## 版权与许可

- **本项目许可**：MaxTool 源码采用 **[PolyForm Shield License 1.0.0](LICENSE)** 发布（源码可见、禁止用于制作同类竞品；如需商业授权请联系版权所有者）。
  - `Required Notice: Copyright (c) 2026 Bn-Looo (https://github.com/Bn-Looo/MaxTool)`
- **商标保留**：`MaxTool` 名称与图标归原作者所有，不随源码许可一并授权。
- **第三方致谢与上游声明**：感谢 PawnIO、OptiScaler、Fakenvapi、MFG-Unlocker 与 Frayxel 等项目。它们是独立组件；是否可用取决于所安装的组件和设备，不能从本仓库推定已随应用分发。本项目包含由早期 MIT 版本 HaloDeck 派生的内容（Copyright (c) 2026 HaloDeck Contributors），完整上游 MIT 许可及各第三方依赖声明见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
