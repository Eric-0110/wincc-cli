# WinCC V8.1 Agent Harness：分析与操作规程（SOP）

本文件对应 CLI-Anything `HARNESS.md` 的 Phase 1–2（后端分析、CLI 设计），记录本工程实测得到的 WinCC V8.1 行为。

## 1. 真实后端（CLI 只调用它们，不自己实现）
| 层 | 真实接口 | 用途 | 前提 |
|---|---|---|---|
| 工程 | WinCC Explorer（`WinCCExplorer.exe <mcp>`），`WinCC.ProjectOrganization.1` → `FindProjectByDSN` | 打开工程、取得 ASO | 工程必须在 Explorer 中打开 |
| 画面 | Graphics Designer 自动化 `Grafexe.Application`（Interop.GRAFEXELib） | 读写 PDL 对象、属性、事件 VBS、动态 | 32 位 + STA；Explorer 未开时 COM 约 50 s 后报 `CO_E_SERVER_EXEC_FAILURE`，所以 CLI 先检查 Explorer |
| 配置 | ASO（32 位进程内 COM）：`WinCC.CCTextRDPAso.1` 文本库、`WinCC.CCTransmuterRDPAso.1` 文本/图形列表、`WinCC.CCDmRDPAso.1` 变量 | 创建图形列表、文本、内部变量 | 只能 32 位进程加载 |
| 配置数据库 | SQL Server `.\WINCC`，库名 = DSN | **只读**核对（计数、查重、回读） | 所有写入都走 ASO，不直接改表 |
| Figma | figma2pdl（Figma REST → Designer） | 设计稿转 PDL、画面截图 | Figma 令牌已加密保存 |

## 2. 数据模型
- **PDL**：二进制，无公开格式；对象 = `HMIObject` + `Properties` 集合；组可嵌套；事件（OnClick 等）挂 VBS 动作；属性动态 = 变量直连触发器或周期 VBS。
- **图形列表**：`ResourceList`（名称，DATATYPE 0 / RESOURCETYPE 1）→ `ResourceListData`（Index 范围、缺省、TEXTID）→ `TXTTable`（各语言图片相对路径）→ `GraCS` 中的 PNG。
- **变量**：`MCPTVARIABLEDESC`；DM ASO 的 32 字段记录（类型 8 = 32 位浮点，连接 0 = 内部）；变量组 `MCPTVARGROUP`。
- **文字**：对象文字按语言存（`LDTexts`）；本工程只用 2052 槽位，内容已是繁体。

## 3. GUI 操作 → API
| GUI 操作 | API | CLI |
|---|---|---|
| 文本和图形列表编辑器新建列表 / 条目 | Transmuter ASO `Create`（列表、范围），Text ASO `Create`（路径） | `graphiclist apply` |
| 变量管理新建内部变量 | DM ASO `ENUM_DM_TAG` Read 模板 → Create | `tag create`、`iofield tags` |
| 画面里放状态显示、I/O 域、文字 | `HMIObjects.AddHMIObject(name, "HMIStatusDisplay")` 等 + 属性 | `seqbutton/iofield/nav apply` |
| 动态对话框 / 变量连接 | `Property.CreateDynamic(VariableDirect, tag)` | `iofield pictures` |
| 事件 VBS | `Events["OnClick"].Actions.AddAction(VBScript)`，检查 `Compiled` | `seqbutton/nav apply` |
| 语言切换后改文字 | `LDTexts[lang].DisplayName` | `text apply` |
| 看画面效果 | Designer 打开临时副本截图 | `picture capture` |

