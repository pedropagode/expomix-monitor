@echo off
setlocal
cd /d "%~dp0"
title EXPOMIX BAMBU - Compilacao
echo ================================================
echo          EXPOMIX BAMBU - COMPILADOR
echo ================================================
echo.
where powershell.exe >nul 2>&1
if errorlevel 1 (
  echo ERRO: Windows PowerShell nao foi encontrado.
  pause
  exit /b 1
)
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-windows.ps1"
set "BUILD_EXIT=%ERRORLEVEL%"
echo.
if not "%BUILD_EXIT%"=="0" (
  echo A compilacao falhou. Envie o arquivo build-log.txt para diagnostico.
) else (
  echo Executavel criado em publish\EXPOMIX_BAMBUv[versao].exe
)
echo.
pause
exit /b %BUILD_EXIT%
