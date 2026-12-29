@echo off
setlocal
cd /d "%~dp0\.."
if not defined PYTHON set "PYTHON=python"
"%PYTHON%" -B native\pack.py build --half-embedding || exit /b 1
cl /nologo /std:c++17 /O2 /MT /EHsc /utf-8 /fp:fast /arch:AVX2 /D__FMA__=1 /DSW_DESKTOP_DEPTH=Adaptive /Ibuild /Inative /DSW_REPORT_DEPTH=1 desktop\windows\native\sky.cpp /Fobuild\sky.obj /LD /Fe:build\sky.dll /link /INCREMENTAL:NO /Brepro /EXPORT:sw_step /EXPORT:sw_snapshot /EXPORT:sw_retarget /EXPORT:sw_last_depth /EXPORT:sw_create /EXPORT:sw_destroy || exit /b 1
exit /b 0