## 4. V8.1 实测要点与坑
- 不可见方式打开的文档 `AddHMIObject` 全部失败：**要写入的画面必须可见打开**；只读检查用不可见打开并在结束时关闭。
- 保存覆盖会生成 `.sav`；`Close()` 直接丢弃未保存修改。写入前 CLI 一律先备份到 `backups\<模块>\`。
- 状态显示：`GraphicList` + `BasePicture` + `Index`；PNG 透明度生效，图片按对象尺寸缩放。
- 脚本要访问的对象放在组外，`ScreenItems("名称")` 直接访问；组成员只做设计期隐藏。
- VBS 周期最快 250 ms：序列帧每帧 ≥ 250 ms。
- 设计器里隐藏对象也会画出来，只有 Runtime 才按 `Visible` 显示。
- `LDTexts` 只能后期绑定，部分对象类型会抛 `DISP_E_UNKNOWNNAME`，要捕获。
- 写入与当前值相同的点坐标会被忽略（线 / 多边形要先写别的值）。
- **运行中的 Graphics Designer 不认识它启动之后新建的 GraCS 子文件夹和图形列表**：新状态显示一律画成“破图”图标。导入图片后先 `project restart-designer`。自动化接口没有 `Quit`；关主窗口后进程会无窗口地常驻，需要结束它。
- Figma 的“模型”组是一张整体渲染图：组里的运动部件（如翻桶）被烘焙在底图上，叠序列帧会出现重影。用 `figma compose --exclude <层>` 把其余子层按原 Z 序重新合成（`--verify` 先证明合成与整组渲染一致），再 `picture set-image` 换掉底图。
- `cli-anything-wincc.cmd` 经过 cmd.exe，参数里的 `|`、`^`、`&` 会被 cmd 解释；带正则的参数直接调用 `bin\cli-anything-wincc.exe`。- 自动化宿主踩过的坑：PowerShell 别名 `H`（Get-History）、`cli`（Clear-Item）会抢在同名函数前面；很长的命令行可能被安全软件拦截，大文件要分段写。

## 5. CLI 设计
- 命令组按领域：`project`、`picture`、`tag`、`graphiclist`、`iofield`、`seqbutton`、`nav`、`text`、`figma`。
- 先看后改：每个生成器都是 `plan`（只读）→ `apply`（备份 + 写入 + 自动 verify）→ `verify`（只读回读）；`--dry-run` 让任何写命令只做 plan。
- 状态模型：WinCC 工程本身就是状态，没有会话文件。生成器幂等：按名称前缀删掉自己上次生成的对象再重建；图形列表、变量只增不删；`seqbutton` 重建时保留用户在设计器里调整过的位置。
- 输出：人类可读（键值 / 表格）或 `--json` 单个信封 `{command, ok, exit_code, data, log, elapsed_ms, error}`，非 ASCII 字符转义为 `\uXXXX`。

## 6. 与 CLI-Anything 约定的差异
| 约定 | 本 harness | 原因 |
|---|---|---|
| Python + Click、pip 命名空间包 | C# / .NET Framework 4.8 x86，目录 + `build.ps1` + `cli-anything-wincc.cmd` | 本机无 Python；配置 ASO 是 32 位进程内 COM |
| pytest | `tests\test-cli.ps1`（子进程 + `--json` 断言） | 同上 |
| ReplSkin / prompt_toolkit | 简单 REPL（无参数启动） | 无第三方依赖 |
| undo / redo | 写前备份 + verify | WinCC 自动化没有撤销接口 |
| 预览不得截屏 | `picture capture` 截 Graphics Designer 窗口（临时副本） | V8.1 原生导出只有 EMF 且丢失透明度；渲染者仍是真实 WinCC |

## 7. 多站点：以站点B为例
同一套生成器，每个站点一份配置（`configs\*-plantb.json`），用 `--config` 指定：
```text
graphiclist apply --config configs\graphiclists-plantb.json     # B_* 列表，图片在 GraCS\PlantB\
project restart-designer                                        # 让 Designer 看到新图片
figma compose <fileKey> --group 820:2574 --exclude 820:2581 --verify --out work\plantb\model_without_tipper.png
picture set-image B-Overview.Pdl Img_模型 work\plantb\model_without_tipper.png
seqbutton apply --config configs\seqbutton-plantb.json          # 提桶/放桶/上翻/下翻 + 4 个序列帧
picture capture B-Overview.Pdl                                      # 真实渲染核对
```
序列帧位置取自 Figma 图层（`翻桶上翻 1` 页面坐标 646,153 → 内容画面坐标减 140,140 = 506,13，210 × 256）。

## 8. 后续实测

| 现象 | 结论 / 做法 |
|---|---|
| 运行系统缓存 | 运行系统只在启动时读取 GraCS 图片和图形列表；换图后必须重启（`runtime status` 按文件时间列出未加载的图片） |
| 激活接口卡死 | `ICCProjectStorage.Activate/Deactivate` 在 WinCC 状态异常时会永久阻塞；CLI 把调用放在独立 STA 线程并设超时；卡死时用 `CCCleaner.exe -terminate`（即 `bin\Reset_WinCC.vbs` 的内容）彻底关闭后重开 |
| 自动重新激活 | 关闭前处于激活状态的工程，`WinCCExplorer.exe <mcp>` 打开后会自动激活 |
| 图形编辑器缓存 | 编辑器启动后才新建的 GraCS 子目录和图形列表，它显示为破图；需要重启编辑器（自动化接口没有 Quit：关主窗口，再结束无窗口残留进程） |
| 叠放顺序 | `Selection.SendToBack/ForwardOneLevel` 只在同一层（Layer）内有效，且作用于当前活动的画面窗口；先把对象放到锚点所在层，并激活该画面的视图 |
| 组成员 | 组里的对象 `Delete()` 返回 E_FAIL；生成器改为原位更新已有对象 |
| figma2pdl 对象的事件 | 设计稿生成的部分对象 `Events[..].Actions` 为 null，不能直接挂脚本；用透明矩形作点击区 |
| 状态标注 | 组内对象在运行系统脚本里不可靠，生成同位置的顶层副本（Sts_*），原对象隐藏 |
| 帧数 | 序列帧数量从配置库 `ResourceListData`（RANGE_FROM/TO）读取，脚本跟随图形列表，换图不用改脚本 |
| 底图里画死的部件 | Figma 模型组是整体渲染；用子图层重新合成（`figma compose --exclude`），全部图层合成与整组渲染平均差约 2.5，可放心替换 |
| 输入框 | I/O 域铺满白框（四角避开圆角边框）+ 框底色实心填充 + `EditAtOnce`，再在框内其余部分加四条透明点击区调用 `ScreenItems(..).Activate`，整个框都能输入。透明填充的 I/O 域在运行系统里只有数字本身接收点击，编辑态用 BackColor 画底 |

## 9. 接入第三个站点

| 现象 | 结论 / 做法 |
|---|---|
| 加页面会不会冲掉主框架 | `figma framework` 会重写 Start，导航、时钟、模拟都要重做。加页面改用 `--content-only --pages`：只按 `Content` 区域裁出新页面的内容画面，主框架不动 |
| 侧栏只有两个位置 | 主框架侧栏来自第一个站点的设计稿（两个侧栏项）。别的站点的侧栏项借用同一位置（`like`），由导航生成器建图标、文字、点击区。显示条件是“当前站点 + 二级有这个页面”，所以同一位置不能有两项同时有页面，配置检查会拦住 |
| 新站点没有点击区 | 主框架只为当时有页面的站点建了 `Nav_Hit_S1/S2`。`nav apply` 发现缺少时，在 `Nav_TabBg_<tab>` 上补建透明点击区 |
| Figma 429，要等 20 小时 | 返回头 `X-Figma-Rate-Limit-Type: low`、`X-Figma-Plan-Tier: starter`：文件在入门套餐团队里、账号只有查看权限时，图层渲染额度很少。另一个能打开文件的账号的令牌（`FIGMA_TOKEN`）不受影响 |
| 少用受限请求 | 两个页面要渲染的 85 个图层合成一次 `/v1/images` 请求，按 figma2pdl 的缓存规则（`api_` + SHA1 前 8 字节）写进各自任务的 `cache`，再 `-Offline` 转换；图片填充按 `fill_<imageRef>.img` 放进 `renders` |
| 子进程输出乱码 | PowerShell 重定向输出用控制台代码页（中文 Windows 为 936），读取时要按 OEM 代码页解码 |
| 图形编辑器里有用户打开的画面 | 用户在编辑器里打开并改过的画面，工具不保存、不关闭；要改它先请用户保存或关闭 |

## 10. 繁体与模拟变量

| 现象 | 结论 / 做法 |
|---|---|
| 内部变量起始值不生效 | DM ASO 建的变量 `VARFLAGS = 2`（只有“内部变量”），运行系统忽略 `STARTVALUE`，启动时是 0、质量码 0x4C。要加 `DM_HAS_STARTUP_VALUE 0x40`（`aplib\DMDEFS.H`，“Variable hat Initialisierungswert”）。现在新建时带上；`iofield tags` / `tag create --start` 补已有变量；`iofield verify` 检查这一位 |
| DM ASO `Modify` 不报错也不改 | 必须先 `Read(id, bLockRecord = 1, …)` 锁住记录，再 `Modify(id, 一维数组, 0, bUnlockRecord = 1)`；不加锁时返回成功但数据库没变 |
| 一个数值显示在两处 | 总览卡片和单机页共用一个变量（同名 `tag`），模拟脚本按变量去重，只写一次 |
| 字库转换漏字 | `LCMapStringEx` 不转“后”“松”。新增词组：后退→後退、松箱→鬆箱 |
| 不动画面核对运行值 | 32 位进程里用 `CCHMIRuntime.HMIRuntime` 的 `Tags(name).Read()` 读值和质量码，不移动鼠标、不切换画面 |

## 11. 三级框架导航（画面窗口 + 直接连接）

| 现象 | 结论 / 做法 |
|---|---|
| 一个主框架装下所有站点 | 各站点的二级栏不同（例如一个站点 14 项、其它站点 11 项），侧栏项数也不同，借用同一组对象做不到。改为三层画面：`Start`（页签）→ `Nav_Frame2` 里的二级框架（每站点一个）→ `Nav_Frame3` 里的三级框架（每个站点 + 二级项一个）→ `Nav_Content` 里的页面 |
| 切换画面 | 点击区的 OnClick 挂直接连接：常量画面名 → 同一画面里画面窗口的 `PictureName`（`DestinationLink.Type = hmiDestTypeProperty`，`ObjectName` = 窗口名）。不用 VBS，也不需要状态机 |
| 直接连接的常量和变量 | 常量写在 `SourceLink.ObjectName`，目标变量写在 `DestinationLink.ObjectName`，两者的 `AutomationName` 留空；`AutomationName` 只用来写对象的属性名（如 `PictureName`）。写进 `AutomationName` 的常量或变量名在设计器里看起来正常、保存也不报错，但运行系统当成空值：画面窗口被清空，变量没人写（质量码一直 0x4C）。`nav verify` 检查这一点 |
| 画面打开时写变量 | 画面的 `Document.Events` 里 EventType 11（`hmiEventTypePictureOpen`，OnOpen）可以挂直接连接：常量 → 变量 |
| 高亮跟随显示的画面 | 内部变量 `Nav_Page` = 页签号 × 10000 + 二级编号 × 100 + 侧栏编号。每个框架打开时写自己的编号；页签、二级、侧栏的高亮是动态对话框按编号区间取值（页签 t×10000..t×10000+9999，二级项 +0..99），触发“变化时” |
| 共用的“未配置”画面 | 所有没有页面的项共用一个画面，它不知道自己代表哪一项，所以这些点击区再用 OnLButtonUp 写编号；“XX 頁面尚未配置”的文字用动态对话框按编号取 |
| 动态对话框的“其他” | 新建对话框自带一行，它就是“其他”：值和 `ElseCase` 是同一个，`Add` 之后它始终排在最后，运行系统不把它的 `RangeTo` 当区间用。先设 `ElseCase`，再逐行 `Add`，自带的这一行不动；每个区间都写明上下两行。（12-16 曾把第一行区间写进它的 `RangeTo`：设计器回读正常，运行系统丢掉这一行，按钮在编号 0 时全部显示成选中、点不了） |
| 运行系统行为不确定 | 同名画面会不会重新打开、嵌套画面先触发外层还是内层的“打开”、OnLButtonUp 和 OnClick 的先后都没有文档。设计成哪种都对，`nav test` 把 8 种组合都模拟一遍 |
| 页面里的按钮跳到同侧栏的别页（12-24 实测） | 页面在内容窗口里，改不了上面的框架，也不用 VBS 走 `Parent` 链。做法：内容窗口 `Nav_Content` 的 `PictureName` 用动态对话框跟随 `Nav_Page`（编号 → 页面，其他编号 → 轻量的“未配置”内容画面；和 14 里弹窗窗口同一个办法），页面里的点击区只做一件事：直接连接“目标编号 → `Nav_Page`”。侧栏高亮本来就跟 `Nav_Page`，所以内容和高亮一起换。运行系统实测：`runtime tag Nav_Page 10305` 之后内容窗口换成 2# 单机画面、侧栏 2# 高亮；不用鼠标就能验证。`nav.json` 的 `contentFollowsState` / `jumps` 生成，`nav test` 把跳转也点一遍 |
| 框架背景 | 顶部渐变（设计稿 `Img_顶部模糊色`）按各框架窗口的位置裁成嵌入图片 `Nav_Bg`，嵌套后与原主框架一致 |

## 12. 无脚本按钮

| 现象 | 结论 / 做法 |
|---|---|
| 按钮不用 VBS | 每组按钮一个内部变量：OnLButtonDown 直接连接写“按下”编号，OnLButtonUp 写“完成/恢复”编号；状态显示 `Index`、文字 `ForeColor`、状态文字 `Text` 都是动态对话框跟随变量（变化时）。`button` 命令生成，规则见使用手册 4.9 |
| 做完的按钮不能再点 | 点击区的 `Operation`（允许操作员控制）用动态对话框跟随变量，完成后为 False。实测运行系统里点它，按下、松开、单击都不触发，变量不变 |
| 按下时的样子 | 实测按住鼠标时变量已是“按下”编号，按钮显示切图 `-1`（选中），松开后才变成完成或恢复 |
| 一个按钮写两个变量 | 中斷自動：按下/松开写本组变量，“鼠标单击”再把自動模式变量写 0。三个事件各挂一个直接连接，互不影响 |
| 复制设计稿文字 | 新建的文字对象 `Text` 只写当前语言；要用 `LDTexts` 把每种语言的文字都复制过去，否则切到别的语言会是空的 |
| 按钮下面的设计稿对象 | 按“中心点落在按钮内且不比按钮大”认定：设计稿里有的文字框比底框宽几像素（如“泵站停止”65 宽、底框 63 宽），按“完全在框内”会漏掉 |
| 切图核对 | 切图 `-0` 和 Figma 整页渲染同位置比较（文字区域除外）：106×88 的四个平均差 0.33，64×81 的 1.2～2.1，推頭 0.6，自动模式 0.4～0.6，位置与设计稿一致；螺旋停止没有单独切图，用 泵站停止 的（图标相同） |

## 13. 序列帧与按钮程序

| 现象 | 结论 / 做法 |
|---|---|
| 序列帧放在哪 | 设计稿的“模型”是一张整图。按 Figma 图层顺序重建：底图（去掉运动部件后合成）、每个运动部件一个状态显示 `Tb_A_<id>`、中间夹静态图（二层地板、透明外壳、前栏杆）。用 `Selection.SendToBack` + `ForwardOneLevel` 放到 `Bg_Img_顶部模糊色` 正上方；`verify` 检查叠放顺序 |
| 帧和位置 | 每个部件一个内部变量 `C1_A_<id>` = 帧号；`Index` 用动态对话框跟随。“前进/后退”“上升/下降”两个文件夹是同一组图倒序（逐帧比较差为 0），只导入一组 |
| 两个部件共用一处 | 闸门帧里画着防水门在上面，防水门帧里画着闸门在上面：两组用 `Visible` 按闸门位置互相替换，并在配置里写 `assume`，`button test` 每一帧检查“显示这组帧时，帧里画着的另一个部件确实在那个位置”。所以闸门只在防水门升起时动，防水门只在闸门升起时动 |
| 按钮程序 | 唯一的脚本是序列时钟 `Tb_Clock`（文字对象的 250 ms 周期 VBS）：每次把当前程序的一个部件移一帧，播完写“完成”编号；一次只播一个程序，正在播的优先，其余排队。按钮本身仍然只有直接连接。`Machine` 类逐行模拟这段脚本供离线测试 |
| 运行系统的“画面打开”不重新加载 | 画面保存后，运行系统里已打开的同名画面不会变；要切到别的画面再切回来（或重启运行系统）。新变量、新图形列表必须重启运行系统 |
| 设计器回读正常，运行系统不对 | 动态对话框的读法两边不同（见第 11 节）。新增 `button live`：32 位 `CCHMIRuntime.HMIRuntime` 读 `Screens` → `ScreenItems` 的实际属性和变量值，和模型逐个比较；只读，不点鼠标 |
| 图形编辑器崩溃（`RPC_E_SERVERFAULT`，Grafexe 0xc0000005 偏移 0x306570） | 在 `foreach` 遍历 `LDTexts` 时改其中一项的 `DisplayName` 会让编辑器崩溃（新建对象、复制语言文字之后必现）。改为先读出全部语言，再按 `ItemByLCID` 只改不同的项；动态对话框的变量触发器同样先收集再改。`button apply` 出错时不保存，画面保持原样 |
| 查编辑器崩溃在哪一步 | 设环境变量 `WINCC_TRACE=<文件>`：`button apply` 每次调用编辑器前把步骤写进文件（逐行落盘），崩溃后看最后一行 |
| 运行系统点击测试 | 内容画面在三层画面窗口里，坐标 = 各层窗口 `Left/Top` × 各层 `Zoom` 累加；`Zoom` 从 `Screens(i).Zoom` 读。按住测试用 `mouse_event` 分开按下、松开 |
| 卸料口 红绿灯 | 设计稿里两个点是一张图片（`Img_Frame_1049`），不能单独变色：隐藏图片，按设计稿圆点的样式新建两个圆（`statuses` 的 `like` + `rect`），颜色取自设计稿渲染（灰 `#D9DEE5`、绿 `#22C55E`、红 `#E64545`） |

