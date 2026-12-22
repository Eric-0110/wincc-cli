# WinCC COM 接口调研

2026-12-22，WinCC V8.1，用一个新建的空白工程实测。目的：除了 Graphics Designer 和 `project create` 之外，WinCC 还有哪些 COM 接口可以从命令行驱动，哪些能写、哪些不能。
下表的“已验证”都是真的调用过并在配置库里核对过；“未验证”写明原因。**1.2.0 起，表里“能做”的项都已实现为命令**（`tag` `alarm` `archive` `user` `script` `project start-picture / window / languages / startup`），用法见使用手册 4.11–4.16，实机测试见 `tests\live-test.ps1`。

## 结论

| 能力 | 接口 | 状态 | 说明 |
|---|---|---|---|
| 变量：建 / 改 / 删 / 列表 | `HMIGenObjects.HMIGO` | 已验证 | 任意内部变量类型、上下限、起始值、注释；变量组不存在时自动创建；外部变量（连接 + 地址）接口支持，靶场没有连接，未实测 |
| 归档（Tag Logging）：归档、触发器、归档变量 | `HMIGO` | 已验证 | `PDE#ARCHIVES / PDE#TIMES / PDE#TAGs` 里记录正确，可删除 |
| 报警（Alarm Logging）：消息 | `HMIGO` | 已验证 | `CreateSingleAlarm(号, 类别, 类型, 文本ID, 变量名, 位)`，触发变量的变量表自动维护 |
| 报警：类别、类型 | ASO `WinCC.CCAlarmRDPAso.1` | 已验证 | 读 / 建 / 改 / 删都通过，见下面“字段布局” |
| 文本库：文本、语言 | `HMIGO` 和 ASO `WinCC.CCTextRDPAso.1` | 已验证 | 加语言后文本表自动多一列 `L<语言ID>`；ASO 路径可设字体，`HMIGO` 不设 |
| 用户管理：用户 | ASO `WinCC.CCUserAdminRDPAso.1` | 已验证 | 建 / 读 / 删用户；用户权限（`PW_PERM`）需另建 |
| 运行系统起始画面、窗口属性 | `<工程>\<计算机名>\GraCS\GraCS.ini` | 已验证 | 不是 COM，是普通 INI：`[General] BasePicture=画面.Pdl`，`[MainWindow]` 一组窗口开关。激活后运行系统读到了该起始画面 |
| 读运行系统报警 / 归档 | `WinCCOLEDBProvider.1`（ADO） | 连接已验证 | 报警视图返回完整列结构；靶场没有数据，行内容未验证 |
| 读写运行系统变量 | `OPC.SiemensDAAuto`、`CCHMIRuntime.HMIRuntime` | 已验证（OPC 能列出 `OPCServer.WinCC`） | `runtime tag` 已在用 HMIRuntime |
| 数据库维护 | `WinCC.CDBManagement` | 对象可创建 | 附加 / 分离 / 复制数据库、执行 SQL；未调用 |
| 菜单与工具栏配置 | `HMIMTConfiguration.HMIMTDocument` | 对象可创建 | `Load / Save / MainMenu / ToolBars / Scripts`；未调用 |
| 归档变量（ASO 直写） | ASO `WinCC.CCTlgRDPAso.1` | 能读，不建议写 | 记录是 59 个字段，顺序和表列不一致；用 `HMIGO` 即可 |
| 用户归档 | ASO `WinCC.CCUserArchiveRDPAso.1` | 能读，写入未通过 | `Create` 的数据参数在类型库里是纯 `out`，需要自己重新声明接口 |
| 画面树（PTM） | ASO `WinCC.CCPtmAso.1` | 能取对象，未调用 | `GetRwInterface` 的签名和其它 ASO 不同 |
| 全局脚本 VBS | 文件 + `CCVBScriptingHost` | 已实现 | 编辑器本身（`WinCCVBScriptDesignerApi`）没有类型库，改成直接写它的文件格式（模块 `.bmo` + `.json`、动作 `.bac`、清单 `.cvb`），语法检查和离线执行用 VBScript 宿主，运行系统里验证过周期触发的动作调用模块函数；见 WINCC.md 18 |
| 全局脚本 C | `gsccs.exe` 的 `.fct` / `.pas` | 只读 | 压缩的二进制格式，只列函数原型 |
| 报表、行布局设计器、计划任务 | `WinCCReportDesignerApi` 等 | 不可用 | 没有类型库，是编辑器内部服务器，没有标准自动化接口 |
| 复制工程 | `CCProjectDuplicator.exe /Command:SaveAs` | 未验证 | WinCC 后台服务（项目管理器、OPC UA 服务器）运行时拒绝，退出码 0、没有拷贝；日志 `WinCC\diagnose\CCProjectDuplicator.txt` |

