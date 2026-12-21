param([string]$Out)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out, (Join-Path $Out 'renders') | Out-Null
$OX=100; $OY=200   # frame position on the Figma canvas (tests origin handling)
function C($hex,$a=1){ @{ r=[Convert]::ToInt32($hex.Substring(1,2),16)/255; g=[Convert]::ToInt32($hex.Substring(3,2),16)/255; b=[Convert]::ToInt32($hex.Substring(5,2),16)/255; a=$a } }
function Solid($hex,$op=1){ @{ type='SOLID'; visible=$true; opacity=$op; blendMode='NORMAL'; color=(C $hex) } }
function BB($x,$y,$w,$h){ @{ x=$x+$OX; y=$y+$OY; width=$w; height=$h } }
function N($id,$name,$type,$x,$y,$w,$h,$extra){
  $n=@{ id=$id; name=$name; type=$type; absoluteBoundingBox=(BB $x $y $w $h); absoluteRenderBounds=(BB $x $y $w $h); relativeTransform=@(@(1,0,$x),@(0,1,$y)); size=@{x=$w;y=$h}; fills=@(); strokes=@(); effects=@(); blendMode='PASS_THROUGH' }
  if($extra){ foreach($k in $extra.Keys){ $n[$k]=$extra[$k] } }
  $n
}
function T($id,$name,$x,$y,$w,$h,$chars,$size,$weight,$hex,$align='LEFT',$auto='WIDTH_AND_HEIGHT',$lh=0,$family='PingFang SC',$extraStyle=$null){
  if($lh -le 0){ $lh=[math]::Round($size*1.4,2) }
  $st=@{ fontFamily=$family; fontPostScriptName=$null; fontWeight=$weight; fontSize=$size; textAlignHorizontal=$align; textAlignVertical='TOP'; textAutoResize=$auto; letterSpacing=0; lineHeightPx=$lh; lineHeightUnit='PIXELS' }
  if($extraStyle){ foreach($k in $extraStyle.Keys){ $st[$k]=$extraStyle[$k] } }
  N $id $name 'TEXT' $x $y $w $h @{ characters=$chars; style=$st; fills=@(Solid $hex); characterStyleOverrides=@(); styleOverrideTable=@{} }
}
$shadow=@{ type='DROP_SHADOW'; visible=$true; color=(C '#111E31' 0.10); blendMode='NORMAL'; offset=@{x=0;y=4}; radius=16; spread=0; showShadowBehindNode=$false }
$border=@(Solid '#E4EAF3')

# sidebar
$nav=@(); $labels='运行总览','泵组控制','趋势分析','报警记录'
for($i=0;$i -lt 4;$i++){
  $y=104+$i*44
  $kids=@( (N "1:1$($i)1" "icon/$i" 'VECTOR' 24 ($y+10) 16 16 @{ fills=@(Solid '#FFFFFF') }), (T "1:1$($i)2" $labels[$i] 50 ($y+8) 64 20 $labels[$i] 14 ($(if($i -eq 0){600}else{400})) ($(if($i -eq 0){'#FFFFFF'}else{'#B8C2D0'})) 'LEFT' 'WIDTH_AND_HEIGHT' 20) )
  $nf=@(); if($i -eq 0){ $nf=@(Solid '#00A492') }
  $nav += N "1:1$($i)0" "Nav/$($labels[$i])" 'INSTANCE' 12 $y 196 36 @{ cornerRadius=8; fills=$nf; children=$kids }
}
$sidebar = N '1:3' 'Sidebar' 'FRAME' 0 0 220 720 @{ fills=@(Solid '#111E31'); clipsContent=$true; children=@( (T '1:4' 'Brand' 24 24 118 30 'AQUA OPS' 22 700 '#FFFFFF' 'LEFT' 'WIDTH_AND_HEIGHT' 30 'Inter'), (T '1:5' 'Caption' 24 58 150 17 '冷却水站 · 原生 WinCC' 12 400 '#76859A') ) + $nav }

# KPI cards
$cards=@(); $titles='供水压力','回水温度','循环流量','模拟功率'; $values='6.72','34.5','186','42.3'; $units='MPa','℃','m³/h','kW'
for($i=0;$i -lt 4;$i++){
  $x=248+$i*254
  $grad=@{ type='GRADIENT_LINEAR'; visible=$true; opacity=1; blendMode='NORMAL'; gradientHandlePositions=@(@{x=0;y=0.5},@{x=1;y=0.5},@{x=0;y=1}); gradientStops=@(@{position=0;color=(C '#00A492')},@{position=1;color=(C '#3474F4')}) }
  $kids=@( (T "1:3$($i)1" 'Title' ($x+20) 112 60 20 $titles[$i] 14 400 '#76859A' 'LEFT' 'WIDTH_AND_HEIGHT' 20),
           (T "1:3$($i)2" 'Value' ($x+20) 134 84 40 $values[$i] 32 700 '#1A2D45' 'LEFT' 'WIDTH_AND_HEIGHT' 40 'Inter'),
           (T "1:3$($i)3" 'Unit' ($x+108) 150 40 20 $units[$i] 14 400 '#76859A' 'LEFT' 'WIDTH_AND_HEIGHT' 20 'Inter'),
           (N "1:3$($i)4" 'Status' 'ELLIPSE' ($x+208) 114 10 10 @{ fills=@(Solid $(if($i -lt 3){'#00A492'}else{'#F5A623'})) }),
           (N "1:3$($i)5" 'Track' 'RECTANGLE' ($x+20) 196 198 6 @{ cornerRadius=3; fills=@(Solid '#EEF2F7') }),
           (N "1:3$($i)6" 'Progress' 'RECTANGLE' ($x+20) 196 (110+$i*22) 6 @{ cornerRadius=3; fills=@($grad) }) )
  $cards += N "1:3$($i)0" "KPI/$($titles[$i])" 'FRAME' $x 96 238 128 @{ cornerRadius=12; fills=@(Solid '#FFFFFF'); strokes=$border; strokeWeight=1; strokeAlign='INSIDE'; effects=@($shadow); clipsContent=$true; children=$kids }
}

