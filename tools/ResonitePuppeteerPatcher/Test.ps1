# Run with PowerShell 7 on Windows against an unpacked, unmodified 0.0.49 release.
param(
    [Parameter(Mandatory)][string]$ResoniteDirectory,
    [Parameter(Mandatory)][string]$OriginalDirectory,
    [Parameter(Mandatory)][string]$Patcher
)
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ("Usaturn 検証 " + [guid]::NewGuid())
$package = Join-Path $root 'Packages/nadena.dev.modular-avatar.resonite'
$target = Join-Path $package 'ResoPuppet~'
$dll = Join-Path $target 'Puppeteer.dll'
$pdb = Join-Path $target 'Puppeteer.pdb'
$manifest = Join-Path $package 'package.json'
$backup = Join-Path $root 'UserSettings/Usaturn/Puppeteer/0.0.49'
$original = (Get-FileHash -LiteralPath (Join-Path $OriginalDirectory 'Puppeteer.dll')).Hash
$symbols = (Get-FileHash -LiteralPath (Join-Path $OriginalDirectory 'Puppeteer.pdb')).Hash
function Assert-Pair([string]$binary, [string]$debug) {
    if ((Get-FileHash -LiteralPath $dll).Hash -ne $binary -or (Get-FileHash -LiteralPath $pdb).Hash -ne $debug) {
        throw "Unexpected DLL/PDB pair"
    }
}
function Invoke-Check([string]$action, [string]$expected, [string]$engine = $ResoniteDirectory, [string]$unity = '2022.3.22f1') {
    $result = & dotnet exec --runtimeconfig "$root/patcher.runtimeconfig.json" "$root/patcher.dll" $action $root $engine $unity
    if ($LASTEXITCODE -or $result -ne $expected) { throw "$action expected $expected, got $result ($LASTEXITCODE)" }
}
function Test-SteamInstallation {
    $source = Join-Path $PSScriptRoot '../../Packages/com.usaturn.avatar-tools/Editor/Resonite/Compatibility/PuppeteerInstallation.cs'
    $probe = @'
public static class SteamProbe
{
    public static string Resolve(string path) => Usaturn.EditorTools.Resonite.PuppeteerInstallation.Resolve(path);
}
'@
    Add-Type -TypeDefinition ((Get-Content -Raw -LiteralPath $source) + [Environment]::NewLine + $probe) -CompilerOptions '/define:UNITY_EDITOR_WIN,USATURN_RESONITE_SUPPORT'
    $steam = New-Item -ItemType Directory -Path "$root/steamapps"
    $first = Join-Path $root 'old'
    $second = Join-Path $root 'live'
    New-Item -ItemType Directory -Path "$first/steamapps/common/Resonite","$second/steamapps" | Out-Null
    $first,$second | ForEach-Object { '"path" "' + $_.Replace('\','\\') + '"' } |
        Set-Content -LiteralPath (Join-Path $steam 'libraryfolders.vdf')
    Set-Content -LiteralPath "$second/steamapps/appmanifest_2519830.acf" -Value '"installdir" "Resonite live"'
    if ([SteamProbe]::Resolve($root) -ne (Join-Path $second 'steamapps/common/Resonite live')) {
        throw 'Expected the registered installation, ignoring the old copy'
    }
    Set-Content -LiteralPath "$first/steamapps/appmanifest_2519830.acf" -Value '"installdir" "Resonite"'
    if ([SteamProbe]::Resolve($root) -ne (Join-Path $first 'steamapps/common/Resonite')) {
        throw 'Expected the first registered installation in Steam library order'
    }
}
try {
    New-Item -ItemType Directory -Path $target | Out-Null
    Test-SteamInstallation
    Copy-Item -LiteralPath $Patcher -Destination "$root/patcher.dll"
    '{"runtimeOptions":{"tfm":"net11.0","framework":{"name":"Microsoft.NETCore.App","version":"11.0.0"}}}' |
        Set-Content -LiteralPath "$root/patcher.runtimeconfig.json"
    foreach ($name in 'Puppeteer.dll','Puppeteer.pdb') {
        Copy-Item -LiteralPath (Join-Path $OriginalDirectory $name) -Destination $target
    }
    $json = '{"name":"nadena.dev.modular-avatar.resonite","version":"0.0.49"}'
    Set-Content -LiteralPath $manifest -Value $json
    Invoke-Check check-restore Original
    Invoke-Check check Ready
    $redirect = Join-Path $root 'UserSettings'
    $other = New-Item -ItemType Directory -Path "$root/other"
    New-Item -ItemType Junction -Path $redirect -Target $other.FullName | Out-Null
    try {
        & dotnet exec --runtimeconfig "$root/patcher.runtimeconfig.json" "$root/patcher.dll" apply $root $ResoniteDirectory '2022.3.22f1' 2>$null
        if ($LASTEXITCODE -ne 1 -or (Get-ChildItem -LiteralPath $other.FullName)) { throw 'Followed a junction' }
    } finally { [IO.Directory]::Delete($redirect) }
    Assert-Pair $original $symbols
    if (Test-Path -LiteralPath $backup) { throw "Read-only check created a backup" }
    Invoke-Check apply UnsupportedEngine $root
    Invoke-Check apply UnsupportedUnity $ResoniteDirectory '2022.3.23f1'
    Set-Content -LiteralPath $manifest -Value ($json.Replace('0.0.49','0.0.50'))
    Invoke-Check apply UnsupportedPackage
    Set-Content -LiteralPath $manifest -Value $json
    Assert-Pair $original $symbols
    Add-Content -LiteralPath $pdb -Value 'changed'
    Invoke-Check apply UnknownFiles
    Copy-Item -LiteralPath (Join-Path $OriginalDirectory 'Puppeteer.pdb') -Destination $pdb -Force
    $lock = [IO.File]::Open($dll, 'Open', 'Read', 'Read')
    try {
        & dotnet exec --runtimeconfig "$root/patcher.runtimeconfig.json" "$root/patcher.dll" apply $root $ResoniteDirectory '2022.3.22f1' 2>$null
        if ($LASTEXITCODE -ne 1) { throw 'Locked DLL did not prevent replacement' }
    } finally { $lock.Dispose() }
    Assert-Pair $original $symbols
    Invoke-Check apply Applied
    $patched = (Get-FileHash -LiteralPath $dll).Hash
    $debug = (Get-FileHash -LiteralPath $pdb).Hash
    if ($patched -eq $original -or $debug -eq $symbols) { throw 'Patch not written' }
    Add-Type -Path (Join-Path $ResoniteDirectory 'Mono.Cecil.dll')
    $module = [Mono.Cecil.ModuleDefinition]::ReadModule($dll)
    try {
        $type = $module.GetType('nadena.dev.resonity.remote.puppeteer.rpc.MeshTranslator')
        $body = ($type.Methods | Where-Object Name -eq 'ToMeshX').Body
        $calls = @($body.Instructions | ForEach-Object { $_.Operand } | Where-Object { $_ -is [Mono.Cecil.MethodReference] })
        foreach ($name in 'MeshX::AddDenseBlendShape','DenseBlendShape::AddFrame','DenseBlendShapeFrame::SetPositionDeltas',
            'DenseBlendShapeFrame::SetNormalDeltas','DenseBlendShapeFrame::SetTangentDeltas') {
            if (@($calls.FullName -like "*Elements.Assets.$name(*").Count -ne 1) { throw "Missing call $name" }
        }
        if ($calls.FullName -like '*MeshX::AddBlendShape(*') { throw 'Old API remains' }
        if (@($body.Variables.VariableType.FullName -like 'Elements.Assets.DenseBlendShape*').Count -ne 2) { throw 'Invalid locals' }
    } finally { $module.Dispose() }
    Invoke-Check apply Applied
    Invoke-Check check Applied
    $engineLock = [IO.File]::Open("$root/Build.version", 'CreateNew', 'ReadWrite', 'None')
    try {
        Invoke-Check check-restore Applied $root
        Assert-Pair $patched $debug
    } finally { $engineLock.Dispose() }
    Invoke-Check check AppliedChanged $root
    Invoke-Check apply AppliedChanged $root
    Assert-Pair $patched $debug
    Set-Content -LiteralPath $manifest -Value ($json.Replace('0.0.49','0.0.50'))
    Invoke-Check restore NotNeeded
    Assert-Pair $patched $debug
    Set-Content -LiteralPath $manifest -Value $json
    Add-Content -LiteralPath "$backup/Puppeteer.dll" -Value 'corrupt'
    Invoke-Check check-restore InvalidBackup
    Invoke-Check restore InvalidBackup
    Assert-Pair $patched $debug
    Copy-Item -LiteralPath "$OriginalDirectory/Puppeteer.dll" -Destination "$backup/Puppeteer.dll" -Force
    Invoke-Check restore Restored $root
    Assert-Pair $original $symbols
    Invoke-Check apply Applied
    Assert-Pair $patched $debug
    Copy-Item -LiteralPath "$OriginalDirectory/Puppeteer.dll" -Destination $dll -Force
    Invoke-Check check-restore Interrupted
    Invoke-Check check Interrupted
    Invoke-Check restore Restored
    Assert-Pair $original $symbols
    Write-Output "Puppeteer round trip OK ($patched, $debug)"
} finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
