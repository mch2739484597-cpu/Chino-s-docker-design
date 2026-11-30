param([string]$Zig = 'zig',[ValidateSet('x64','x86')][string]$Architecture='x64')
$target=if($Architecture -eq 'x64'){'x86_64-windows-gnu'}else{'x86-windows-gnu'}
$output=if($Architecture -eq 'x64'){'work/LumaGenie.dll'}else{'work/x86/LumaGenie.dll'}
$ErrorActionPreference='Stop'
& $Zig c++ -target $target -std=c++17 -O2 -s -shared -static -o $output work/Genie.cpp work/ChatAudio.cpp work/DesktopLayout.cpp -lole32 -lshell32 -luuid -ld3d11 -ldxgi -ldcomp -ld3dcompiler_47 -ldwmapi -luser32 -ldxguid
exit $LASTEXITCODE
