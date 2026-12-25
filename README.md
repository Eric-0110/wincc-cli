<div align="center">

<img src="docs/assets/banner.svg" alt="wincc-cli" width="100%">

<h3>把 WinCC 组态从“手工点”变成“写配置 + 一条命令”</h3>

<p>工程师用它批量生成、核对画面和配置；AI Agent 用它安全地操作 WinCC。<br>
每条命令都有 <code>--json</code> 输出、离线测试和写后回读校验。</p>

<p>
  <img alt="WinCC" src="https://img.shields.io/badge/WinCC-V8.1%20tested-00A3A3?style=flat-square&logo=siemens&logoColor=white">
  <img alt="Windows" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows&logoColor=white">
  <img alt=".NET Framework" src="https://img.shields.io/badge/.NET%20Framework-4.x-512BD4?style=flat-square&logo=dotnet&logoColor=white">
  <img alt="version" src="https://img.shields.io/badge/version-1.7.0-0B1E2E?style=flat-square">
  <img alt="commands" src="https://img.shields.io/badge/commands-111-00C2B8?style=flat-square">
  <img alt="AI agents" src="https://img.shields.io/badge/AI%20agents-ready-8A63D2?style=flat-square">
  <img alt="license" src="https://img.shields.io/badge/license-MIT-2EA043?style=flat-square">
</p>

<p>
  <a href="#快速开始"><b>快速开始</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="#能做什么"><b>能做什么</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="#接入-ai-agent"><b>接入 AI Agent</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="#工作方式"><b>工作方式</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="docs/使用手册.md"><b>使用手册</b></a>&nbsp;&nbsp;·&nbsp;&nbsp;
  <a href="docs/命令参考.md"><b>命令参考</b></a>
</p>

</div>

---

**wincc-cli** 是 Siemens WinCC 的命令行工具，程序名 `cli-anything-wincc`，短名 `wincc`。

- **画面**：按钮、弹窗、三级导航、I/O 域、图形列表、简繁文字写在 JSON 配置里，一条命令生成。
- **工程数据**：变量、报警、归档、用户、全局脚本、语言、起始画面，用命令直接建，也可以写成 JSON 批量生成。
- **安全**：全部经过 WinCC 自己的自动化接口生成**原生对象**。写之前备份，写之后逐项回读校验，不定位窗口，不动鼠标。