# trend card
$tk=@( (T '1:41' 'Title' 268 262 96 22 '回水温度趋势' 16 700 '#1A2D45' 'LEFT' 'WIDTH_AND_HEIGHT' 22), (T '1:42' 'Sub' 268 286 140 17 '最近 2 分钟 · 1 秒刷新' 12 400 '#76859A' 'LEFT' 'WIDTH_AND_HEIGHT' 17) )
for($k=0;$k -lt 4;$k++){ $tk += N "1:4$(3+$k)" "grid$k" 'LINE' 268 (330+$k*50) 640 0 @{ strokes=@(Solid '#E4EAF3'); strokeWeight=1; strokeAlign='CENTER' }; $tk += T "1:5$(7+$k)" "axis$k" 912 (322+$k*50) 20 16 ([string](40-5*$k)) 11 400 '#9AA6B6' 'RIGHT' 'WIDTH_AND_HEIGHT' 16 'Inter' }
$chart = N '1:47' 'Chart line' 'VECTOR' 268 320 640 200 @{ strokes=@(Solid '#00A492'); strokeWeight=2 }
$chart.absoluteRenderBounds = BB 267 319 642 202
$tk += $chart
$tk += (T '1:66' 'Y label' 236 392 16 60 'TEMP ℃' 11 600 '#9AA6B6' 'LEFT' 'WIDTH_AND_HEIGHT' 16 'Inter')
$tk[-1].relativeTransform = @(@(0,1,236),@(-1,0,452))
$trend = N '1:40' 'Trend card' 'FRAME' 248 244 700 316 @{ cornerRadius=12; fills=@(Solid '#FFFFFF'); strokes=$border; strokeWeight=1; strokeAlign='INSIDE'; effects=@($shadow); clipsContent=$false; children=$tk }

# status card (header bar is clipped by the rounded card)
$para='循环水泵 P-101 运行正常，出口压力稳定。板式换热器温差 5.2 ℃，建议在下次停机时清洗滤网。'
$badge = N '1:54' 'Badge' 'FRAME' 984 404 76 24 @{ cornerRadius=12; fills=@(Solid '#E6F7F5'); children=@( (T '1:55' 'Badge text' 984 407 76 17 '运行中' 12 600 '#00A492' 'CENTER' 'NONE' 17) ) }
$photo = N '1:56' 'Photo' 'RECTANGLE' 1120 404 112 84 @{ cornerRadius=8; fills=@(@{ type='IMAGE'; visible=$true; opacity=1; scaleMode='FILL'; imageRef='abc123' }) }
$status = N '1:50' 'Status card' 'FRAME' 968 244 280 316 @{ cornerRadius=12; fills=@(Solid '#FFFFFF'); strokes=$border; strokeWeight=1; strokeAlign='INSIDE'; effects=@($shadow); clipsContent=$true; children=@(
  (N '1:51' 'Header' 'RECTANGLE' 968 244 280 44 @{ fills=@(Solid '#F7F9FC') }),
  (T '1:52' 'Header text' 984 255 64 21 '设备状态' 15 700 '#1A2D45' 'LEFT' 'WIDTH_AND_HEIGHT' 21),
  (T '1:53' 'Paragraph' 984 300 248 88 $para 14 400 '#4A5B70' 'LEFT' 'HEIGHT' 22),
  $badge, $photo ) }