## 14. 弹窗（画面窗口 + 一个变量）

| 现象 | 结论 / 做法 |
|---|---|
| 画面窗口能不能透明 | 不能。实测运行系统里画面窗口总是画出自己画面的背景色，`FillStyle` 设成透明（65536）也一样。所以弹窗画面只能是弹窗本身那一块；设计稿上弹窗后面的半透明遮罩，要由每一层画面自己画：框架里的 `Nav_Dim`，内容页里的 `Pop_Dim` |
| 半透明矩形挡不挡点击 | 挡。实测 50% 透明的矩形盖在按钮上，点它按钮不响应，所以变暗层同时让弹窗成为模态 |
| 隐藏的画面窗口挡不挡点击 | 不挡。`Visible = False` 的画面窗口下面的对象照常能点 |
| 画面窗口叠在一起谁在上面 | `OnTop = True` 的在上面；弹窗窗口都设成始终在最前 |
| 一个窗口显示多页 | `Visible` 和 `PictureName` 都用动态对话框跟随 `Pop_Page`，触发选“变化时”。实测切换页签时运行系统换画面没有闪烁 |
| 一个设计稿弹窗做成几个画面 | 視頻監控 设计稿只画了通道1，通道2 用同一个节点生成：fixture 里按节点 id 改文字（`fix`），再把两个按钮的样子（填充、描边、字体样式等，不含位置和文字）互换（`swap`），选中样式就到了卸料口2。两个画面都和同一张设计稿比对，通道2 的差异正好落在改过的地方（实测 96.9%，通道1 99.2%） |
| 离开页面时关闭弹窗 | 画面的 `Document.Events` 里 EventType 12（`hmiEventTypePictureClose`，OnClose）可以挂直接连接（常量 → 变量）。实测切换侧栏页面后 `Pop_Page` 回到 0 |
| 弹窗里按钮“等于按下页面上的按钮” | 按下时用直接连接写那个按钮组变量的“按下”编号，松开时关闭弹窗；`Operation` 用和那个按钮一样的动态对话框。这样对接程序照常由序列时钟播放 |
| 生成器互相覆盖叠放顺序 | 后加的对象会盖住 `Pop_` 对象。`PopupModel.KeepOnTop` 把所有 `Pop_` 对象按原顺序 `BringToFront`；`button apply`、`iofield pictures` 保存前都调用它，`popup verify` 检查 |
| 圆角弹窗 | 画面是矩形。figma2pdl 新参数 `-Outside <颜色>`：画面背景用弹窗外面露出的颜色（设计稿里遮罩下面是 #838893），弹窗底板画成抗锯齿 SVG 圆角形状 |
| 图片不糊 | Figma 渲染按 2 倍（`-Scale 2`），对象仍是 1 倍大小，运行系统放大到约 1.16 倍时依然清晰。figma2pdl 以前按 1 倍画图片填充（视频底图），现在也按渲染倍数画 |
| Figma 额度 | 本账号 nodes 接口（tier 1）被限流约 88 小时（`Retry-After` 318870 s，starter 计划），但 files 接口带 `ids=`、images 渲染接口照常可用。`tools\figma-popups.ps1` 只用后两者：files 取图层数据并做成 figma2pdl 的 fixture，images 按 2 倍渲染需要栅格化的图层 |
| S3 下载很慢 | Figma 渲染结果在 S3 上，本机有时只有几 KB/s，`Invoke-WebRequest` 会卡住、文件不完整。改用 `curl.exe -C -` 断点续传并检查文件结尾（PNG 的 IEND、SVG 的 `</svg>`）|

