$ErrorActionPreference = "Stop"
$versions = 2018..2027

foreach ($v in $versions) {
    Write-Host "`n=== Сборка для Revit $v ===" -ForegroundColor Cyan
    dotnet build RevitPlugin.sln -c Release -p:RevitVersion=$v --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Сборка для Revit $v завершилась с ошибкой (код $LASTEXITCODE)"
    }
}

Write-Host "`nсе версии Revit 2018-2027 успешно собраны!" -ForegroundColor Green
