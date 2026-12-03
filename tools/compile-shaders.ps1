<#
.SYNOPSIS
  Compile the Unity mount's shaders (engines/Unity/Shaders/*.shader, plus any other -Source folders) with s&box's ShaderCompiler.exe and copy
  the .shader and .shader_c files to a mount's Assets\shaders folder.

.DESCRIPTION
  ShaderCompiler.exe only compiles files under the s&box root it runs from, so this builds a stand-in root in %TEMP%:
  junctions to the real install's bin and core, empty addon folders the engine file system expects, and
  mounts\<Mount>\Assets\shaders holding copies of our sources. FACEPUNCH_ENGINE points the compiler at it.
  Nothing is written inside the s&box install except the final copy to OutDir.

.EXAMPLE
  tools\compile-shaders.ps1 -OutDir D:\SteamLibrary\steamapps\common\sbox\mounts\ParadoxProject\Assets\shaders
#>
param(
	[Parameter( Mandatory = $true )][string]$OutDir,
	# Folders of .shader files, separated by ';'. Default: engines\Unity\Shaders.
	[string]$Source = '',
	[string]$Engine = $(if ( $env:FACEPUNCH_ENGINE ) { $env:FACEPUNCH_ENGINE } else { 'D:\SteamLibrary\steamapps\common\sbox' }),
	[string]$Mount = 'UnityShaders'
)
$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 leaves $PSScriptRoot empty in param defaults, so the default is resolved here.
if ( -not $Source ) { $Source = Join-Path $PSScriptRoot '..\engines\Unity\Shaders' }
$sources = foreach ( $dir in $Source -split ';' ) { if ( $dir.Trim() ) { (Resolve-Path $dir.Trim()).Path } }
$compiler = Join-Path $Engine 'bin\managed\ShaderCompiler.exe'
if ( -not (Test-Path $compiler) ) { throw "ShaderCompiler.exe not found under $Engine" }

$root = Join-Path $env:TEMP 'sboxmounts-shaders'
$work = Join-Path $root "mounts\$Mount\Assets\shaders"
New-Item -ItemType Directory -Force $work | Out-Null

# Junctions into the live install. Remove them with rmdir (never a recursive delete, which would follow them).
function Remove-Junctions { foreach ( $link in 'bin', 'core' ) { $p = Join-Path $root $link; if ( Test-Path $p ) { cmd /c rmdir "$p" | Out-Null } } }
Remove-Junctions
foreach ( $link in 'bin', 'core' ) { New-Item -ItemType Junction -Path (Join-Path $root $link) -Target (Join-Path $Engine $link) | Out-Null }
try {
# The engine file system mounts every addon's Assets folder at startup and fails if one is missing.
Get-ChildItem (Join-Path $Engine 'addons') -Directory | ForEach-Object {
	New-Item -ItemType Directory -Force (Join-Path $root "addons\$($_.Name)\Assets") | Out-Null
}

$shaders = foreach ( $dir in $sources ) { Get-ChildItem $dir -Filter *.shader }
if ( -not $shaders ) { throw "no .shader files in $Source" }
$dupes = $shaders | Group-Object Name | Where-Object Count -gt 1
if ( $dupes ) { throw "same shader name in more than one -Source folder: $(($dupes | ForEach-Object Name) -join ', ')" }
$inputs = foreach ( $s in $shaders )
{
	Copy-Item $s.FullName $work -Force
	Remove-Item (Join-Path $work ($s.Name + '_c')) -ErrorAction SilentlyContinue # never ship a stale compile
	Join-Path $work $s.Name
}

# Run it through the junction: the compiler takes its root from its own location, so the real install's copy
# would ignore files under the stand-in root ("Finished in 0 seconds", nothing compiled).
$previous = $env:FACEPUNCH_ENGINE
$env:FACEPUNCH_ENGINE = $root
try { & (Join-Path $root 'bin\managed\ShaderCompiler.exe') -f @inputs }
finally { $env:FACEPUNCH_ENGINE = $previous }
if ( $LASTEXITCODE -ne 0 ) { throw "ShaderCompiler.exe failed ($LASTEXITCODE)" }
}
finally { Remove-Junctions }

New-Item -ItemType Directory -Force $OutDir | Out-Null
foreach ( $s in $shaders )
{
	$compiled = Join-Path $work ($s.Name + '_c')
	if ( -not (Test-Path $compiled) ) { throw "$($s.Name) produced no .shader_c" }
	Copy-Item $s.FullName, $compiled $OutDir -Force
}
Write-Host "Compiled $($shaders.Count) shaders to $OutDir"
