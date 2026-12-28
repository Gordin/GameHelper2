@echo off
setlocal enabledelayedexpansion

REM ============================================================
REM  GameHelper2 release builder
REM  Usage: release.bat <commit-or-tag-or-branch>
REM  - Checks out the given ref into .\release_build (git worktree)
REM  - Builds the solution in Release
REM  - Produces GameHelper2_<ref>.zip with a top-level GameHelper\ folder
REM  - Saves the zip AND an unzipped GameHelper\ folder into OUTDIR (below)
REM  NOTE: only COMMITTED changes are built. Commit your changes first.
REM ============================================================

REM ---- Where the finished release is saved ----
set "OUTDIR=C:\Users\ziffr\Documents\PathGamingCHair\GH2"

if "%~1"=="" (
    echo ERROR: No commit/tag specified.
    echo Usage: %~nx0 ^<commit-or-tag-or-branch^>
    exit /b 1
)

set "REF=%~1"
set "ROOT=%~dp0"
REM Strip trailing backslash so quoted paths don't end in \" (which escapes the quote)
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"
set "WORKTREE=%ROOT%\release_build"
REM Make the ref safe for use in a filename (replace / with _)
set "SAFEREF=%REF:/=_%"
set "ZIPNAME=GameHelper2_%SAFEREF%.zip"
set "ZIPPATH=%OUTDIR%\%ZIPNAME%"

if not exist "%OUTDIR%" mkdir "%OUTDIR%"
if not exist "%OUTDIR%" (
    echo ERROR: Could not create output folder "%OUTDIR%".
    exit /b 1
)

echo === Preparing clean worktree for ref "%REF%" ===

REM Remove any previous worktree/folder
if exist "%WORKTREE%" (
    git -C "%ROOT%" worktree remove --force "%WORKTREE%" >nul 2>&1
    if exist "%WORKTREE%" rmdir /s /q "%WORKTREE%"
)

git -C "%ROOT%" worktree add --detach "%WORKTREE%" "%REF%"
if errorlevel 1 (
    echo ERROR: Failed to check out "%REF%".
    exit /b 1
)

echo === Building solution (Release) ===
pushd "%WORKTREE%"
dotnet build GameOverlay.sln -c Release
if errorlevel 1 (
    echo ERROR: Build failed.
    popd
    git -C "%ROOT%" worktree remove --force "%WORKTREE%" >nul 2>&1
    exit /b 1
)
popd

set "BUILDOUT=%WORKTREE%\GameHelper\bin\Release\net10.0-windows\win-x64"
if not exist "%BUILDOUT%" (
    echo ERROR: Build output not found at "%BUILDOUT%".
    git -C "%ROOT%" worktree remove --force "%WORKTREE%" >nul 2>&1
    exit /b 1
)

echo === Packaging "%ZIPNAME%" ===
if exist "%ZIPPATH%" del /q "%ZIPPATH%"

REM Stage the output under a folder named "GameHelper" so the zip has that as its top-level folder
set "STAGE=%WORKTREE%\_stage"
if exist "%STAGE%" rmdir /s /q "%STAGE%"
mkdir "%STAGE%\GameHelper"

powershell -NoProfile -Command "Copy-Item -Path '%BUILDOUT%\*' -Destination '%STAGE%\GameHelper' -Recurse -Force"
if errorlevel 1 (
    echo ERROR: Failed to stage files.
    git -C "%ROOT%" worktree remove --force "%WORKTREE%" >nul 2>&1
    exit /b 1
)

powershell -NoProfile -Command "Compress-Archive -Path '%STAGE%\GameHelper' -DestinationPath '%ZIPPATH%' -Force"
if errorlevel 1 (
    echo ERROR: Failed to create zip.
    git -C "%ROOT%" worktree remove --force "%WORKTREE%" >nul 2>&1
    exit /b 1
)

REM Also keep an unzipped, ready-to-run copy in the output folder.
REM Files are overwritten but nothing else in the folder is deleted, so saved settings survive.
REM (Delete this block if you only want the zip.)
powershell -NoProfile -Command "Copy-Item -Path '%STAGE%\GameHelper' -Destination '%OUTDIR%' -Recurse -Force"
if errorlevel 1 (
    echo WARNING: Could not copy the unzipped folder. Is GameHelper still running?
)

REM Sign only versioned releases. The key must be pinned in the actual tagged build.
set "SIGN_FAILED="
if "%REF:~0,1%"=="v" (
    pwsh -NoProfile -File "%ROOT%\tools\Sign-GameHelperRelease.ps1" -Zip "%ZIPPATH%" -BuiltAssembly "%BUILDOUT%\GameHelper.dll" -PublicKeys "%WORKTREE%\GameHelper\Updates\ReleaseKeys.txt"
    if errorlevel 1 set "SIGN_FAILED=1"
)

echo === Cleaning up worktree ===
git -C "%ROOT%" worktree remove --force "%WORKTREE%" >nul 2>&1
if exist "%WORKTREE%" rmdir /s /q "%WORKTREE%"

echo.
if defined SIGN_FAILED (
    echo ERROR: Signing failed. Do not publish the ZIP.
    exit /b 1
)
if "%REF:~0,1%"=="v" (
    echo Created: %OUTDIR%\GameHelper2_%SAFEREF%.manifest.json
    echo Created: %OUTDIR%\GameHelper2_%SAFEREF%.manifest.sig
) else (
    echo Local unsigned build. Updater will reject this ZIP.
)
echo === DONE ===
echo Created: %ZIPPATH%
echo Ready to run: %OUTDIR%\GameHelper\GameHelper.exe
endlocal