## 15. 弹窗里的点动按钮与模拟状态

| 现象 | 结论 / 做法 |
|---|---|
| 一个配置写多个画面 | 按钮组和状态可以写 `picture`（例：弹窗画面）。`button apply` 先打开、检查所有画面，全部没有错误才逐个写；模型和序列时钟只在主画面。弹窗画面在运行系统里只要打开着就和主画面共用同一个序列时钟和变量 |
| 点动按钮复用序列帧 | 两组按钮绑定同一个部件（頂拉箱、鎖緊機構 都是 `Lock`）时，序列时钟按部件位置同步两组的编号，所以一组做完另一组自动变灰/恢复 |
| 闭锁 | 组的 `requires`：部件位置条件。时钟同步编号时条件不满足就写 9（两个按钮都灰、不能点）；排队的程序开始前再查一次，不满足就取消（编号回 0，再按位置同步）。离线测试的 `assume` 检查（显示的帧里画着的其他部件确实在那个位置）会发现缺少的闭锁（T39） |
| 阀门指示点 | 序列时钟每移一帧写动作编码 `C1_Motion` = 动画序号×100 + 移入帧号（下降 +50），没有移动写 0；指示点的动态对话框按编码区间变绿。每 250 ms 最多一个部件在动，所以一次最多一组阀门亮 |
| 模拟状态点 | 状态的动态对话框表达式改成 `'自己的变量'+'C1_S_<id>'*100000`：编码 ≥100000 时显示 `on` 值，否则按原表格。每个画面一个 `Tb_SimClock`（1 s 周期 VBS）用 `Rnd` 随机写 0/1，只在值变化时写；弹窗关闭时画面不运行，时钟也停 |
| 程序步骤 | 已有的步骤变量 `<组变量>_S` = 运行编号×100 + 步骤，流程計步 的数字和名称直接用动态对话框按它取值，不运行时显示 0 / “-” |
| 原生按钮的灰色样子 | 原生（无切图）按钮也能做 `pair`：`native.disabled` 是做完/闭锁时的底色和文字色。设计稿按钮上的描边矩形（`*_Border`）原样复制在底框上面 |
| 开关按钮 | `toggle`：两个叠在一起的透明点击区，按变量各显示一个，点击写另一状态（直接连接不能写“取反”）。隐藏的点击区不接收点击（12-16 实测） |
| 参数输入框只在解锁后可改 | I/O 域的 `Operation` 用动态对话框跟随解锁变量（`iofields.json` 的 `enable`） |
| emoji 显示成方框 | WinCC 的文字对象显示不了 emoji（“🔒 工程師解鎖”）。设计稿文字按 `fix` 去掉，已有画面里直接改文字（所有语言，先读后写） |
| 测试时点击没反应 | 显示分辨率变了以后运行系统窗口会移动；点击坐标要每次重新读窗口位置和缩放。测试脚本还会在检测到别人用鼠标键盘时立即停止 |

