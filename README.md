<div align="center">

<img src="docs/assets/banner.svg" alt="wincc-cli" width="100%">

<h3>把 WinCC 组态从“手工点”变成“写配置 + 一条命令”</h3>

<p>
  <img alt="WinCC" src="https://img.shields.io/badge/WinCC-V8.1%20tested-00A3A3?style=flat-square&logo=siemens&logoColor=white">
  <img alt="Windows" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows&logoColor=white">
  <img alt=".NET Framework" src="https://img.shields.io/badge/.NET%20Framework-4.x-512BD4?style=flat-square&logo=dotnet&logoColor=white">
  <img alt="version" src="https://img.shields.io/badge/version-1.2.0-0B1E2E?style=flat-square">
  <img alt="AI agents" src="https://img.shields.io/badge/AI%20agents-ready-8A63D2?style=flat-square">
  <img alt="license" src="https://img.shields.io/badge/license-MIT-2EA043?style=flat-square">
</p>

<p>
  <a href="#快速开始"><b>快速开始</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="#能做什么"><b>能做什么</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="#工作方式"><b>工作方式</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="docs/使用手册.md"><b>使用手册</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="docs/命令参考.md"><b>命令参考</b></a>
</p>

</div>

---

**wincc-cli** 是 Siemens WinCC 的命令行工具。按钮、弹窗、三级导航、I/O 域、图形列表、简繁文字……都写在 JSON 配置里，
由工具通过 WinCC 自己的自动化接口生成**原生对象**，写之前备份，写之后逐项回读校验。它既能给人用，也为 AI 编程助手设计：
每条命令都有 `--json` 输出，有离线测试，也有一条命令完成的运行系统实测。

<br>

## 为什么用它

<table>
  <tr>
    <td width="33%" valign="top">
      <h4>配置就是画面</h4>
      用 JSON 描述“按哪里、写什么变量、什么状态显示什么”。生成直接连接和动态对话框，<b>按钮不写 VBS</b>。
    </td>
    <td width="33%" valign="top">
      <h4>先看、再改、必验</h4>
      <code>plan</code> → <code>test</code> → <code>apply</code> → <code>verify</code>。写前自动备份到工程里，写后把每个对象、每张表读回来核对。
    </td>
    <td width="33%" valign="top">
      <h4>没变就不碰</h4>
      每个画面记住上次成功时的模型和文件指纹。什么都没改时 <b>0.3 秒</b>出结果；改了配置只重写受影响的画面。
    </td>
  </tr>
  <tr>
    <td width="33%" valign="top">
      <h4>不开 WinCC 也能测</h4>
      离线模拟运行系统，把每个状态下的每个点击都点一遍：按钮互锁、弹窗遮罩、导航高亮，一次跑完上万次点击。
    </td>
    <td width="33%" valign="top">
      <h4>运行系统一条命令实测</h4>
      <code>runtime probe</code>：设变量、读焦点和属性、截图，最后自动还原变量；全程走运行系统对象接口。鼠标点击和键盘输入默认拒绝，要加 `--ui` 才执行。
    </td>
    <td width="33%" valign="top">
      <h4>一套工具，所有工程</h4>
      工具里没有工程数据。每个工程的配置、图片、备份都在自己的 <code>.wincc\</code> 里，跟着工程走。
    </td>
  </tr>
</table>

<div align="center">
  <img src="docs/assets/terminal.svg" alt="wincc-cli 会话示例" width="88%">
</div>

<br>

## 能做什么

