$ErrorActionPreference = "Continue"
Set-Location "C:\Proyectos\dron"

1..5 | ForEach-Object {
    $runId = "Dron_v2_config$_"
    $yaml  = "drone_config_$_.yaml"

    Write-Host "`n======================================================="
    Write-Host "Iniciando $runId usando $yaml"
    Write-Host "======================================================="

    python -m mlagents.trainers.learn $yaml `
        --env=Build\asdad.exe `
        --no-graphics `
        --run-id=$runId `
        --force

    $onnxSrc = "results\$runId\Drone.onnx"
    $onnxDst = "results\$runId\$runId.onnx"
    if (Test-Path $onnxSrc) {
        Copy-Item $onnxSrc $onnxDst -Force
        Write-Host "Modelo exportado como: $onnxDst"
    }
}

Write-Host "`n=== RESUMEN COMPARATIVO DE LAS 5 PRUEBAS V2 ==="
if (Test-Path "historial_pruebas.csv") {
    Import-Csv "historial_pruebas.csv" | Select-Object -Last 5 | Sort-Object {[double]$_.exito_final_pct} -Descending | Format-Table -AutoSize
}
