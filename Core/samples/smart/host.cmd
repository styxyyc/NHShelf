@echo off
call "%~1" -arch=x64 -host_arch=x64 -no_logo
if errorlevel 1 exit /b 1
cl /nologo /std:c++17 /EHsc /utf-8 /LD /I"%~2\include" /I"%~2\include\win32" "%~3\Core\android\bridge.cpp" nhshelf_core.dll.lib /Fe:nhcbz_jni.dll
if errorlevel 1 exit /b 1
cl /nologo /std:c++17 /EHsc /utf-8 /LD /I. /I"%~4" ohos\bridge.cpp nhshelf_core.dll.lib node.lib /link /out:oh.node
exit /b %errorlevel%
