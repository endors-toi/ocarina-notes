$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'out'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw "vswhere was not found at $vswhere" }
$vcvars = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find 'VC\Auxiliary\Build\vcvars64.bat' | Select-Object -First 1
if (-not $vcvars) { throw "vswhere found no Visual Studio with the C++ x64 tools" }

New-Item -ItemType Directory -Force $out | Out-Null
cmd /c "`"$vcvars`" >nul && set" | ForEach-Object {
    if ($_ -match '^([^=]+)=(.*)$') { Set-Item "env:$($Matches[1])" $Matches[2] }
}

$system = Join-Path $env:SystemRoot 'System32\winmm.dll'
$listing = @(dumpbin /nologo /exports $system)
if ($LASTEXITCODE -ne 0) { throw "dumpbin could not read $system" }
$exports = @($listing | ForEach-Object {
    if ($_ -match '^\s+(\d+)\s+[0-9A-F]+\s+[0-9A-F]{8}\s+(\S+)$') {
        [pscustomobject]@{ Ordinal = $Matches[1]; Name = $Matches[2] }
    }
    elseif ($_ -match '^\s+(\d+)\s+[0-9A-F]{8}\s+\[NONAME\]$') {
        [pscustomobject]@{ Ordinal = $Matches[1]; Name = $null }
    }
})
$functions = [int](($listing -match '^\s+\d+ number of functions$')[0].Trim() -split ' ')[0]
$named = [int](($listing -match '^\s+\d+ number of names$')[0].Trim() -split ' ')[0]
$withName = @($exports | Where-Object Name).Count
if ($exports.Count -ne $functions -or $withName -ne $named) {
    throw "$system has $functions exports, $named named, and $($exports.Count) were read, $withName named"
}

$def = [Collections.Generic.List[string]]::new()
$def.Add('LIBRARY winmm')
$def.Add('EXPORTS')
$names = [Collections.Generic.List[string]]::new()
$slots = [Collections.Generic.List[string]]::new()
$stubs = [Collections.Generic.List[string]]::new()
for ($i = 0; $i -lt $exports.Count; $i++) {
    $name = $exports[$i].Name
    $ordinal = $exports[$i].Ordinal
    if ($name) {
        $def.Add("    $name=fw_$i @$ordinal PRIVATE")
        $names.Add("    { `"$name`", $ordinal },")
    }
    else {
        $def.Add("    nameless_$ordinal=fw_$i @$ordinal NONAME PRIVATE")
        $names.Add("    { NULL, $ordinal },")
    }
    $slots.Add("    QWORD fw_lazy_$i")
    $stubs.Add("fw_$i PROC")
    $stubs.Add("    jmp QWORD PTR [fw_slots + $(8 * $i)]")
    $stubs.Add("fw_$i ENDP")
    $stubs.Add("fw_lazy_$i PROC")
    $stubs.Add("    mov eax, $i")
    $stubs.Add("    jmp fw_lazy")
    $stubs.Add("fw_lazy_$i ENDP")
}
$header = @('#pragma once', "#define FORWARD_COUNT $($exports.Count)", 'static const struct { const char *name; unsigned short ordinal; } forwards[FORWARD_COUNT] = {') + $names + @('};')
$asm = @('EXTERN fw_lazy:PROC', 'PUBLIC fw_slots', '_TEXT SEGMENT') + $stubs + @('_TEXT ENDS', '_DATA SEGMENT', 'fw_slots LABEL QWORD') + $slots + @('_DATA ENDS', 'END')
Set-Content -Path (Join-Path $out 'forwards.def') -Value $def -Encoding ascii
Set-Content -Path (Join-Path $out 'forwards.h') -Value $header -Encoding ascii
Set-Content -Path (Join-Path $out 'forwards.asm') -Value $asm -Encoding ascii
Write-Host "Forwarding $($exports.Count) of $functions exports, $($functions - $named) by ordinal, resolved at run time"

$sources = @(Get-ChildItem (Join-Path $root '*.c') | ForEach-Object FullName)
cl /nologo /c /O2 /W4 /WX /MT /GS /I $out /I $root /Fo"$out\\" $sources
if ($LASTEXITCODE -ne 0) { throw "cl failed" }
$assembly = @(Get-ChildItem (Join-Path $root '*.asm') | ForEach-Object FullName) + @(Join-Path $out 'forwards.asm')
foreach ($file in $assembly) {
    ml64 /nologo /c /W3 /WX /Fo"$out\$([IO.Path]::ChangeExtension((Split-Path $file -Leaf), '.obj'))" $file
    if ($LASTEXITCODE -ne 0) { throw "ml64 failed on $file" }
}
$objects = @(($sources + $assembly) | ForEach-Object { Join-Path $out ([IO.Path]::ChangeExtension((Split-Path $_ -Leaf), '.obj')) })
link /nologo /DLL /IGNORE:4222 /DEF:"$out\forwards.def" /OUT:"$out\winmm.dll" /IMPLIB:"$out\winmm_proxy.lib" $objects kernel32.lib ws2_32.lib bcrypt.lib secur32.lib crypt32.lib
if ($LASTEXITCODE -ne 0) { throw "link failed" }
Get-Item "$out\winmm.dll"