# bottom bar + buttons
$bar = N '1:60' 'Bottom bar' 'RECTANGLE' 220 664 1060 56 @{ fills=@(Solid '#FFFFFF'); strokes=$border; strokeWeight=1; strokeAlign='INSIDE'; individualStrokeWeights=@{top=1;right=0;bottom=0;left=0} }
$btn1 = N '1:61' 'Button/Primary' 'INSTANCE' 1080 674 168 36 @{ cornerRadius=18; fills=@(Solid '#3474F4'); children=@( (T '1:62' 'Label' 1080 682 168 20 '启动泵组' 15 600 '#FFFFFF' 'CENTER' 'NONE' 20) ) }
$btn2 = N '1:63' 'Button/Secondary' 'INSTANCE' 900 674 168 36 @{ cornerRadius=18; fills=@(Solid '#FFFFFF'); strokes=@(Solid '#3474F4'); strokeWeight=1; strokeAlign='INSIDE'; children=@( (T '1:64' 'Label' 900 682 168 20 '暂停生成' 15 600 '#3474F4' 'CENTER' 'NONE' 20) ) }
$overlay = N '1:65' 'Overlay chip' 'FRAME' 248 676 132 32 @{ cornerRadius=6; fills=@(Solid '#000000' 0.3); children=@( (T '1:67' 'Chip text' 248 683 132 18 '30% overlay chip' 12 400 '#FFFFFF' 'CENTER' 'NONE' 18 'Inter') ) }

$frame = N '1:2' '设备总览 Overview' 'FRAME' 0 0 1280 720 @{ fills=@(Solid '#F3F6FB'); clipsContent=$true; children=@($sidebar, (T '1:20' 'Page title' 248 24 96 34 '运行总览' 24 700 '#1A2D45' 'LEFT' 'WIDTH_AND_HEIGHT' 34), (T '1:21' 'Badge line' 248 62 230 17 'SIMULATION · INTERNAL TAGS' 12 600 '#00A492' 'LEFT' 'WIDTH_AND_HEIGHT' 17 'Inter' @{letterSpacing=1}) ) + $cards + @($trend, $status, $bar, $btn1, $btn2, $overlay) }
$doc=@{ name='Fixture: Dashboard'; lastModified='2026-12-01T08:00:00Z'; version='fixture-1'; nodes=@{ '1:2'=@{ document=$frame; components=@{}; styles=@{} } } }
[IO.File]::WriteAllText((Join-Path $Out 'nodes.json'), ($doc | ConvertTo-Json -Depth 60), (New-Object Text.UTF8Encoding($false)))

# renders for raster nodes (what Figma's /v1/images would return at scale 1)
function Png($id,$w,$h,[scriptblock]$draw){ $b=New-Object System.Drawing.Bitmap $w,$h,([System.Drawing.Imaging.PixelFormat]::Format32bppArgb); $g=[System.Drawing.Graphics]::FromImage($b); $g.SmoothingMode='AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent); & $draw $g $w $h; $g.Dispose(); $b.Save((Join-Path $Out ('renders\'+($id -replace '[^A-Za-z0-9_-]','_')+'.png')),[System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose() }
$white=[System.Drawing.Color]::White
for($i=0;$i -lt 4;$i++){ Png "1:1$($i)1" 16 16 { param($g,$w,$h) $p=New-Object System.Drawing.Pen ($white),1.6; $g.DrawEllipse($p,2,2,11,11); $g.DrawLine($p,8,4.5,8,8.5); $g.DrawLine($p,8,8.5,10.5,10) } }
Png '1:47' 642 202 { param($g,$w,$h) $pts=@(); for($x=0;$x -le 640;$x+=8){ $pts += New-Object System.Drawing.PointF ([single]($x+1)),([single](100 + 38*[math]::Sin($x/70.0) + 16*[math]::Sin($x/23.0))) }; $path=New-Object System.Drawing.Drawing2D.GraphicsPath; $path.AddLines($pts); $area=$path.Clone(); $area.AddLine($pts[-1].X,$pts[-1].Y,641,201); $area.AddLine(641,201,1,201); $area.CloseFigure(); $lg=New-Object System.Drawing.Drawing2D.LinearGradientBrush ((New-Object System.Drawing.PointF 0,0)),((New-Object System.Drawing.PointF 0,202)),([System.Drawing.Color]::FromArgb(70,0,164,146)),([System.Drawing.Color]::FromArgb(0,0,164,146)); $g.FillPath($lg,$area); $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255,0,164,146)),2),$path) }
Png '1:56' 112 84 { param($g,$w,$h) $lg=New-Object System.Drawing.Drawing2D.LinearGradientBrush ((New-Object System.Drawing.PointF 0,0)),((New-Object System.Drawing.PointF 0,84)),([System.Drawing.Color]::FromArgb(255,120,170,230)),([System.Drawing.Color]::FromArgb(255,40,70,110)); $rp=New-Object System.Drawing.Drawing2D.GraphicsPath; $rp.AddArc(0,0,16,16,180,90); $rp.AddArc(96,0,16,16,270,90); $rp.AddArc(96,68,16,16,0,90); $rp.AddArc(0,68,16,16,90,90); $rp.CloseFigure(); $g.FillPath($lg,$rp); $g.SetClip($rp); $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(200,255,214,120))),70,10,22,22); $g.FillPolygon((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255,30,50,70))),[System.Drawing.PointF[]]@((New-Object System.Drawing.PointF 0,84),(New-Object System.Drawing.PointF 40,40),(New-Object System.Drawing.PointF 70,70),(New-Object System.Drawing.PointF 90,50),(New-Object System.Drawing.PointF 112,84))) }
'fixture written: ' + (Get-ChildItem $Out -Recurse -File | Measure-Object).Count + ' files'