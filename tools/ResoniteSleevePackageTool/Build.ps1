param(
    [Parameter(Mandatory)][string]$ResoniteDirectory,
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$PatcherOutputPath
)

$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$engine = (Resolve-Path -LiteralPath $ResoniteDirectory).ProviderPath
$config = Get-Content -LiteralPath (Join-Path $engine 'Renderite.Host.runtimeconfig.json') -Raw | ConvertFrom-Json
$framework = $config.runtimeOptions.frameworks | Where-Object name -eq 'Microsoft.NETCore.App' | Select-Object -First 1
if (!$framework) { throw 'Could not locate the .NET runtime used by the Resonite installation.' }
$required = [version]$framework.version
$runtime = & $dotnet --list-runtimes | ForEach-Object {
    if ($_ -match '^Microsoft\.NETCore\.App (\d+\.\d+\.\d+) \[(.+)\]$') {
        $installed = [version]$Matches[1]
        if ($installed.Major -eq $required.Major -and $installed.Minor -eq $required.Minor -and $installed -ge $required) {
            Join-Path $Matches[2] $Matches[1]
        }
    }
} | Select-Object -Last 1
if (!$runtime) { throw "Install Microsoft.NETCore.App $required or a newer patch of the same minor version." }
$sdk = & $dotnet --list-sdks | Select-Object -Last 1
if (!$sdk -or $sdk -notmatch '^(\S+) \[(.+)\]$') { throw 'A .NET SDK is required to build the helper.' }
$compiler = Join-Path (Join-Path $Matches[2] $Matches[1]) 'Roslyn/bincore/csc.dll'
$references = Get-ChildItem -LiteralPath $runtime -Filter '*.dll' | Where-Object {
    $_.BaseName -match '^(Microsoft.CSharp|System(?:\.|$)|netstandard)' -and $_.BaseName -notmatch '\.Native($|\.)'
} | ForEach-Object { '/r:' + $_.FullName }

& $dotnet exec $compiler /nologo /target:exe /nostdlib /optimize+ /deterministic+ @references `
    ('/r:' + (Join-Path $engine 'Elements.Core.dll')) ('/out:' + $OutputPath) (Join-Path $PSScriptRoot 'Program.cs')
if ($LASTEXITCODE) { throw "Helper compilation failed ($LASTEXITCODE)." }

if ($PatcherOutputPath) {
    if ($required.Major -ne 11) { throw 'The Puppeteer helper requires the Resonite .NET 11 runtime.' }
    $sources = Join-Path $PSScriptRoot '../ResonitePuppeteerPatcher'
    & $dotnet exec $compiler /nologo /target:exe /nostdlib /optimize+ /deterministic+ @references `
        ('/r:' + (Join-Path $engine 'Mono.Cecil.dll')) ('/out:' + $PatcherOutputPath) `
        (Join-Path $sources 'Program.cs') (Join-Path $sources 'BlendShapePatch.cs')
    if ($LASTEXITCODE) { throw "Puppeteer helper compilation failed ($LASTEXITCODE)." }
}
