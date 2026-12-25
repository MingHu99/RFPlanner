@echo off
cd /d "%~dp0"
set "APP_EXE=%~dp0csharp\RFPlanner.App\bin\Release\net10.0-windows\RFPlanner.exe"
if exist "%APP_EXE%" goto :run
echo [RFPlanner] Release executable not found: "%APP_EXE%"
echo Please run: dotnet build csharp\RFPlanner.sln -c Release
pause
exit /b 1
:run
start "" "%APP_EXE%" %*
