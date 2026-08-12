$port = 5000

$listener = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
if ($listener -and $listener.OwningProcess) {
    Write-Host "Stopping existing process using port $port (PID $($listener.OwningProcess))..."
    Stop-Process -Id $listener.OwningProcess -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
}

Write-Host "Starting backend on http://localhost:$port"
dotnet run --launch-profile http --urls "http://localhost:$port"
