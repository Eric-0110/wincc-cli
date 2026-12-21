# WinCC V8.1 画面生成：实测要点（2026-12-01，本机 V8.01.00.00_01.74.00.09）

依据：两份交付资料（`WinCC_AI_完整技术交付与云端接入.md`，V8.0 环境；`AquaOps_视觉优化V3` 原生工程，含 `AquaNativeGraphics.cs`）、本机 V8.1 帮助（WhatsNew / Properties / Screens / VBA Reference）、类型库反射，以及本机 Graphics Designer 的实际渲染测量。证据文件在 `knowledge\` 与 `work\calib\`。

## 1. 基本原理（与交付资料一致）
- PDL 是 OLE 复合文档（`D0 CF 11 E0`），没有公开格式；只能通过 Graphics Designer 自动化 `Grafexe.Application` 生成，宿主须为 **32 位 + STA**，且 WinCC Explorer 已打开工程（否则 COM 启动报 `CO_E_SERVER_EXEC_FAILURE`）。
- 对象都是通用 `HMIObject` + `Properties` 集合（类型库里没有按形状划分的接口）；`AddHMIObject(name, "HMIxxx")` 创建对象。
- 变量、文本库、图形列表属于工程级配置（ASO / ProjectOrganization），与 PDL 分离；纯视觉转换不需要触碰它们。
- 本机工程：`MyProject.mcp`，数据语言 2052，Designer 自动化可用，项目设计不是 “WinCC Classic”（PNG/SVG 可用）。

## 2. V8.1 实测行为（含与 V8.0 资料不同之处）
| 项 | 实测结论 | 证据 |
|---|---|---|
| 字号 | `FontSize` = 字体 em 高度（画面像素）：EMF 中 `lfHeight = -FontSize`，Arial/微软雅黑/Segoe UI 一致 → Figma px **1:1**（资料中“按点、乘 4/3”的假设不成立） | calib-trace.txt |
| 文本布局 | GDI 字符格模型：无内边距（仅扣除边框宽）；`AlignmentLeft/Top` 0/1/2；垂直居中按 ascent+descent；**静态文本不自动换行**，只认 CRLF；超出对象框被裁剪 | calib-trace.txt |
| 圆角 | `CornerRadiusMode=True` 为固定像素，但 **值 = 圆角直径**（20→半径 10）；False 为半宽/半高百分比 | visual-calib.txt |
| 边框 | `DrawInsideFrame=True` 内描边（PS_INSIDEFRAME），False 居中描边 | calib-trace.txt |
| 透明 | `Transparency` 0–100 对填充和文字都生效（帮助称文字仅 100 有效，实测 50 也生效） | designer-picture.png |
| PNG/SVG | `HMIGraphicObject`/`HMISVGObject` 可内嵌（`PicReferenced/PictureReferenced=False`），完整 Alpha、SVG 渐变/透明正常；**设置 PictureName 时 Designer 会把源文件复制到 GraCS 根目录**（转换器用唯一文件名暂存并在保存后清理） | 实测 |
| 抗锯齿 | 原生圆角/椭圆无抗锯齿；SVG 对象抗锯齿 | 像素分析 |
| 缩放 | Designer 为 DPI 感知：150% 系统缩放下，100% 视图 1 画面像素 = 1 物理像素 | visual-calib.txt |
| 文档 | `Documents.Add(2)`（不可见）上 `AddHMIObject` 全部 E_FAIL；用 `Add(1)` + 隐藏应用；`Open(path, 2)` 读取校验可用；`Close()` 直接丢弃未保存修改 | probe |
| 导出 | `Export(EMF)` 只导出当前选中对象（需先 `Selection.DeselectAll()`）；EMF 不含透明/Alpha，仅作结构参考 | calib |
| 线/多边形 | `Index` + `ActualPointLeft/Top`（画面绝对坐标）；写入与当前值相同的值会被忽略，需先写一个不同值 | calib-trace.txt |
| 属性访问 | `Properties.Item(name)` 可按名取，比遍历快约 4 倍；PowerShell 晚绑定写 Boolean 报“指定的转换无效”，需 C# 早绑定 | 实测 |
| 计数/保存 | `HMIObjects.Count` 是平铺计数（含组和组成员）；覆盖保存自动生成 `.sav` 备份 | 实测 |
| 组 | 选中对象后 `Selection.CreateGroup()`，组可嵌套，保持 Z 序 | 实测 |
| 旋转 | 静态文本/线/多边形/SVG 有 `RotationAngle`，顺时针、绕对象左上角 | calib-trace.txt |

## 3. V8.1 新能力（帮助 WhatsNew）
- 图形对象/按钮/圆按钮/状态显示可直接使用 SVG；新增 SVGHMI 可动态 SVG（属性驱动颜色、位置、旋转、显隐、文字）。
- 新设计 WinCC Neo Bright/Dark/Lava/Ocean，中央调色板支持颜色索引引用。
- Custom Web Control 支持 windowless/windowed 渲染模式；WinCC Explorer 新首页、全工程搜索。
- 注意：项目设计若为 “WinCC Classic”，图形对象不支持 PNG。

## 4. 与两份交付资料的关系
- 8108 网站链路（AI scene → CloudConverter）与 AquaOps 生成器的核心调用（`AddHMIObject`、属性写入、`CreateDynamic`、`AddAction`、保存重开校验）在 V8.1 上同样适用；figma2pdl 复用了这些做法，并按 V8.1 实测修正了字号、圆角、透明、文档模式等细节。
- figma2pdl 只负责视觉层；需要变量/动画/按钮动作时，可沿用交付资料中的 ASO 变量、图形列表、VBS 动态方案，或按 Figma 图层命名约定扩展。
## 5. 第二轮实测补充（2026-12-02，真实 Figma 页面）
| 项 | 结论 |
|---|---|
| 静态文本水平内边距 | 设计器屏幕渲染左右各缩进 FontSize/6（12→2、24→4、48→8 px），居中不变；垂直方向与 GDI 完全一致。转换器把文本框左右各加宽 FontSize/6 抵消（EMF 导出看不到此内边距） |
| 文字宽度 | 与 GDI `GetTextExtentPoint32` 一致（±1 px），转换器按 GDI 实测排版、按基线定位 |
| 控制字符 | 单独的 CR 在 WinCC 文本里会换行，Figma 中只占约 1 em 宽；转换器移除并补偿位移 |
| `Document.Path` | 返回完整文件路径（不是目录） |
| 视图 | 文档打开后再最大化设计器窗口会让页面居中偏移；`ScrollPosX/Y` 设置无效；`Document.Refresh(...)` 返回 E_FAIL。先最大化再打开文档，缩放 25→100 可让页面回到左上角 |
| 设计期显示 | 设计器会画出 `Visible=False` 的对象；画面窗口只显示「画面窗口: xxx.Pdl」占位与缩略图（Ctrl+双击打开） |
| 关闭 | 已修改的可见文档 `Close()` 偶尔失败而不报错——验证截图只在临时副本上进行，绝不在工程画面上加标记 |
| 可见性与速度 | 设计器可见时，大量 `Selection`/`CreateGroup` 会触发属性窗口刷新，写入速度下降约 3 倍；写入时保持隐藏 |
| Figma 图片 | `scaleMode: STRETCH` + `imageTransform` 是裁剪；`filters.exposure` 等需要额外处理；带 LAYER_BLUR 的节点导出图未被父级裁切，需按「节点框 + 模糊半径」定位 |