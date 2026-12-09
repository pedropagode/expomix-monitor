@echo off
setlocal
cd /d "%~dp0"
title EXPOMIX BAMBU - Controle de Build e Releases
:menu
cls
echo ==========================================================
echo       EXPOMIX BAMBU - CONTROLE DE BUILD / PUBLICACAO
echo ==========================================================
echo Repositorio: pedropagode/expomix-monitor
echo.
echo  [1] Build local (selecionar versao)
echo  [2] Publicar nova versao no GitHub
echo  [3] Reenviar uma versao existente (substituir release/tag)
echo  [4] Sair
echo.
set "CHOICE="
set /p CHOICE=Selecione uma opcao: 
if "%CHOICE%"=="1" goto build
if "%CHOICE%"=="2" goto publish
if "%CHOICE%"=="3" goto reupload
if "%CHOICE%"=="4" exit /b 0
goto menu

:build
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\release-manager.ps1" -Mode Build
echo.
pause
goto menu

:publish
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\release-manager.ps1" -Mode Publish
echo.
pause
goto menu

:reupload
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\release-manager.ps1" -Mode Reupload
echo.
pause
goto menu