| 模块 | 生成 / 做什么 | 关键命令 |
|:--|:--|:--|
| **button** | 无脚本按钮（图形列表三态 + 直接连接 + 动态对话框）、按钮程序播放序列帧、状态点、随机模拟状态点 | `plan` `test` `apply` `verify` `live` |
| **popup** | 宿主画面里的画面窗口做弹窗：一个变量控制打开、切页、关闭，后面自动变暗（模态） | `plan` `test` `apply` `verify` `live` |
| **nav** | 三级导航框架：站点页签 → 二级栏 → 侧栏 → 页面，全部用画面窗口 + 直接连接 | `plan` `test` `apply` `verify` `dump` |
| **iofield** | 设计稿上的数字 → I/O 域 + 内部变量 + 模拟时钟；输入框铺满白框、整框可点 | `plan` `tags` `pictures` `verify` |
| **graphiclist** | 图片文件夹 / 文件清单 → 图形列表，换图时只替换变了的图片 | `plan` `apply` `update` `verify` |
| **text** | 画面上所有显示文字简体 → 繁体（带词组修正） | `plan` `apply` `verify` |
| **figma** | Figma 设计稿 → WinCC 画面，节点渲染，图层坐标，去掉图层重新合成 | `convert` `framework` `render` `layers` |
| **picture** | 对象清单、多语言文字、真实渲染截图、备份 / 恢复、替换嵌入图片、脚本审计 | `objects` `capture` `restore` `scripts` |
| **tag** | 任意类型的变量（布尔、整型、浮点、文本、外部变量），变量组自动建，上下限 / 起始值 / 注释，列表 / 查看 / 删除 | `add` `info` `delete` `list` |
| **alarm** | 报警类别、类型、消息（多语言文本 + 触发变量），整套写成 `alarm.json` 一次生成、回读校验 | `plan` `apply` `verify` `add` `list` |
| **archive** | 变量记录：触发器、归档、归档变量，写成 `archive.json` | `plan` `apply` `verify` `add` `list` |
| **user** | 用户管理器：列表、新增、删除用户 | `list` `add` `remove` |
| **script** | **全局脚本 VBS**：模块和动作按编辑器的文件格式生成（含 2 秒周期触发器），用 WinCC 自带的 VBScript 宿主做语法检查和离线执行；C 函数清单 | `vbs-write` `vbs-check` `vbs-run` `list` |
| **runtime** | 启动 / 停止 / 重启、截图、**一条命令实测**、读写变量（点击 / 键盘需 `--ui`） | `probe` `tag` `view` `restart` |
| **project** | 新建工程、初始化、打开、彻底关闭；**运行系统起始画面 / 窗口、语言增删、运行系统启动项** | `create` `start-picture` `window` `language-add` `startup` |

<sub>还有 <code>image</code>（序列帧对齐、比较、按钮三态图）、<code>seqbutton</code>（旧式脚本按钮）。完整列表见 <a href="docs/命令参考.md">命令参考</a>。</sub>

<br>

## 工作方式

<div align="center">
  <img src="docs/assets/workflow.svg" alt="一次改动的流程和架构" width="100%">
</div>

> 工具从不直接改 `.Pdl` 文件、不写数据库：画面走图形编辑器，变量、报警、归档、文本、语言、用户和图形列表走 WinCC 的配置接口，数据库只读；全局脚本按编辑器自己的文件格式写，再用 WinCC 的 VBScript 宿主检查。

<br>

## 快速开始

**需要**：装好并授权的 WinCC（V8.1 实测）· Windows 10 / 11 · Windows 自带的 .NET Framework 4.x · PowerShell 5

**1. 编译**

```powershell
git clone <仓库地址> wincc-cli
cd wincc-cli
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1   # 从注册表找 WinCC；也可设 WINCC_BIN
.\wincc.cmd --help
```

**2. 新建或打开工程，初始化**

```powershell
# 还没有工程：一条命令从零建一个空白工程，打开它，并建好第一张画面（约 35 秒）
.\wincc.cmd project create D:\Projects\Plant7 --picture start --templates

# 已有工程：打开，初始化
.\wincc.cmd project open --project D:\Projects\Plant7   # 或者自己在 WinCC 项目管理器里打开
.\wincc.cmd project init --templates                    # 生成 .wincc\、project.json 和配置模板
.\wincc.cmd project status                              # 工程、数据库、画面尺寸、找到工程的方式
```

**3. 写配置，生成，校验**

```powershell
# 编辑 D:\Projects\Plant7\.wincc\configs\button.json（参考 templates\examples\demo\）
.\wincc.cmd button plan      # 预览：每个按钮找到了哪些设计对象、会生成什么
.\wincc.cmd button test      # 离线：每个状态下的每个点击
.\wincc.cmd button apply     # 备份 → 写入 → 自动 verify
```

**4. 在运行系统里实测**

```powershell
.\wincc.cmd runtime probe --tags "Pop_Page=1" --read "tag:Pop_Page" --out work\check.png
```

<br>

## 工程目录

