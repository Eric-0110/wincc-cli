param([string]$Out)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$png = Join-Path $Out 'alpha.png'
$bmp = New-Object System.Drawing.Bitmap 120,80,([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g=[System.Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode='AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
$g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(128,255,0,0))),10,10,60,60)
$g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255,0,128,255))),70,20,40,40)
$g.Dispose(); $bmp.Save($png,[System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
$svg = Join-Path $Out 'test.svg'
[IO.File]::WriteAllText($svg,'<svg xmlns="http://www.w3.org/2000/svg" width="120" height="80" viewBox="0 0 120 80"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#00A492"/><stop offset="1" stop-color="#3474F4"/></linearGradient></defs><rect x="2" y="2" width="116" height="76" rx="12" fill="url(#g)"/><circle cx="60" cy="40" r="20" fill="#fff" fill-opacity="0.6"/></svg>')
function SetP($o,[string]$n,$v){ $p=$null; foreach($q in $o.Properties){ if($q.Name -eq $n){ $p=$q; break } }; if($p -eq $null){ throw "Missing property $n" }; $old=$p.value; $cv=$v; if($old -ne $null -and $v -ne $null -and $old.GetType() -ne $v.GetType()){ $cv=[Convert]::ChangeType($v,$old.GetType(),[Globalization.CultureInfo]::InvariantCulture) }; try { $p.value = $cv } catch { throw ("Set {0}={1} (old type {2}, new type {3}) failed: {4}" -f $n,$v,$(if($old -ne $null){$old.GetType().Name}else{"null"}),$cv.GetType().Name,$_.Exception.Message) } }
function Base($o,$x,$y,$w,$h){ SetP $o 'Left' $x; SetP $o 'Top' $y; SetP $o 'Width' $w; SetP $o 'Height' $h; SetP $o 'GlobalColorScheme' $false; SetP $o 'GlobalShadow' $false }
function Txt($d,$name,$text,$font,$size,$x,$y,$w,$h){ $o=$d.HMIObjects.AddHMIObject($name,'HMIStaticText'); Base $o $x $y $w $h; SetP $o 'Text' $text; SetP $o 'FontName' $font; SetP $o 'FontSize' $size; SetP $o 'ForeColor' 0; SetP $o 'FillStyle' 65536; SetP $o 'BorderWidth' 0; SetP $o 'AlignmentLeft' 0; SetP $o 'AlignmentTop' 0; $o }
$app = New-Object -ComObject Grafexe.Application
$wasVisible=$app.Visible
$doc = $app.Documents.Add(1)
try {
  SetP $doc 'Width' 900; SetP $doc 'Height' 700; SetP $doc 'BackColor' 16777215; SetP $doc 'GlobalColorScheme' $false
  $t=Txt $doc 'T1' 'HHHH xg' 'Arial' 100 20 20 700 150
  $t=Txt $doc 'T2' ([string][char]0x4E2D + [char]0x6587 + 'Hg') 'Microsoft YaHei' 50 20 180 400 80
  $t=Txt $doc 'T3' 'The quick brown fox jumps over the lazy dog 1234567890' 'Arial' 16 450 180 150 100
  $t=Txt $doc 'T4' ("Line1`r`nLine2") 'Arial' 20 650 180 200 80
  $o=$doc.HMIObjects.AddHMIObject('R1','HMIRectangle'); Base $o 20 280 200 100; SetP $o 'BackColor' 16711680; SetP $o 'BorderColor' 255; SetP $o 'BorderWidth' 10; SetP $o 'DrawInsideFrame' $true
  $o=$doc.HMIObjects.AddHMIObject('R2','HMIRectangle'); Base $o 250 280 200 100; SetP $o 'BackColor' 16711680; SetP $o 'BorderColor' 255; SetP $o 'BorderWidth' 10; SetP $o 'DrawInsideFrame' $false
  $o=$doc.HMIObjects.AddHMIObject('RR1','HMIRoundRectangle'); Base $o 480 280 200 100; SetP $o 'BackColor' 8421504; SetP $o 'BorderWidth' 0; SetP $o 'CornerRadiusMode' $true; SetP $o 'RoundCornerHeight' 20; SetP $o 'RoundCornerWidth' 20
  $o=$doc.HMIObjects.AddHMIObject('RR2','HMIRoundRectangle'); Base $o 700 280 180 100; SetP $o 'BackColor' 8421504; SetP $o 'BorderWidth' 0; SetP $o 'CornerRadiusMode' $false; SetP $o 'RoundCornerHeight' 20; SetP $o 'RoundCornerWidth' 20
  $o=$doc.HMIObjects.AddHMIObject('R3','HMIRectangle'); Base $o 20 400 200 100; SetP $o 'BackColor' 255; SetP $o 'BorderWidth' 0; SetP $o 'Transparency' 50
  $o=$doc.HMIObjects.AddHMIObject('E1','HMIEllipse'); Base $o 250 400 200 100; SetP $o 'BackColor' 65280; SetP $o 'BorderWidth' 0
  $o=$doc.HMIObjects.AddHMIObject('L1','HMILine'); SetP $o 'GlobalColorScheme' $false; SetP $o 'GlobalShadow' $false; SetP $o 'BorderWidth' 4; SetP $o 'BorderColor' 0; SetP $o 'Index' 1; SetP $o 'ActualPointLeft' 480; SetP $o 'ActualPointTop' 400; SetP $o 'Index' 2; SetP $o 'ActualPointLeft' 680; SetP $o 'ActualPointTop' 500
  "L1 after points: Left=" + $o.Left.value + " Top=" + $o.Top.value + " W=" + $o.Width.value + " H=" + $o.Height.value
  $o=$doc.HMIObjects.AddHMIObject('BGY','HMIRectangle'); Base $o 10 510 440 100; SetP $o 'BackColor' 65535; SetP $o 'BorderWidth' 0
  $o=$doc.HMIObjects.AddHMIObject('G1','HMIGraphicObject'); Base $o 20 520 120 80; SetP $o 'PicReferenced' $false; SetP $o 'PictureName' $png
  "G1 PictureName=" + $o.Properties.Item('PictureName').value
  $o=$doc.HMIObjects.AddHMIObject('S1','HMISVGObject'); Base $o 300 520 120 80; SetP $o 'PictureReferenced' $false; SetP $o 'PictureName' $svg
  "S1 PictureName=" + $o.Properties.Item('PictureName').value
  $doc.Export(0, (Join-Path $Out 'calib.emf'))
  'EMF exported: ' + (Get-Item (Join-Path $Out 'calib.emf')).Length + ' bytes'
} finally { $doc.Close(); $app.Visible=$wasVisible }

