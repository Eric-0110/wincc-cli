# Generates docs\命令参考.md from the program itself (cli-anything-wincc --json commands), so the reference never drifts.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$j = & (Join-Path $root 'bin\cli-anything-wincc.exe') --json commands | ConvertFrom-Json
if (-not $j.ok) { throw 'commands failed' }
$zh = [ordered]@{
  project = '工程：新建、打开、关闭、状态、init；起始画面、窗口属性、语言、启动列表（全部走 COM / 文件）'
  runtime = '运行系统：状态、启动/停止/重启、截图、点击、probe 一条命令实测、读写变量'
  picture = '画面：清单、对象/文字检查、真实渲染截图、备份/恢复、替换图片'
  tag = '变量：变量组/变量查询，新建 / 查询 / 删除变量（HMIGO 与 DM ASO）'
  graphiclist = '图形列表：从图片文件夹/文件清单导入、换图（update）、校验'
  seqbutton = '按钮 + 序列帧：按钮状态图、点击播放、状态标注、叠放顺序'
  button = '无脚本按钮与序列帧：直接连接 + 动态对话框，按钮程序播放序列帧，状态点（含随机模拟），离线测试与运行系统只读核对'
  popup = '弹窗：宿主画面里的画面窗口随一个变量显示、切换、关闭，后面变暗；离线测试与运行系统只读核对'
  iofield = '数字 → I/O 域 + 内部变量模拟；参数页输入框加大'
  nav = '主框架导航：站点页签、二级/三级导航'
  text = '显示文字简体 → 繁体'
  figma = 'Figma：设计稿转画面、节点渲染、图层坐标、去掉图层重新合成'
  image = '图片工具：对齐、比较、重新合成、按钮三态图生成'
  alarm = '报警记录：报警类别 / 类型 / 消息，按 alarm.json 计划、应用、核对'
  archive = '变量记录：归档、触发器、归档变量，按 archive.json 计划、应用、核对'
  script = '全局脚本：VBS 模块 / 动作读写、语法检查、经 VBScript 宿主运行；C 函数只列出'
  user = '用户管理：列出 / 新增 / 删除用户（密码与授权仍在用户管理器里设）'
}
$L = New-Object System.Collections.Generic.List[string]
$L.Add('# cli-anything-wincc 命令参考')
$L.Add('')
$L.Add(('版本 {0}，共 {1} 个命令，由 `tools\gen-command-ref.ps1` 根据程序自动生成（{2}）。' -f $j.data.version, @($j.data.commands).Count, (Get-Date -Format 'yyyy-MM-dd HH:mm')))
$L.Add('')
$L.Add('通用写法：`wincc [--json] [--dry-run] [--project <工程目录|.mcp>] <组> <命令> [参数] [--选项 值]`。所有命令都支持 `--json`（输出一个 JSON 对象）和 `<组> <命令> --help`；标“写入”的命令会修改 WinCC 工程，加 `--dry-run` 只报告不修改。模块命令都可以用 `--config <文件>` 换配置。')
$L.Add('')
$ordered = @($zh.Keys | ForEach-Object { $k = $_; $j.data.groups | Where-Object { $_.group -eq $k } }) + @($j.data.groups | Where-Object { -not $zh.Contains($_.group) })
foreach ($g in $ordered) {
  $name = $g.group
  $L.Add('## ' + $name + ' — ' + $(if ($zh.Contains($name)) { $zh[$name] } else { '' }))
  $L.Add('')
  $L.Add('> ' + $g.summary)
  $L.Add('')
  $L.Add('| 命令 | 参数 | 选项 | 写入 | 说明 |')
  $L.Add('|---|---|---|---|---|')
  foreach ($c in ($j.data.commands | Where-Object { $_.command.Split(' ')[0] -eq $name })) {
    $opts = (($c.options -split ',') | Where-Object { $_ } | ForEach-Object { if ($_.EndsWith('=')) { '`--' + $_.TrimEnd('=') + ' <值>`' } else { '`--' + $_ + '`' } }) -join ' '
    $usage = if ($c.usage) { '`' + ($c.usage -replace '\|', '\|') + '`' } else { '' }
    $L.Add(('| `{0}` | {1} | {2} | {3} | {4} |' -f $c.command, $usage, $opts, $(if ($c.writes) { '是' } else { '' }), ($c.summary -replace '\|', '/')))
  }
  $L.Add('')
}
$out = Join-Path $root 'docs\命令参考.md'
[IO.File]::WriteAllLines($out, $L, (New-Object Text.UTF8Encoding($true)))
'wrote ' + $out + ' (' + $L.Count + ' lines)'
