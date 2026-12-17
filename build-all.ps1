$ErrorActionPreference = "Stop"
$versions = 2018..2027

# 1. Сборка плагина для всех версий Revit (2018-2027)
foreach ($v in $versions) {
    Write-Host "`n=== Сборка для Revit $v ===" -ForegroundColor Cyan
    dotnet build RevitPlugin.sln -c Release -p:RevitVersion=$v --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Сборка для Revit $v завершилась с ошибкой (код $LASTEXITCODE)"
    }
}

# 2. Сборка веб-установщика (WebInstaller)
Write-Host "`n=== Сборка WebInstaller ===" -ForegroundColor Cyan
$installerProj = Get-ChildItem -Path ".\installer\WebInstaller" -Filter "*.csproj" -Recurse | Select-Object -First 1

if ($installerProj) {
    dotnet publish $installerProj.FullName -c Release -o ".\installer_out" --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Сборка WebInstaller завершилась с ошибкой (код $LASTEXITCODE)"
    }
} else {
    Write-Warning "Файл .csproj в .\installer\WebInstaller не найден. Пропускаем сборку установщика."
}

Write-Host "`nВсе компоненты успешно собраны!" -ForegroundColor Green

# 3. Упаковка релиза в ZIP
Write-Host "`n=== Упаковка архива для GitHub Releases ===" -ForegroundColor Cyan

$releaseDir = ".\release_package"
$zipPath = ".\TY_Extensions_v1.0.0_Revit_2018-2027.zip"

if (Test-Path $releaseDir) { Remove-Item $releaseDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Path $releaseDir | Out-Null

# Копируем собранный WebInstaller (если он собрался)
if (Test-Path ".\installer_out") {
    $installerDest = Join-Path $releaseDir "WebInstaller"
    New-Item -ItemType Directory -Path $installerDest | Out-Null
    Copy-Item ".\installer_out\*" -Destination $installerDest -Recurse -Exclude *.pdb,*.xml
    Remove-Item ".\installer_out" -Recurse -Force
}

# Копируем сборки плагина из папок Release (без отладочных .pdb и .xml)
$pluginDest = Join-Path $releaseDir "ManualInstall"
New-Item -ItemType Directory -Path $pluginDest | Out-Null

Get-ChildItem -Path ".\src" -Directory -Filter "Release" -Recurse | ForEach-Object {
    $destSub = Join-Path $pluginDest $_.Parent.Name
    Copy-Item $_.FullName -Destination $destSub -Recurse -Exclude *.pdb,*.xml
}

# Копируем манифест .addin и README
Copy-Item ".\src\RevitPlugin.App\TY_Extensions.addin" -Destination $pluginDest -ErrorAction SilentlyContinue
Copy-Item ".\README.md" -Destination $releaseDir -ErrorAction SilentlyContinue

# Создаем итоговый ZIP-архив и удаляем временную папку
Compress-Archive -Path "$releaseDir\*" -DestinationPath $zipPath -Force
Remove-Item $releaseDir -Recurse -Force

Write-Host "Готово! Архив создан: $zipPath" -ForegroundColor Green
