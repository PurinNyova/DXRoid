@echo off
rem Rebuilds the Windows game in a NEW folder from a DXRoid data folder and its windows\ restore files.
rem Double-click, or: restore.bat "D:\Games\Restored". Only reads the DXRoid folder; an SD card stays as it is.
setlocal DisableDelayedExpansion
for %%D in ("%~dp0..") do set "android=%%~fD"
set "dest=%~1"
if not defined dest set /p "dest=New folder for the Windows game (e.g. D:\Games\Restored): "
if not defined dest exit /b 1
set "dest=%dest:"=%"
for %%D in ("%dest%") do set "dest=%%~fD"
if exist "%dest%" (
    echo "%dest%" already exists. Choose a new folder.
    if "%~1"=="" pause
    exit /b 1
)
set "opts=/E /COPY:DT /MT:8 /R:1 /W:1 /NP /NFL /NDL /NJH"
rem Shared data first, without the Android asset bundles, then the original Windows files.
for /d %%D in ("%android%\*_Data") do (
    robocopy "%%D\StreamingAssets" "%dest%\%%~nxD\StreamingAssets" %opts% /XD "%%D\StreamingAssets\A000\AssetBundleImages" "%dest%"
    if errorlevel 8 set "failed=1"
)
robocopy "%~dp0." "%dest%" %opts% /XD "%dest%" /XF "%~f0"
if errorlevel 8 set "failed=1"
if defined failed (
    echo Restore FAILED. "%dest%" is incomplete; see the errors above.
) else (
    echo Done. Start the game from "%dest%" the way you did before.
)
if "%~1"=="" pause
if defined failed exit /b 1
exit /b 0
