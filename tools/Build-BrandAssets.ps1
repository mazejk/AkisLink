$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$taskWorkspace=Split-Path $PSScriptRoot
$logo=[Drawing.Bitmap]::FromFile((Join-Path $taskWorkspace 'assets/akislink-logo.png'))
if($logo.GetPixel(0,0).A -ne 0){throw 'Logo background is not transparent.'}
function Render-Logo([int]$size,[string]$path,[bool]$background=$false,[double]$scale=1.0){
    $bitmap=[Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear($(if($background){[Drawing.Color]::FromArgb(15,23,36)}else{[Drawing.Color]::Transparent}))
    $graphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $extent=[int]($size*$scale);$inset=[int](($size-$extent)/2)
    $graphics.DrawImage($logo,[Drawing.Rectangle]::new($inset,$inset,$extent,$extent));$graphics.Dispose()
    $bitmap.Save($path,[Drawing.Imaging.ImageFormat]::Png);$bitmap.Dispose()
}
$androidRes=Join-Path $taskWorkspace 'android/app/src/main/res'
foreach($entry in @(@('mdpi',1.0),@('hdpi',1.5),@('xhdpi',2.0),@('xxhdpi',3.0),@('xxxhdpi',4.0))){
    $density=$entry[0];$factor=$entry[1];$folder=Join-Path $androidRes ('mipmap-'+$density)
    foreach($asset in @('ic_launcher','ic_launcher_round','ic_launcher_foreground')){
        $oldFile=Join-Path $folder ($asset+'.webp')
        if(Test-Path -LiteralPath $oldFile){Remove-Item -LiteralPath $oldFile}
        Render-Logo ([int](48*$factor)) (Join-Path $folder ($asset+'.png')) $true
    }
    Render-Logo ([int](108*$factor)) (Join-Path $folder 'ic_launcher_foreground.png') $false (84.0/108.0)
    $notificationFolder=Join-Path $androidRes ('drawable-'+$density)
    New-Item -ItemType Directory -Path $notificationFolder -Force|Out-Null
    $notificationPath=Join-Path $notificationFolder 'splitwire_notification.png'
    Render-Logo ([int](24*$factor)) $notificationPath
    $mono=[Drawing.Bitmap]::FromFile($notificationPath)
    for($x=0;$x -lt $mono.Width;$x++){for($y=0;$y -lt $mono.Height;$y++){$alpha=$mono.GetPixel($x,$y).A;$mono.SetPixel($x,$y,[Drawing.Color]::FromArgb($alpha,255,255,255))}}
    $temporary=$notificationPath+'.tmp';$mono.Save($temporary,[Drawing.Imaging.ImageFormat]::Png);$mono.Dispose();Move-Item -LiteralPath $temporary -Destination $notificationPath -Force
}
$drawable=Join-Path $androidRes 'drawable-nodpi';New-Item -ItemType Directory -Path $drawable -Force|Out-Null
Render-Logo 256 (Join-Path $drawable 'splitwire_logo.png')
$windowsAssets=Join-Path $taskWorkspace 'windows/assets';New-Item -ItemType Directory -Path $windowsAssets -Force|Out-Null
Render-Logo 256 (Join-Path $windowsAssets 'akislink.png')
$sizes=@(16,24,32,48,64,128,256);$pngs=@()
foreach($size in $sizes){
    $temporary=Join-Path $taskWorkspace ('.tools/icon-'+$size+'.png');Render-Logo $size $temporary
    $pngs+=,[IO.File]::ReadAllBytes($temporary)
}
$iconPath=Join-Path $taskWorkspace 'assets/akislink.ico'
$stream=[IO.File]::Create($iconPath);$writer=[IO.BinaryWriter]::new($stream)
$writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$sizes.Count)
$offset=6+16*$sizes.Count
for($index=0;$index -lt $sizes.Count;$index++){
    $dimension=if($sizes[$index] -eq 256){0}else{$sizes[$index]}
    $writer.Write([byte]$dimension);$writer.Write([byte]$dimension);$writer.Write([byte]0);$writer.Write([byte]0)
    $writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([uint32]$pngs[$index].Length);$writer.Write([uint32]$offset)
    $offset+=$pngs[$index].Length
}
foreach($png in $pngs){$writer.Write([byte[]]$png)};$writer.Dispose();$stream.Dispose();$logo.Dispose()
Copy-Item -LiteralPath $iconPath -Destination (Join-Path $windowsAssets 'akislink.ico')
Write-Output 'Generated Android adaptive/legacy/notification icons and Windows 16–256px ICO from the shared transparent logo.'
