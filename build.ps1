param(
    [string]$ModelDirectory,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin')
)

$ErrorActionPreference = 'Stop'
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$programs32 = [Environment]::GetFolderPath('ProgramFilesX86')
$sdk = Join-Path $programs32 'Windows Kits\10\UnionMetadata'
$winmd = Get-ChildItem -LiteralPath $sdk -Directory | Where-Object { $_.Name -match '^\d+(\.\d+){3}$' -and (Test-Path "$($_.FullName)\Windows.winmd") } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (-not $winmd) { throw 'Instale o Windows SDK antes de compilar.' }
$facades = Join-Path $programs32 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades'
$refs = @('/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll', '/r:System.Web.dll',
    '/r:Microsoft.CSharp.dll', "/r:$($winmd.FullName)\Windows.winmd", "/r:$framework\System.Runtime.WindowsRuntime.dll",
    "/r:$facades\System.Runtime.InteropServices.WindowsRuntime.dll", "/r:$facades\System.Runtime.dll")

$resources = @()
if ($ModelDirectory) {
    $weights = Get-Item -LiteralPath (Join-Path $ModelDirectory 'discogs-effnet-bsdynamic-1.onnx')
    $labels = Get-Item -LiteralPath (Join-Path $ModelDirectory 'discogs-effnet-bsdynamic-1.json')
    $expected = 'A280825B334797CF677939DB8CD5762C0392AEDD0CA6415DBC1CD083F045E43C'
    if ($weights.Length -ne 18027718 -or (Get-FileHash -LiteralPath $weights.FullName -Algorithm SHA256).Hash -ne $expected) {
        throw 'Os pesos não correspondem ao Discogs-EffNet v1 fixado.'
    }
    $expectedLabels = '1E140159496F7F932E4267B478E246BD60FBD526A7A67D3E12684A2978916420'
    if ((Get-FileHash -LiteralPath $labels.FullName -Algorithm SHA256).Hash -ne $expectedLabels) {
        throw 'Os metadados não correspondem ao Discogs-EffNet v1 fixado.'
    }
    $metadata = Get-Content -Raw -LiteralPath $labels.FullName | ConvertFrom-Json
    if ($metadata.name -ne 'EffnetDiscogs' -or $metadata.framework -ne 'ONNX' -or $metadata.version -ne '1' -or $metadata.classes.Count -ne 400) {
        throw 'O JSON não corresponde aos metadados oficiais do Discogs-EffNet v1.'
    }
    $resources = @("/resource:$($weights.FullName),WACUP.DiscogsEffNet.v1.Model", "/resource:$($labels.FullName),WACUP.DiscogsEffNet.v1.Labels")
}

$out = New-Item -ItemType Directory -Path $OutputDirectory -Force
$exe = Join-Path $out.FullName 'WACUPBaixarETocar.exe'
$installer = Join-Path $out.FullName 'InstalarWACUPBaixarETocar.exe'
$icon = Join-Path $PSScriptRoot 'assets\WACUPBaixarETocar.ico'
$iconGenerator = Join-Path $out.FullName 'IconGenerator.exe'
& "$framework\csc.exe" /nologo /target:exe /optimize+ /r:System.Drawing.dll "/out:$iconGenerator" (Join-Path $PSScriptRoot 'tools\IconGenerator.cs')
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar o gerador do ícone.' }
& $iconGenerator $icon
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $icon)) { throw 'Falha ao gerar o ícone do aplicativo.' }
$source = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | Select-Object -ExpandProperty FullName)
& "$framework\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /nowarn:1701 "/win32icon:$icon" @refs @resources "/out:$exe" @source
if ($LASTEXITCODE -ne 0) { throw 'Falha na compilação.' }
$test = Start-Process -FilePath $exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
if ($test.ExitCode -ne 0) { throw 'Falha no teste de inicialização.' }
Copy-Item -LiteralPath $exe -Destination $installer -Force
Write-Output $installer