## HMIGO 用法

`HMIGenObjects.HMIGO` 是 Siemens 自带的“工程自动化”接口，进程内 COM，对在 WinCC Explorer 里打开的工程直接生效，不需要 DSN 和 ASO 细节。系统里没有 `tlbimp`，用 `tools\com-survey\TlbImp.cs` 从 `HMIGenObjects.dll` 导出互操作程序集，再 32 位编译引用。

流程固定：`CreateX(...)` → 设属性 → `CommitX()` → `CloseX()`。读已有对象：`GetX(...)` → 读属性 → `CloseX()`。

```
CreateTag(名, 类型, 连接, 地址, 变量组)        CommitTag    DeleteTag(名)
CreateTlgArchive(名, 类型)                     CommitTlgArchive
CreateTlgTrigger(名, 基准, 因子)               CommitTlgTrigger
CreateTlgTag(归档名, 变量名, 类型)             CommitTlgTag
CreateText(语言, 文本, 模式, out 文本ID)       CreateTextLanguage(语言ID)
CreateSingleAlarm(号, 类别, 类型, 文本ID, 变量名, 位)   CommitSingleAlarm
ListTag / ListText / ListTlgArchive / ListTlgTag / ListSingleAlarm
```

注意：
- `DeleteTag` 在运行系统激活时返回 `0x80046416`，先 `runtime stop`。
- 上一个对象没有 `Close` 就调用 `List*`，返回 `0x80046603`（Current operation not commited）。
- 变量名不能带 `\`，变量组用单独参数；删光变量后空变量组留着，HMIGO 没有删组方法。
- 内部字符串变量设置 `TagLengthText` 被拒绝（“Only for external tag allowed”），而变量此时已经建出，需要删掉。
- 删除报警消息后，`CC_Alg_VarList` 里它引用的变量条目不会删（引用计数停在 1），无害。
- `CreateTextLanguage` 不写字体，`TXTLanguages.LFFACENAME` 为空；要字体用 ASO（见下）。

## ASO（`ICCProjectStorage.GetAso(ProgID)`）

`WinCC.CCDmRDPAso.1`（变量管理）、`CCAlarmRDPAso.1`、`CCTlgRDPAso.1`、`CCUserAdminRDPAso.1`、`CCUserArchiveRDPAso.1`、`CCPtmAso.1`、`CCLBMAso.1`、`CCTextRDPAso.1`、`CCTransmuterRDPAso.1` 都能取到。
接口形状一致：`GetRwInterface(枚举)` 得到读写对象，`CreateEnumerator()` 的 `GetCount(枚举, 过滤)` 得到记录数，`GetCheckInterface(枚举, "").GetDefaultValues()` 得到默认记录（部分对象实现）。
互操作程序集用 Siemens 自带的 `bin\Interop.CC*ASOLib.dll`；注意命名空间大小写不统一（`CCTlgAso`、`CCALARMASOLib`），用反射按类型名找比较稳。
`tools\com-survey\AsoProbe.cs` 把每个 ASO 的每个数据类型的“能否取到读写对象、记录数、默认记录”列出来。

### 字段布局（实测）

读记录：`Read(ref key, out data, out err)`，**key 必须是数组** `new object[]{ 值 }`，传标量返回 `0x80070057`。返回和创建用的都是一维 `object[]`（变量 ASO 才用 `[n,1]` 二维）。

| 对象 | key | 字段 |
|---|---|---|
| 报警类别 `ENUM_SINGLE_CLASS` | `NAME`（类别名的文本 ID，不是类别号） | 29 个：`NAME, QUITTYP, HUPE_QUIT, HUPE_VAR, KOMMT, GEHT, KOM_GEHT, QUIT, TYP_1..TYP_16, LOCKIT, CLASSTYP, ACS_ML_NAME, ACS_FN_NAME, CREAT_ID` |
| 报警类型 `ENUM_SINGLE_TYPE` | `ID` | 22 个：`ID, NAME(文本ID), 三组前景/背景色, LOCKIT, QUITTYP, ... , Priority, Flags`。类型 ID = (类别号 − 1) × 16 + 序号，类别 2 的第一个类型是 17 |
| 报警消息 `ENUM_SINGLE_ALARM_3` | `NR`（消息号） | 47 个，对应 `MSMsgs` 去掉 `RecordVersion / RecordId`：`NR, CLASS, TYPE, QUIT_MORE, PARAMS, TB1..TB10, PV1..PV10, AG_NR, CPU__NR, MSGVAR, MSGBIT, ...` |
| 用户 `ENUM_USERINFO2` | `ID` | 16 个，对应 `PW_USER`；创建 `Create(ref 记录, 0)`，删除 `Remove(ref key, 0)` |
| 语言 `ENUM_LANGUAGE`（文本 ASO） | `LANGUAGEID` | 17 个：`LANGUAGEID, LFHEIGHT .. LFFACENAME(14), LANGUAGEORDER(15), Counter(16)`；繁体 1028 用字符集 136、字体 PMingLiU |

陷阱：
- **`MSGVAR` 不是变量 ID**，是 `CC_Alg_VarList.VarID`（变量表索引）。用 ASO 直接建消息时写变量 ID 会得到一条触发变量错误的消息；建消息用 `HMIGO.CreateSingleAlarm`，它自动维护变量表。
- 类别名、类型名、消息文本都是文本库的 ID，先建文本再建记录。
- 删除类别要用 `NAME`（文本 ID）做 key；用类别号 key 不报错，但什么也没删。
- 文本 ASO 的 `Remove` key 也是数组。

## 工具

`tools\com-survey\`：
- `TlbImp.cs`：把任意类型库导出为互操作程序集（系统没有 `tlbimp` 时用）。`csc /platform:x86 TlbImp.cs`，`TlbImp.exe <dll 或 exe> <输出.dll>`。
- `AsoProbe.cs`：ASO 探针，`AsoProbe.exe <DSN> [名称过滤]`。需要把 `bin\Interop.CC*ASOLib.dll` 放在同一目录。
- `HmigoDemo.cs`：HMIGO 创建 / 删除示例（变量、归档、触发器、归档变量、文本、报警消息、语言）。引用导出的 `Interop.HMIGenObjects.dll`。

## 建议的实现顺序

1. `project create` 自动写起始画面（`GraCS.ini`），再加 `project start-picture <画面>` 和窗口属性：不依赖 COM，半小时。
2. `project language list / add / remove`：ASO 路径，设字体。
3. `tag` 组：按类型建变量、变量组、上下限、起始值，配置文件 + plan / apply / verify；外部变量等有 PLC 连接的工程再验证。
4. `alarm` 组：类别、类型、消息，配置驱动；类别 / 类型走 ASO，消息走 `HMIGO`。
5. `archive` 组：归档、触发器、归档变量（`HMIGO`）。
6. `user` 组：用户和权限（ASO）。