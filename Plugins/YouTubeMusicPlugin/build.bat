@echo off
setlocal

:: Find VS 2022 installation
set "VCVARS="
for %%d in (
    "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
    "C:\Program Files\Microsoft Visual Studio\18\Professional\VC\Auxiliary\Build\vcvars64.bat"
    "C:\Program Files\Microsoft Visual Studio\18\Enterprise\VC\Auxiliary\Build\vcvars64.bat"
    "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
    "C:\Program Files\Microsoft Visual Studio\2022\Professional\VC\Auxiliary\Build\vcvars64.bat"
    "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\VC\Auxiliary\Build\vcvars64.bat"
    "C:\Program Files\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
) do (
    if exist %%d set "VCVARS=%%d"
)

if not defined VCVARS (
    echo ERROR: Visual Studio 2022 not found.
    exit /b 1
)

echo Using: %VCVARS%
call %VCVARS% >nul 2>&1

echo Compiling YouTubeMusicPlugin.dll ...

if not exist bin mkdir bin

cl.exe /std:c++20 /EHsc /O2 /W3 /nologo ^
    /I "..\SDK\include" ^
    YouTubeMusicPlugin.cpp ^
    /LD /Fe:bin\YouTubeMusicPlugin.dll ^
    /link /DLL

if %ERRORLEVEL% neq 0 (
    echo Build FAILED.
    exit /b %ERRORLEVEL%
)

echo.
echo Build succeeded: bin\YouTubeMusicPlugin.dll
echo.
echo Next: copy bin\YouTubeMusicPlugin.dll  to  ^<server^>\plugins\
echo       (config + youtube.txt go in ^<server^>\plugins\YouTubeMusicPlugin\)
endlocal