## 16. 新建工程（12-22 实测）

- **接口**：`WinCC.ProjectOrganization.1`（`CCProjectMgr.exe`，32 位本地服务器）的 `ICCProjectOrganization2.CreateProject2(<目录>\<名>.mcp, 0, 1)`。标志 0 = 普通，类型 1 = 单机。目录必须先存在且为空，否则 `STG_E_PATHNOTFOUND`。约 10 秒生成完整工程：配置库 + 运行库（.mdf）、全部子目录、`GraCS\`、语言 1033 和 2052。不弹窗，不用打开项目管理器。
- **必须释放**：创建后项目管理器仍把新工程当作“当前工程”并留下 `ProjectOpened.lck`，这时直接启动 `WinCCExplorer.exe <mcp>` 会立刻退出、没有任何提示。要先 `CloseProject2("<调用者>", 16, 0, <mcp>)`（16 = 总是关闭），锁文件消失后 Explorer 才能正常打开。
- **一次一个工程**：Explorer 或管理器里已有工程时 `CreateProject2` 返回 `0x80046107`。`GetCurrentProject` 在没有当前工程时返回 `0x80046124`。
- **关闭不需要管理员**：`CCCleaner -terminate` 要求提升（“请求的操作需要提升”）。普通用户：`ICCProjectStorage.Deactivate()` → 关图形编辑器主窗口 → 对 Explorer `CloseMainWindow`，它会弹“退出 WinCC 项目管理器”对话框（`#32770`，复选框 id 1001“退出时关闭项目”，确定 id 1；文字随界面语言变，控件 id 不变），勾上并点确定，约 7 秒。
- **`DeleteProject` 不删文件**：只做注册层面的清理，工程文件夹原样保留；共享 `WinCC_Project_<名>` 要用 `ICCProjectOrganization.DeleteShare` 另删。测试工程要自己删文件夹。
- **新工程没有画面**：`GraCS\` 里只有 `V7Designs.xml`。`picture new` 用 `Documents.Add` → 设 `Width`/`Height` → `SaveAs`；图形编辑器会自动连上新工程。
- **没做**：多用户 / 多客户端工程（`CreateProject2` 的类型 2、3，需要服务器配置）、创建后增删语言、建变量组。

## 17. 其它 COM 接口（12-22 调研）

- 完整结论、字段布局和陷阱见 `docs\COM接口调研.md`。要点：`HMIGenObjects.HMIGO` 能建变量、归档、报警消息、文本和语言；ASO 的 key 必须是数组；`MSGVAR` 是变量表索引不是变量 ID；起始画面在 `GraCS.ini`。`DeleteProject` 再次实测确认不删文件（110 秒后 290 个文件原样）。`CCProjectDuplicator` 在 WinCC 后台服务运行时静默退出。

## 18. 全局脚本 VBS（12-22 实测）

- **存放**：项目模块 `ScriptLib\<名>.bmo` + `<名>.json`；动作 `ScriptAct\<名>.bac`（没有 json）；运行系统加载的清单 `Config\UsedVBSModules.cvb`（UTF-16 带 BOM，每行一个相对路径：`scriptlib\X.bmo`、`scriptact\Y.bac`）。**模块不在这张清单里，动作调用模块函数会静默失败**（动作整个不执行，没有报错）。
- **`.bmo` / `.bac` 容器**：24 字节头 `04 00 00 00 | 0 | 文本字节数(含结尾 NUL) | 0 | 0 | 0`（后两个是光标位置，写 0 即可），UTF-16LE 代码 + `00 00`，52 字节尾部：两个时间戳（`0A 00 00 80` + Unix 秒 + `00 00 00 00`）、`1 0 0`、三个空 CString（`FF FE FF 00`）、`0`。动作再加触发器：`int 个数` + 每个触发器一条记录（`2`、显示文本“2 秒”的 CString、编号、`2 1 4`、…；`4` 是周期枚举）。个数为 0 的动作尾部多 4 个 0 字节。其它周期的记录没有完全解码：在编辑器里做一份再 `--trigger-from` 复制。
- **`.json`**（只有模块有）：UTF-16LE 无 BOM，`scriptmodules[0].scripts[]`，每个过程一项 `{ name: "Func(a, b)", elementID, code: Base64(UTF-16LE 过程源码) }`。编辑器靠它建导航树，运行系统靠 `.bmo` 的整段文本。
- **运行系统**：`gscrt.exe`（全局脚本运行系统）必须在启动项里（见 19），激活时它再拉起 `CCVBScriptingHost.exe`。验证：CLI 生成的模块 + 动作（标准周期 2 秒）每 2 秒执行一次，动作里调用模块函数写变量，`LT_out` 得到 142。
- **VBScript 宿主**（`CCVBScriptingHost`，COM `ICCVBScriptingHost`）：`Initialize(false, false, 0, "cli", callback)` → `AddModuleCode(名, 代码)`（编译错误经 `OnTrace` 回报，`OnActionAdded` 的 hr 非 0）→ `Start(false)` → `Execute(名, 函数)`（只能调无参函数，结果经 `OnActionExecuted`；`ExecuteEx` 带参数的调用实测全部返回 0x800A01C2）。**工程未激活时 `Initialize` 返回 E_FAIL**。VBS 标识符不能以下划线开头。
- **C 全局脚本**：`Library\<名>.fct` 是 MFC 序列化的二进制，代码在压缩块里，不能生成；`Library\AP_PBIB.H` 是明文，每个项目函数一行原型（`void F (); //GSC_NAME:F GSC_PROTOTYPE:\f.fct`）。C 动作 `.pas` 同样是二进制。
- 编辑器：`CCScriptEditor.exe -Project <mcp>`（VBS）、`gsccs.exe` 不带参数（C，路径参数会报共享冲突）。WM_COMMAND：新建项目模块 32777、标准模块 32776、动作 32778、保存 57603、语法检查 32821、信息 / 触发器 32820。属性对话框的“确定”要真点击，`WM_COMMAND IDOK` 只会关窗不保存。**不要靠这些做自动化**：中文输入法吞字母键，许可证提示（`CCUCSurrogate`）和任务视图会抢焦点。