> [!TIP]
> **想让 AI 来操作 WinCC？** 编译后把 `bin` 加入 PATH，把[接入片段](#3-放入接入片段)贴进你的 agent 规则文件。
> 再让它先跑 `cli-anything-wincc --json project status`。Codex、Claude Code、Cursor、Copilot、Gemini CLI、Trae 等的具体接法见[接入 AI Agent](#接入-ai-agent)。

<br>

<table>
  <tr>
    <td align="center" width="25%"><h2>111</h2>条命令 · 17 个命令组</td>
    <td align="center" width="25%"><h2>0.3 s</h2>没有变化时的 apply / verify</td>
    <td align="center" width="25%"><h2>0</h2>默认的鼠标 / 键盘操作</td>
    <td align="center" width="25%"><h2>21 + 9</h2>离线自测 / 实机测试</td>
  </tr>
</table>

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
      <h4>只走接口</h4>
      图形编辑器、HMIGO、配置接口 ASO、VBScript 宿主、运行系统对象模型，全是 WinCC 自己的接口。<b>不定位窗口、不移动鼠标、不发键盘</b>。
    </td>
    <td width="33%" valign="top">
      <h4>工程数据一起建</h4>
      变量、报警、归档、用户、语言、起始画面、运行系统启动项：一条命令，或者一份 <code>alarm.json</code> / <code>archive.json</code>。
    </td>
  </tr>
  <tr>
    <td width="33%" valign="top">
      <h4>全局脚本 VBS</h4>
      按编辑器自己的文件格式生成模块和动作，用 WinCC 自带的 VBScript 宿主检查语法、试运行。已在运行系统里实测。
    </td>
    <td width="33%" valign="top">
      <h4>为 AI Agent 设计</h4>
      每条命令只输出一个 JSON 对象。<code>commands</code> 列出完整工具清单，并标明哪些会写入。规则写在 <code>AGENTS.md</code> / <code>SKILL.md</code>。
    </td>
    <td width="33%" valign="top">
      <h4>一套工具，所有工程</h4>
      工具里没有工程数据。每个工程的配置、图片、备份、说明都在自己的 <code>.wincc\</code> 里，跟着工程走。
    </td>
  </tr>
</table>

<div align="center">
  <img src="docs/assets/terminal.svg" alt="wincc-cli 会话示例" width="88%">
</div>

<br>

## 能做什么

### 画面与交互

| 模块 | 生成 / 做什么 | 关键命令 |
|:--|:--|:--|
| **button** | 无脚本按钮（图形列表三态 + 直接连接 + 动态对话框），按钮程序播放序列帧，状态点（可用随机模拟） | `plan` `test` `apply` `verify` `live` |
| **popup** | 用宿主画面里的画面窗口做弹窗：一个变量控制打开、切页、关闭，背后自动变暗（模态） | `plan` `test` `apply` `verify` `live` |
| **nav** | 三级导航框架：站点页签 → 二级栏 → 侧栏 → 页面，全部用画面窗口 + 直接连接 | `plan` `test` `apply` `verify` `dump` |
| **iofield** | 设计稿上的数字 → I/O 域 + 内部变量 + 模拟时钟；输入框铺满白框，整框可点 | `plan` `tags` `pictures` `verify` |
| **graphiclist** | 图片文件夹或文件清单 → 图形列表；换图时只替换变了的图片 | `plan` `apply` `update` `verify` |
| **text** | 画面上所有显示文字由简体转繁体（带词组修正） | `plan` `apply` `verify` |
| **figma** | Figma 设计稿 → WinCC 画面；节点渲染、图层坐标、去掉图层重新合成 | `convert` `framework` `render` `layers` |
| **picture** | 对象清单、多语言文字、真实渲染截图、备份 / 恢复；**搭建画面**：新建（背景色）、加任意对象和 ActiveX 控件（趋势 / 报警）、批量改属性、挂 VBS 事件脚本、复制画面；脚本审计 | `objects` `capture` `new` `add-object` `set-props` `set-script` `clone` `restore` `scripts` |
| **image** | 序列帧对齐、比较、重新合成、按钮三态图生成 | `align` `compare` `recompose` `button-states` |

### 工程数据

| 模块 | 生成 / 做什么 | 关键命令 |
|:--|:--|:--|
| **tag** | 任意类型的变量（布尔、整型、浮点、文本、外部变量），变量组自动建，可设上下限、起始值、注释 | `add` `info` `delete` `list` `groups` |
| **alarm** | 报警类别、类型、消息（多语言文本 + 触发变量和位），整套写成 `alarm.json`，一次生成、回读校验 | `plan` `apply` `verify` `add` `list` |
| **archive** | 变量记录：触发器、归档、归档变量，写成 `archive.json` | `plan` `apply` `verify` `add` `tag-add` |
| **user** | 用户管理器：列出、新增、删除用户 | `list` `add` `remove` |
| **script** | **全局脚本 VBS** 模块和动作（含 2 秒周期触发器），语法检查和试运行；C 函数只能列出 | `vbs-write` `vbs-check` `vbs-run` `list` |

### 工程与运行系统

| 模块 | 生成 / 做什么 | 关键命令 |
|:--|:--|:--|
| **project** | 从零新建工程、初始化、打开、彻底关闭；运行系统起始画面和窗口、语言增删、启动项 | `create` `init` `status` `start-picture` `language-add` `startup` |
| **runtime** | 启动、停止、重启、截图；**一条命令实测**（设变量 → 读属性 → 截图 → 还原变量），读写变量 | `probe` `tag` `view` `restart` |

<sub>还有 <code>seqbutton</code>（旧式脚本按钮）。全部 111 条命令和选项见<a href="docs/命令参考.md">命令参考</a>，会写入的命令都支持 <code>--dry-run</code>。</sub>

<br>

## 工作方式

<div align="center">
  <img src="docs/assets/workflow.svg" alt="一次改动的流程和架构" width="100%">
</div>

每类对象都走 WinCC 自己的接口：

| 对象 | 接口 | 说明 |
|:--|:--|:--|
| 画面 `.Pdl` | 图形编辑器 COM（`Grafexe.Application`） | 只经编辑器读写，从不直接改文件；有未保存修改的画面拒绝写入 |
| 变量、报警、归档 | 工程自动化接口 HMIGO、报警 ASO | 变量组、类别、类型、触发器按需自动建 |
| 文本、语言、用户、启动项、图形列表 | WinCC 配置接口 ASO | 语言带字体；启动项改完 `--reopen` 生效 |
| 全局脚本 VBS | 编辑器自己的文件格式（`ScriptLib\` / `ScriptAct\`）+ VBScript 宿主 | 同时维护运行系统加载清单 `UsedVBSModules.cvb` |
| 工程 | 项目管理器 COM（`WinCC.ProjectOrganization`） | 新建、打开、释放残留工程 |
| 运行系统 | 运行系统对象模型（`CCHMIRuntime.HMIRuntime`） | 读写变量、读对象属性和焦点 |
| 配置数据库 | SQL，**只读** | 只用来核对，从不写入 |

> [!IMPORTANT]
> 工具从不直接改 `.Pdl` 文件，也不写配置数据库，默认也不做任何窗口定位或鼠标键盘操作。
> `runtime click` 和 `runtime probe --click / --type / --esc` 会真的动鼠标、发键盘，不加 `--ui` 一律拒绝。

<br>

## 快速开始

**需要**：装好并授权的 WinCC（V8.1 实测）· Windows 10 / 11 · Windows 自带的 .NET Framework 4.x · PowerShell 5

**1. 编译**

```powershell
git clone https://github.com/Eric-0110/wincc-cli.git D:\Tools\wincc-cli
cd D:\Tools\wincc-cli
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1   # 从注册表找 WinCC；也可以设 WINCC_BIN
.\wincc.cmd --version
```

**2. 加入 PATH**（推荐；接入 agent 时必需）

```powershell
$bin = 'D:\Tools\wincc-cli\bin'
$old = [Environment]::GetEnvironmentVariable('Path', 'User')
if (($old -split ';') -notcontains $bin) { [Environment]::SetEnvironmentVariable('Path', "$old;$bin", 'User') }
# 重新打开终端（和 agent）后：
cli-anything-wincc --version
```

<sub>在 PATH 里放的是 <code>bin\cli-anything-wincc.exe</code>，不是 <code>wincc.cmd</code>：直接调 exe，参数里的 <code>|</code> <code>^</code> <code>&amp;</code> 不会被 cmd.exe 改掉。</sub>

**3. 新建或打开工程，初始化**

```powershell
# 还没有工程：一条命令建空白工程、打开它、建好第一张画面（约 35 秒）
cli-anything-wincc project create D:\Projects\Plant7 --picture start --templates

# 已有工程：打开，初始化
cli-anything-wincc project open --project D:\Projects\Plant7   # 或在 WinCC 项目管理器里自己打开
cli-anything-wincc project init --templates                    # 生成 .wincc\、project.json、配置模板和 AGENTS.md
cli-anything-wincc project status                              # 工程、数据库、画面尺寸、找到工程的方式
```

**4. 写配置，生成，校验**

```powershell
# 编辑 D:\Projects\Plant7\.wincc\configs\button.json（参考 templates\examples\demo\）
cli-anything-wincc button plan      # 预览：每个按钮找到了哪些设计对象、会生成什么
cli-anything-wincc button test      # 离线：每个状态下的每个点击
cli-anything-wincc button apply     # 备份 → 写入 → 自动 verify
```

**5. 建工程数据**

```powershell
cli-anything-wincc tag add Pressure --type float --group Plant --min 0 --max 16
cli-anything-wincc alarm plan; cli-anything-wincc alarm apply       # 按 .wincc\configs\alarm.json
cli-anything-wincc script vbs-write Calc --code "Function Twice(x)`r`n  Twice = x * 2`r`nEnd Function"
```

**6. 在运行系统里验证**（只走接口）

```powershell
cli-anything-wincc runtime start
cli-anything-wincc runtime probe --tags "Pop_Page=1" --read "tag:Pop_Page" --out work\check.png
```

<br>

## 接入 AI Agent

<div align="center">
  <img src="docs/assets/agents.svg" alt="AI Agent 如何接入 wincc-cli" width="100%">
</div>

wincc-cli 不需要 MCP 服务，也不需要插件。命令加 `--json` 就是一个工具调用；规则写在 Markdown 里，任何 agent 都能读。
所以只要 agent **能在这台电脑上执行命令、能读文件**，就能接入。

### 1. 前提

| 条件 | 说明 |
|:--|:--|
| **本机运行** | agent 必须跑在装了 WinCC 的这台 Windows 电脑上。云端 agent（GitHub Copilot coding agent、各家网页版 / 云端沙箱）连不到 WinCC，只能改配置和文档。 |
| **能执行命令** | 需要 agent 的“智能体 / Agent 模式”，能在终端里执行命令并读输出。 |
| **能访问 WinCC** | 有沙箱的 agent 要允许它访问工程目录、调用本机的 WinCC COM 服务；出现 COM 错误或超时，先放开沙箱再排查。 |
| **在 PATH 里** | 按[快速开始](#快速开始)第 2 步把 `bin` 加入 PATH，然后**重启 agent**，让它拿到新的 PATH。 |

### 2. 通用接入（三步）

1. **编译并加入 PATH**：任何终端里 `cli-anything-wincc --version` 都能出版本号。
2. **让 agent 读规则**：工具目录的 [`AGENTS.md`](AGENTS.md)、[`SKILL.md`](skills/cli-anything-wincc/SKILL.md)，以及工程里的 `.wincc\AGENTS.md`（`project init` 自动生成）。
3. **放入接入片段**：把下面这段贴进 agent 的规则文件。每个 agent 放在哪，见[第 4 步](#4-各-agent-的接法)。

### 3. 放入接入片段

````markdown
## WinCC（wincc-cli）
本机的 WinCC 只通过 wincc-cli 操作：命令 `cli-anything-wincc`（D:\Tools\wincc-cli\bin\cli-anything-wincc.exe）。
- 开工前读：D:\Tools\wincc-cli\AGENTS.md、D:\Tools\wincc-cli\skills\cli-anything-wincc\SKILL.md、<工程>\.wincc\AGENTS.md。
- 每条命令都加 `--json`；看 `ok`、`data`、`error.message`。第一步永远是 `project status`，用 `--project <工程目录>` 指定工程。
- 先看后改：`plan` / `test` / `--dry-run` → `apply`（自动备份）→ `verify`。完成后报告备份路径。
- 不直接改 .Pdl，不写配置数据库，不用窗口定位、鼠标或键盘。`--ui`（真实鼠标 / 键盘）只在用户明确同意时使用。
- 运行系统验证用 `runtime probe --tags … --read …` 和 `runtime tag <变量> [值]`。
- 不知道有什么命令：`cli-anything-wincc --json commands`（`writes: true` 的会修改工程）。
````

<sub>把 <code>D:\Tools\wincc-cli</code> 换成你的工具目录。片段刻意很短：细节都在 AGENTS.md 和 SKILL.md 里，工具升级后不用改片段。</sub>

### 4. 各 Agent 的接法

| Agent | 自动读取的规则文件 | 接入片段放在 | Skill |
|:--|:--|:--|:--|
| **Codex** | `AGENTS.md`（全局 + 工作区） | `%USERPROFILE%\.codex\AGENTS.md` 或工作区 `AGENTS.md` | `%USERPROFILE%\.agents\skills\` |
| **Claude Code** | `CLAUDE.md`（可 `@` 导入其它文件） | 工作区 `CLAUDE.md` | `%USERPROFILE%\.claude\skills\` |
| **Cursor** | `.cursor/rules/*.mdc`、`AGENTS.md` | `.cursor/rules/wincc.mdc` | — |
| **Copilot** | `.github/copilot-instructions.md`、`AGENTS.md` | `.github/copilot-instructions.md` | — |
| **Gemini CLI** | `GEMINI.md`（文件名可配置） | `.gemini/settings.json` 指向 `AGENTS.md` | — |
| **Trae** | `.trae/rules/project_rules.md` | 同左 | — |
| **Windsurf** | `.windsurf/rules/*.md` | `.windsurf/rules/wincc.md` | — |
| **Cline** | `.clinerules/` | `.clinerules/wincc.md` | — |
| **Aider** | `--read` 指定的文件 | `.aider.conf.yml` | — |
| **自己的脚本** | — | 系统提示词 | `commands` 生成工具清单 |

<sub>“工作区”指你在 agent 里打开的文件夹：WinCC 工程目录（推荐，`.wincc\` 就在里面），或者 wincc-cli 目录。</sub>

<details>
<summary><b>Codex</b>（CLI · IDE 插件 · 桌面 App）</summary>

<br>

Codex 会自动读 `AGENTS.md`：先读全局的 `%USERPROFILE%\.codex\AGENTS.md`，再从工作区根目录一路读到当前目录。

```powershell
# 规则：贴入接入片段（全局生效；只想对一个工程生效就放工作区根目录的 AGENTS.md）
notepad "$env:USERPROFILE\.codex\AGENTS.md"

# Skill（可选）：用目录联接装成用户 skill，工具更新后自动同步，不需要管理员权限
$skills = "$env:USERPROFILE\.agents\skills"
New-Item -ItemType Directory -Force $skills | Out-Null
New-Item -ItemType Junction -Path "$skills\cli-anything-wincc" -Target 'D:\Tools\wincc-cli\skills\cli-anything-wincc'
```

- 用的时候直接说“用 wincc-cli ……”，Codex 会按 skill 的描述自动选用。
- 如果你的 Codex 版本从 `%USERPROFILE%\.codex\skills\` 读 skill，就把联接建在那里。
- 沙箱拦住了对 WinCC 的调用（COM 错误、超时）时，用 `codex --sandbox danger-full-access` 启动，或者在审批里放行 `cli-anything-wincc`。

</details>

<details>
<summary><b>Claude Code</b></summary>

<br>

Claude Code 读 `CLAUDE.md`，不直接读 `AGENTS.md`，但可以用 `@路径` 导入。在工作区根目录建 `CLAUDE.md`：

```markdown
@D:/Tools/wincc-cli/AGENTS.md

（在这里贴接入片段）
```

```powershell
# Skill（可选）：个人 skill，所有项目都能用
$skills = "$env:USERPROFILE\.claude\skills"
New-Item -ItemType Directory -Force $skills | Out-Null
New-Item -ItemType Junction -Path "$skills\cli-anything-wincc" -Target 'D:\Tools\wincc-cli\skills\cli-anything-wincc'
```

免确认（可选），在工作区 `.claude/settings.json` 里加：

```json
{
  "permissions": {
    "allow": ["Bash(cli-anything-wincc:*)"]
  }
}
```

- 写命令都会先备份。想每次写入都手动确认，就不要加这条。
- Claude Code 在 Windows 上通过 Git Bash 执行命令：路径用 `/`，exe 在 PATH 里时直接写 `cli-anything-wincc --json …`。

</details>

<details>
<summary><b>Cursor</b></summary>

<br>

在工作区建 `.cursor/rules/wincc.mdc`：

```markdown
---
description: WinCC 组态一律通过 wincc-cli 完成
alwaysApply: true
---

（在这里贴接入片段）
```

- Cursor 也读工作区根目录的 `AGENTS.md`；简单场景直接把片段放在那里也行。
- 用 Agent 模式，它会在终端（PowerShell）里执行命令。想免确认，在 Cursor 设置的命令允许列表里加 `cli-anything-wincc`。

</details>

<details>
<summary><b>GitHub Copilot</b>（VS Code Agent 模式）</summary>

<br>

二选一：

- 把接入片段写进工作区的 `.github/copilot-instructions.md`；
- 或在 VS Code 设置里打开 `chat.useAgentsMdFile`，直接用工作区根目录的 `AGENTS.md`。

在 Copilot Chat 里切到 **Agent** 模式，它才会执行终端命令。

> **注意**：GitHub 云端的 Copilot coding agent 跑在 GitHub 的容器里，连不到你电脑上的 WinCC，只适合改 `.wincc\configs\*.json` 和文档。

</details>

<details>
<summary><b>Gemini CLI</b></summary>

<br>

Gemini CLI 默认读 `GEMINI.md`，可以配置成同时读 `AGENTS.md`。在工作区建 `.gemini/settings.json`：

```json
{
  "context": {
    "fileName": ["AGENTS.md", "GEMINI.md"]
  }
}
```

然后把接入片段放进工作区的 `AGENTS.md`，在 Gemini CLI 里用 `/memory show` 确认已经加载。

</details>

<details>
<summary><b>Trae</b></summary>

<br>

在工作区根目录建 `.trae/rules/project_rules.md`，贴入接入片段。用能执行终端命令的智能体模式提需求。

</details>

<details>
<summary><b>Windsurf</b></summary>

<br>

在工作区建 `.windsurf/rules/wincc.md`，贴入接入片段，并在 Windsurf 的 Rules 设置里把它的激活方式设为 **Always On**。

</details>

<details>
<summary><b>Cline</b></summary>

<br>

在工作区根目录建 `.clinerules/wincc.md`，贴入接入片段。`.clinerules/` 下的 Markdown 文件都会当作规则加载。

</details>

<details>
<summary><b>Aider</b></summary>

<br>

在工作区建 `.aider.conf.yml`：

```yaml
read:
  - D:/Tools/wincc-cli/AGENTS.md
  - D:/Tools/wincc-cli/skills/cli-anything-wincc/SKILL.md
```

Aider 以改文件为主。让它编辑 `.wincc\configs\*.json`，再用 `/run cli-anything-wincc --json button plan` 执行命令并把结果交给它。

</details>

<details>
<summary><b>自己写的 agent / 脚本</b>（Python、PowerShell、任何语言）</summary>

<br>

调用 exe，取输出的最后一行，按 JSON 解析：

```python
import json, subprocess

CLI = r"D:\Tools\wincc-cli\bin\cli-anything-wincc.exe"

def wincc(*args, project=None):
    cmd = [CLI, "--json"] + (["--project", project] if project else []) + list(args)
    out = subprocess.run(cmd, capture_output=True, text=True).stdout
    return json.loads(out.strip().splitlines()[-1])

r = wincc("project", "status", project=r"D:\Projects\Plant7")
print(r["ok"], r["data"]["mcp"])
```

用 `commands` 自动生成工具清单。每条命令带 `usage`、`options`、`summary`，以及 `writes`（是否修改工程）：

```powershell
$c = (cli-anything-wincc --json commands | ConvertFrom-Json).data.commands
$c | Where-Object { -not $_.writes } | ForEach-Object command    # 只读命令：可以自动放行
$c | Where-Object { $_.writes }     | ForEach-Object command    # 写命令：先 plan / --dry-run，再确认
```

</details>

<details>
<summary><b>其它 agent</b>（通义灵码、CodeBuddy、Roo Code ……）</summary>

<br>

做法都一样：找到它的“项目规则 / 自定义指令”文件，贴入接入片段，确认它能在本机终端执行命令。支持 `AGENTS.md` 的 agent，直接用工作区根目录的 `AGENTS.md`。

</details>

### 5. JSON 约定

每条命令加 `--json` 后只输出**一个 JSON 对象**，非 ASCII 字符会转义：

```json
{
  "command": "project status",
  "ok": true,
  "exit_code": 0,
  "data": {
    "mcp": "D:\\Projects\\Plant7\\Plant7.mcp",
    "found_by": "--project",
    "screen": "1920x1080",
    "activated": false,
    "pictures": 12
  },
  "log": [],
  "elapsed_ms": 195
}
```

```json
{
  "command": "tag add",
  "ok": false,
  "exit_code": 1,
  "data": {},
  "log": [],
  "elapsed_ms": 4,
  "error": {
    "type": "CliException",
    "message": "tag name 'Bad.Name': no spaces, '\\', ':' or '.', at most 128 characters; ..."
  }
}
```

| 字段 | 含义 |
|:--|:--|
| `ok` | 是否成功。agent 只看这个判断成败 |
| `data` | 结果：清单、备份路径、核对差异、截图路径…… |
| `log` | 执行过程中的进度行 |
| `error` | 失败时的类型和原因，原因写明下一步该怎么做 |
| `exit_code` | 进程退出码：`0` 成功，`1` 失败；全局参数错误（如 `--project` 缺值）返回 `2` |

### 6. 权限分级（建议）

| 等级 | 例子 | 建议 |
|:--|:--|:--|
| <img alt="只读" src="https://img.shields.io/badge/%E5%8F%AA%E8%AF%BB-writes%3Dfalse-2EA043?style=flat-square"> | `project status` `picture objects` `tag list` `button plan` `nav test` `alarm verify` `runtime status` | 自动放行 |
| <img alt="写工程" src="https://img.shields.io/badge/%E5%86%99%E5%B7%A5%E7%A8%8B-writes%3Dtrue-D29922?style=flat-square"> | `button apply` `tag add` `alarm apply` `script vbs-write` `project create` | 先 `plan` / `--dry-run`，确认后执行；画面会自动备份 |
| <img alt="鼠标键盘" src="https://img.shields.io/badge/%E9%BC%A0%E6%A0%87%20%2F%20%E9%94%AE%E7%9B%98-%2D%2Dui-CF222E?style=flat-square"> | `runtime click`、`runtime probe --click / --type / --esc` | 默认拒绝，必须加 `--ui`，并且要用户明确同意 |

### 7. 怎么对 agent 说

```text
用 wincc-cli 操作 D:\Projects\Plant7。先读 AGENTS.md 和 SKILL.md，跑 project status。
给“C-Unit1”画面加一对手动按钮：锁钩锁止 / 锁钩松开，互锁，按下播放序列帧 C1_Lock_*.png。
先 plan 和 test 给我看结果，我确认后再 apply，最后 verify，告诉我备份在哪。
```

```text
按 .wincc\configs\alarm.json 建报警：100001 压力过高（中文 / 英文），触发变量 Pressure_High 第 0 位。
plan → apply → verify，把结果列给我。
```

```text
新建全局脚本模块 Calc，函数 Scale(x) 返回 x*10。用 vbs-check 检查、vbs-run 试跑，
再写一个 2 秒周期的动作调用它，打开运行系统的全局脚本启动项。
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
   ├─ configs\              button / popup / nav / iofields / graphiclists / alarm / archive … .json
   ├─ assets\               配置引用的图片（配置里的相对路径以 .wincc\ 为准）
   ├─ AGENTS.md             这个工程的说明，给人也给 agent
   ├─ backups\              每次写画面前的备份
   └─ work\                 截图、中间文件、增量缓存
```

**用哪个工程**：`--project <目录或 .mcp>` → 环境变量 `WINCC_PROJECT` → 当前目录（或上级） → WinCC 项目管理器里打开的工程。
`project status` 的 `found_by` 会告诉你是哪一种。配置里的路径可以用占位符 `{data}` `{project}` `{gracs}` `{tool}`。

## 命令约定

```text
cli-anything-wincc [--json] [--dry-run] [--project <工程目录|.mcp>] <组> <命令> [参数] [--选项 值]
```

| 写法 | 作用 |
|:--|:--|
| `--json` | 输出一个 JSON 对象（见 [JSON 约定](#5-json-约定)） |
| `--dry-run` | 写命令只报告会改什么，不修改 |
| `--project` | 指定工程；三个全局选项可以放在任何位置 |
| `<组> --help`、`<组> <命令> --help` | 查看用法 |
| `commands` | 全部命令的机器可读清单 |
| 不带参数运行 | 交互模式（REPL） |

<br>

## 速度

| 场景 | 以前 | 现在 |
|:--|--:|--:|
| 什么都没改，再 `apply` / `verify` 一遍 | 25 s – 6 min | **≈ 0.3 s** |
| 改一处配置，`button apply` | ≈ 6 min（全部画面重建） | **≈ 40 s**（只重写受影响的 1 个画面） |
| 重写一个 25 个对象的画面 | 29 s | **18 s** |
| 运行系统里设变量、读值、截图 | 每次手写脚本 | **一条命令** |
| 读一张 746 个对象的画面（`picture objects`） | 39 s | **1.0 s** |
| 同上，加 `--scripts`（事件和动态） | 3.5 min | **1.1 s** |
| 读画面里的文字（`picture texts`） | 9 s | **0.9 s** |
| 按名字找对象再改属性（`picture set-props`，6.6 MB 画面） | 5.6 s | **1.5 s** |
| 校验 9 张框架画面（`nav verify --full`） | 41 s | **20 s** |
| 重新生成 9 张框架画面 + 起始画面 + 跳转区并校验（`nav apply --full`） | 88 s | **41 s** |
| 重新生成一张 746 个对象、168 个动态对话框的画面（`button apply --full`） | 289 s | **54 s** |
| 校验同一张画面（`button verify`） | 49 s | **3.6 s** |
| 生成 30 个输入框的 I/O 域，输入框铺满底框（`iofield pictures`） | 50 s | **2.0 s** |
| 校验这 30 个 I/O 域（`iofield verify`） | 20 s | **2.9 s** |
| 生成并校验 10 张画面的弹窗（`popup apply`） | 53 s | **19.5 s** |
| 30 个文字转繁体（`text apply`） | 8 s | **1.0 s** |
| Figma 转一张 318 个对象的画面（`figma convert`，用缓存，不含网络） | 33 s | **3.3 s** |
| Figma 转一张 679 个对象、258 个组的画面 | 61 s | **7.0 s** |
| Figma 起始画面 + 5 张内容画面（`figma framework`） | 139 s | **14 s** |
| 生成对照图（图形编辑器导出 EMF 再和 Figma 渲染比） | 23 s | **1.3 s** |

<sub>真实工程实测数据，新旧两条路径的输出逐项比对过，完全一致。读取快，是因为改在图形编辑器内部用 VBA 一次读完（以前每个对象、每个属性都是一次跨进程 COM 调用，约 0.3 – 3 ms）；
VBA 用不了或出错时自动退回原来的路径。写入的下限是图形编辑器自己的处理：每改一次动态对话框（建、其它值、每一行、表达式）约 48 ms，在编辑器里面做也一样。所以动态对话框多的画面最多快约 5 倍，对话框少的（I/O 域、文字、弹窗）快 10 – 25 倍。`button`、`iofield`、`popup`、`text`、`nav`、`figma convert / framework` 的生成和校验都在编辑器里一次完成（对 COM 路径逐个对象比对过，完全一致；原来的路径保留，出错自动退回）；`seqbutton`、`graphiclist` 还走 COM。Figma 的网络请求、图片下载不在其中。快就快在不做没必要的事。
排查慢在哪里：`WINCC_CLI_PROFILE=1`；检查助手：`project vba-check`。</sub>

<br>

## 测试

```powershell
# 离线自测：21 项，不需要打开工程
powershell -NoProfile -ExecutionPolicy Bypass -File tests\selftest.ps1

# 实机测试：9 项，会建 / 删变量、报警、归档、脚本。只在测试工程上跑，不要用生产工程
powershell -NoProfile -ExecutionPolicy Bypass -File tests\live-test.ps1 -Project D:\Scratch\CliTest -Runtime
```

<br>

## 常见问题

<details>
<summary><b>支持哪些 WinCC 版本？</b></summary>

在 WinCC V8.1 上实测。编译时从本机 WinCC 复制接口 DLL，所以在装了其它版本的电脑上直接编译即可。生成器用到的对象和属性名按 V8.1 来；
在其它版本上先用 `picture objects --props` 和离线 `test` 确认，再 `apply`。
</details>

<details>
<summary><b>会不会把我的画面改坏？</b></summary>

每次写之前把画面复制到 `.wincc\backups\<模块>\`，`picture restore` 一步放回。设计对象只隐藏、不删除；重新生成时只删除工具自己加了前缀的对象（`Tb_` `Pop_` `Nav_` `IO_` …）。
图形编辑器里有未保存修改的画面时，写命令拒绝执行。
</details>

<details>
<summary><b>会不会抢我的鼠标、打断我用电脑？</b></summary>

不会。所有命令都走接口，不定位窗口、不移动鼠标、不发键盘。只有 `runtime click` 和 `runtime probe --click / --type / --esc` 会动鼠标或键盘，它们不加 `--ui` 一律拒绝。
</details>

<details>
<summary><b>agent 报 COM 错误或超时？</b></summary>

依次检查：agent 是否在本机运行、是否在沙箱里；`project status` 能否找到工程（看 `found_by`）；工程是否在 WinCC Explorer 里打开。
需要运行系统的命令还要先 `runtime start`。WinCC 本身不响应时，用 `runtime restart --hard`（需要管理员权限）或 WinCC 自带的 `Reset_WinCC.vbs`。
</details>

<details>
<summary><b>云端 agent 能用吗？</b></summary>

不能直接操作 WinCC：WinCC 的接口只在装了 WinCC 的 Windows 电脑上可用。云端 agent 可以改 `.wincc\configs\*.json`、文档和模板，再在本机运行命令生成。
</details>

<details>
<summary><b>不想要缓存，想全部重查？</b></summary>

任何 `apply` / `verify` 加 `--full`。缓存在 `.wincc\work\.state\`，删掉等于下次全量。
</details>

<details>
<summary><b>Figma 令牌放在哪？</b></summary>

`figma2pdl\figma2pdl.ps1 -Token figd_… -SaveToken`：按当前 Windows 用户加密保存在 `%APPDATA%\wincc-cli\figma.token`，不在仓库里。也可以设环境变量 `FIGMA_TOKEN`。
</details>

<br>

## 文档

| 文档 | 内容 |
|:--|:--|
| [使用手册](docs/使用手册.md) | 每个模块、操作流程、配置字段、常见问题、备份恢复 |
| [命令参考](docs/命令参考.md) | 全部 111 条命令和选项，由程序自动生成 |
| [AGENTS.md](AGENTS.md) | 目录结构、快的用法、踩过的坑（人和 agent 都先读这个） |
| [SKILL.md](skills/cli-anything-wincc/SKILL.md) | 给 agent 的规则和命令总览，可直接装成 Codex / Claude Code skill |
| [WINCC.md](WINCC.md) | WinCC 自动化接口细节和实测结论 |
| [COM 接口调研](docs/COM接口调研.md) | 本机可调用的 WinCC COM 接口、能做什么、做不到什么 |
| [templates/](templates/) | 配置模板和完整示例 `examples/demo` |
| [CHANGELOG](CHANGELOG.md) | 版本记录 |

<br>

<div align="center">
<sub>MIT License · SIMATIC 和 WinCC 是 Siemens AG 的商标，本项目与 Siemens 无关。</sub>
</div>