param(
    [Parameter(Mandatory)][string]$ResoniteDirectory,
    [Parameter(Mandatory)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -CommandType Application).Source
$dotnetRoot = Split-Path -Parent $dotnet
$engine = (Resolve-Path -LiteralPath $ResoniteDirectory).ProviderPath
$config = Get-Content -LiteralPath (Join-Path $engine 'Renderite.Host.runtimeconfig.json') -Raw | ConvertFrom-Json
$framework = $config.runtimeOptions.frameworks | Where-Object name -eq 'Microsoft.NETCore.App' | Select-Object -First 1
if (!$framework) { throw 'Could not locate the .NET runtime used by the Resonite installation.' }
$runtime = Join-Path $dotnetRoot ('shared/Microsoft.NETCore.App/' + $framework.version)
$sdk = (& $dotnet --list-sdks | Select-Object -Last 1) -split ' ', 2
if (!$sdk[0]) { throw 'A .NET SDK is required to build the helper.' }
$compiler = Join-Path $dotnetRoot ('sdk/' + $sdk[0] + '/Roslyn/bincore/csc.dll')
$references = Get-ChildItem -LiteralPath $runtime -Filter '*.dll' | Where-Object {
    $_.BaseName -match '^(Microsoft.CSharp|System(?:\.|$)|netstandard)' -and $_.BaseName -notmatch '\.Native($|\.)'
} | ForEach-Object { '/r:' + $_.FullName }

& $dotnet exec $compiler /nologo /target:exe /nostdlib /optimize+ /deterministic+ @references `
    ('/r:' + (Join-Path $engine 'Elements.Core.dll')) ('/out:' + $OutputPath) (Join-Path $PSScriptRoot 'Program.cs')
if ($LASTEXITCODE) { throw "Helper compilation failed ($LASTEXITCODE)." }
