# Figma → WinCC V8.1 PDL 转换器（figma2pdl）

把 Figma 中的一个 Frame 直接生成为 WinCC V8.1 经典版 Graphics Designer 的 **原生 .Pdl 画面**：文字、矩形、圆角矩形、椭圆、线条保持为原生对象（可继续在 Graphics Designer 中编辑、动态化），WinCC 无法原生表达的内容（矢量图标、图片、渐变、阴影等）以内嵌 PNG/SVG 对象补齐。PDL 自包含，不依赖外部图片文件。

## 前提
1. 本机已安装 WinCC V8.1，并用 WinCC Explorer 打开目标工程（或 `-Project <.mcp>`；通过 CLI 的 `figma` 命令调用时自动传入当前工程）。
2. Figma 个人访问令牌（Personal Access Token，`figd_...`，需要 `file_content:read` 权限）和设计稿链接。
3. 不需要 Node/Python；使用本机 .NET Framework 4.8 与 WinCC 自带 Interop 编译（`build.ps1`）。

## 用法
```powershell
cd <wincc-cli>\figma2pdl
# 第一次：带令牌并加密保存（DPAPI，仅当前 Windows 用户可解密）
.\figma2pdl.ps1 -Url "https://www.figma.com/design/<KEY>/<名称>?node-id=12-345" -Token "figd_xxx" -SaveToken
# 之后：直接给链接（链接里的 node-id 就是要转换的 Frame）
.\figma2pdl.ps1 -Url "<链接>" -Picture "运行总览" -Open
# 链接里没有 node-id：列出文件中的所有 Frame 再选
.\figma2pdl.ps1 -Url "<链接>" -List
.\figma2pdl.ps1 -Url "<链接>" -Node 12:345
```
脚本会自动切换到 32 位 STA PowerShell（WinCC 自动化要求）。

| 参数 | 作用 |
|---|---|
| `-Picture` | PDL 名称（默认用 Frame 名，空格转 `_`） |
| `-Overwrite` | 覆盖同名画面（WinCC 会自动留 `.sav` 备份）；默认生成 `_2`、`_3` 新文件 |
| `-Open` | 完成后在 Graphics Designer 中打开 |
| `-DryRun` | 只拉取与映射，生成 `plan.json`，不写 WinCC |
| `-SmoothShapes` | 圆角矩形/椭圆改用抗锯齿 SVG（WinCC 原生圆角无抗锯齿，但原生对象更便于动态化） |
| `-NoGroups` / `-NoShadows` | 不建 WinCC 组 / 不生成阴影层 |
| `-ReferenceImages` | 图片放到 `GraCS\Figma\...` 并引用（默认内嵌到 PDL） |
| `-OutDir` | PDL 输出目录（默认当前工程 GraCS） |
| `-Offline` | 只用上次缓存的 Figma 响应 |
| `-Scale 2` | Figma 渲染（图标、图片、图片填充）按 2 倍下载，对象大小不变；运行系统放大时不糊 |
| `-Outside <#RRGGBB>` | 根节点是圆角面板（弹窗）时：画面背景用面板外面露出的颜色，面板本身画成抗锯齿圆角形状 |
| `-Fixture` / `-FixtureRenders` / `-FixtureReference` | 用本地的节点 JSON 和渲染图代替 Figma 接口（`cli-anything-wincc\tools\figma-popups.ps1` 用它绕开 nodes 接口限流） |
| `-ContentOnly` / `-Pages a,b` | 与 `-Framework` 一起用：只生成（指定页面的）内容画面，不改主框架 |

## 速度（12-25）

