param([Parameter(Mandatory)][string]$Runtime, [string]$Game = '')
$ErrorActionPreference = 'Stop'
$native = Join-Path (Split-Path $PSScriptRoot) 'native'
$out = Join-Path $native 'out\portcheck'
$exe = Join-Path $out 'portcheck.exe'
$sources = @(Get-ChildItem (Join-Path $native '*.c') | Where-Object Name -notin 'proxy.c', 'forward.c' | ForEach-Object FullName) + (Join-Path $PSScriptRoot 'portcheck.c')
$newest = ($sources + (Get-ChildItem (Join-Path $native '*.h') | ForEach-Object FullName) | ForEach-Object { (Get-Item $_).LastWriteTimeUtc } | Measure-Object -Maximum).Maximum
if (-not (Test-Path $exe) -or (Get-Item $exe).LastWriteTimeUtc -lt $newest) {
    New-Item -ItemType Directory -Force $out | Out-Null
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $env:Path += ';' + (Split-Path $vswhere)
    $vcvars = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find 'VC\Auxiliary\Build\vcvars64.bat' | Select-Object -First 1
    if (-not $vcvars) { throw 'vswhere found no Visual Studio with the C++ x64 tools' }
    $response = Join-Path $out 'portcheck.rsp'
    Set-Content $response (@('/nologo /O2 /W4 /WX /MT /MP', "/I `"$native`"", "/Fo`"$out\\`"", "/Fe`"$exe`"") + ($sources | ForEach-Object { "`"$_`"" }) + '/link kernel32.lib user32.lib ws2_32.lib bcrypt.lib secur32.lib crypt32.lib') -Encoding ascii
    cmd /c "`"$vcvars`" >nul && cl @`"$response`""
    if ($LASTEXITCODE -ne 0) { throw 'cl failed' }
}
if ($Game) { & $exe $Runtime $Game } else { & $exe $Runtime }
exit $LASTEXITCODE
