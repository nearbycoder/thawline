#!/bin/zsh
# Builds the headless balance simulator using the .NET runtime and Roslyn bundled with Unity.
set -e
here=${0:A:h}
# set UNITY_APP if your Unity 6000.3.30f1 is somewhere else
UNITY=${UNITY_APP:-/Applications/Unity/Hub/Editor/6000.3.30f1/Unity.app}
DOTNET=$UNITY/Contents/Resources/Scripting/NetCoreRuntime/dotnet
CSC=$UNITY/Contents/Resources/Scripting/DotNetSdkRoslyn/csc.dll
FW=$(ls -d $UNITY/Contents/Resources/Scripting/NetCoreRuntime/shared/Microsoft.NETCore.App/* | head -1)
out=${BOTSIM_OUT:-$here/bin}
mkdir -p $out
refs=()
for f in $FW/*.dll; do
  case ${f:t} in Microsoft.VisualBasic*|mscorlib.dll|netstandard.dll|System.Private.*) ;; *) refs+=(-r:$f);; esac
done
refs+=(-r:$FW/netstandard.dll -r:$FW/System.Private.CoreLib.dll)
core=$here/../../game/Assets/Thawline/Scripts/Core
$DOTNET $CSC -nologo -target:exe -optimize+ -unsafe -langversion:latest -nullable:disable -out:$out/botsim.dll $refs \
  $here/Shim.cs $here/BotMain.cs $core/*.cs
cat > $out/botsim.runtimeconfig.json <<JSON
{"runtimeOptions":{"tfm":"net6.0","framework":{"name":"Microsoft.NETCore.App","version":"${FW:t}"},"configProperties":{"System.GC.Server":false}}}
JSON
echo "built $out/botsim.dll"