写 WinCC 画面不再一个对象一个对象地调 COM：整张画面先记成一份操作清单（`add / set / group / cyclic / vbs` ……），由图形编辑器里的一个 VBA 宏一次执行，再从这里保存、重新打开核对。318 个对象 33 s → 3.3 s，679 个对象 61 s → 7 s，对照图里“去掉不可见对象”的 23 s → 0.3 s（网络请求和图片下载不在其中）。结果和原来的路径逐个对象比对过，完全一致；宏用不了或某个操作失败时自动退回原来的 COM 写法（报告里有一条警告）。`WINCC_CLI_NO_VBA=1` 强制走 COM，`WINCC_CLI_PROFILE=1` 打印每一步耗时。本目录必须在 wincc-cli 仓库里编译：`build.ps1` 会把 `..\src\utils\` 里的宏宿主一起编进 `Figma2Pdl.dll`。

## 输出（`work\<fileKey>_<nodeId>\`）
- `.Pdl` 写入工程 `GraCS`（或 `-OutDir`），保存后自动重开核对对象数。
- `figma.png`（Figma 官方渲染）、`wincc.png`（Graphics Designer 真实渲染：默认走 EMF 导出，不显示也不截取任何窗口，嵌入图片的透明通道会丢；环境变量 `FIGMA2PDL_CAPTURE=window` 改回屏幕截图）、`compare.png`（并排 + 差异热图）、`report.md`（相似度、映射统计、警告）、`plan.json`（中间映射）。
- 每个 WinCC 对象的 `UserData` = `figma:<节点ID>`，便于以后按 Figma 节点增量同步。

## 映射规则
| Figma | WinCC 结果 |
|---|---|
| TEXT | `HMIStaticText`：FontSize=Figma px（1:1，已实测），字体映射到本机字体（PingFang/思源→微软雅黑，Inter/Roboto→Segoe UI，DIN→Bahnschrift），按 GDI 实测宽度自动折行；行高与 WinCC 自然行高不一致时按行拆分并精确定位 |
| RECTANGLE / FRAME 背景 | `HMIRectangle` / `HMIRoundRectangle`（固定像素模式，值=2r），描边 INSIDE/CENTER/OUTSIDE 精确处理，单边描边拆成细矩形 |
| ELLIPSE、水平/垂直 LINE | `HMIEllipse`、细矩形；斜线/虚线 → `HMILine` |
| 渐变、不等圆角、被圆角父容器裁切的子矩形 | 生成 SVG → `HMISVGObject`（抗锯齿） |
| DROP_SHADOW | 本地高斯模糊 PNG 置于原生形状下方 |
| VECTOR / 布尔运算 / 遮罩 / 图片 / 模糊 / 小图标组 | Figma 官方渲染 PNG → `HMIGraphicObject`（内嵌，保留 Alpha） |
| Frame/Group/Instance | WinCC 组（保持层级与 Z 序） |
| 透明度 | `Transparency`（0~100） |

## 画面窗口框架（-Framework）
多个页面转换完成后，可整理成「主框架 + 画面窗口」结构：
```powershell
.\figma2pdl.ps1 -Framework .\framework.json
```
`framework.json`（本项目已配置）：
| 字段 | 含义 |
|---|---|
| `Main` | 主框架画面名（`Start`） |
| `Content` | 画面窗口区域 x,y,w,h（`140,140,1780,905`，即侧栏右侧、二级导航下方、页脚上方） |
| `TabRegion` / `SideRegion` | 站点页签区域 / 左侧页面导航区域 |
| `Pages` | 每页：转换任务目录 `Job`、画面名 `Picture`、站点 `Station`（与页签文字一致）、页面 `Page`（与侧栏文字一致）、`Default` |

生成结果：
- `Start.Pdl`：页头、站点页签、二级导航、左侧栏、页脚（实时时钟，VBS 1 s 动态）+ 画面窗口 `Nav_Content`。
- 内容画面 `A-Overview.Pdl`、`A-Parameters.Pdl`、`B-Overview.Pdl`：只含内容区（1780×905），背景光晕已裁切延续。
- 导航（原生 VBS OnClick，保存重开后均为 Compiled）：
  - 站点页签 `Nav_Hit_S1`(站点A) / `Nav_Hit_S2`(站点B)：切换 `Nav_Content.PictureName`，页签背景/文字变色；该站点没有当前页面时回到该站点第一页。
  - 侧栏 `Nav_Hit_P1`(壓實轉運) / `Nav_Hit_P2`(参数设置)：切换页面，图标在选中/未选中两种状态间切换；当前站点没有该页面时不动作。
  - 状态保存在隐藏文本 `Nav_State_Station` / `Nav_State_Page`，不新建变量。
- 命名约定：`Nav_TabBg_NN`/`Nav_TabTxt_NN`（页签，按从左到右编号）、`Nav_SideOn_Pn`/`Nav_SideOff_Pn`/`Nav_SideTxt_Pn`、`Nav_ClockDate`/`Nav_ClockTime`。脚本对象都放在组外，`ScreenItems("名称")` 可直接访问。
- 新增页面（主框架已经加过导航、时钟、模拟时）：先转换该 Figma 页面，把它加入 `Pages`，再只生成它的内容画面，主框架不动：
  ```powershell
  .\figma2pdl.ps1 -Framework .\framework.json -ContentOnly -Pages "C-Overview,C-Unit1"
  ```
  - `-Pages` 必须写明页面：已有的内容画面上有后加的按钮、I/O 域、繁体文字，重写会丢掉。加 `-DryRun` 只列出会写哪些画面。
  - 核对方式：设计器真实渲染贴回 Figma 整页渲染图，比较内容区。
  - 导航由 cli-anything-wincc 的 `nav apply` 负责（站点、侧栏、页面表在它的 `configs\nav.json`）。
- 重新整理全部：把页面加入 `Pages` 重新执行 `-Framework`，会重写主框架和所有内容画面。整理前的整页版本备份在 `work\framework\fullpage_backup`。
- 运行：WinCC Explorer 中把 `Start.Pdl` 设为起始画面后激活运行系统。设计器里画面窗口只显示占位缩略图，隐藏对象也会被画出来，这些都是设计期表现。

## 当前限制
- 字间距、删除线、混合字符样式（取主样式）、INNER_SHADOW/背景模糊不能原生表达，会在报告中列出。
- 只处理视觉层，不创建变量、不绑定 PLC；动态化（变量、按钮动作、图形列表动画）可在生成后用 WinCC 原生方式或后续扩展的命名约定实现。
- 文字只写入当前编辑语言（本工程 2052）。
- 字体回退会让个别文字宽度与 Figma 略有差异（已自动加宽文本框避免裁字）。

## 自检
```powershell
.\figma2pdl.ps1 -Fixture .\test\fixture\nodes.json -FixtureRenders .\test\fixture\renders -Picture F2P_SelfTest -Job selftest -OutDir .\work\selftest\pdl -Overwrite
```
离线样例（仪表盘：阴影卡片、渐变进度、裁切头部、段落、旋转文字、半透明、图片、图标、按钮），生成 101 个原生对象，保存重开通过；不写入工程 GraCS。