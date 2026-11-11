@echo off
rem Builds ScrapTune into the "dist" folder next to this file.
rem   dist\ScrapTune-portable.exe  - runs anywhere, nothing to install (about 80 MB)
rem   dist\ScrapTune.exe           - small, needs the .NET 10 Desktop Runtime
rem Needs the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
setlocal
chcp 65001 >nul
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET SDK was not found. Install the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
  echo Не найден .NET SDK. Установите .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)

if exist dist rmdir /s /q dist
if exist "%TEMP%\scraptune-build" rmdir /s /q "%TEMP%\scraptune-build"

echo [1/2] Portable version...
dotnet publish ScrapTune\ScrapTune.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o "%TEMP%\scraptune-build\portable" || goto failed
echo [2/2] Small version (needs .NET 10 Desktop Runtime)...
dotnet publish ScrapTune\ScrapTune.csproj -c Release -r win-x64 --self-contained false -o "%TEMP%\scraptune-build\standard" || goto failed

mkdir dist
copy /y "%TEMP%\scraptune-build\portable\ScrapTune.exe" "dist\ScrapTune-portable.exe" >nul || goto failed
copy /y "%TEMP%\scraptune-build\standard\ScrapTune.exe" "dist\ScrapTune.exe" >nul || goto failed
rmdir /s /q "%TEMP%\scraptune-build"

echo.
echo Done / Готово: %~dp0dist
pause
exit /b 0

:failed
echo.
echo Build failed / Сборка не удалась.
pause
exit /b 1