工具本身不放任何工程数据，每个工程一个 `.wincc\`：

```text
D:\Projects\Plant7\
├─ Plant7.mcp
├─ GraCS\ …
└─ .wincc\                  ← project init 生成
   ├─ project.json          画面尺寸、起始画面（数据库、WinCC 路径都自动识别，可在这里覆盖）
   ├─ configs\              button / popup / nav / iofields / graphiclists … .json
   ├─ assets\               配置引用的图片（配置里的相对路径以 .wincc\ 为准）
   ├─ AGENTS.md             这个工程的说明，给人也给 AI
   ├─ backups\              每次写画面前的备份
   └─ work\                 截图、中间文件、增量缓存
```

**用哪个工程**：`--project <目录或 .mcp>` → 环境变量 `WINCC_PROJECT` → 当前目录（或上级） → WinCC 项目管理器里打开的工程。
配置里的路径可用占位符 `{data}` `{project}` `{gracs}` `{tool}`。

<br>

## 速度

| 场景 | 以前 | 现在 |
|:--|--:|--:|
| 什么都没改，再 `apply` / `verify` 一遍 | 25 s – 6 min | **≈ 0.3 s** |
| 改一处配置，`button apply` | ≈ 6 min（全部画面重建） | **≈ 40 s**（只重写受影响的 1 个画面） |
| 重写一个 25 个对象的画面 | 29 s | **18 s** |
| 运行系统里点 13 下、输入、读值 | 每次手写脚本 | **一条命令 ≈ 18 s** |

<sub>真实工程实测数据。图形编辑器的每次 COM 调用约 1 ms，所以真正要写的时候快不到哪去——快在不做没必要的事。</sub>

<br>

## 常见问题

<details>
<summary><b>支持哪些 WinCC 版本？</b></summary>

在 WinCC V8.1 上实测。编译时从本机 WinCC 复制接口 DLL，所以在别的版本的电脑上编译即可；生成器用到的对象和属性名按 V8.1，
先用 `picture objects --props` 和离线 `test` 确认，再 `apply`。
</details>

<details>
<summary><b>会不会把我的画面改坏？</b></summary>

每次写之前把画面复制到 `.wincc\backups\<模块>\`，`picture restore` 一步放回。设计对象只隐藏、不删除；重新生成只删除工具自己的前缀对象（`Tb_` `Pop_` `Nav_` `IO_` …）。
图形编辑器里有未保存修改的画面，写命令会拒绝执行。
</details>

<details>
<summary><b>不想要缓存，想全部重查？</b></summary>

任何 `apply` / `verify` 加 `--full`。缓存在 `.wincc\work\.state\`，删掉等于下次全量。
</details>

<details>
<summary><b>Figma 令牌放哪？</b></summary>

`figma2pdl\figma2pdl.ps1 -Token figd_… -SaveToken`：按当前 Windows 用户加密保存在 `%APPDATA%\wincc-cli\figma.token`，不在仓库里。也可以设环境变量 `FIGMA_TOKEN`。
</details>

<details>
<summary><b>怎么让 AI 助手来用？</b></summary>

让它先读 [AGENTS.md](AGENTS.md) 和工程里的 `.wincc\AGENTS.md`，再按 [SKILL.md](skills/cli-anything-wincc/SKILL.md) 的规则调用：
所有命令加 `--json`，先 `plan` / `test`，写完看 `verify`，运行系统用 `runtime probe` 实测。
</details>

<br>

## 文档

| 文档 | 内容 |
|:--|:--|
| [使用手册](docs/使用手册.md) | 每个模块、操作流程、配置字段、常见问题、备份恢复 |
| [命令参考](docs/命令参考.md) | 全部命令和选项，由程序自动生成 |
| [AGENTS.md](AGENTS.md) | 目录结构、快的用法、踩过的坑（人和 AI 都先读这个） |
| [SKILL.md](skills/cli-anything-wincc/SKILL.md) | 给 AI 助手的规则和命令总览 |
| [WINCC.md](WINCC.md) | WinCC 自动化接口细节和实测结论 |
| [templates/](templates/) | 配置模板和完整示例 `examples/demo` |
| [CHANGELOG](CHANGELOG.md) | 版本记录 |

<br>

<div align="center">
<sub>MIT License · SIMATIC 和 WinCC 是 Siemens AG 的商标，本项目与 Siemens 无关。</sub>
</div>