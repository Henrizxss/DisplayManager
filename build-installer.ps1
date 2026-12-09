<#
.SYNOPSIS
    Publica o Display Manager e gera o instalador MSI em .\artifacts.

.DESCRIPTION
    1. Executa os testes unitários.
    2. Publica o app self-contained em arquivo único (não exige .NET instalado no PC de destino).
    3. Compila o instalador WiX (o SDK do WiX é baixado automaticamente via NuGet).

.EXAMPLE
    .\build-installer.ps1
    .\build-installer.ps1 -SkipTests
#>
[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$publishDir = Join-Path $artifacts 'publish'
$project = Join-Path $root 'src\DisplayManager\DisplayManager.csproj'

[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
Write-Host "Display Manager $version" -ForegroundColor Magenta

if (-not $SkipTests) {
    Write-Host "`n[1/3] Testes unitários" -ForegroundColor Cyan
    dotnet test (Join-Path $root 'tests\DisplayManager.Tests\DisplayManager.Tests.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Os testes falharam.' }
}

Write-Host "`n[2/3] Publicando o aplicativo" -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'A publicação falhou.' }

Write-Host "`n[3/3] Gerando o instalador" -ForegroundColor Cyan
$installerProject = Join-Path $root 'installer\DisplayManager.Installer.wixproj'
dotnet build $installerProject -c Release `
    -p:AppPublishDir="$publishDir\" `
    -p:ProductVersion=$version `
    -o (Join-Path $artifacts 'installer')
if ($LASTEXITCODE -ne 0) { throw 'A geração do instalador falhou.' }

$msi = Get-ChildItem (Join-Path $artifacts 'installer') -Filter '*.msi' -Recurse | Select-Object -First 1
$final = Join-Path $artifacts "DisplayManager-Setup-$version.msi"
Copy-Item $msi.FullName $final -Force
Write-Host "`nInstalador pronto: $final" -ForegroundColor Green