## 19. 运行系统启动项（12-22 实测）

- 计算机属性 → 启动 = 配置库表 `MCPTSTARTUNIT` 的 `STARTPRIORITY`（1 = 勾选）。新工程只勾图形运行系统、文本库运行系统（`pdlrt.exe`、`textbirt.exe`、`GfxRTS_x64.exe`、`WebNavigatorRT_x64.exe`）；`gscrt.exe`（全局脚本）、`msrt.exe`（报警记录）、`pdert.exe`（变量记录）、`CCUsrAcv.exe`（用户归档）、`rptrt.exe`（报表）都是 0。
- **项目管理器在打开工程时读这张表并缓存**。激活时的日志在 `WinCC\diagnose\PMDiagnose.log`：`Application X must not be activated MODE_RT(2) not set` 是注册表 `HKLM\SOFTWARE\WOW6432Node\Siemens\WinCC\ProjectManager\Applications\<应用>\ModeFlags` 里没有 RT 位的应用，与勾选无关；没被勾选的应用不出现在 `PMActivate.log` 里。
- 正规写法：DM ASO `ENUM_DM_STARTLIST`，**key 用标量（STARTINDEX，如 -2）、数据用一维 `object[]`**，`Read(ref key, 1, out rec)` 带锁读，改第 5 项（`PRIO`），`Modify(ref key, ref data, 0, 1)`。数组 key 或 n×1 矩阵都会 E_FAIL。
- Explorer 异常退出但项目管理器还握着工程（运行系统甚至还在跑）时，再启动 Explorer 会立刻退出：先 `ICCProjectOrganization2.CloseProject2(…, 16, 0, 路径)` 释放（`project open` 已自动做）。

## 20. 其它实测要点（12-22）

- HMIGO：建 / 改 / 删变量、归档、触发器、归档变量、报警消息、文本、语言；变量删除要求工程未激活（0x80046416）；`CreateTextLanguage` 不写字体；报警消息的触发变量经 `CC_Alg_VarList`。
- 报警 ASO：类别 key = `NAME`（文本 ID），类型 key = `ID`，消息 key = `NR`，记录是一维数组（29 / 22 / 47 个字段）。
- `CCProjectDuplicator.exe`：日志在 `WinCC\diagnose\CCProjectDuplicator.txt`；WinCC 的后台服务（CCProjectMgr、OPC UA 服务器）在运行时它拒绝复制，退出码 0、没有输出。
- 用户 ASO（`ENUM_USERINFO2`）：key `[ID]`，`Create(ref 记录, 0)`，16 个字段，权限（`PW_PERM`）不会自动建。
- OLE DB（`WinCCOLEDBProvider.1`，Catalog `<DSN>R`）：报警视图 `ALARMVIEW:Select * FROM ALGSHORTTERMARCHIVE` 能连上并返回完整列；报警 / 变量记录的运行系统组件（`msrt` / `pdert`）要先在启动项里打开才有数据。
- **别在 Explorer 开着时调 `CloseProject2`，更别强杀 Explorer 后再调（12-22 实测）**：Explorer 还开着时 `CloseProject2("…", 16, 0, mcp)` 一直不返回（等了 2 分钟以上）；用 `Process.Kill` 结束 Explorer 后再调也不返回，之后 `CCProjectMgr`（系统服务）整体卡住，新启动的 Explorer 一直没有窗口，`project open` 超时。非管理员既不能结束也不能重启这个服务，只能管理员运行 `bin\Reset_WinCC.vbs`（CCCleaner -terminate）或重启电脑。所以 `project close` 仍走“反激活 → 关 Explorer 主窗口 → 应答退出确认框（按控件 ID 发消息，不用坐标、不动鼠标）”；`CloseProject2` 只用于“Explorer 已自己退出”的残留工程。

