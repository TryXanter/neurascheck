@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "FLAGS=/nologo /platform:x64 /optimize+ /utf8output /win32manifest:app.manifest /win32icon:Neuras21.ico /resource:avatar.png,NeurasCheck.avatar.png /resource:rules.txt,NeurasCheck.rules /resource:sha256.txt,NeurasCheck.sha256 /r:System.Runtime.Serialization.dll /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.ServiceProcess.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll"
"%CSC%" %FLAGS% /target:winexe /out:NeurasCheck_v2.6.3.exe src\*.cs
if errorlevel 1 goto failed
if /I not "%~1"=="test" goto ok
if not exist qa mkdir qa
"%CSC%" %FLAGS% /target:exe /main:NeurasSS.CheckSuite /out:qa\checks.exe src\*.cs tests\*.cs
if errorlevel 1 goto failed
qa\checks.exe qa
if errorlevel 1 goto failed
:ok
echo Built NeurasCheck_v2.6.3.exe
popd
exit /b 0
:failed
popd
exit /b 1
