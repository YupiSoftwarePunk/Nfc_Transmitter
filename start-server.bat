@echo off
chcp 65001 >nul
cd /d "%~dp0"

echo Starting OpenShareBridge server...
start "OpenShareBridge" cmd /k "dotnet run --project server/server.csproj --no-launch-profile"

timeout /t 3 /nobreak >nul
start "" "https://127.0.0.1:5000/pairing"