## 21. 1.2.1 实测要点（12-23 / 12-24）
- **无窗口的图形编辑器**：用 COM 启动的 `Grafexe.exe` 没有主窗口（`MainWindowHandle` = 0），`CloseMainWindow` 对它无效；项目管理器关闭时要等它约 2 分钟才退出。直接结束进程即可（写入命令都在最后才保存，不会丢数据；有未保存画面时先拒绝）。取消激活返回时 `PdlRt` 还没退出，要先等它。
- **EMF 导出**：`Document.Export(hmiImportExportTypeEMF, 路径)` 不需要显示窗口，用 GDI+ `Metafile` 画成 PNG 即可得到编辑器的真实渲染。注意：①嵌入 PNG 的透明通道丢失（背后是黑色）；②编辑器会把 `Visible = False` 和 `Transparency = 100` 的对象也画出来，要先删；③组内对象不能直接 `Delete()`（E_FAIL），先 `GroupedHMIObjects.Remove(名字)` 移出每一层组再删；④想用 `PicUseTransColor` = 黑色补回图标透明：试了一次，编辑器崩溃（`0x800706BE`），但那段时间编辑器本来就在频繁崩溃，原因未确认，没有采用。
- **ActiveX 控件**：`HMIObjects.AddActiveXControl(名字, ProgID)` 只能在“可见类型”打开的画面里用（`hmiOpenDocumentTypeVisible`；编辑器本身仍然隐藏），否则 `RPC_E_SERVERFAULT`。趋势控件 `CCAxOnlineTrendControl.AxOnlineTrendControl` 有 212 个属性，报警控件 `CCAxAlarmControl.AxAlarmControl` 232 个；多条曲线 / 多列都是“设 `…Index` 再读写当前项”的写法（`TrendAdd`、`TrendIndex`、`MessageColumnAdd` 等）。在线变量数据源是 `Var2TagProvider`（`{A3F69593-8AB0-11D2-A440-00A0C9DBB64E}`，`TrendProvider = 2`）。加入这类控件后，隐藏的编辑器崩溃明显变多（当天 13:48 到 15:13 之间记录到 10 次 `Grafexe.exe` 崩溃，异常码 `0xc0000374` 堆损坏为主，多发生在加控件之后；因果没有单独验证）。
- **激活状态**：工程显示“已激活”但 `PdlRt` 已经没了（编辑器崩溃牵连、手动关了运行系统）时，再次激活报 `0x80046113`，先取消激活。
- **运行系统缩放**：窗口比画面大时 `PdlRt` 按 1:1 显示，起始画面从客户区原点开始；对象模型里的 `Zoom` 是比例（1 = 100%）。
---

## 22. 速度：慢在哪里、在图形编辑器里跑 VBA（12-25 实测）

| 现象 | 结论 / 做法 |
|---|---|
| 慢在哪里 | 图形编辑器是单独进程，每个对象、每个属性都是一个新的跨进程代理：取一个属性对象约 2.5 ms，按名字查属性 4.8 ms，读一个值约 0.25 ms，`o.Left` 这类成员返回的也是属性对象（要再 `.value`）。一个对象读 5 个数约 10 ms：746 个对象的画面读一遍 40 s，`--scripts`（每个对象扫约 100 个属性的动态）3.5 min。用 `WINCC_CLI_PROFILE=1` 看每一步的次数和耗时 |
| 服务器端的批量接口 | `HMIObjects.Find(类型, 名称, 属性名)` 在编辑器内部搜索，一次 15 – 40 ms，支持名称通配、类型、“有没有某个属性”；`o.GroupParent`、`p.DynamicStateType` 比枚举便宜。但返回的仍是集合，逐个取元素仍是逐个代理，只能用来缩小范围。`CSApi`（`PDLCSEnumObjList` / `PDLCSGetProperty` 等）按名字传字符串，没有代理，但每次调用仍约 1 – 3 ms，没有数量级的好处 |
| PDL 文件结构 | OLE 复合文档：`Contents`（对象，专有序列化，总览画面 658 KB）、`DynamicsStream`、`SummaryInformation`、VBA 的 `_VBA_PROJECT` / `dir` / `ThisDocument` 等。`Contents` 没有公开格式，没有解析 |
| 在编辑器进程里跑代码 | 图形编辑器自带 VBA 7.1，`Application.VBE`（VBA 扩展对象模型）能用，VBA 工程没有加保护。往一张新画面的 `ThisDocument` 模块里 `CodeModule.AddFromString` 写一个事件过程，`SaveAs` 存成辅助画面；之后用 COM `Documents.Open` 打开它，`Opened` 事件触发，宏在编辑器进程里运行，`Documents.Open` 在宏结束时返回。宏读请求文件、写应答文件（`Scripting.FileSystemObject` 写 Unicode），CLI 再读。746 个对象 7 个属性：宏内 0.24 s，整个往返 0.34 s（COM 逐个读约 7 s） |
| 事件过程的名字和签名 | `Private Sub Document_Opened(CancelForwarding As Boolean)`。签名不对就是编译错误：**弹模态框 `编译错误: 过程声明与事件描述不匹配…`，整个编辑器和调用它的 COM 都被卡住**。文档事件还有 `Activated`、`BeforeSave(Cancel, CancelForwarding)`、`Saved`、`BeforeClose`、`HMIObjectAdded(ThisObject, …)`、`HMIObjectPropertyChanged(Property, …)`、`DocumentPropertyChanged` |
| 宏卡住的两种样子 | ① 编译错误 / 运行时错误对话框（类 `#32770`，标题 `Microsoft Visual Basic for Applications`）：给“确定”或“结束”按钮发 `BM_CLICK`（`0xF5`）消息，不动鼠标键盘；② 进入 VBA 调试器的中断状态（VBE 标题带 `[中断]`），没有对话框：通过 `Application.VBE.CommandBars.FindControl(, 228).Execute()`（“重新设置”，编号 228）结束。调用它的线程已经被 `Documents.Open` 卡住，所以要用另一个线程、另一个 `Grafexe.Application` 代理来调。`VBE.MainWindow.Visible = False` 把 VBA 编辑器窗口藏回去。看门狗实现在 `VbaHost`，`project vba-check --hang <s>` 可演练 |
| VBA 里的写法 | 全部用 `As Object` 晚绑定（不依赖类型库名字）；`On Error Resume Next` 里的错误在编辑器进程内部处理很便宜；`Documents.Item("名字")` 不接受文件名，要遍历 `Documents` 比较 `Name`；`Timer` 精度约 15 ms，计时要重复多次取平均；过程里不要写 `On Error GoTo 某标签` 却没有这个标签，错误向上传到调用者的处理 |
| “同一类型的对象属性相同”不成立 | `HMIGroup` 带有它所含对象的属性（有的组有 `Text`，有的没有），所以不能按类型记住“没有 Text”。其它类型（矩形、线、文字……）可以 |
| 编辑器里的动态对话框 | 每个**改动动态的调用**约 48 ms：创建、`ElseCase`、表带的每一行、设表达式（`SourceCode`），在编辑器进程里跑一样慢，在只有一个对象的画面里也一样，与画面大小、运行系统是否激活、变量无关（12-25 实测：COM 52 – 66 ms、VBA 49 – 63 ms；停掉运行系统 57.7 s 对 57.0 s）。编辑器进程只占 CPU 约 34 %，在等别的东西，没有找到能绕开的办法。读也有隐藏的开销：画面刚从磁盘读进来时，读触发器列表约 50 ms、读 `Compiled` 约 50 ms（各一次编译），读 `SourceCode`、`ResultType`、`ElseCase`、各行都是 0。**搬进去之后的做法**：动态对话框先用常量表达式 `0` 创建，设 `ElseCase` 和各行，**最后**才设标签表达式，之后读触发器和 `Compiled` 就是 0 ms（168 个对话框 55 s → 46 s）；读回时同一个表达式只读一次触发器和 `Compiled`（`WINCC_CLI_VERIFY_DEEP=1` 逐个读），17 s → 3.6 s。属性查找 + 写值则 COM 3.8 – 5 ms、VBA 0.02 ms。VBS 型动态（`cyclic`）只要 4 ms，但语义不同，不能替换动态对话框。把相同的动态对话框用复制粘贴（4 ms）代替创建没有收益：746 个对象里 168 个对话框有 155 个不同 |
| 在编辑器里生成画面（12-25 实测） | 宏按操作清单执行：`add`（建对象并设位置大小）、`set` / `tryset`（设属性，按原值的类型转换；`tryset` 属性不存在就跳过）、`dialog`（删旧动态、`CreateDynamic`、`ResultType`、`ElseCase`、逐行 `Add`、触发器改成“变化时”、检查 `Compiled`）、`connect` / `clearev` / `openconnect`（直接连接）、`docprop`、`deselect`；值带类型前缀（`b1` `i123` `d1.5` `s文字` `n`），换行和制表符转义。第一个失败的操作返回 `#error op N …`，C# 抛异常，画面不保存。画面本身用 COM `Documents.Add` 建、`SaveAs` 存 |
| 一次读回整张画面 | 宏的 `snap`：画面宽高、对象数、z 序、每个对象的几个属性、每个动态对话框（表达式、`Compiled`、触发器、`ElseCase`、每一行）、每个事件的动作（直接连接的来源和目标）。动态对话框里 `Compiled` 约 76 ms、触发器约 71 ms，其它几乎为零，所以 101 个对话框的回读最少 15 s |
| 写入搬进编辑器之后的数字（12-25 实测，草稿副本，COM 与宏的输出逐个对象比对过，差异 0） | `button apply --full`（746 对象、168 对话框）289 s → 54 s，校验 49 s → 3.6 s；`iofield pictures` 30 个输入框 50.2 s → 2.0 s，校验 19.9 s → 2.9 s；`popup apply` 10 张 53 s → 19.5 s；`text apply` 30 个文字 8 s → 1.0 s；`nav apply --full` 88 s → 41 s（9 张生成画面里 29 s 是动态对话框；起始画面约 18 s → 1.9 s，跳转区 0.2 s）。每次宏运行要先打开辅助画面（约 0.2 s），所以很多小画面的命令剩下的时间主要是这个 |
| 宏里的写操作清单（12-25） | 在原有 `add / set / tryset / dialog / connect / clearev / openconnect / docprop / del / rmdyn / deselect` 之外：`copyprops`（从另一个对象复制属性，缺的跳过）、`copylang`、`setlang`、`setld`（按语言号写一个语言的文字，要写的对象先读过再写，否则 RPC_E_SERVERFAULT）、`vbs`（事件加 VBS 动作并检查编译）、`cyclic`（文本动态，标准周期）、`stack` / `toback` / `ontop`（图层顺序，需要活动视图，`apply` 先激活）、`grpadd` / `trygrpadd`（组成员，后者失败只记一条提示）、`vardirect`（变量直接连接，触发器“变化时”，已绑同一变量就保持）、`closeconnect`（画面关闭事件）。每次运行结束，宏按操作种类汇总次数和耗时（`WINCC_CLI_PROFILE=1` 时打到 stderr）。VBA 过程里不要有与参数同名的变量（VBA 不分大小写：`tS` 和参数 `ts` 冲突，编译错误弹框，看门狗点掉后整个辅助画面被标记损坏）；`Rd`、`ls`、`cd` 是 PowerShell 别名，别拿来当函数名（别名优先于函数，`Rd 文件` 会真的删文件） |
| 读回的补充（12-25） | `snap` 现在还读：变量直接连接的变量名和周期（`W` 行）、脚本动态的 `Compiled`/原型/触发器/源码（`V` 行）、脚本动作的源码和 `Compiled`、画面关闭事件、`UserData` 含某个标记的对象（`U` 行）、`BoxType`、`EditAtOnce`、`FillStyle`、`BackColor`、`Layer`、`OnTop`、`IndependentWindow` |
| Figma 转换搬进编辑器（12-25 实测，缓存的真实设计稿，COM 与宏的输出逐个对象比对，差异 0） | 写画面：318 个对象 32.7 s → 3.3 s，679 个对象（258 个组）60.9 s → 7.0 s，`figma framework`（起始画面 + 5 页）139 s → 14 s。静态对象和属性几乎不花时间（创建 0.7 ms、写属性 0.1 ms），`group` 每个约 11 ms（`Selection.CreateGroup` 要先选中成员）；没有动态对话框，所以比 `button` 快得多。对照图的 `RemoveInvisible`（逐个对象 COM，679 个对象 18.6 s，数图片 3.2 s）改成宏里的 `rminvisible` 0.34 s，渲染出的 PNG 字节完全相同。宏跑完后辅助画面成了活动文档，`Document.Export` 会什么都不写（EMF 导出 0.6 ms、“wrote no EMF”），导出前要先激活自己那张画面的视图 |
| 宏的看门狗超时 | 固定 60 s 太紧：`button apply`（1867 个操作）已经跑了 54 s，超时会被复位并把辅助画面标成损坏（`.bad`）。现在最短时间随工作量增加：30 s + 每个动态对话框 0.7 s + 每 50 个操作 1 s，不小于 `WINCC_CLI_VBA_TIMEOUT` / 60 s |
| 运行系统重启 | `Activate` 约 13 s（WinCC 自己）、`Deactivate` 约 2 s；窗口出现后固定等 5 s，现在 `--settle` 可调 || 超时 | 默认 60 s（`WINCC_CLI_VBA_TIMEOUT`）。失败后写 `.bad`，之后的命令直接走 COM，直到删除该文件 |
